using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Plugins;

// 由服务契约供需推导插件依赖并解析拓扑启动顺序
public static class PluginDependencyResolver
{
    // 解析拓扑启动顺序，拦截提供方数量不符与循环依赖
    public static IReadOnlyList<PluginDescriptor> ResolveStartupOrder(
        IReadOnlyList<PluginDescriptor> descriptors,
        Func<Type, int> countHostProvided)
    {
        ArgumentNullException.ThrowIfNull(descriptors);
        ArgumentNullException.ThrowIfNull(countHostProvided);

        var descriptorMap = BuildDescriptorMap(descriptors);
        var providers = MapServiceProviders(descriptors);
        EnsureProviderCounts(descriptors, providers, countHostProvided);
        var upstreamIds = MapUpstreamIds(descriptors, providers);
        return SortByPendingUpstream(descriptors, descriptorMap, upstreamIds);
    }

    // 按拓扑正序收集目标插件的全部传递下游标识
    internal static HashSet<string> CollectTransitiveDependentIds(
        IEnumerable<PluginDescriptor> startupOrder,
        PluginDescriptor target)
    {
        var staleServices = new HashSet<Type>(target.ProvidedServices);
        var dependentIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var descriptor in startupOrder)
        {
            if (ConsumedServices(descriptor).Any(staleServices.Contains))
            {
                staleServices.UnionWith(descriptor.ProvidedServices);
                dependentIds.Add(descriptor.Id);
            }
        }

        return dependentIds;
    }

    // 建立插件唯一索引并拦截重复注册
    private static Dictionary<string, PluginDescriptor> BuildDescriptorMap(
        IReadOnlyList<PluginDescriptor> descriptors)
    {
        var map = new Dictionary<string, PluginDescriptor>(descriptors.Count, StringComparer.OrdinalIgnoreCase);

        foreach (var descriptor in descriptors)
        {
            ArgumentNullException.ThrowIfNull(descriptor);

            if (!map.TryAdd(descriptor.Id, descriptor))
            {
                throw new InvalidOperationException(
                    $"Duplicate plugin id '{descriptor.Id}' was detected.");
            }
        }

        return map;
    }

    // 汇总插件以必需、可选或集合方式消费的契约
    private static IEnumerable<Type> ConsumedServices(PluginDescriptor descriptor) =>
        descriptor.RequiredServices
            .Concat(descriptor.OptionalServices)
            .Concat(descriptor.CollectedServices);

    // 建立契约到其全部提供方插件的索引
    private static Dictionary<Type, List<PluginDescriptor>> MapServiceProviders(
        IReadOnlyList<PluginDescriptor> descriptors)
    {
        var providers = new Dictionary<Type, List<PluginDescriptor>>();

        foreach (var descriptor in descriptors)
        {
            foreach (var contract in descriptor.ProvidedServices)
            {
                if (!providers.TryGetValue(contract, out var contractProviders))
                {
                    contractProviders = [];
                    providers[contract] = contractProviders;
                }

                contractProviders.Add(descriptor);
            }
        }

        return providers;
    }

    // 按消费方声明校验必需与可选契约的提供方数量
    private static void EnsureProviderCounts(
        IReadOnlyList<PluginDescriptor> descriptors,
        Dictionary<Type, List<PluginDescriptor>> providers,
        Func<Type, int> countHostProvided)
    {
        foreach (var consumer in descriptors)
        {
            foreach (var contract in consumer.RequiredServices)
            {
                var sources = ListSources(contract, providers, countHostProvided);
                if (sources.Count == 0)
                {
                    throw new InvalidOperationException(
                        $"Plugin '{consumer.Id}' requires service '{contract.FullName}', but no registered plugin or host provides it.");
                }

                EnsureAtMostOneSource(consumer, contract, sources, "requires exactly one provider");
            }

            foreach (var contract in consumer.OptionalServices)
            {
                var sources = ListSources(contract, providers, countHostProvided);
                EnsureAtMostOneSource(consumer, contract, sources, "accepts at most one provider");
            }
        }
    }

    // 列出契约的全部提供来源，含插件与宿主实例
    private static List<string> ListSources(
        Type contract,
        Dictionary<Type, List<PluginDescriptor>> providers,
        Func<Type, int> countHostProvided)
    {
        List<string> sources = [];

        if (providers.TryGetValue(contract, out var contractProviders))
        {
            sources.AddRange(contractProviders.Select(provider => $"'{provider.Id}'"));
        }

        sources.AddRange(Enumerable.Repeat("the host", countHostProvided(contract)));
        return sources;
    }

    // 拦截要求唯一的契约出现多个提供来源
    private static void EnsureAtMostOneSource(
        PluginDescriptor consumer,
        Type contract,
        List<string> sources,
        string expectation)
    {
        if (sources.Count <= 1)
        {
            return;
        }

        throw new InvalidOperationException(
            $"Plugin '{consumer.Id}' {expectation} of service '{contract.FullName}', " +
            $"but {sources.Count} are registered: {string.Join(", ", sources)}.");
    }

    // 由契约需求推导每个插件的直接上游插件
    private static Dictionary<string, HashSet<string>> MapUpstreamIds(
        IReadOnlyList<PluginDescriptor> descriptors,
        Dictionary<Type, List<PluginDescriptor>> providers)
    {
        var upstreamIds = new Dictionary<string, HashSet<string>>(descriptors.Count, StringComparer.OrdinalIgnoreCase);

        foreach (var descriptor in descriptors)
        {
            // 无插件提供方的契约不产生依赖边
            upstreamIds[descriptor.Id] = ConsumedServices(descriptor)
                .Where(providers.ContainsKey)
                .SelectMany(contract => providers[contract])
                .Select(provider => provider.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        return upstreamIds;
    }

    // 按待解析上游数做拓扑排序并拦截环路
    private static List<PluginDescriptor> SortByPendingUpstream(
        IReadOnlyList<PluginDescriptor> descriptors,
        Dictionary<string, PluginDescriptor> descriptorMap,
        Dictionary<string, HashSet<string>> upstreamIds)
    {
        var pendingCounts = new Dictionary<string, int>(descriptors.Count, StringComparer.OrdinalIgnoreCase);
        var downstreamIds = MapDownstreamIds(descriptors, upstreamIds);
        var readyQueue = new Queue<string>();

        foreach (var descriptor in descriptors)
        {
            pendingCounts[descriptor.Id] = upstreamIds[descriptor.Id].Count;
            if (pendingCounts[descriptor.Id] == 0)
            {
                readyQueue.Enqueue(descriptor.Id);
            }
        }

        var ordered = new List<PluginDescriptor>(descriptors.Count);

        while (readyQueue.TryDequeue(out var currentId))
        {
            ordered.Add(descriptorMap[currentId]);

            foreach (var downstreamId in downstreamIds[currentId])
            {
                if (--pendingCounts[downstreamId] == 0)
                {
                    readyQueue.Enqueue(downstreamId);
                }
            }
        }

        if (ordered.Count == descriptors.Count)
        {
            return ordered;
        }

        var unresolvedIds = descriptors
            .Where(item => pendingCounts[item.Id] > 0)
            .Select(item => item.Id)
            .ToList();
        var cycle = TraceCycle(unresolvedIds, upstreamIds);

        throw new InvalidOperationException(
            $"Circular plugin dependency detected: {string.Join(" -> ", cycle)}.");
    }

    // 将上游映射反转为每个插件的直接下游列表
    private static Dictionary<string, List<string>> MapDownstreamIds(
        IReadOnlyList<PluginDescriptor> descriptors,
        Dictionary<string, HashSet<string>> upstreamIds)
    {
        var downstreamIds = new Dictionary<string, List<string>>(descriptors.Count, StringComparer.OrdinalIgnoreCase);

        foreach (var descriptor in descriptors)
        {
            downstreamIds[descriptor.Id] = [];
        }

        foreach (var descriptor in descriptors)
        {
            foreach (var upstreamId in upstreamIds[descriptor.Id])
            {
                downstreamIds[upstreamId].Add(descriptor.Id);
            }
        }

        return downstreamIds;
    }

    // 沿未解析的上游依赖回溯出一条真实环路
    private static List<string> TraceCycle(
        List<string> unresolvedIds,
        Dictionary<string, HashSet<string>> upstreamIds)
    {
        var path = new List<string>();
        var currentId = unresolvedIds[0];

        // 未解析插件必有未解析上游，回溯必然成环
        while (!path.Contains(currentId))
        {
            path.Add(currentId);
            currentId = upstreamIds[currentId].First(unresolvedIds.Contains);
        }

        return [.. path.Skip(path.IndexOf(currentId)), currentId];
    }
}

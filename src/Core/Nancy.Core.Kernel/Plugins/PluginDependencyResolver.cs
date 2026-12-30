using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Plugins;

// 由服务契约供需推导插件依赖并解析拓扑启动顺序
public static class PluginDependencyResolver
{
    // 解析拓扑启动顺序，拦截重复、缺失与循环依赖
    public static IReadOnlyList<PluginDescriptor> ResolveStartupOrder(
        IReadOnlyList<PluginDescriptor> descriptors,
        Func<Type, bool> isHostProvided)
    {
        ArgumentNullException.ThrowIfNull(descriptors);
        ArgumentNullException.ThrowIfNull(isHostProvided);

        var descriptorMap = BuildDescriptorMap(descriptors);
        var providers = MapServiceProviders(descriptors);
        var upstreamIds = MapUpstreamIds(descriptors, providers, isHostProvided);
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
            if (descriptor.RequiredServices.Any(staleServices.Contains) ||
                descriptor.OptionalServices.Any(staleServices.Contains))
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

    // 建立契约到提供方的索引并拦截重复提供
    private static Dictionary<Type, PluginDescriptor> MapServiceProviders(
        IReadOnlyList<PluginDescriptor> descriptors)
    {
        var providers = new Dictionary<Type, PluginDescriptor>();

        foreach (var descriptor in descriptors)
        {
            foreach (var contract in descriptor.ProvidedServices)
            {
                if (!providers.TryAdd(contract, descriptor))
                {
                    throw new InvalidOperationException(
                        $"Service '{contract.FullName}' is provided by both '{providers[contract].Id}' and '{descriptor.Id}'.");
                }
            }
        }

        return providers;
    }

    // 由契约需求推导每个插件的直接上游并拦截缺失
    private static Dictionary<string, HashSet<string>> MapUpstreamIds(
        IReadOnlyList<PluginDescriptor> descriptors,
        Dictionary<Type, PluginDescriptor> providers,
        Func<Type, bool> isHostProvided)
    {
        var upstreamIds = new Dictionary<string, HashSet<string>>(descriptors.Count, StringComparer.OrdinalIgnoreCase);

        foreach (var descriptor in descriptors)
        {
            var missing = descriptor.RequiredServices
                .FirstOrDefault(contract => !providers.ContainsKey(contract) && !isHostProvided(contract));
            if (missing is not null)
            {
                throw new InvalidOperationException(
                    $"Plugin '{descriptor.Id}' requires service '{missing.FullName}', but no registered plugin or host provides it.");
            }

            // 可选契约无提供方时不产生依赖边
            upstreamIds[descriptor.Id] = descriptor.RequiredServices
                .Concat(descriptor.OptionalServices)
                .Where(providers.ContainsKey)
                .Select(contract => providers[contract].Id)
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

using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Plugins;

// 插件依赖关系校验与拓扑启动顺序解析器
public static class PluginDependencyResolver
{
    // 解析拓扑启动顺序，拦截缺失与循环依赖
    public static IReadOnlyList<PluginDescriptor> ResolveStartupOrder(
        IReadOnlyList<PluginDescriptor> descriptors)
    {
        ArgumentNullException.ThrowIfNull(descriptors);

        if (descriptors.Count == 0)
        {
            return [];
        }

        var descriptorMap = BuildDescriptorMap(descriptors);
        var inDegrees = new Dictionary<string, int>(descriptors.Count, StringComparer.OrdinalIgnoreCase);
        var dependents = new Dictionary<string, List<string>>(descriptors.Count, StringComparer.OrdinalIgnoreCase);

        foreach (var descriptor in descriptors)
        {
            inDegrees[descriptor.Id] = 0;
            dependents[descriptor.Id] = [];
        }

        foreach (var descriptor in descriptors)
        {
            RegisterPluginEdges(descriptor, descriptorMap, inDegrees, dependents);
        }

        return SortByInDegree(descriptors, descriptorMap, inDegrees, dependents);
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

    // 校验单个插件前置依赖并构建入度边
    private static void RegisterPluginEdges(
        PluginDescriptor descriptor,
        Dictionary<string, PluginDescriptor> descriptorMap,
        Dictionary<string, int> inDegrees,
        Dictionary<string, List<string>> dependents)
    {
        foreach (var dependencyId in descriptor.Dependencies)
        {
            if (!descriptorMap.TryGetValue(dependencyId, out var dependencyDescriptor))
            {
                throw new InvalidOperationException(
                    $"Plugin '{descriptor.Id}' depends on missing plugin '{dependencyId}'.");
            }

            dependents[dependencyDescriptor.Id].Add(descriptor.Id);
            inDegrees[descriptor.Id]++;
        }
    }

    // 执行入度拓扑排序并检测循环依赖
    private static List<PluginDescriptor> SortByInDegree(
        IReadOnlyList<PluginDescriptor> descriptors,
        Dictionary<string, PluginDescriptor> descriptorMap,
        Dictionary<string, int> inDegrees,
        Dictionary<string, List<string>> dependents)
    {
        var readyQueue = new Queue<string>();

        foreach (var descriptor in descriptors)
        {
            if (inDegrees[descriptor.Id] == 0)
            {
                readyQueue.Enqueue(descriptor.Id);
            }
        }

        var ordered = new List<PluginDescriptor>(descriptors.Count);

        while (readyQueue.Count > 0)
        {
            var currentId = readyQueue.Dequeue();
            ordered.Add(descriptorMap[currentId]);
            ReleaseDependents(currentId, dependents, inDegrees, readyQueue);
        }

        if (ordered.Count != descriptors.Count)
        {
            var cycleIds = descriptors
                .Where(item => inDegrees[item.Id] > 0)
                .Select(item => item.Id);

            throw new InvalidOperationException(
                $"Circular plugin dependency detected among: {string.Join(", ", cycleIds)}.");
        }

        return ordered;
    }

    // 递减下游插件入度并将就绪节点入队
    private static void ReleaseDependents(
        string completedId,
        Dictionary<string, List<string>> dependents,
        Dictionary<string, int> inDegrees,
        Queue<string> readyQueue)
    {
        foreach (var dependentId in dependents[completedId])
        {
            inDegrees[dependentId]--;
            if (inDegrees[dependentId] == 0)
            {
                readyQueue.Enqueue(dependentId);
            }
        }
    }
}

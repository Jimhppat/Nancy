using System.Collections.ObjectModel;

namespace Nancy.Core.Abstractions.Plugins;

// 插件模块元数据与前置依赖声明
public sealed class PluginDescriptor
{
    // 构建并校验插件元数据合法性
    public PluginDescriptor(
        string id,
        string name,
        Version version,
        IEnumerable<string>? dependencies = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(version);

        Id = id.Trim();
        Name = name.Trim();
        Version = version;
        Dependencies = NormalizeDependencies(Id, dependencies);
    }

    public string Id { get; }

    public string Name { get; }

    public Version Version { get; }

    public IReadOnlyList<string> Dependencies { get; }

    // 格式化输出插件标识与版本
    public override string ToString() => $"{Name} ({Id} v{Version})";

    // 去重并校验前置依赖列表，拦截自依赖
    private static ReadOnlyCollection<string> NormalizeDependencies(
        string pluginId,
        IEnumerable<string>? dependencies)
    {
        if (dependencies is null)
        {
            return ReadOnlyCollection<string>.Empty;
        }

        var uniqueIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        foreach (var rawDependency in dependencies)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rawDependency, nameof(dependencies));
            var normalized = rawDependency.Trim();

            if (string.Equals(pluginId, normalized, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Plugin '{pluginId}' cannot depend on itself.", nameof(dependencies));
            }

            if (uniqueIds.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result.Count == 0
            ? ReadOnlyCollection<string>.Empty
            : result.AsReadOnly();
    }
}
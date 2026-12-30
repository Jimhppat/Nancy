using System.Collections.ObjectModel;

namespace Nancy.Core.Abstractions.Plugins;

// 插件模块元数据与服务契约供需声明
public sealed class PluginDescriptor
{
    // 构建并校验插件元数据与契约声明合法性
    public PluginDescriptor(
        string id,
        string name,
        Version version,
        IEnumerable<Type>? providedServices = null,
        IEnumerable<Type>? requiredServices = null,
        IEnumerable<Type>? optionalServices = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(version);

        Id = id.Trim();
        Name = name.Trim();
        Version = version;
        ProvidedServices = NormalizeContracts(providedServices, nameof(providedServices));
        RequiredServices = NormalizeContracts(requiredServices, nameof(requiredServices));
        OptionalServices = NormalizeContracts(optionalServices, nameof(optionalServices));

        EnsureNoOverlap(RequiredServices, ProvidedServices, "requires a service it provides itself");
        EnsureNoOverlap(OptionalServices, ProvidedServices, "optionally uses a service it provides itself");
        EnsureNoOverlap(RequiredServices, OptionalServices, "declares a service as both required and optional");
    }

    public string Id { get; }

    public string Name { get; }

    public Version Version { get; }

    // 本插件在初始化阶段注册的服务契约
    public IReadOnlyList<Type> ProvidedServices { get; }

    // 无提供方时拒绝启动的必需服务契约
    public IReadOnlyList<Type> RequiredServices { get; }

    // 有提供方时才使用的可选服务契约
    public IReadOnlyList<Type> OptionalServices { get; }

    // 格式化输出插件标识与版本
    public override string ToString() => $"{Name} ({Id} v{Version})";

    // 去重契约列表并拦截空项
    private static ReadOnlyCollection<Type> NormalizeContracts(IEnumerable<Type>? contracts, string paramName)
    {
        if (contracts is null)
        {
            return ReadOnlyCollection<Type>.Empty;
        }

        var result = new List<Type>();

        foreach (var contract in contracts)
        {
            if (contract is null)
            {
                throw new ArgumentException("Service contract types cannot be null.", paramName);
            }

            if (!result.Contains(contract))
            {
                result.Add(contract);
            }
        }

        return result.AsReadOnly();
    }

    // 拦截同一契约出现在两类互斥声明中
    private void EnsureNoOverlap(IReadOnlyList<Type> first, IReadOnlyList<Type> second, string violation)
    {
        var overlap = first.FirstOrDefault(second.Contains);
        if (overlap is not null)
        {
            throw new ArgumentException($"Plugin '{Id}' {violation}: '{overlap.FullName}'.");
        }
    }
}

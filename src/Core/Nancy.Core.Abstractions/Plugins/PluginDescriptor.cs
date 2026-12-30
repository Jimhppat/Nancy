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
        IEnumerable<Type>? optionalServices = null,
        IEnumerable<Type>? collectedServices = null)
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
        CollectedServices = NormalizeContracts(collectedServices, nameof(collectedServices));

        EnsureEachContractDeclaredOnce();
    }

    public string Id { get; }

    public string Name { get; }

    public Version Version { get; }

    // 本插件在初始化阶段注册的服务契约
    public IReadOnlyList<Type> ProvidedServices { get; }

    // 必须恰有一个提供方的必需服务契约
    public IReadOnlyList<Type> RequiredServices { get; }

    // 至多一个提供方、有则使用的可选服务契约
    public IReadOnlyList<Type> OptionalServices { get; }

    // 提供方数量不限、全部取用的集合服务契约
    public IReadOnlyList<Type> CollectedServices { get; }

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

    // 拦截同一契约出现在两类声明中
    private void EnsureEachContractDeclaredOnce()
    {
        var declaredIn = new Dictionary<Type, string>();
        (string Kind, IReadOnlyList<Type> Contracts)[] declarations =
        [
            (nameof(ProvidedServices), ProvidedServices),
            (nameof(RequiredServices), RequiredServices),
            (nameof(OptionalServices), OptionalServices),
            (nameof(CollectedServices), CollectedServices),
        ];

        foreach (var (kind, contracts) in declarations)
        {
            foreach (var contract in contracts)
            {
                if (!declaredIn.TryAdd(contract, kind))
                {
                    throw new ArgumentException(
                        $"Plugin '{Id}' declares service '{contract.FullName}' in both {declaredIn[contract]} and {kind}.");
                }
            }
        }
    }
}

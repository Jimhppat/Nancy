using System.Diagnostics.CodeAnalysis;
using Nancy.Core.Abstractions.Services;

namespace Nancy.Core.Kernel.Services;

// 绑定插件身份与依赖边界的服务注册表视图
internal sealed class PluginScopedServiceRegistry : IServiceRegistry
{
    private readonly ServiceRegistry _root;
    private readonly string _pluginId;
    private readonly HashSet<string> _declaredDependencies;

    // 构建绑定特定插件标识与依赖集合的受限视图
    public PluginScopedServiceRegistry(
        ServiceRegistry root,
        string pluginId,
        IEnumerable<string> declaredDependencies)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(declaredDependencies);

        _root = root;
        _pluginId = pluginId;
        _declaredDependencies = new HashSet<string>(declaredDependencies, StringComparer.OrdinalIgnoreCase);
    }

    // 以当前插件作为归属方注册单例服务契约
    public void Register<TService>(TService instance) where TService : class =>
        _root.RegisterOwned(instance, _pluginId);

    // 在当前插件授权依赖范围内尝试解析服务
    public bool TryResolve<TService>([NotNullWhen(true)] out TService? service) where TService : class =>
        _root.TryResolveForPlugin(_pluginId, _declaredDependencies, out service);

    // 在当前插件授权依赖范围内解析必需服务
    public TService ResolveRequired<TService>() where TService : class =>
        _root.ResolveRequiredForPlugin<TService>(_pluginId, _declaredDependencies);
}

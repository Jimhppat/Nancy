using System.Diagnostics.CodeAnalysis;
using Nancy.Core.Abstractions.Services;

namespace Nancy.Core.Kernel.Services;

// 绑定插件身份、依赖边界与在役校验的服务视图
internal sealed class PluginScopedServiceRegistry : IServiceRegistry
{
    private readonly ServiceRegistry _root;
    private readonly string _pluginId;
    private readonly HashSet<string> _declaredDependencies;
    private readonly Func<Action, bool> _tryRunWhileOwnerActive;

    // 构建绑定插件标识、依赖集合与在役闸门的视图
    public PluginScopedServiceRegistry(
        ServiceRegistry root,
        string pluginId,
        IEnumerable<string> declaredDependencies,
        Func<Action, bool> tryRunWhileOwnerActive)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(declaredDependencies);
        ArgumentNullException.ThrowIfNull(tryRunWhileOwnerActive);

        _root = root;
        _pluginId = pluginId;
        _declaredDependencies = new HashSet<string>(declaredDependencies, StringComparer.OrdinalIgnoreCase);
        _tryRunWhileOwnerActive = tryRunWhileOwnerActive;
    }

    // 仅在归属实例仍在役时以其名义注册服务
    public void Register<TService>(TService instance) where TService : class
    {
        if (_tryRunWhileOwnerActive(() => _root.RegisterOwned(instance, _pluginId)))
        {
            return;
        }

        throw new InvalidOperationException(
            $"Plugin '{_pluginId}' can no longer register services: its instance is faulted, disposed, or replaced.");
    }

    // 在当前插件授权依赖范围内尝试解析服务
    public bool TryResolve<TService>([NotNullWhen(true)] out TService? service) where TService : class =>
        _root.TryResolveForPlugin(_pluginId, _declaredDependencies, out service);

    // 在当前插件授权依赖范围内解析必需服务
    public TService ResolveRequired<TService>() where TService : class =>
        _root.ResolveRequiredForPlugin<TService>(_pluginId, _declaredDependencies);
}

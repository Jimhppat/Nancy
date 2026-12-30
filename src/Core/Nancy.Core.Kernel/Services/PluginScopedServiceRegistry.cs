using System.Diagnostics.CodeAnalysis;
using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Abstractions.Services;

namespace Nancy.Core.Kernel.Services;

// 按插件契约声明与在役状态受限的服务视图
internal sealed class PluginScopedServiceRegistry : IServiceRegistry
{
    private readonly ServiceRegistry _root;
    private readonly string _pluginId;
    private readonly HashSet<Type> _registrableContracts;
    private readonly HashSet<Type> _singleContracts;
    private readonly HashSet<Type> _collectedContracts;
    private readonly Func<Action, bool> _tryRunWhileOwnerActive;

    // 构建绑定插件契约声明与在役闸门的视图
    public PluginScopedServiceRegistry(
        ServiceRegistry root,
        PluginDescriptor descriptor,
        Func<Action, bool> tryRunWhileOwnerActive)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(tryRunWhileOwnerActive);

        _root = root;
        _pluginId = descriptor.Id;
        _registrableContracts = [.. descriptor.ProvidedServices];
        _singleContracts =
        [
            .. descriptor.ProvidedServices,
            .. descriptor.RequiredServices,
            .. descriptor.OptionalServices,
        ];
        _collectedContracts = [.. descriptor.CollectedServices];
        _tryRunWhileOwnerActive = tryRunWhileOwnerActive;
    }

    // 仅在归属实例在役时注册其声明提供的服务
    public void Register<TService>(TService instance) where TService : class
    {
        if (!_registrableContracts.Contains(typeof(TService)))
        {
            throw new InvalidOperationException(
                $"Plugin '{_pluginId}' cannot register service '{typeof(TService).FullName}' without declaring it in ProvidedServices.");
        }

        if (_tryRunWhileOwnerActive(() => _root.RegisterOwned(instance, _pluginId)))
        {
            return;
        }

        throw new InvalidOperationException(
            $"Plugin '{_pluginId}' can no longer register services: its instance is faulted, disposed, or replaced.");
    }

    // 尝试解析当前插件声明为唯一的服务契约
    public bool TryResolve<TService>([NotNullWhen(true)] out TService? service) where TService : class
    {
        EnsureDeclared<TService>(_singleContracts, "RequiredServices or OptionalServices");
        return _root.TryResolve(out service);
    }

    // 解析当前插件声明为唯一的必需服务契约
    public TService ResolveRequired<TService>() where TService : class
    {
        EnsureDeclared<TService>(_singleContracts, "RequiredServices or OptionalServices");
        return _root.ResolveRequired<TService>();
    }

    // 解析当前插件声明为集合的契约的全部实例
    public IReadOnlyList<TService> ResolveAll<TService>() where TService : class
    {
        EnsureDeclared<TService>(_collectedContracts, "CollectedServices");
        return _root.ResolveAll<TService>();
    }

    // 拦截解析未按该方式声明的契约，保证顺序推导可信
    private void EnsureDeclared<TService>(HashSet<Type> declaredContracts, string requiredDeclaration)
    {
        if (declaredContracts.Contains(typeof(TService)))
        {
            return;
        }

        throw new InvalidOperationException(
            $"Plugin '{_pluginId}' cannot resolve service '{typeof(TService).FullName}' without declaring it in {requiredDeclaration}.");
    }
}

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Nancy.Core.Abstractions.Services;

namespace Nancy.Core.Kernel.Services;

// 线程安全且记录插件归属的单例服务注册表
public sealed class ServiceRegistry : IServiceRegistry
{
    private sealed record ServiceEntry(object Instance, string? OwnerPluginId);

    private readonly ConcurrentDictionary<Type, ServiceEntry> _services = new();

    // 注册内核或宿主级单例服务，拦截重复注册
    public void Register<TService>(TService instance) where TService : class =>
        RegisterCore(instance, ownerPluginId: null);

    // 尝试按契约类型获取已注册实例
    public bool TryResolve<TService>([NotNullWhen(true)] out TService? service) where TService : class
    {
        if (_services.TryGetValue(typeof(TService), out var entry))
        {
            service = (TService)entry.Instance;
            return true;
        }

        service = null;
        return false;
    }

    // 获取必需服务实例，未注册则抛异常
    public TService ResolveRequired<TService>() where TService : class
    {
        if (TryResolve<TService>(out var service))
        {
            return service;
        }

        throw new InvalidOperationException(
            $"Required service '{typeof(TService).FullName}' is not registered.");
    }

    // 注册归属于指定插件的单例服务实例
    internal void RegisterOwned<TService>(TService instance, string ownerPluginId) where TService : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerPluginId);
        RegisterCore(instance, ownerPluginId);
    }

    // 校验调用方插件依赖声明后尝试解析服务
    internal bool TryResolveForPlugin<TService>(
        string callerPluginId,
        IReadOnlySet<string> declaredDependencies,
        [NotNullWhen(true)] out TService? service) where TService : class
    {
        if (!_services.TryGetValue(typeof(TService), out var entry))
        {
            service = null;
            return false;
        }

        EnsureDependencyDeclared<TService>(callerPluginId, declaredDependencies, entry.OwnerPluginId);
        service = (TService)entry.Instance;
        return true;
    }

    // 校验调用方插件依赖声明后解析必需服务
    internal TService ResolveRequiredForPlugin<TService>(
        string callerPluginId,
        IReadOnlySet<string> declaredDependencies) where TService : class
    {
        if (TryResolveForPlugin<TService>(callerPluginId, declaredDependencies, out var service))
        {
            return service;
        }

        throw new InvalidOperationException(
            $"Required service '{typeof(TService).FullName}' is not registered.");
    }

    // 移除指定故障或已销毁插件注册的全部服务
    internal void RemoveServicesOwnedBy(string ownerPluginId)
    {
        foreach (var pair in _services)
        {
            if (string.Equals(pair.Value.OwnerPluginId, ownerPluginId, StringComparison.OrdinalIgnoreCase))
            {
                _services.TryRemove(pair);
            }
        }
    }

    // 写入服务映射并拦截重复契约注册
    private void RegisterCore<TService>(TService instance, string? ownerPluginId) where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        var entry = new ServiceEntry(instance, ownerPluginId);

        if (!_services.TryAdd(typeof(TService), entry))
        {
            throw new InvalidOperationException(
                $"Service '{typeof(TService).FullName}' is already registered.");
        }
    }

    // 校验服务提供者为内核、自身或已声明依赖
    private static void EnsureDependencyDeclared<TService>(
        string callerPluginId,
        IReadOnlySet<string> declaredDependencies,
        string? ownerPluginId)
    {
        if (ownerPluginId is null)
        {
            return;
        }

        if (string.Equals(callerPluginId, ownerPluginId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (declaredDependencies.Contains(ownerPluginId))
        {
            return;
        }

        throw new InvalidOperationException(
            $"Plugin '{callerPluginId}' cannot resolve service '{typeof(TService).FullName}' provided by '{ownerPluginId}' without declaring '{ownerPluginId}' in Dependencies.");
    }
}

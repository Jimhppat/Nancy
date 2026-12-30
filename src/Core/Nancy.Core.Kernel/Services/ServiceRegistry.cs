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

    // 判断契约是否由内核或宿主直接注册
    internal bool IsHostProvided(Type contract) =>
        _services.TryGetValue(contract, out var entry) && entry.OwnerPluginId is null;

    // 判断契约当前是否由指定插件注册
    internal bool IsOwnedBy(Type contract, string pluginId) =>
        _services.TryGetValue(contract, out var entry) &&
        string.Equals(entry.OwnerPluginId, pluginId, StringComparison.OrdinalIgnoreCase);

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
}

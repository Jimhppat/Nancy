using System.Diagnostics.CodeAnalysis;
using Nancy.Core.Abstractions.Services;

namespace Nancy.Core.Kernel.Services;

// 线程安全且记录插件归属的多实例服务注册表
public sealed class ServiceRegistry : IServiceRegistry
{
    private sealed record ServiceEntry(object Instance, string? OwnerPluginId);

    private readonly Lock _sync = new();
    private readonly Dictionary<Type, List<ServiceEntry>> _services = [];

    // 为契约追加一个内核或宿主级服务实例
    public void Register<TService>(TService instance) where TService : class =>
        RegisterCore(instance, ownerPluginId: null);

    // 尝试获取契约的唯一实例，存在多个时抛异常
    public bool TryResolve<TService>([NotNullWhen(true)] out TService? service) where TService : class
    {
        lock (_sync)
        {
            if (!_services.TryGetValue(typeof(TService), out var entries) || entries.Count == 0)
            {
                service = null;
                return false;
            }

            // 多个实例时绝不替调用方挑选其一
            if (entries.Count > 1)
            {
                throw new InvalidOperationException(
                    $"Service '{typeof(TService).FullName}' has {entries.Count} registered instances; resolve them with {nameof(ResolveAll)}.");
            }

            service = (TService)entries[0].Instance;
            return true;
        }
    }

    // 获取契约的唯一实例，缺失或存在多个时抛异常
    public TService ResolveRequired<TService>() where TService : class
    {
        if (TryResolve<TService>(out var service))
        {
            return service;
        }

        throw new InvalidOperationException(
            $"Required service '{typeof(TService).FullName}' is not registered.");
    }

    // 按注册顺序获取契约的全部实例快照
    public IReadOnlyList<TService> ResolveAll<TService>() where TService : class
    {
        lock (_sync)
        {
            return _services.TryGetValue(typeof(TService), out var entries)
                ? [.. entries.Select(entry => (TService)entry.Instance)]
                : [];
        }
    }

    // 为契约追加一个归属于指定插件的服务实例
    internal void RegisterOwned<TService>(TService instance, string ownerPluginId) where TService : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerPluginId);
        RegisterCore(instance, ownerPluginId);
    }

    // 统计契约由内核或宿主直接注册的实例数
    internal int CountHostProvided(Type contract)
    {
        lock (_sync)
        {
            return _services.TryGetValue(contract, out var entries)
                ? entries.Count(entry => entry.OwnerPluginId is null)
                : 0;
        }
    }

    // 判断指定插件当前是否注册了该契约
    internal bool IsOwnedBy(Type contract, string pluginId)
    {
        lock (_sync)
        {
            return _services.TryGetValue(contract, out var entries) &&
                entries.Exists(entry => IsOwner(entry, pluginId));
        }
    }

    // 移除指定故障或已销毁插件注册的全部服务
    internal void RemoveServicesOwnedBy(string ownerPluginId)
    {
        lock (_sync)
        {
            foreach (var entries in _services.Values)
            {
                entries.RemoveAll(entry => IsOwner(entry, ownerPluginId));
            }
        }
    }

    // 在契约的实例列表末尾追加一项
    private void RegisterCore<TService>(TService instance, string? ownerPluginId) where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);

        lock (_sync)
        {
            if (!_services.TryGetValue(typeof(TService), out var entries))
            {
                entries = [];
                _services[typeof(TService)] = entries;
            }

            entries.Add(new ServiceEntry(instance, ownerPluginId));
        }
    }

    // 判断服务项是否归属于指定插件
    private static bool IsOwner(ServiceEntry entry, string pluginId) =>
        string.Equals(entry.OwnerPluginId, pluginId, StringComparison.OrdinalIgnoreCase);
}

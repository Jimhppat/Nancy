using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Nancy.Core.Abstractions.Services;

namespace Nancy.Core.Kernel.Services;

// 线程安全的内核单例服务注册表
public sealed class ServiceRegistry : IServiceRegistry
{
    private readonly ConcurrentDictionary<Type, object> _services = new();

    // 注册单例服务实例，拦截重复注册
    public void Register<TService>(TService instance) where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);

        if (!_services.TryAdd(typeof(TService), instance))
        {
            throw new InvalidOperationException(
                $"Service '{typeof(TService).FullName}' is already registered.");
        }
    }

    // 尝试按契约类型获取已注册实例
    public bool TryResolve<TService>([NotNullWhen(true)] out TService? service) where TService : class
    {
        if (_services.TryGetValue(typeof(TService), out var rawInstance))
        {
            service = (TService)rawInstance;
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
}

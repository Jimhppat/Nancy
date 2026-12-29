using System.Diagnostics.CodeAnalysis;

namespace Nancy.Core.Abstractions.Services;

// 内核服务契约注册与解析接口
public interface IServiceRegistry
{
    // 注册单例服务契约实例，重复注册抛异常
    void Register<TService>(TService instance) where TService : class;

    // 尝试按契约类型获取已注册的服务
    bool TryResolve<TService>([NotNullWhen(true)] out TService? service) where TService : class;

    // 获取必需的服务契约，缺失时抛异常
    TService ResolveRequired<TService>() where TService : class;
}
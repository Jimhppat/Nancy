using System.Diagnostics.CodeAnalysis;

namespace Nancy.Core.Abstractions.Services;

// 内核服务契约注册与解析接口
public interface IServiceRegistry
{
    // 为契约追加一个服务实例，同一契约可有多个
    void Register<TService>(TService instance) where TService : class;

    // 尝试获取契约的唯一实例，存在多个时抛异常
    bool TryResolve<TService>([NotNullWhen(true)] out TService? service) where TService : class;

    // 获取契约的唯一实例，缺失或存在多个时抛异常
    TService ResolveRequired<TService>() where TService : class;

    // 按注册顺序获取契约的全部实例，无则为空
    IReadOnlyList<TService> ResolveAll<TService>() where TService : class;
}

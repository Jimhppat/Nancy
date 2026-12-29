namespace Nancy.Core.Abstractions.Events;

// 内核模块间解耦异步事件总线契约
public interface IKernelEventBus
{
    // 异步发布内核事件并透传取消令牌
    ValueTask PublishAsync<TEvent>(TEvent kernelEvent, CancellationToken cancellationToken = default)
        where TEvent : IKernelEvent;

    // 订阅指定事件，返回句柄用于显式退订
    IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, ValueTask> handler)
        where TEvent : IKernelEvent;
}
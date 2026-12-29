using System.Collections.Concurrent;
using Nancy.Core.Abstractions.Events;

namespace Nancy.Core.Kernel.Events;

// 基于内存快照的无装箱异步事件总线
public sealed class InMemoryKernelEventBus : IKernelEventBus, IDisposable
{
    private readonly ConcurrentDictionary<Type, IEventBucket> _buckets = new();
    private int _disposed;

    // 异步发布事件并透传取消令牌
    public ValueTask PublishAsync<TEvent>(
        TEvent kernelEvent,
        CancellationToken cancellationToken = default)
        where TEvent : IKernelEvent
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (!typeof(TEvent).IsValueType && kernelEvent is null)
        {
            throw new ArgumentNullException(nameof(kernelEvent));
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (!_buckets.TryGetValue(typeof(TEvent), out var rawBucket))
        {
            return ValueTask.CompletedTask;
        }

        return ((EventBucket<TEvent>)rawBucket).PublishAsync(kernelEvent, cancellationToken);
    }

    // 订阅指定类型事件并返回显式退订句柄
    public IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, ValueTask> handler)
        where TEvent : IKernelEvent
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(handler);

        var bucket = (EventBucket<TEvent>)_buckets.GetOrAdd(
            typeof(TEvent),
            static _ => new EventBucket<TEvent>());

        return bucket.Add(handler);
    }

    // 销毁事件总线并清空全部订阅引用
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var bucket in _buckets.Values)
        {
            bucket.Clear();
        }

        _buckets.Clear();
    }
}

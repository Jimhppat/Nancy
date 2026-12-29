using Nancy.Core.Abstractions.Events;

namespace Nancy.Core.Kernel.Events;

// 事件分桶统一清理契约
internal interface IEventBucket
{
    // 清空当前分桶全部订阅
    void Clear();
}

// 按单一事件类型管理订阅快照与无锁派发
internal sealed class EventBucket<TEvent> : IEventBucket
    where TEvent : IKernelEvent
{
    private sealed class HandlerEntry(Func<TEvent, CancellationToken, ValueTask> handler)
    {
        public Func<TEvent, CancellationToken, ValueTask> Handler { get; } = handler;
    }

    private readonly Lock _sync = new();
    private HandlerEntry[] _entries = [];

    // 添加订阅处理器并返回唯一退订句柄
    public IDisposable Add(Func<TEvent, CancellationToken, ValueTask> handler)
    {
        var entry = new HandlerEntry(handler);

        lock (_sync)
        {
            _entries = [.. _entries, entry];
        }

        return new EventSubscription(() => Remove(entry));
    }

    // 基于只读快照顺序派发并聚合非取消异常
    public ValueTask PublishAsync(TEvent kernelEvent, CancellationToken cancellationToken)
    {
        var snapshot = Volatile.Read(ref _entries);
        List<Exception>? errors = null;

        for (var index = 0; index < snapshot.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            ValueTask pending;
            try
            {
                pending = snapshot[index].Handler(kernelEvent, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors ??= [];
                errors.Add(ex);
                continue;
            }

            if (!pending.IsCompletedSuccessfully)
            {
                return AwaitRemainingAsync(
                    pending,
                    snapshot,
                    index + 1,
                    kernelEvent,
                    errors,
                    cancellationToken);
            }
        }

        if (errors is not null)
        {
            throw new AggregateException(errors);
        }

        return ValueTask.CompletedTask;
    }

    // 清空当前事件类型下的全部订阅
    public void Clear()
    {
        lock (_sync)
        {
            _entries = [];
        }
    }

    // 遇到挂起或异常任务时顺序等待剩余订阅项
    private static async ValueTask AwaitRemainingAsync(
        ValueTask currentPending,
        HandlerEntry[] snapshot,
        int nextIndex,
        TEvent kernelEvent,
        List<Exception>? errors,
        CancellationToken cancellationToken)
    {
        errors = await AwaitHandlerAsync(currentPending, errors, cancellationToken).ConfigureAwait(false);

        for (var index = nextIndex; index < snapshot.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            ValueTask nextPending;
            try
            {
                nextPending = snapshot[index].Handler(kernelEvent, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors ??= [];
                errors.Add(ex);
                continue;
            }

            errors = await AwaitHandlerAsync(nextPending, errors, cancellationToken).ConfigureAwait(false);
        }

        if (errors is not null)
        {
            throw new AggregateException(errors);
        }
    }

    // 等待单个异步任务并捕获隔离非取消异常
    private static async ValueTask<List<Exception>?> AwaitHandlerAsync(
        ValueTask pending,
        List<Exception>? errors,
        CancellationToken cancellationToken)
    {
        try
        {
            await pending.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            errors ??= [];
            errors.Add(ex);
        }

        return errors;
    }

    // 按引用精确移除单个订阅项
    private void Remove(HandlerEntry target)
    {
        lock (_sync)
        {
            var index = Array.FindIndex(_entries, item => ReferenceEquals(item, target));
            if (index < 0)
            {
                return;
            }

            if (_entries.Length == 1)
            {
                _entries = [];
                return;
            }

            var updated = new HandlerEntry[_entries.Length - 1];
            Array.Copy(_entries, 0, updated, 0, index);
            Array.Copy(_entries, index + 1, updated, index, _entries.Length - index - 1);
            _entries = updated;
        }
    }
}

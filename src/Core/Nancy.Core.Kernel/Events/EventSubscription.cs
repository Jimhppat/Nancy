namespace Nancy.Core.Kernel.Events;

// 幂等线程安全的事件退订句柄
internal sealed class EventSubscription : IDisposable
{
    private Action? _unsubscribe;

    // 绑定退订回调动作
    public EventSubscription(Action unsubscribe)
    {
        ArgumentNullException.ThrowIfNull(unsubscribe);
        _unsubscribe = unsubscribe;
    }

    // 执行单次退订并释放回调委托引用
    public void Dispose()
    {
        Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
    }
}

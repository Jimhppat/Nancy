namespace Nancy.Core.Kernel.Plugins;

// 单次生命周期操作内按事件类型的通知熔断器
internal sealed class NotificationCircuit
{
    private readonly HashSet<Type> _trippedEventTypes = [];

    // 判断该类事件的订阅方是否已在本次操作超时
    public bool IsTripped<TEvent>() => _trippedEventTypes.Contains(typeof(TEvent));

    // 记录该类事件订阅方超时，后续同类通知跳过
    public void Trip<TEvent>() => _trippedEventTypes.Add(typeof(TEvent));
}

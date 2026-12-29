namespace Nancy.Core.Abstractions.Events;

// 内核事件统一标记与发生时间契约
public interface IKernelEvent
{
    // 事件产生的时间戳
    DateTimeOffset OccurredAt { get; }
}
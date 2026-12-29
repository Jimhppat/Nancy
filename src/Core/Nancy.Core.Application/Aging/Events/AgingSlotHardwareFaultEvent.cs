using Nancy.Core.Abstractions.Events;

namespace Nancy.Core.Application.Aging.Events;

// 工位分闸失败触发锁死与总急停告警内核事件
public readonly record struct AgingSlotHardwareFaultEvent(
    int SlotId,
    string? ProductId,
    Exception Fault,
    DateTimeOffset OccurredAt) : IKernelEvent;

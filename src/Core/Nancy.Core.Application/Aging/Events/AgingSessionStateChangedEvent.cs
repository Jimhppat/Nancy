using Nancy.Core.Abstractions.Events;
using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Events;

// 工位老化会话状态流转内核事件
public readonly record struct AgingSessionStateChangedEvent(
    int SlotId,
    string ProductId,
    AgingState PreviousState,
    AgingState CurrentState,
    DateTimeOffset OccurredAt,
    AgingFailureInfo? Failure = null) : IKernelEvent;

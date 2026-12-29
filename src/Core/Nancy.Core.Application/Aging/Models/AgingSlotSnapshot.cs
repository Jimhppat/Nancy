using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Models;

// 面向监控轮询的单工位老化实时快照
public readonly record struct AgingSlotSnapshot(
    int SlotId,
    string ProductId,
    AgingState State,
    TimeSpan Elapsed,
    TimeSpan TargetDuration,
    int ItemCount,
    bool AreAllItemsVerified,
    bool HasActiveFailure,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    AgingFailureInfo? Failure);

using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Models;

// 面向监控轮询的单工位老化实时状态快照
public readonly record struct AgingSlotSnapshot(
    int SlotId,
    string ProductId,
    AgingState State,
    bool IsFaultLocked,
    TimeSpan Elapsed,
    TimeSpan TargetDuration,
    int ItemCount,
    bool AreAllItemsVerified,
    bool HasActiveFailure,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    AgingFailureInfo? Failure);

using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Models;

// 工位老化进入终态时的结算归档快照
public readonly record struct AgingSessionResult(
    int SlotId,
    string ProductId,
    AgingState FinalState,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt,
    TimeSpan TargetDuration,
    AgingFailureInfo? Failure = null)
{
    public TimeSpan ActualDuration => CompletedAt - StartedAt;
}

namespace Nancy.Core.Domain.Aging;

// 产品老化触发连续不良时的故障证据快照
public sealed class AgingFailureInfo
{
    // 构建不良故障快照并校验时间先后顺序
    public AgingFailureInfo(
        string itemId,
        double triggeringValue,
        DateTimeOffset failureStartedAt,
        DateTimeOffset failedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);

        if (failedAt < failureStartedAt)
        {
            throw new ArgumentOutOfRangeException(
                nameof(failedAt),
                "FailedAt cannot be earlier than FailureStartedAt.");
        }

        ItemId = itemId.Trim();
        TriggeringValue = triggeringValue;
        FailureStartedAt = failureStartedAt;
        FailedAt = failedAt;
    }

    public string ItemId { get; }

    public double TriggeringValue { get; }

    public DateTimeOffset FailureStartedAt { get; }

    public DateTimeOffset FailedAt { get; }

    public TimeSpan ContinuousFailureDuration => FailedAt - FailureStartedAt;
}

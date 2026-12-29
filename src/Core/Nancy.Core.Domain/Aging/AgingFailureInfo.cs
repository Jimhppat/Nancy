namespace Nancy.Core.Domain.Aging;

// 老化触发不良或设备故障时的单调时钟快照
public sealed class AgingFailureInfo
{
    // 构建故障快照并校验单调耗时先后顺序
    public AgingFailureInfo(
        string itemId,
        AgingFaultKind faultKind,
        double triggeringValue,
        TimeSpan failureStartedElapsed,
        TimeSpan failedElapsed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);

        if (failureStartedElapsed < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(failureStartedElapsed),
                "FailureStartedElapsed cannot be negative.");
        }

        if (failedElapsed < failureStartedElapsed)
        {
            throw new ArgumentOutOfRangeException(
                nameof(failedElapsed),
                "FailedElapsed cannot precede FailureStartedElapsed.");
        }

        ItemId = itemId.Trim();
        FaultKind = faultKind;
        TriggeringValue = triggeringValue;
        FailureStartedElapsed = failureStartedElapsed;
        FailedElapsed = failedElapsed;
    }

    public string ItemId { get; }

    public AgingFaultKind FaultKind { get; }

    public double TriggeringValue { get; }

    public TimeSpan FailureStartedElapsed { get; }

    public TimeSpan FailedElapsed { get; }

    public TimeSpan ContinuousFailureDuration => FailedElapsed - FailureStartedElapsed;

    public bool IsDeviceFault =>
        FaultKind is AgingFaultKind.SensorInvalidReading
            or AgingFaultKind.SampleSilenceTimeout;
}

namespace Nancy.Core.Domain.Aging;

// 单测试项双层阈值防抖与采样看门狗追踪器
internal sealed class ItemEvaluationTracker
{
    // 绑定测试项索引与双层判定规则
    public ItemEvaluationTracker(int itemIndex, TestItemRule rule)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(itemIndex);
        ArgumentNullException.ThrowIfNull(rule);
        ItemIndex = itemIndex;
        Rule = rule;
    }

    public int ItemIndex { get; }

    public TestItemRule Rule { get; }

    public double? LastValue { get; private set; }

    public bool HasPassedSample { get; private set; }

    public TimeSpan? ActiveFailureStartedElapsed { get; private set; }

    public TimeSpan? LastSampledElapsed { get; private set; }

    public bool HasActiveFailure => ActiveFailureStartedElapsed.HasValue;

    // 校验采样耗时未回退于当前项历史记录
    public bool CanAcceptElapsed(TimeSpan sampleElapsed) =>
        sampleElapsed >= TimeSpan.Zero &&
        (!LastSampledElapsed.HasValue || sampleElapsed >= LastSampledElapsed.Value);

    // 分级评估采样值，触发硬瞬断、传感器故障或防抖
    public AgingFailureInfo? EvaluateSample(double value, TimeSpan sampleElapsed)
    {
        LastValue = value;
        LastSampledElapsed = sampleElapsed;

        var grade = Rule.EvaluateReading(value);
        if (grade == SampleReadingGrade.InBounds)
        {
            // 防抖期内恢复达标，清零软超限计时起点
            ActiveFailureStartedElapsed = null;
            HasPassedSample = true;
            return null;
        }

        if (grade == SampleReadingGrade.SensorInvalid)
        {
            return new AgingFailureInfo(
                Rule.ItemId,
                AgingFaultKind.SensorInvalidReading,
                value,
                sampleElapsed,
                sampleElapsed);
        }

        if (grade == SampleReadingGrade.HardOutOfBounds)
        {
            return new AgingFailureInfo(
                Rule.ItemId,
                AgingFaultKind.HardLimitInstantTrip,
                value,
                sampleElapsed,
                sampleElapsed);
        }

        var failureStart = ActiveFailureStartedElapsed ?? sampleElapsed;
        ActiveFailureStartedElapsed = failureStart;

        return sampleElapsed - failureStart >= Rule.MaxContinuousFailureDuration
            ? new AgingFailureInfo(
                Rule.ItemId,
                AgingFaultKind.SoftLimitTimeout,
                value,
                failureStart,
                sampleElapsed)
            : null;
    }

    // 主动巡检未恢复软超限到期与采样失联看门狗
    public AgingFailureInfo? EvaluateWatchdog(TimeSpan currentElapsed, TimeSpan? maxSilenceDuration)
    {
        if (ActiveFailureStartedElapsed.HasValue)
        {
            var failureStart = ActiveFailureStartedElapsed.Value;
            if (currentElapsed - failureStart >= Rule.MaxContinuousFailureDuration)
            {
                return new AgingFailureInfo(
                    Rule.ItemId,
                    AgingFaultKind.SoftLimitTimeout,
                    LastValue ?? double.NaN,
                    failureStart,
                    currentElapsed);
            }
        }

        if (!maxSilenceDuration.HasValue)
        {
            return null;
        }

        var lastPoint = LastSampledElapsed ?? TimeSpan.Zero;
        return currentElapsed - lastPoint > maxSilenceDuration.Value
            ? new AgingFailureInfo(
                Rule.ItemId,
                AgingFaultKind.SampleSilenceTimeout,
                LastValue ?? double.NaN,
                lastPoint,
                currentElapsed)
            : null;
    }

    // 生成当前测试项零分配只读状态快照
    public AgingItemStatus ToStatus() =>
        new(
            ItemIndex,
            Rule.ItemId,
            LastValue,
            LastSampledElapsed,
            HasPassedSample,
            HasActiveFailure,
            ActiveFailureStartedElapsed);
}

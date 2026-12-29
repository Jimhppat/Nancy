namespace Nancy.Core.Domain.Aging;

// 单测试项达标覆盖与连续不良防抖追踪器
internal sealed class ItemEvaluationTracker
{
    // 绑定测试项索引与判定规则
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

    public DateTimeOffset? ActiveFailureStartedAt { get; private set; }

    public DateTimeOffset? LastSampledAt { get; private set; }

    public bool HasActiveFailure => ActiveFailureStartedAt.HasValue;

    // 评估采样值，防抖恢复清零或超时返回故障
    public AgingFailureInfo? Evaluate(double value, DateTimeOffset sampledAt)
    {
        if (LastSampledAt.HasValue && sampledAt < LastSampledAt.Value)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sampledAt),
                $"Sample timestamp for '{Rule.ItemId}' cannot move backwards.");
        }

        LastValue = value;
        LastSampledAt = sampledAt;

        if (Rule.IsSatisfiedBy(value))
        {
            // 防抖期内恢复达标，清零不良计时起点
            ActiveFailureStartedAt = null;
            HasPassedSample = true;
            return null;
        }

        var failureStart = ActiveFailureStartedAt ?? sampledAt;
        ActiveFailureStartedAt = failureStart;

        var continuousDuration = sampledAt - failureStart;
        return continuousDuration >= Rule.MaxContinuousFailureDuration
            ? new AgingFailureInfo(Rule.ItemId, value, failureStart, sampledAt)
            : null;
    }

    // 生成当前测试项零分配只读状态快照
    public AgingItemStatus ToStatus() =>
        new(
            ItemIndex,
            Rule.ItemId,
            LastValue,
            LastSampledAt,
            HasPassedSample,
            HasActiveFailure,
            ActiveFailureStartedAt);
}

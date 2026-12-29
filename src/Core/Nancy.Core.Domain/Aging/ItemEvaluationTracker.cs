namespace Nancy.Core.Domain.Aging;

// 单测试项达标覆盖与连续不良防抖追踪器
internal sealed class ItemEvaluationTracker
{
    // 绑定测试项判定规则
    public ItemEvaluationTracker(TestItemRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        Rule = rule;
    }

    public TestItemRule Rule { get; }

    public bool HasPassedSample { get; private set; }

    public DateTimeOffset? ActiveFailureStartedAt { get; private set; }

    public DateTimeOffset? LastSampledAt { get; private set; }

    public bool HasActiveFailure => ActiveFailureStartedAt.HasValue;

    // 评估采样值，防抖恢复清零或超时返回故障
    public AgingFailureInfo? Evaluate(TestSample sample)
    {
        if (LastSampledAt.HasValue && sample.SampledAt < LastSampledAt.Value)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sample),
                $"Sample timestamp for '{Rule.ItemId}' cannot move backwards.");
        }

        LastSampledAt = sample.SampledAt;

        if (Rule.IsSatisfiedBy(sample.Value))
        {
            // 防抖期内恢复达标，清零不良计时起点
            ActiveFailureStartedAt = null;
            HasPassedSample = true;
            return null;
        }

        var failureStart = ActiveFailureStartedAt ?? sample.SampledAt;
        ActiveFailureStartedAt = failureStart;

        var continuousDuration = sample.SampledAt - failureStart;
        return continuousDuration >= Rule.MaxContinuousFailureDuration
            ? new AgingFailureInfo(Rule.ItemId, sample.Value, failureStart, sample.SampledAt)
            : null;
    }
}

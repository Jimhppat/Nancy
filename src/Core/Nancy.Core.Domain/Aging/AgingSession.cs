namespace Nancy.Core.Domain.Aging;

// 被测产品单次老化过程状态与判定聚合根
public sealed class AgingSession
{
    private readonly Dictionary<string, ItemEvaluationTracker> _trackers;

    // 绑定被测产品标识与老化测试规格
    public AgingSession(string productId, AgingSpecification specification)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productId);
        ArgumentNullException.ThrowIfNull(specification);

        ProductId = productId.Trim();
        Specification = specification;
        State = AgingState.Pending;
        _trackers = new Dictionary<string, ItemEvaluationTracker>(
            specification.Rules.Count,
            StringComparer.OrdinalIgnoreCase);

        foreach (var rule in specification.Rules)
        {
            _trackers[rule.ItemId] = new ItemEvaluationTracker(rule);
        }
    }

    public string ProductId { get; }

    public AgingSpecification Specification { get; }

    public AgingState State { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public AgingFailureInfo? Failure { get; private set; }

    public bool HasActiveFailure => _trackers.Values.Any(item => item.HasActiveFailure);

    public bool AreAllItemsVerified => _trackers.Values.All(item => item.HasPassedSample);

    // 启动产品老化计时并转入运行态
    public void Start(DateTimeOffset startedAt)
    {
        TransitionTo(AgingState.Running);
        StartedAt = startedAt;
    }

    // 录入单次采样并执行连续不良防抖判定
    public AgingState RecordSample(TestSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        EnsureRunning();

        if (sample.SampledAt < StartedAt!.Value)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sample),
                "Sample timestamp cannot precede session start time.");
        }

        if (!_trackers.TryGetValue(sample.ItemId, out var tracker))
        {
            throw new ArgumentException(
                $"Test item '{sample.ItemId}' is not defined in specification.",
                nameof(sample));
        }

        var failure = tracker.Evaluate(sample);
        if (failure is null)
        {
            return State;
        }

        Failure = failure;
        CompletedAt = sample.SampledAt;
        TransitionTo(AgingState.Failed);
        return State;
    }

    // 校验时长与全项达标条件以结算合格状态
    public bool TryComplete(DateTimeOffset evaluatedAt)
    {
        EnsureRunning();
        EnsureTimestampNotBehind(evaluatedAt);

        var elapsed = evaluatedAt - StartedAt!.Value;
        if (elapsed < Specification.TargetDuration)
        {
            return false;
        }

        // 未覆盖全部必测项或存在未恢复不良时禁判合格
        if (!AreAllItemsVerified || HasActiveFailure)
        {
            return false;
        }

        CompletedAt = evaluatedAt;
        TransitionTo(AgingState.Passed);
        return true;
    }

    // 人工或外部中止当前老化测试会话
    public void Abort(DateTimeOffset abortedAt)
    {
        if (StartedAt.HasValue && abortedAt < StartedAt.Value)
        {
            throw new ArgumentOutOfRangeException(
                nameof(abortedAt),
                "AbortedAt cannot precede session start time.");
        }

        TransitionTo(AgingState.Aborted);
        CompletedAt = abortedAt;
    }

    // 校验当前会话必须处于运行状态
    private void EnsureRunning()
    {
        if (State != AgingState.Running)
        {
            throw new InvalidOperationException(
                $"Operation requires Running state, but current state is '{State}'.");
        }
    }

    // 校验结算时间不得早于开始或最新采样时间
    private void EnsureTimestampNotBehind(DateTimeOffset evaluatedAt)
    {
        if (evaluatedAt < StartedAt!.Value)
        {
            throw new ArgumentOutOfRangeException(
                nameof(evaluatedAt),
                "EvaluatedAt cannot precede session start time.");
        }

        foreach (var tracker in _trackers.Values)
        {
            if (tracker.LastSampledAt.HasValue && evaluatedAt < tracker.LastSampledAt.Value)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(evaluatedAt),
                    "EvaluatedAt cannot precede recorded sample timestamps.");
            }
        }
    }

    // 校验状态机流转规则并更新老化状态
    private void TransitionTo(AgingState nextState)
    {
        if (!State.CanTransitionTo(nextState))
        {
            throw new InvalidOperationException(
                $"AgingSession '{ProductId}' cannot transition from '{State}' to '{nextState}'.");
        }

        State = nextState;
    }
}

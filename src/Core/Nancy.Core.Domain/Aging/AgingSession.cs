namespace Nancy.Core.Domain.Aging;

// 被测产品单次老化过程状态与判定聚合根
public sealed class AgingSession
{
    private readonly ItemEvaluationTracker[] _trackers;
    private int _verifiedItemCount;
    private int _activeFailureCount;

    // 绑定被测产品标识与老化测试规格
    public AgingSession(string productId, AgingSpecification specification)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productId);
        ArgumentNullException.ThrowIfNull(specification);

        ProductId = productId.Trim();
        Specification = specification;
        State = AgingState.Pending;

        var rules = specification.Rules;
        _trackers = new ItemEvaluationTracker[rules.Count];
        for (var index = 0; index < rules.Count; index++)
        {
            _trackers[index] = new ItemEvaluationTracker(index, rules[index]);
        }
    }

    public string ProductId { get; }

    public AgingSpecification Specification { get; }

    public AgingState State { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? LastSampledAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public AgingFailureInfo? Failure { get; private set; }

    public bool HasActiveFailure => _activeFailureCount > 0;

    public bool AreAllItemsVerified => _verifiedItemCount == _trackers.Length;

    // 启动产品老化计时并转入运行态
    public void Start(DateTimeOffset startedAt)
    {
        TransitionTo(AgingState.Running);
        StartedAt = startedAt;
    }

    // 按测试项标识录入单次采样并执行防抖判定
    public AgingState RecordSample(in TestSample sample)
    {
        EnsureRunning();

        if (string.IsNullOrWhiteSpace(sample.ItemId))
        {
            throw new ArgumentException("Sample ItemId cannot be empty.", nameof(sample));
        }

        if (!Specification.TryGetItemIndex(sample.ItemId, out var itemIndex))
        {
            throw new ArgumentException(
                $"Test item '{sample.ItemId}' is not defined in specification.",
                nameof(sample));
        }

        return RecordSample(itemIndex, sample.Value, sample.SampledAt);
    }

    // 按测试项索引零分配录入采样并执行防抖判定
    public AgingState RecordSample(int itemIndex, double value, DateTimeOffset sampledAt)
    {
        EnsureRunning();

        if ((uint)itemIndex >= (uint)_trackers.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(itemIndex),
                $"Test item index '{itemIndex}' is out of specification bounds.");
        }

        if (sampledAt < StartedAt!.Value)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sampledAt),
                "Sample timestamp cannot precede session start time.");
        }

        var tracker = _trackers[itemIndex];
        var hadPassed = tracker.HasPassedSample;
        var hadFailure = tracker.HasActiveFailure;

        var failure = tracker.Evaluate(value, sampledAt);
        UpdateLatestSampleTimestamp(sampledAt);
        UpdateCounters(hadPassed, tracker.HasPassedSample, hadFailure, tracker.HasActiveFailure);

        if (failure is null)
        {
            return State;
        }

        Failure = failure;
        CompletedAt = sampledAt;
        TransitionTo(AgingState.Failed);
        return State;
    }

    // 按测试项索引读取当前单项判定状态快照
    public AgingItemStatus GetItemStatus(int itemIndex)
    {
        if ((uint)itemIndex >= (uint)_trackers.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(itemIndex));
        }

        return _trackers[itemIndex].ToStatus();
    }

    // 将各测试项状态快照批量拷贝至预分配缓冲区
    public int CopyItemStatuses(Span<AgingItemStatus> destination)
    {
        var count = Math.Min(_trackers.Length, destination.Length);
        for (var index = 0; index < count; index++)
        {
            destination[index] = _trackers[index].ToStatus();
        }

        return count;
    }

    // 校验时长与全项达标条件以结算合格状态
    public bool TryComplete(DateTimeOffset evaluatedAt)
    {
        EnsureRunning();
        EnsureTimestampNotBehind(evaluatedAt, nameof(evaluatedAt));

        var elapsed = evaluatedAt - StartedAt!.Value;
        if (elapsed < Specification.TargetDuration)
        {
            return false;
        }

        // 漏采必测项或存在活跃不良时禁判合格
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
        EnsureTransitionAllowed(AgingState.Aborted);

        if (StartedAt.HasValue)
        {
            EnsureTimestampNotBehind(abortedAt, nameof(abortedAt));
        }

        TransitionTo(AgingState.Aborted);
        CompletedAt = abortedAt;
    }

    // 更新会话全局最新采样时间戳水位线
    private void UpdateLatestSampleTimestamp(DateTimeOffset sampledAt)
    {
        if (!LastSampledAt.HasValue || sampledAt > LastSampledAt.Value)
        {
            LastSampledAt = sampledAt;
        }
    }

    // 增量同步已验证项与活跃不良项统计计数
    private void UpdateCounters(bool hadPassed, bool nowPassed, bool hadFailure, bool nowFailure)
    {
        if (!hadPassed && nowPassed)
        {
            _verifiedItemCount++;
        }

        if (!hadFailure && nowFailure)
        {
            _activeFailureCount++;
        }
        else if (hadFailure && !nowFailure)
        {
            _activeFailureCount--;
        }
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

    // 校验结算或中止时间不早于开始与最新采样
    private void EnsureTimestampNotBehind(DateTimeOffset timestamp, string paramName)
    {
        if (timestamp < StartedAt!.Value)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                "Timestamp cannot precede session start time.");
        }

        if (LastSampledAt.HasValue && timestamp < LastSampledAt.Value)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                "Timestamp cannot precede recorded sample timestamps.");
        }
    }

    // 校验当前状态允许跳转至目标状态
    private void EnsureTransitionAllowed(AgingState nextState)
    {
        if (!State.CanTransitionTo(nextState))
        {
            throw new InvalidOperationException(
                $"AgingSession '{ProductId}' cannot transition from '{State}' to '{nextState}'.");
        }
    }

    // 校验状态机流转规则并更新老化状态
    private void TransitionTo(AgingState nextState)
    {
        EnsureTransitionAllowed(nextState);
        State = nextState;
    }
}

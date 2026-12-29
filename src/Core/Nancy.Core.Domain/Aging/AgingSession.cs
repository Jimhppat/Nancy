namespace Nancy.Core.Domain.Aging;

// 被测产品单次老化过程状态与保护判定聚合根
public sealed class AgingSession
{
    private readonly ItemEvaluationTracker[] _trackers;
    private int _verifiedItemCount;
    private int _activeFailureCount;

    // 绑定被测产品、规格与断点续跑累计时长
    public AgingSession(
        string productId,
        AgingSpecification specification,
        TimeSpan priorAccumulatedDuration = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productId);
        ArgumentNullException.ThrowIfNull(specification);

        if (priorAccumulatedDuration < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(priorAccumulatedDuration),
                "PriorAccumulatedDuration cannot be negative.");
        }

        ProductId = productId.Trim();
        Specification = specification;
        PriorAccumulatedDuration = priorAccumulatedDuration;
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

    public TimeSpan PriorAccumulatedDuration { get; }

    public AgingState State { get; private set; }

    public TimeSpan? LastSampledElapsed { get; private set; }

    public TimeSpan? CompletedTotalElapsed { get; private set; }

    public AgingFailureInfo? Failure { get; private set; }

    public bool HasActiveFailure => _activeFailureCount > 0;

    public bool AreAllItemsVerified => _verifiedItemCount == _trackers.Length;

    // 计算包含断点历史累计值的总有效老化时长
    public TimeSpan GetTotalElapsed(TimeSpan currentRunElapsed) =>
        currentRunElapsed > TimeSpan.Zero
            ? PriorAccumulatedDuration + currentRunElapsed
            : PriorAccumulatedDuration;

    // 启动当前轮次产品老化并转入运行态
    public void Start()
    {
        TransitionTo(AgingState.Running);
    }

    // 热路径无异常录入采样并返回拒绝原因码
    public bool TryRecordSample(
        int itemIndex,
        double value,
        TimeSpan runElapsed,
        out SampleRejectReason rejectReason)
    {
        if (State != AgingState.Running)
        {
            rejectReason = SampleRejectReason.NotRunning;
            return false;
        }

        if ((uint)itemIndex >= (uint)_trackers.Length)
        {
            rejectReason = SampleRejectReason.InvalidItemIndex;
            return false;
        }

        var tracker = _trackers[itemIndex];
        if (!tracker.CanAcceptElapsed(runElapsed))
        {
            rejectReason = SampleRejectReason.TimestampRegression;
            return false;
        }

        rejectReason = SampleRejectReason.None;
        var hadPassed = tracker.HasPassedSample;
        var hadFailure = tracker.HasActiveFailure;

        var failure = tracker.EvaluateSample(value, runElapsed);
        UpdateLatestElapsed(runElapsed);
        UpdateCounters(hadPassed, tracker.HasPassedSample, hadFailure, tracker.HasActiveFailure);

        if (failure is not null)
        {
            LockFailureOrFault(failure, runElapsed);
        }

        return true;
    }

    // 按测试项标识录入单次采样并执行保护判定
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

        return RecordSample(itemIndex, sample.Value, sample.Elapsed);
    }

    // 按测试项索引录入采样，非法输入抛出异常
    public AgingState RecordSample(int itemIndex, double value, TimeSpan runElapsed)
    {
        if (TryRecordSample(itemIndex, value, runElapsed, out var reason))
        {
            return State;
        }

        throw reason switch
        {
            SampleRejectReason.NotRunning => new InvalidOperationException(
                $"Operation requires Running state, but current state is '{State}'."),
            SampleRejectReason.InvalidItemIndex => new ArgumentOutOfRangeException(
                nameof(itemIndex),
                $"Test item index '{itemIndex}' is out of specification bounds."),
            _ => new ArgumentOutOfRangeException(
                nameof(runElapsed),
                "Sample monotonic elapsed duration cannot move backwards.")
        };
    }

    // 主动巡检防抖超时、看门狗及满时长合格结算
    public AgingState EvaluatePatrol(TimeSpan runElapsed)
    {
        EnsureRunning();
        EnsureElapsedNotBehind(runElapsed, nameof(runElapsed));

        for (var index = 0; index < _trackers.Length; index++)
        {
            var failure = _trackers[index].EvaluateWatchdog(
                runElapsed,
                Specification.MaxSampleSilenceDuration);
            if (failure is not null)
            {
                LockFailureOrFault(failure, runElapsed);
                return State;
            }
        }

        if (GetTotalElapsed(runElapsed) < Specification.TargetDuration)
        {
            return State;
        }

        // 漏采必测项或存在活跃不良时禁判合格
        if (!AreAllItemsVerified || HasActiveFailure)
        {
            return State;
        }

        CompletedTotalElapsed = GetTotalElapsed(runElapsed);
        TransitionTo(AgingState.Passed);
        return State;
    }

    // 人工或外部中止当前老化测试会话
    public void Abort(TimeSpan runElapsed = default)
    {
        EnsureTransitionAllowed(AgingState.Aborted);

        if (State == AgingState.Running)
        {
            EnsureElapsedNotBehind(runElapsed, nameof(runElapsed));
        }

        CompletedTotalElapsed = GetTotalElapsed(runElapsed);
        TransitionTo(AgingState.Aborted);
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

    // 根据故障类别锁定产品不良或设备故障终态
    private void LockFailureOrFault(AgingFailureInfo failure, TimeSpan runElapsed)
    {
        Failure = failure;
        CompletedTotalElapsed = GetTotalElapsed(runElapsed);
        TransitionTo(failure.IsDeviceFault ? AgingState.DeviceFault : AgingState.Failed);
    }

    // 更新本轮会话最新单调采样水位线
    private void UpdateLatestElapsed(TimeSpan runElapsed)
    {
        if (!LastSampledElapsed.HasValue || runElapsed > LastSampledElapsed.Value)
        {
            LastSampledElapsed = runElapsed;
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

    // 校验单调耗时不早于零点与最新采样记录
    private void EnsureElapsedNotBehind(TimeSpan runElapsed, string paramName)
    {
        if (runElapsed < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(paramName, "Elapsed duration cannot be negative.");
        }

        if (LastSampledElapsed.HasValue && runElapsed < LastSampledElapsed.Value)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                "Elapsed duration cannot precede recorded sample elapsed timestamps.");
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

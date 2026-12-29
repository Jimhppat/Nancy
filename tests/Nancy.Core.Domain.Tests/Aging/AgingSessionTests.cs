using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Domain.Tests.Aging;

// 产品老化会话防抖判定与结算单元测试
public sealed class AgingSessionTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);

    // 验证防抖期内恢复正常不判不良且满时长合格
    [Fact]
    public void DebounceRecovery_ShouldResetTimerAndEventuallyPass()
    {
        var spec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5))]);

        var session = new AgingSession("DUT-001", spec);
        session.Start(BaseTime);

        session.RecordSample(new TestSample("Voltage", 5.0, BaseTime.AddSeconds(5)));

        // 连续不良4秒未达5秒阈值，随后恢复正常
        Assert.Equal(
            AgingState.Running,
            session.RecordSample(new TestSample("Voltage", 4.2, BaseTime.AddSeconds(10))));
        Assert.Equal(
            AgingState.Running,
            session.RecordSample(new TestSample("Voltage", 4.1, BaseTime.AddSeconds(14))));
        Assert.True(session.HasActiveFailure);

        Assert.Equal(
            AgingState.Running,
            session.RecordSample(new TestSample("Voltage", 5.0, BaseTime.AddSeconds(14.5))));
        Assert.False(session.HasActiveFailure);

        // 第二次独立波动应从零重新计时而非累加前次
        Assert.Equal(
            AgingState.Running,
            session.RecordSample(new TestSample("Voltage", 4.3, BaseTime.AddSeconds(30))));
        Assert.Equal(
            AgingState.Running,
            session.RecordSample(new TestSample("Voltage", 4.3, BaseTime.AddSeconds(33))));
        Assert.Equal(
            AgingState.Running,
            session.RecordSample(new TestSample("Voltage", 5.0, BaseTime.AddSeconds(33.5))));

        Assert.False(session.TryComplete(BaseTime.AddSeconds(59)));
        Assert.True(session.TryComplete(BaseTime.AddSeconds(60)));
        Assert.Equal(AgingState.Passed, session.State);
    }

    // 验证达到连续不良时间阈值时判定为不良品
    [Fact]
    public void ContinuousFailureExceedingThreshold_ShouldTransitionToFailed()
    {
        var spec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [new TestItemRule("Current", 0.5, 2.0, TimeSpan.FromSeconds(5))]);

        var session = new AgingSession("DUT-002", spec);
        session.Start(BaseTime);

        Assert.Equal(
            AgingState.Running,
            session.RecordSample(new TestSample("Current", 2.8, BaseTime.AddSeconds(10))));
        Assert.Equal(
            AgingState.Running,
            session.RecordSample(new TestSample("Current", 2.9, BaseTime.AddSeconds(14))));
        Assert.Equal(
            AgingState.Failed,
            session.RecordSample(new TestSample("Current", 3.1, BaseTime.AddSeconds(15))));

        Assert.NotNull(session.Failure);
        Assert.Equal("Current", session.Failure.ItemId);
        Assert.Equal(3.1, session.Failure.TriggeringValue);
        Assert.Equal(TimeSpan.FromSeconds(5), session.Failure.ContinuousFailureDuration);

        Assert.Throws<InvalidOperationException>(() =>
            session.RecordSample(new TestSample("Current", 1.0, BaseTime.AddSeconds(16))));
    }

    // 验证零防抖配置下首次超限立即判为不良
    [Fact]
    public void ZeroDebounceRule_FirstBadSample_ShouldFailImmediately()
    {
        var spec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [new TestItemRule("ShortCircuit", 0.0, 1.0, TimeSpan.Zero)]);

        var session = new AgingSession("DUT-003", spec);
        session.Start(BaseTime);

        var state = session.RecordSample(new TestSample("ShortCircuit", 5.0, BaseTime.AddSeconds(1)));

        Assert.Equal(AgingState.Failed, state);
        Assert.Equal(TimeSpan.Zero, session.Failure?.ContinuousFailureDuration);
    }

    // 验证漏采必测项或存在未恢复波动时禁判合格
    [Fact]
    public void TryComplete_MissingRequiredItemOrActiveFailure_ShouldRejectPass()
    {
        var spec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [
                new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5)),
                new TestItemRule("Temperature", 20.0, 85.0, TimeSpan.FromSeconds(5))
            ]);

        var session = new AgingSession("DUT-004", spec);
        session.Start(BaseTime);

        // 仅采样了Voltage，漏采Temperature，满60秒不得判合格
        session.RecordSample(new TestSample("Voltage", 5.0, BaseTime.AddSeconds(10)));
        Assert.False(session.TryComplete(BaseTime.AddSeconds(60)));
        Assert.Equal(AgingState.Running, session.State);

        // 补齐Temperature但在第59秒Voltage出现未恢复波动，60秒仍不得判合格
        session.RecordSample(new TestSample("Temperature", 65.0, BaseTime.AddSeconds(58)));
        session.RecordSample(new TestSample("Voltage", 4.0, BaseTime.AddSeconds(59)));
        Assert.False(session.TryComplete(BaseTime.AddSeconds(60)));

        // 第61秒Voltage在防抖期内恢复后允许合格完结
        session.RecordSample(new TestSample("Voltage", 5.0, BaseTime.AddSeconds(61)));
        Assert.True(session.TryComplete(BaseTime.AddSeconds(61)));
        Assert.Equal(AgingState.Passed, session.State);
    }

    // 验证人工中止流转、时间水位校验及终态锁定
    [Fact]
    public void Abort_ShouldLockSessionAndValidateSampleWatermark()
    {
        var spec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [new TestItemRule("Voltage", 4.8, 5.2)]);

        var session = new AgingSession("DUT-005", spec);
        session.Start(BaseTime);
        session.RecordSample(0, 5.0, BaseTime.AddSeconds(10));

        Assert.Throws<ArgumentOutOfRangeException>(() => session.Abort(BaseTime.AddSeconds(5)));

        session.Abort(BaseTime.AddSeconds(12));
        Assert.Equal(AgingState.Aborted, session.State);
        Assert.Equal(BaseTime.AddSeconds(12), session.CompletedAt);
        Assert.Throws<InvalidOperationException>(() => session.Abort(BaseTime.AddSeconds(1)));
        Assert.Throws<InvalidOperationException>(() => session.TryComplete(BaseTime.AddSeconds(60)));
    }

    // 验证按整数索引采样与状态快照拷贝正确性
    [Fact]
    public void IndexedSampling_ShouldRecordAndCopyItemStatusesAccurately()
    {
        var spec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [
                new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5)),
                new TestItemRule("Current", 0.5, 2.0, TimeSpan.FromSeconds(5))
            ]);

        Assert.True(spec.TryGetItemIndex("current", out var currentIndex));
        Assert.Equal(1, currentIndex);

        var session = new AgingSession("DUT-006", spec);
        session.Start(BaseTime);

        session.RecordSample(0, 5.05, BaseTime.AddSeconds(2));
        session.RecordSample(currentIndex, 2.5, BaseTime.AddSeconds(3));

        var statuses = new AgingItemStatus[2];
        Assert.Equal(2, session.CopyItemStatuses(statuses));

        Assert.Equal(5.05, statuses[0].LastValue);
        Assert.True(statuses[0].HasPassedSample);
        Assert.False(statuses[0].HasActiveFailure);

        Assert.Equal(2.5, statuses[1].LastValue);
        Assert.False(statuses[1].HasPassedSample);
        Assert.True(statuses[1].HasActiveFailure);
    }
}

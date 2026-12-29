using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Domain.Tests.Aging;

// 老化单调计时、硬瞬断、看门狗与续跑测试
public sealed class AgingSessionTests
{
    // 验证防抖期内恢复正常不判不良且满时长合格
    [Fact]
    public void DebounceRecovery_ShouldResetTimerAndEventuallyPass()
    {
        var spec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5))]);

        var session = new AgingSession("DUT-001", spec);
        session.Start();

        Assert.True(session.TryRecordSample(0, 5.0, TimeSpan.FromSeconds(5), out _));

        Assert.True(session.TryRecordSample(0, 4.2, TimeSpan.FromSeconds(10), out _));
        Assert.Equal(AgingState.Running, session.State);
        Assert.True(session.TryRecordSample(0, 4.1, TimeSpan.FromSeconds(14), out _));
        Assert.Equal(AgingState.Running, session.State);
        Assert.True(session.HasActiveFailure);

        Assert.True(session.TryRecordSample(0, 5.0, TimeSpan.FromSeconds(14.5), out _));
        Assert.Equal(AgingState.Running, session.State);
        Assert.False(session.HasActiveFailure);

        // 第二次独立波动应从零重新计时而非累加前次
        Assert.True(session.TryRecordSample(0, 4.3, TimeSpan.FromSeconds(30), out _));
        Assert.True(session.TryRecordSample(0, 4.3, TimeSpan.FromSeconds(33), out _));
        Assert.True(session.TryRecordSample(0, 5.0, TimeSpan.FromSeconds(33.5), out _));

        Assert.Equal(AgingState.Running, session.EvaluatePatrol(TimeSpan.FromSeconds(59)));
        Assert.Equal(AgingState.Passed, session.EvaluatePatrol(TimeSpan.FromSeconds(60)));
    }

    // 验证硬极限零延迟瞬断与传感器故障隔离区分
    [Fact]
    public void HardTripAndSensorFault_ShouldDistinguishFromSoftLimitFailure()
    {
        var rule = new TestItemRule(
            "Current",
            minValue: 0.5,
            maxValue: 2.0,
            maxContinuousFailureDuration: TimeSpan.FromSeconds(5),
            hardMinValue: 0.0,
            hardMaxValue: 10.0);
        var spec = new AgingSpecification(TimeSpan.FromSeconds(60), [rule]);

        // 触及短路硬极限立即判不良而非等待防抖到期
        var shortCircuit = new AgingSession("DUT-SHORT", spec);
        shortCircuit.Start();
        Assert.True(shortCircuit.TryRecordSample(0, 15.0, TimeSpan.FromSeconds(1), out _));
        Assert.Equal(AgingState.Failed, shortCircuit.State);
        Assert.Equal(AgingFaultKind.HardLimitInstantTrip, shortCircuit.Failure?.FaultKind);

        // 传感器断线应判设备故障避免误杀良品报废
        var brokenWire = new AgingSession("DUT-SENSOR", spec);
        brokenWire.Start();
        Assert.True(brokenWire.TryRecordSample(0, double.NaN, TimeSpan.FromSeconds(2), out _));
        Assert.Equal(AgingState.DeviceFault, brokenWire.State);
        Assert.Equal(AgingFaultKind.SensorInvalidReading, brokenWire.Failure?.FaultKind);
    }

    // 验证过流后断线与拔线失联均由看门狗拦截
    [Fact]
    public void EvaluatePatrol_ShouldCatchSilentFailureTimeoutAndWireDisconnect()
    {
        var spec = new AgingSpecification(
            TimeSpan.FromHours(24),
            [new TestItemRule("Current", 0.5, 2.0, TimeSpan.FromSeconds(5))],
            maxSampleSilenceDuration: TimeSpan.FromSeconds(10));

        // 过流后通信中断无新采样时由巡检兜底判不良
        var stuckOverCurrent = new AgingSession("DUT-STUCK", spec);
        stuckOverCurrent.Start();
        Assert.True(stuckOverCurrent.TryRecordSample(0, 3.0, TimeSpan.FromSeconds(2), out _));
        Assert.Equal(AgingState.Failed, stuckOverCurrent.EvaluatePatrol(TimeSpan.FromSeconds(7)));
        Assert.Equal(AgingFaultKind.SoftLimitTimeout, stuckOverCurrent.Failure?.FaultKind);

        // 单点采样后拔线失联由巡检判定设备故障
        var unplugged = new AgingSession("DUT-UNPLUG", spec);
        unplugged.Start();
        Assert.True(unplugged.TryRecordSample(0, 1.0, TimeSpan.FromSeconds(1), out _));
        Assert.Equal(AgingState.DeviceFault, unplugged.EvaluatePatrol(TimeSpan.FromSeconds(12)));
        Assert.Equal(AgingFaultKind.SampleSilenceTimeout, unplugged.Failure?.FaultKind);
    }

    // 验证断点续跑累加时长且要求本轮重采必测项
    [Fact]
    public void CheckpointResume_ShouldAccumulatePriorDurationAndRequireFreshSamples()
    {
        var spec = new AgingSpecification(
            TimeSpan.FromHours(48),
            [new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5))]);

        var resumed = new AgingSession(
            "DUT-RESUME",
            spec,
            priorAccumulatedDuration: TimeSpan.FromHours(47));
        resumed.Start();

        // 续跑轮次未采到有效点前严禁直接判定合格
        Assert.Equal(AgingState.Running, resumed.EvaluatePatrol(TimeSpan.FromHours(1)));

        Assert.True(resumed.TryRecordSample(0, 5.0, TimeSpan.FromHours(1), out _));
        Assert.Equal(AgingState.Passed, resumed.EvaluatePatrol(TimeSpan.FromHours(1)));
        Assert.Equal(TimeSpan.FromHours(48), resumed.CompletedTotalElapsed);
    }
}

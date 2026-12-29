using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Domain.Tests.Aging;

// 老化状态流转、双层阈值与看门狗规格单元测试
public sealed class AgingRuleAndSpecTests
{
    // 验证含设备故障态的合法流转与终态约束
    [Fact]
    public void AgingState_ValidAndTerminalTransitions_ShouldEnforceGuards()
    {
        Assert.True(AgingState.Pending.CanTransitionTo(AgingState.Running));
        Assert.True(AgingState.Pending.CanTransitionTo(AgingState.Aborted));
        Assert.True(AgingState.Running.CanTransitionTo(AgingState.Passed));
        Assert.True(AgingState.Running.CanTransitionTo(AgingState.Failed));
        Assert.True(AgingState.Running.CanTransitionTo(AgingState.DeviceFault));
        Assert.True(AgingState.Running.CanTransitionTo(AgingState.Aborted));

        Assert.False(AgingState.Pending.CanTransitionTo(AgingState.Passed));
        Assert.False(AgingState.DeviceFault.CanTransitionTo(AgingState.Running));
        Assert.False(AgingState.Failed.CanTransitionTo(AgingState.Passed));

        Assert.True(AgingState.Passed.IsTerminal());
        Assert.True(AgingState.Failed.IsTerminal());
        Assert.True(AgingState.DeviceFault.IsTerminal());
        Assert.True(AgingState.Aborted.IsTerminal());
        Assert.False(AgingState.Running.IsTerminal());
    }

    // 验证软硬双层阈值与传感器异常读数分级判定
    [Fact]
    public void TestItemRule_ShouldClassifySoftHardAndSensorReadings()
    {
        var rule = new TestItemRule(
            "Current",
            minValue: 0.5,
            maxValue: 2.0,
            maxContinuousFailureDuration: TimeSpan.FromSeconds(5),
            hardMinValue: 0.1,
            hardMaxValue: 8.0);

        Assert.Equal(SampleReadingGrade.InBounds, rule.EvaluateReading(1.2));
        Assert.Equal(SampleReadingGrade.SoftOutOfBounds, rule.EvaluateReading(2.5));
        Assert.Equal(SampleReadingGrade.SoftOutOfBounds, rule.EvaluateReading(0.2));
        Assert.Equal(SampleReadingGrade.HardOutOfBounds, rule.EvaluateReading(8.5));
        Assert.Equal(SampleReadingGrade.HardOutOfBounds, rule.EvaluateReading(0.05));
        Assert.Equal(SampleReadingGrade.SensorInvalid, rule.EvaluateReading(double.NaN));
        Assert.Equal(SampleReadingGrade.SensorInvalid, rule.EvaluateReading(double.PositiveInfinity));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TestItemRule("InvalidHard", 1.0, 5.0, default, hardMinValue: 2.0, hardMaxValue: 6.0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TestItemRule("InvalidHardMax", 1.0, 5.0, default, hardMinValue: 0.0, hardMaxValue: 4.0));
    }

    // 验证规格对空时长、非法看门狗与重名项拦截
    [Fact]
    public void AgingSpecification_InvalidArguments_ShouldThrow()
    {
        var rule = new TestItemRule("Voltage", 4.8, 5.2);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AgingSpecification(TimeSpan.Zero, [rule]));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AgingSpecification(TimeSpan.FromMinutes(10), [rule], TimeSpan.Zero));

        Assert.Throws<ArgumentException>(() =>
            new AgingSpecification(TimeSpan.FromMinutes(10), []));

        Assert.Throws<ArgumentException>(() =>
            new AgingSpecification(
                TimeSpan.FromMinutes(10),
                [rule, new TestItemRule("VOLTAGE", 4.5, 5.5)]));
    }
}

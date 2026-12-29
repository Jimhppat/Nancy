using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Domain.Tests.Aging;

// 老化状态流转与规格校验单元测试
public sealed class AgingRuleAndSpecTests
{
    // 验证老化状态合法流转与终态不可逆约束
    [Fact]
    public void AgingState_ValidAndTerminalTransitions_ShouldEnforceGuards()
    {
        Assert.True(AgingState.Pending.CanTransitionTo(AgingState.Running));
        Assert.True(AgingState.Pending.CanTransitionTo(AgingState.Aborted));
        Assert.True(AgingState.Running.CanTransitionTo(AgingState.Passed));
        Assert.True(AgingState.Running.CanTransitionTo(AgingState.Failed));
        Assert.True(AgingState.Running.CanTransitionTo(AgingState.Aborted));

        Assert.False(AgingState.Pending.CanTransitionTo(AgingState.Passed));
        Assert.False(AgingState.Passed.CanTransitionTo(AgingState.Running));
        Assert.False(AgingState.Failed.CanTransitionTo(AgingState.Passed));
        Assert.False(AgingState.Aborted.CanTransitionTo(AgingState.Running));

        Assert.True(AgingState.Passed.IsTerminal());
        Assert.True(AgingState.Failed.IsTerminal());
        Assert.True(AgingState.Aborted.IsTerminal());
        Assert.False(AgingState.Running.IsTerminal());
    }

    // 验证测试项区间判定与非法参数拦截
    [Fact]
    public void TestItemRule_ShouldValidateBoundsAndEvaluateSamples()
    {
        var rule = new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5));

        Assert.True(rule.IsSatisfiedBy(4.8));
        Assert.True(rule.IsSatisfiedBy(5.0));
        Assert.True(rule.IsSatisfiedBy(5.2));
        Assert.False(rule.IsSatisfiedBy(4.79));
        Assert.False(rule.IsSatisfiedBy(5.21));
        Assert.False(rule.IsSatisfiedBy(double.NaN));

        Assert.Throws<ArgumentOutOfRangeException>(() => new TestItemRule("V", 5.5, 5.0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TestItemRule("V", 4.0, 5.0, TimeSpan.FromSeconds(-1)));
    }

    // 验证老化规格对空时长、空规则与重名项的拦截
    [Fact]
    public void AgingSpecification_InvalidArguments_ShouldThrow()
    {
        var rule = new TestItemRule("Voltage", 4.8, 5.2);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AgingSpecification(TimeSpan.Zero, [rule]));

        Assert.Throws<ArgumentException>(() =>
            new AgingSpecification(TimeSpan.FromMinutes(10), []));

        Assert.Throws<ArgumentException>(() =>
            new AgingSpecification(
                TimeSpan.FromMinutes(10),
                [rule, new TestItemRule("VOLTAGE", 4.5, 5.5)]));
    }
}

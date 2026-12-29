using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Tests.Plugins;

// 插件状态机全矩阵流转与过渡态判断单元测试
public sealed class PluginStateExtensionsTests
{
    private static readonly HashSet<(PluginState From, PluginState To)> LegalTransitions =
    [
        (PluginState.Registered, PluginState.Initializing),
        (PluginState.Registered, PluginState.Disposed),
        (PluginState.Initializing, PluginState.Initialized),
        (PluginState.Initializing, PluginState.Faulted),
        (PluginState.Initialized, PluginState.Starting),
        (PluginState.Initialized, PluginState.Disposed),
        (PluginState.Starting, PluginState.Running),
        (PluginState.Starting, PluginState.Faulted),
        (PluginState.Running, PluginState.Stopping),
        (PluginState.Running, PluginState.Faulted),
        (PluginState.Stopping, PluginState.Stopped),
        (PluginState.Stopping, PluginState.Faulted),
        (PluginState.Stopped, PluginState.Starting),
        (PluginState.Stopped, PluginState.Disposed),
        (PluginState.Faulted, PluginState.Disposed)
    ];

    // 生成15条合法状态流转测试数据集
    public static TheoryData<PluginState, PluginState> ValidTransitionCases()
    {
        var data = new TheoryData<PluginState, PluginState>();
        foreach (var (from, to) in LegalTransitions)
        {
            data.Add(from, to);
        }

        return data;
    }

    // 生成其余66种非法状态流转组合测试数据集
    public static TheoryData<PluginState, PluginState> InvalidTransitionCases()
    {
        var data = new TheoryData<PluginState, PluginState>();
        var states = Enum.GetValues<PluginState>();

        foreach (var from in states)
        {
            foreach (var to in states)
            {
                if (!LegalTransitions.Contains((from, to)))
                {
                    data.Add(from, to);
                }
            }
        }

        return data;
    }

    // 验证全部15条合法状态流转均返回真
    [Theory]
    [MemberData(nameof(ValidTransitionCases))]
    public void CanTransitionTo_ValidTransitions_ShouldReturnTrue(PluginState from, PluginState to)
    {
        Assert.Equal(15, LegalTransitions.Count);
        Assert.True(from.CanTransitionTo(to));
    }

    // 验证其余全部66种非法状态组合均返回假
    [Theory]
    [MemberData(nameof(InvalidTransitionCases))]
    public void CanTransitionTo_InvalidTransitions_ShouldReturnFalse(PluginState from, PluginState to)
    {
        Assert.False(from.CanTransitionTo(to));
    }

    // 验证仅三个执行中过渡态返回真
    [Theory]
    [InlineData(PluginState.Registered, false)]
    [InlineData(PluginState.Initializing, true)]
    [InlineData(PluginState.Initialized, false)]
    [InlineData(PluginState.Starting, true)]
    [InlineData(PluginState.Running, false)]
    [InlineData(PluginState.Stopping, true)]
    [InlineData(PluginState.Stopped, false)]
    [InlineData(PluginState.Faulted, false)]
    [InlineData(PluginState.Disposed, false)]
    public void IsTransient_AllStates_ShouldMatchExpected(PluginState state, bool expected)
    {
        Assert.Equal(expected, state.IsTransient());
    }
}

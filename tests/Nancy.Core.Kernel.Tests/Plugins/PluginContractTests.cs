using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Tests.Plugins;

// 插件状态流转与元数据契约单元测试
public sealed class PluginContractTests
{
    // 验证正常生命周期流转与过渡态判断
    [Fact]
    public void PluginState_ValidLifecycleTransitions_ShouldSucceed()
    {
        Assert.True(PluginState.Registered.CanTransitionTo(PluginState.Initializing));
        Assert.True(PluginState.Initializing.CanTransitionTo(PluginState.Initialized));
        Assert.True(PluginState.Initialized.CanTransitionTo(PluginState.Starting));
        Assert.True(PluginState.Starting.CanTransitionTo(PluginState.Running));
        Assert.True(PluginState.Running.CanTransitionTo(PluginState.Stopping));
        Assert.True(PluginState.Stopping.CanTransitionTo(PluginState.Stopped));
        Assert.True(PluginState.Stopped.CanTransitionTo(PluginState.Starting));
        Assert.True(PluginState.Stopped.CanTransitionTo(PluginState.Disposed));

        Assert.True(PluginState.Initializing.IsTransient());
        Assert.True(PluginState.Starting.IsTransient());
        Assert.True(PluginState.Stopping.IsTransient());
        Assert.False(PluginState.Running.IsTransient());
    }

    // 验证故障态禁止直接重启且销毁态不可逆
    [Fact]
    public void PluginState_FaultedAndDisposedGuards_ShouldBlockIllegalTransitions()
    {
        Assert.False(PluginState.Faulted.CanTransitionTo(PluginState.Starting));
        Assert.True(PluginState.Faulted.CanTransitionTo(PluginState.Disposed));
        Assert.False(PluginState.Disposed.CanTransitionTo(PluginState.Registered));
        Assert.False(PluginState.Disposed.CanTransitionTo(PluginState.Starting));
    }

    // 验证元数据裁剪与依赖忽略大小写去重
    [Fact]
    public void PluginDescriptor_ShouldNormalizeAndDeduplicateDependencies()
    {
        var descriptor = new PluginDescriptor(
            "  nancy.aging  ",
            "  Aging Module  ",
            new Version(1, 0, 0),
            [" nancy.power ", "NANCY.POWER", "nancy.chamber"]);

        Assert.Equal("nancy.aging", descriptor.Id);
        Assert.Equal("Aging Module", descriptor.Name);
        Assert.Equal(["nancy.power", "nancy.chamber"], descriptor.Dependencies);
    }

    // 验证插件元数据拦截自身循环依赖
    [Fact]
    public void PluginDescriptor_SelfDependency_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new PluginDescriptor(
                "nancy.power",
                "Power",
                new Version(1, 0, 0),
                ["NANCY.POWER"]));
    }
}

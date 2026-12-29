using Nancy.Core.Kernel.Tests.Fakes;

namespace Nancy.Core.Kernel.Tests;

// 内核时限配置的取值校验测试
public sealed class KernelOptionsTests
{
    private static readonly TimeSpan MaxTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    // 验证各时限拒绝非正值与超定时器上限的值
    [Theory]
    [InlineData(0d)]
    [InlineData(-5d)]
    [InlineData(4294967295d)]
    public void Timeouts_WhenOutOfRange_ShouldBeRejected(double milliseconds)
    {
        var value = TimeSpan.FromMilliseconds(milliseconds);

        Assert.Throws<ArgumentOutOfRangeException>(() => new KernelOptions { PluginStartupTimeout = value });
        Assert.Throws<ArgumentOutOfRangeException>(() => new KernelOptions { PluginShutdownTimeout = value });
        Assert.Throws<ArgumentOutOfRangeException>(() => new KernelOptions { NotificationTimeout = value });
    }

    // 验证仅启动时限允许设为无限
    [Fact]
    public void InfiniteTimeout_ShouldOnlyBeAcceptedForStartup()
    {
        var infinite = Timeout.InfiniteTimeSpan;
        var options = new KernelOptions { PluginStartupTimeout = infinite };

        Assert.Equal(infinite, options.PluginStartupTimeout);
        Assert.Throws<ArgumentOutOfRangeException>(() => new KernelOptions { PluginShutdownTimeout = infinite });
        Assert.Throws<ArgumentOutOfRangeException>(() => new KernelOptions { NotificationTimeout = infinite });
    }

    // 验证时限上限值可被运行时定时器实际接受
    [Fact]
    public async Task MaxTimeout_ShouldBeUsableByRuntimeTimers()
    {
        var timeline = new List<string>();
        var options = new KernelOptions
        {
            PluginStartupTimeout = MaxTimeout,
            PluginShutdownTimeout = MaxTimeout,
            NotificationTimeout = MaxTimeout,
        };

        await using var engine = new KernelEngine(options: options);
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.power", timeline));

        await engine.StartAsync();
        await engine.StopAsync();

        Assert.Equal(["init:plugin.power", "start:plugin.power", "stop:plugin.power"], timeline.ToArray());
    }
}

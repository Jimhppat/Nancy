using Nancy.Core.Abstractions.Events;
using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Kernel.Tests.Fakes;

namespace Nancy.Core.Kernel.Tests;

// 状态通知异常与挂起的生命周期隔离测试
public sealed class KernelNotificationIsolationTests
{
    private const string SubscriberFailure = "Simulated subscriber crash.";

    // 验证订阅方停机通知抛异常时插件仍被停止
    [Fact]
    public async Task StopAsync_WhenSubscriberThrowsOnStopping_ShouldStillStopPlugin()
    {
        var timeline = new List<string>();
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.power", timeline));
        using var sub = SubscribeThrowingOn(engine, PluginState.Stopping);

        await engine.StartAsync();
        var ex = await Assert.ThrowsAsync<AggregateException>(() => engine.StopAsync());

        Assert.Contains(ex.Flatten().InnerExceptions, inner => inner.Message == SubscriberFailure);
        Assert.Contains("stop:plugin.power", timeline);
        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.power"));
    }

    // 验证订阅方挂起时停机受通知时限约束
    [Fact]
    public async Task StopAsync_WhenSubscriberHangsOnStopping_ShouldBeBoundedByNotificationTimeout()
    {
        var timeline = new List<string>();
        var neverCompletes = new TaskCompletionSource();

        await using var engine = new KernelEngine(
            options: new KernelOptions { NotificationTimeout = TimeSpan.FromMilliseconds(60) });
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.power", timeline));
        using var sub = engine.EventBus.Subscribe<PluginStateChanged>((evt, _) =>
            evt.CurrentState == PluginState.Stopping
                ? new ValueTask(neverCompletes.Task)
                : ValueTask.CompletedTask);

        await engine.StartAsync();
        await Assert.ThrowsAsync<TimeoutException>(() => engine.StopAsync());

        Assert.Contains("stop:plugin.power", timeline);
        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.power"));
    }

    // 验证订阅方初始化通知抛异常不卡死启动
    [Fact]
    public async Task StartAsync_WhenSubscriberThrowsOnInitializing_ShouldStillReachRunning()
    {
        var timeline = new List<string>();
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.power", timeline));
        using var sub = SubscribeThrowingOn(engine, PluginState.Initializing);

        var ex = await Assert.ThrowsAsync<AggregateException>(() => engine.StartAsync());

        Assert.Contains(ex.Flatten().InnerExceptions, inner => inner.Message == SubscriberFailure);
        Assert.Equal(["init:plugin.power", "start:plugin.power"], timeline);
        Assert.Equal(PluginState.Running, engine.GetPluginState("plugin.power"));

        await engine.StopAsync();
        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.power"));
    }

    // 验证插件启动失败时通知异常一并抛出
    [Fact]
    public async Task StartAsync_WhenPluginAndSubscriberBothFail_ShouldReportBoth()
    {
        var timeline = new List<string>();
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.broken",
            timeline,
            onStart: _ => throw new IOException("Hardware init failed.")));
        using var sub = SubscribeThrowingOn(engine, PluginState.Initializing);

        var ex = await Assert.ThrowsAsync<AggregateException>(() => engine.StartAsync());
        var inner = ex.Flatten().InnerExceptions;

        Assert.Contains(inner, item => item is IOException);
        Assert.Contains(inner, item => item.Message == SubscriberFailure);
        Assert.Equal(PluginState.Faulted, engine.GetPluginState("plugin.broken"));
    }

    // 订阅状态事件并在目标状态抛出异常
    private static IDisposable SubscribeThrowingOn(KernelEngine engine, PluginState targetState) =>
        engine.EventBus.Subscribe<PluginStateChanged>((evt, _) =>
            evt.CurrentState == targetState
                ? throw new InvalidOperationException(SubscriberFailure)
                : ValueTask.CompletedTask);
}

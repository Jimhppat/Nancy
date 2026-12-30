using Nancy.Core.Abstractions.Events;
using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Kernel.Tests.Fakes;

namespace Nancy.Core.Kernel.Tests;

// 状态通知异常与挂起的生命周期隔离测试
public sealed class KernelNotificationIsolationTests
{
    private const string SubscriberFailure = "Simulated subscriber crash.";
    private static readonly DateTimeOffset BaseTime = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan NotificationTimeout = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RealGuard = TimeSpan.FromSeconds(5);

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

    // 验证订阅方挂起时停机只受通知时限约束
    [Fact]
    public async Task StopAsync_WhenSubscriberHangsOnStopping_ShouldBeBoundedByNotificationTimeout()
    {
        var clock = new ManualTimeProvider(BaseTime);
        var timeline = new List<string>();
        var entered = new TaskCompletionSource();
        var engine = CreateEngineWithLongShutdownTimeout(clock);
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.power", timeline));
        using var sub = engine.EventBus.Subscribe<PluginStateChanged>((evt, _) =>
            evt.CurrentState == PluginState.Stopping ? HangAfterSignal(entered) : ValueTask.CompletedTask);

        await engine.StartAsync();
        var stopTask = engine.StopAsync();
        await entered.Task;
        clock.Advance(NotificationTimeout);
        var ex = await Assert.ThrowsAsync<TimeoutException>(() => stopTask.WaitAsync(RealGuard));

        Assert.Contains(nameof(PluginStateChanged), ex.Message);
        Assert.Contains("stop:plugin.power", timeline);
        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.power"));
        await engine.DisposeAsync();
    }

    // 验证订阅方超时一次后本次停机不再等待通知
    [Fact]
    public async Task StopAsync_WhenSubscriberHangsOnEveryEvent_ShouldWaitOnlyOnce()
    {
        var clock = new ManualTimeProvider(BaseTime);
        var timeline = new List<string>();
        var entered = new TaskCompletionSource();
        var hangEnabled = false;
        var engine = CreateEngineWithLongShutdownTimeout(clock);
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.power", timeline, provides: [typeof(ILowerLayer)]));
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.mid",
            timeline,
            provides: [typeof(IMiddleLayer)],
            requires: [typeof(ILowerLayer)]));
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.top", timeline, requires: [typeof(IMiddleLayer)]));
        var sub = engine.EventBus.Subscribe<PluginStateChanged>((_, _) =>
            hangEnabled ? HangAfterSignal(entered) : ValueTask.CompletedTask);

        await engine.StartAsync();
        hangEnabled = true;
        var stopTask = engine.StopAsync();
        await entered.Task;
        clock.Advance(NotificationTimeout);
        var ex = await Assert.ThrowsAsync<TimeoutException>(() => stopTask.WaitAsync(RealGuard));

        Assert.Contains(nameof(PluginStateChanged), ex.Message);
        Assert.Equal(
            ["stop:plugin.top", "stop:plugin.mid", "stop:plugin.power"],
            timeline.Where(entry => entry.StartsWith("stop:", StringComparison.Ordinal)).ToArray());
        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.power"));
        sub.Dispose();
        await engine.DisposeAsync();
    }

    // 验证状态订阅方挂起时故障事件仍会送达
    [Fact]
    public async Task ReportFaultAsync_WhenStateSubscriberHangs_ShouldStillDeliverFaultEvent()
    {
        var clock = new ManualTimeProvider(BaseTime);
        var entered = new TaskCompletionSource();
        var faultEvents = new List<PluginFaulted>();
        IPluginContext? context = null;
        var engine = CreateEngineWithLongShutdownTimeout(clock);
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.driver",
            [],
            onInitialize: (pluginContext, _) =>
            {
                context = pluginContext;
                return Task.CompletedTask;
            }));
        using var stateSub = engine.EventBus.Subscribe<PluginStateChanged>((evt, _) =>
            evt.CurrentState == PluginState.Faulted ? HangAfterSignal(entered) : ValueTask.CompletedTask);
        using var faultSub = engine.EventBus.Subscribe<PluginFaulted>((evt, _) =>
        {
            faultEvents.Add(evt);
            return ValueTask.CompletedTask;
        });

        await engine.StartAsync();
        var reportTask = context!.ReportFaultAsync(new IOException("Link lost.")).AsTask();
        await entered.Task;
        clock.Advance(NotificationTimeout);
        var ex = await Assert.ThrowsAsync<TimeoutException>(() => reportTask.WaitAsync(RealGuard));

        Assert.Contains(nameof(PluginStateChanged), ex.Message);
        Assert.Single(faultEvents);
        Assert.Equal(PluginState.Faulted, engine.GetPluginState("plugin.driver"));
        await engine.DisposeAsync();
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

    // 构建手动时钟下停机时限远长于通知时限的引擎
    private static KernelEngine CreateEngineWithLongShutdownTimeout(ManualTimeProvider clock) =>
        new(
            timeProvider: clock,
            options: new KernelOptions
            {
                PluginShutdownTimeout = TimeSpan.FromHours(1),
                NotificationTimeout = NotificationTimeout,
            });

    // 发出已进入信号后返回永不完成的通知任务
    private static ValueTask HangAfterSignal(TaskCompletionSource entered)
    {
        entered.TrySetResult();
        return new ValueTask(new TaskCompletionSource().Task);
    }

    // 订阅状态事件并在目标状态抛出异常
    private static IDisposable SubscribeThrowingOn(KernelEngine engine, PluginState targetState) =>
        engine.EventBus.Subscribe<PluginStateChanged>((evt, _) =>
            evt.CurrentState == targetState
                ? throw new InvalidOperationException(SubscriberFailure)
                : ValueTask.CompletedTask);
}

using Nancy.Core.Abstractions.Events;
using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Kernel.Tests.Fakes;

namespace Nancy.Core.Kernel.Tests;

// 注入时间源与各阶段时限的内核行为测试
public sealed class KernelTimeAndTimeoutTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan PhaseTimeout = TimeSpan.FromHours(1);
    private static readonly TimeSpan RealGuard = TimeSpan.FromSeconds(5);

    // 验证状态与故障事件时间戳取自注入时间源
    [Fact]
    public async Task Events_ShouldBeStampedByInjectedClock()
    {
        var clock = new ManualTimeProvider(BaseTime);
        var stateStamps = new List<DateTimeOffset>();
        var faultStamps = new List<DateTimeOffset>();
        IPluginContext? context = null;

        await using var engine = new KernelEngine(timeProvider: clock);
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.driver",
            [],
            onInitialize: (pluginContext, _) =>
            {
                context = pluginContext;
                return Task.CompletedTask;
            }));
        using var stateSub = engine.EventBus.Subscribe<PluginStateChanged>((evt, _) =>
        {
            stateStamps.Add(evt.OccurredAt);
            return ValueTask.CompletedTask;
        });
        using var faultSub = engine.EventBus.Subscribe<PluginFaulted>((evt, _) =>
        {
            faultStamps.Add(evt.OccurredAt);
            return ValueTask.CompletedTask;
        });

        await engine.StartAsync();
        clock.Advance(TimeSpan.FromSeconds(3));
        await context!.ReportFaultAsync(new IOException("Link lost."));

        var faultTime = BaseTime.AddSeconds(3);
        Assert.Equal([BaseTime, BaseTime, BaseTime, BaseTime, faultTime], stateStamps.ToArray());
        Assert.Equal([faultTime], faultStamps.ToArray());
    }

    // 验证停机时限仅随注入时间源推进而触发
    [Fact]
    public async Task StopAsync_WhenPluginHangs_ShouldTimeoutOnInjectedClock()
    {
        var clock = new ManualTimeProvider(BaseTime);
        var entered = new TaskCompletionSource();
        var engine = new KernelEngine(
            timeProvider: clock,
            options: new KernelOptions { PluginShutdownTimeout = PhaseTimeout });
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.hung",
            [],
            onStop: _ => HangAfterSignal(entered)));

        await engine.StartAsync();
        var stopTask = engine.StopAsync();
        await entered.Task;
        clock.Advance(PhaseTimeout - TimeSpan.FromTicks(1));
        Assert.False(stopTask.IsCompleted);

        clock.Advance(TimeSpan.FromTicks(1));
        var ex = await Assert.ThrowsAsync<TimeoutException>(() => stopTask.WaitAsync(RealGuard));

        Assert.Contains("plugin.hung", ex.Message);
        Assert.Equal(PluginState.Faulted, engine.GetPluginState("plugin.hung"));
        await engine.DisposeAsync();
    }

    // 验证初始化挂起超出启动时限后插件转故障
    [Fact]
    public async Task StartAsync_WhenInitializeHangs_ShouldTimeoutAndFaultPlugin()
    {
        var clock = new ManualTimeProvider(BaseTime);
        var entered = new TaskCompletionSource();
        var engine = new KernelEngine(
            timeProvider: clock,
            options: new KernelOptions { PluginStartupTimeout = PhaseTimeout });
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.slow",
            [],
            onInitialize: (_, _) => HangAfterSignal(entered)));

        var startTask = engine.StartAsync();
        await entered.Task;
        clock.Advance(PhaseTimeout);
        var ex = await Assert.ThrowsAsync<TimeoutException>(() => startTask.WaitAsync(RealGuard));

        Assert.Contains("plugin.slow", ex.Message);
        Assert.Contains(nameof(IPlugin.InitializeAsync), ex.Message);
        Assert.Equal(PluginState.Faulted, engine.GetPluginState("plugin.slow"));
        await engine.DisposeAsync();
    }

    // 验证默认时限下启动挂起会超时并回滚下层插件
    [Fact]
    public async Task StartAsync_WhenStartHangsUnderDefaults_ShouldTimeoutAndRollBackStarted()
    {
        var clock = new ManualTimeProvider(BaseTime);
        var timeline = new List<string>();
        var entered = new TaskCompletionSource();
        var defaultStartupTimeout = new KernelOptions().PluginStartupTimeout;
        var engine = new KernelEngine(timeProvider: clock);
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.power", timeline, provides: [typeof(ILowerLayer)]));
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.slow",
            timeline,
            requires: [typeof(ILowerLayer)],
            onStart: _ => HangAfterSignal(entered)));

        var startTask = engine.StartAsync();
        await entered.Task;
        clock.Advance(defaultStartupTimeout);
        var ex = await Assert.ThrowsAsync<TimeoutException>(() => startTask.WaitAsync(RealGuard));

        Assert.Contains(nameof(IPlugin.StartAsync), ex.Message);
        Assert.Equal(PluginState.Faulted, engine.GetPluginState("plugin.slow"));
        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.power"));
        Assert.Contains("stop:plugin.power", timeline);
        await engine.DisposeAsync().AsTask().WaitAsync(RealGuard);
    }

    // 验证取消启动对不理会令牌的插件同样生效
    [Fact]
    public async Task StartAsync_WhenCancelledAndPluginIgnoresToken_ShouldAbandonAndRollBack()
    {
        var timeline = new List<string>();
        var entered = new TaskCompletionSource();
        using var cancellation = new CancellationTokenSource();
        var engine = new KernelEngine(timeProvider: new ManualTimeProvider(BaseTime));
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.power", timeline, provides: [typeof(ILowerLayer)]));
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.deaf",
            timeline,
            requires: [typeof(ILowerLayer)],
            onStart: _ => HangAfterSignal(entered)));

        var startTask = engine.StartAsync(cancellation.Token);
        await entered.Task;
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => startTask.WaitAsync(RealGuard));

        Assert.Equal(PluginState.Faulted, engine.GetPluginState("plugin.deaf"));
        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.power"));
        Assert.Contains("stop:plugin.power", timeline);
        await engine.DisposeAsync();
    }

    // 验证启动时限设为无限时不限制初始化耗时
    [Fact]
    public async Task StartAsync_WhenStartupTimeoutIsInfinite_ShouldNotBoundSlowInitialization()
    {
        var clock = new ManualTimeProvider(BaseTime);
        var entered = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var engine = new KernelEngine(
            timeProvider: clock,
            options: new KernelOptions { PluginStartupTimeout = Timeout.InfiniteTimeSpan });
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.slow",
            [],
            onInitialize: (_, _) =>
            {
                entered.SetResult();
                return release.Task;
            }));

        var startTask = engine.StartAsync();
        await entered.Task;
        clock.Advance(TimeSpan.FromDays(30));
        Assert.False(startTask.IsCompleted);

        release.SetResult();
        await startTask.WaitAsync(RealGuard);

        Assert.Equal(PluginState.Running, engine.GetPluginState("plugin.slow"));
        await engine.DisposeAsync();
    }

    // 发出已进入信号后返回永不完成的任务
    private static Task HangAfterSignal(TaskCompletionSource entered)
    {
        entered.SetResult();
        return new TaskCompletionSource().Task;
    }
}

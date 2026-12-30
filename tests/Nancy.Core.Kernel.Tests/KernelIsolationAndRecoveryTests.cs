using Nancy.Core.Abstractions.Events;
using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Kernel.Tests.Fakes;

namespace Nancy.Core.Kernel.Tests;

// 微内核故障重建、依赖权限隔离与事件上报测试
public sealed class KernelIsolationAndRecoveryTests
{
    private interface IDriverContract
    {
        int Generation { get; }
    }

    private interface IHostConfigContract
    {
        string Environment { get; }
    }

    private sealed class DriverService(int generation) : IDriverContract
    {
        public int Generation { get; } = generation;
    }

    private sealed class HostConfig(string environment) : IHostConfigContract
    {
        public string Environment { get; } = environment;
    }

    // 验证启动取消致故障后可通过工厂重建恢复
    [Fact]
    public async Task RebuildPluginAsync_AfterStartupCancellation_ShouldRecoverToRunning()
    {
        var timeline = new List<string>();
        var generation = 0;
        using var cancelFirstAttempt = new CancellationTokenSource();

        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.base", timeline, provides: [typeof(ILowerLayer)]));
        engine.RegisterPlugin(() =>
        {
            var currentGen = ++generation;
            return new RecordingPlugin(
                "plugin.recoverable",
                timeline,
                provides: [typeof(IDriverContract)],
                requires: [typeof(ILowerLayer)],
                onInitialize: (ctx, _) =>
                {
                    ctx.Services.Register<IDriverContract>(new DriverService(currentGen));
                    return Task.CompletedTask;
                },
                onStart: ct =>
                {
                    if (currentGen == 1)
                    {
                        cancelFirstAttempt.Cancel();
                        ct.ThrowIfCancellationRequested();
                    }

                    return Task.CompletedTask;
                });
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            engine.StartAsync(cancelFirstAttempt.Token));

        Assert.Equal(PluginState.Faulted, engine.GetPluginState("plugin.recoverable"));
        Assert.False(engine.Services.TryResolve<IDriverContract>(out _));

        await engine.RebuildPluginAsync("plugin.recoverable");
        Assert.Equal(PluginState.Registered, engine.GetPluginState("plugin.recoverable"));

        await engine.StartAsync();
        Assert.Equal(PluginState.Running, engine.GetPluginState("plugin.recoverable"));
        Assert.Equal(2, engine.Services.ResolveRequired<IDriverContract>().Generation);
    }

    // 验证解析未声明契约被拦截而宿主契约可声明使用
    [Fact]
    public async Task ScopedServices_UndeclaredContractResolve_ShouldThrowNamingPluginAndContract()
    {
        var timeline = new List<string>();
        await using var engine = new KernelEngine();
        engine.Services.Register<IHostConfigContract>(new HostConfig("Production"));

        IPluginContext? consumerContext = null;
        string? hostEnv = null;

        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.provider",
            timeline,
            provides: [typeof(IDriverContract)],
            onInitialize: (ctx, _) =>
            {
                ctx.Services.Register<IDriverContract>(new DriverService(1));
                return Task.CompletedTask;
            }));

        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.consumer",
            timeline,
            requires: [typeof(IHostConfigContract)],
            onInitialize: (ctx, _) =>
            {
                consumerContext = ctx;
                hostEnv = ctx.Services.ResolveRequired<IHostConfigContract>().Environment;
                return Task.CompletedTask;
            }));

        await engine.StartAsync();
        Assert.Equal("Production", hostEnv);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            consumerContext!.Services.ResolveRequired<IDriverContract>());

        Assert.Contains("plugin.consumer", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(nameof(IDriverContract), ex.Message, StringComparison.Ordinal);
    }

    // 验证插件销毁后其注册的服务被自动清理
    [Fact]
    public async Task ServiceCleanup_WhenPluginDisposed_ShouldUnregisterOwnedServices()
    {
        var timeline = new List<string>();
        var engine = new KernelEngine();

        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.ephemeral",
            timeline,
            provides: [typeof(IDriverContract)],
            onInitialize: (ctx, _) =>
            {
                ctx.Services.Register<IDriverContract>(new DriverService(1));
                return Task.CompletedTask;
            }));

        await engine.StartAsync();
        Assert.True(engine.Services.TryResolve<IDriverContract>(out _));

        await engine.DisposeAsync();
        Assert.False(engine.Services.TryResolve<IDriverContract>(out _));
    }

    // 验证插件启动异常时精准发布状态与故障事件
    [Fact]
    public async Task FaultReporting_WhenStartThrows_ShouldPublishFaultedAndStateEvents()
    {
        var timeline = new List<string>();
        var faultEvents = new List<PluginFaulted>();
        var stateEvents = new List<PluginStateChanged>();

        await using var engine = new KernelEngine();
        using var subFault = engine.EventBus.Subscribe<PluginFaulted>((evt, _) =>
        {
            faultEvents.Add(evt);
            return ValueTask.CompletedTask;
        });
        using var subState = engine.EventBus.Subscribe<PluginStateChanged>((evt, _) =>
        {
            stateEvents.Add(evt);
            return ValueTask.CompletedTask;
        });

        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.broken",
            timeline,
            onStart: _ => throw new InvalidOperationException("Hardware init failed.")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync());

        var singleFault = Assert.Single(faultEvents);
        Assert.Equal("plugin.broken", singleFault.PluginId);
        Assert.IsType<InvalidOperationException>(singleFault.Exception);

        Assert.Equal(
            [
                (PluginState.Registered, PluginState.Initializing),
                (PluginState.Initializing, PluginState.Initialized),
                (PluginState.Initialized, PluginState.Starting),
                (PluginState.Starting, PluginState.Faulted)
            ],
            stateEvents.Select(item => (item.PreviousState, item.CurrentState)).ToArray());
    }

    // 验证运行期主动报障时立即隔离并清理服务
    [Fact]
    public async Task ReportFaultAsync_DuringRuntime_ShouldIsolatePluginAndCleanServices()
    {
        var timeline = new List<string>();
        var faultEvents = new List<PluginFaulted>();
        IPluginContext? driverContext = null;

        await using var engine = new KernelEngine();
        using var sub = engine.EventBus.Subscribe<PluginFaulted>((evt, _) =>
        {
            faultEvents.Add(evt);
            return ValueTask.CompletedTask;
        });

        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.modbus",
            timeline,
            provides: [typeof(IDriverContract)],
            onInitialize: (ctx, _) =>
            {
                driverContext = ctx;
                ctx.Services.Register<IDriverContract>(new DriverService(1));
                return Task.CompletedTask;
            }));

        await engine.StartAsync();
        Assert.True(engine.Services.TryResolve<IDriverContract>(out _));

        await driverContext!.ReportFaultAsync(new IOException("RS485 disconnected."));

        Assert.Equal(PluginState.Faulted, engine.GetPluginState("plugin.modbus"));
        Assert.False(engine.Services.TryResolve<IDriverContract>(out _));
        Assert.Single(faultEvents);
    }

    // 验证上层停机卡死超时后仍安全停止底层插件
    [Fact]
    public async Task StopAsync_WhenUpperPluginHangs_ShouldTimeoutAndStillStopLowerPlugin()
    {
        var timeline = new List<string>();
        var neverCompletes = new TaskCompletionSource();

        await using var engine = new KernelEngine(
            options: new KernelOptions { PluginShutdownTimeout = TimeSpan.FromMilliseconds(60) });
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.power", timeline, provides: [typeof(ILowerLayer)]));
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.hung.mes",
            timeline,
            requires: [typeof(ILowerLayer)],
            onStop: _ => neverCompletes.Task));

        await engine.StartAsync();
        await Assert.ThrowsAsync<TimeoutException>(() => engine.StopAsync());

        Assert.Equal(PluginState.Faulted, engine.GetPluginState("plugin.hung.mes"));
        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.power"));
    }
}

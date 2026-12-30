using Nancy.Core.Abstractions.Events;
using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Kernel.Tests.Fakes;

namespace Nancy.Core.Kernel.Tests;

// 超时或重建后旧插件实例上下文失效测试
public sealed class KernelStaleInstanceTests
{
    private interface IDriverContract;

    private sealed class DriverService : IDriverContract;

    private const string PluginId = "plugin.slow";
    private static readonly DateTimeOffset BaseTime = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromHours(1);
    private static readonly TimeSpan RealGuard = TimeSpan.FromSeconds(5);

    private readonly ManualTimeProvider _clock = new(BaseTime);
    private readonly TaskCompletionSource _firstInitEntered = new();
    private readonly TaskCompletionSource _releaseFirstInit = new();
    private readonly TaskCompletionSource<Exception?> _lateRegistration = new();

    // 验证初始化超时后旧实例迟到的服务注册被拒绝
    [Fact]
    public async Task Register_AfterInitializeTimedOut_ShouldBeRejected()
    {
        var engine = await StartUntilFirstInitTimesOutAsync();

        _releaseFirstInit.SetResult();
        var rejection = await _lateRegistration.Task.WaitAsync(RealGuard);

        Assert.IsType<InvalidOperationException>(rejection);
        Assert.Equal(PluginState.Faulted, engine.GetPluginState(PluginId));
        Assert.False(engine.Services.TryResolve<IDriverContract>(out _));
        await engine.DisposeAsync();
    }

    // 验证重建后旧实例迟到注册不妨碍新实例启动
    [Fact]
    public async Task StartAsync_AfterRebuild_ShouldNotBeBlockedByStaleInstanceRegistration()
    {
        var engine = await StartUntilFirstInitTimesOutAsync();
        await engine.RebuildPluginAsync(PluginId);

        _releaseFirstInit.SetResult();
        var rejection = await _lateRegistration.Task.WaitAsync(RealGuard);
        await engine.StartAsync().WaitAsync(RealGuard);

        Assert.IsType<InvalidOperationException>(rejection);
        Assert.Equal(PluginState.Running, engine.GetPluginState(PluginId));
        Assert.True(engine.Services.TryResolve<IDriverContract>(out _));
        await engine.DisposeAsync();
    }

    // 验证重建重启后旧实例迟到报障不影响新实例
    [Fact]
    public async Task ReportFaultAsync_FromReplacedInstance_ShouldNotFaultNewInstance()
    {
        IPluginContext? firstContext = null;
        var faultEvents = new List<PluginFaulted>();
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.driver",
            [],
            onInitialize: (context, _) =>
            {
                firstContext ??= context;
                return Task.CompletedTask;
            }));
        using var sub = engine.EventBus.Subscribe<PluginFaulted>((evt, _) =>
        {
            faultEvents.Add(evt);
            return ValueTask.CompletedTask;
        });

        await engine.StartAsync();
        await firstContext!.ReportFaultAsync(new IOException("Real fault."));
        await engine.RebuildPluginAsync("plugin.driver");
        await engine.StopAsync();
        await engine.StartAsync();

        await firstContext.ReportFaultAsync(new IOException("Late report from the replaced instance."));

        Assert.Equal(PluginState.Running, engine.GetPluginState("plugin.driver"));
        Assert.Single(faultEvents);
    }

    // 启动首代初始化挂起的插件并推进至其超时故障
    private async Task<KernelEngine> StartUntilFirstInitTimesOutAsync()
    {
        var generation = 0;
        var engine = new KernelEngine(
            timeProvider: _clock,
            options: new KernelOptions { PluginStartupTimeout = StartupTimeout });
        engine.RegisterPlugin(() =>
        {
            var isFirst = ++generation == 1;
            return new RecordingPlugin(
                PluginId,
                [],
                provides: [typeof(IDriverContract)],
                onInitialize: (context, _) =>
                {
                    if (isFirst)
                    {
                        return RegisterLateAsync(context);
                    }

                    RegisterDriver(context);
                    return Task.CompletedTask;
                });
        });

        var startTask = engine.StartAsync();
        await _firstInitEntered.Task;
        _clock.Advance(StartupTimeout);
        var ex = await Assert.ThrowsAsync<TimeoutException>(() => startTask.WaitAsync(RealGuard));

        Assert.Contains(PluginId, ex.Message);
        return engine;
    }

    // 首代实例挂起至放行后才尝试注册并记录结果
    private async Task RegisterLateAsync(IPluginContext context)
    {
        _firstInitEntered.SetResult();
        await _releaseFirstInit.Task;
        _lateRegistration.SetResult(Record.Exception(() => RegisterDriver(context)));
    }

    // 以当前插件名义注册驱动服务
    private static void RegisterDriver(IPluginContext context) =>
        context.Services.Register<IDriverContract>(new DriverService());
}

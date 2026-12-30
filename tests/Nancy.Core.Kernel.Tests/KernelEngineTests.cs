using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Kernel.Tests.Fakes;

namespace Nancy.Core.Kernel.Tests;

// 微内核生命周期编排与异常回滚集成测试
public sealed class KernelEngineTests
{
    private interface ISharedClock
    {
        string Source { get; }
    }

    private sealed class FakeClock(string source) : ISharedClock
    {
        public string Source { get; } = source;
    }

    // 验证两阶段正序启动与严格逆序停机销毁
    [Fact]
    public async Task StartStopAndDispose_ShouldFollowTwoPhaseAndReverseOrder()
    {
        var timeline = new List<string>();
        string? resolvedClockSource = null;

        var engine = new KernelEngine();
        IPluginContext? appContext = null;

        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.app",
            timeline,
            requires: [typeof(ISharedClock)],
            onInitialize: (ctx, _) =>
            {
                appContext = ctx;
                return Task.CompletedTask;
            },
            onStart: _ =>
            {
                resolvedClockSource = appContext!.Services.ResolveRequired<ISharedClock>().Source;
                return Task.CompletedTask;
            }));

        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.driver",
            timeline,
            provides: [typeof(ISharedClock)],
            requires: [typeof(ILowerLayer)],
            onInitialize: (ctx, _) =>
            {
                ctx.Services.Register<ISharedClock>(new FakeClock("driver-clock"));
                return Task.CompletedTask;
            }));

        engine.RegisterPlugin(() => new RecordingPlugin("plugin.core", timeline, provides: [typeof(ILowerLayer)]));

        await engine.StartAsync();
        Assert.Equal("driver-clock", resolvedClockSource);
        Assert.Equal(PluginState.Running, engine.GetPluginState("plugin.app"));

        await engine.StopAsync();
        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.core"));

        await engine.DisposeAsync();
        Assert.Equal(PluginState.Disposed, engine.GetPluginState("plugin.core"));

        Assert.Equal(
            [
                "init:plugin.core",
                "init:plugin.driver",
                "init:plugin.app",
                "start:plugin.core",
                "start:plugin.driver",
                "start:plugin.app",
                "stop:plugin.app",
                "stop:plugin.driver",
                "stop:plugin.core",
                "dispose:plugin.app",
                "dispose:plugin.driver",
                "dispose:plugin.core"
            ],
            timeline);
    }

    // 验证中途启动失败时已启动插件自动逆序回滚
    [Fact]
    public async Task StartAsync_WhenMiddlePluginFails_ShouldRollbackStartedInReverse()
    {
        var timeline = new List<string>();
        await using var engine = new KernelEngine();

        engine.RegisterPlugin(() => new RecordingPlugin("plugin.first", timeline, provides: [typeof(ILowerLayer)]));
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.second",
            timeline,
            provides: [typeof(IMiddleLayer)],
            requires: [typeof(ILowerLayer)]));
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.failing",
            timeline,
            requires: [typeof(IMiddleLayer)],
            onStart: _ => throw new InvalidOperationException("Simulated startup crash.")));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync());
        Assert.Contains("Simulated startup crash", ex.Message);

        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.first"));
        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.second"));
        Assert.Equal(PluginState.Faulted, engine.GetPluginState("plugin.failing"));

        Assert.Equal(
            [
                "init:plugin.first",
                "init:plugin.second",
                "init:plugin.failing",
                "start:plugin.first",
                "start:plugin.second",
                "start:plugin.failing",
                "stop:plugin.second",
                "stop:plugin.first"
            ],
            timeline);

        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync());
    }

    // 验证正常停止后可重启且启动后禁止新增注册
    [Fact]
    public async Task StopAndRestart_ShouldSucceed_AndLateRegistrationShouldThrow()
    {
        var timeline = new List<string>();
        await using var engine = new KernelEngine();

        engine.RegisterPlugin(() => new RecordingPlugin("plugin.alpha", timeline));
        await engine.StartAsync();

        Assert.Throws<InvalidOperationException>(() =>
            engine.RegisterPlugin(() => new RecordingPlugin("plugin.late", timeline)));

        await engine.StopAsync();
        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.alpha"));

        await engine.StartAsync();
        Assert.Equal(PluginState.Running, engine.GetPluginState("plugin.alpha"));
    }
}

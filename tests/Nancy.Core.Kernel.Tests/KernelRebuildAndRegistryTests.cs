using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Kernel.Services;
using Nancy.Core.Kernel.Tests.Fakes;

namespace Nancy.Core.Kernel.Tests;

// 运行期重建停机顺序与注入注册表测试
public sealed class KernelRebuildAndRegistryTests
{
    private interface IDriverContract;

    private sealed class DriverService : IDriverContract;

    // 验证运行期重建后停机生效且可再次启动
    [Fact]
    public async Task StopAsync_AfterRuntimeRebuild_ShouldStopAllAndAllowRestart()
    {
        var timeline = new List<string>();
        IPluginContext? sideContext = null;

        await using var engine = new KernelEngine();
        RegisterOutOfOrder(engine, timeline, ctx => sideContext = ctx);

        await engine.StartAsync();
        await sideContext!.ReportFaultAsync(new IOException("Link lost."));
        await engine.RebuildPluginAsync("plugin.side");

        await engine.StopAsync();
        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.high"));
        Assert.Equal(PluginState.Stopped, engine.GetPluginState("plugin.low"));

        await engine.StartAsync();
        Assert.Equal(PluginState.Running, engine.GetPluginState("plugin.high"));
        Assert.Equal(PluginState.Running, engine.GetPluginState("plugin.low"));
        Assert.Equal(PluginState.Running, engine.GetPluginState("plugin.side"));
    }

    // 验证运行期重建后销毁仍按依赖逆序停机
    [Fact]
    public async Task DisposeAsync_AfterRuntimeRebuild_ShouldStopInReverseDependencyOrder()
    {
        var timeline = new List<string>();
        IPluginContext? sideContext = null;

        var engine = new KernelEngine();
        RegisterOutOfOrder(engine, timeline, ctx => sideContext = ctx);

        await engine.StartAsync();
        await sideContext!.ReportFaultAsync(new IOException("Link lost."));
        await engine.RebuildPluginAsync("plugin.side");
        await engine.DisposeAsync();

        Assert.Equal(
            ["stop:plugin.high", "stop:plugin.low"],
            timeline.Where(item => item.StartsWith("stop:", StringComparison.Ordinal)).ToArray());
    }

    // 验证注入的注册表仍强制契约声明边界与故障清理
    [Fact]
    public async Task InjectedRegistry_ShouldKeepContractBoundaryAndFaultCleanup()
    {
        var timeline = new List<string>();
        var registry = new ServiceRegistry();
        IPluginContext? providerContext = null;
        IPluginContext? consumerContext = null;

        await using var engine = new KernelEngine(services: registry);
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.provider",
            timeline,
            provides: [typeof(IDriverContract)],
            onInitialize: (ctx, _) =>
            {
                providerContext = ctx;
                ctx.Services.Register<IDriverContract>(new DriverService());
                return Task.CompletedTask;
            }));
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.consumer",
            timeline,
            onInitialize: (ctx, _) =>
            {
                consumerContext = ctx;
                return Task.CompletedTask;
            }));

        await engine.StartAsync();
        Assert.Throws<InvalidOperationException>(() =>
            consumerContext!.Services.ResolveRequired<IDriverContract>());

        await providerContext!.ReportFaultAsync(new IOException("Link lost."));
        Assert.False(registry.TryResolve<IDriverContract>(out _));
    }

    // 以依赖乱序注册上层、底层与可故障旁路插件
    private static void RegisterOutOfOrder(
        KernelEngine engine,
        List<string> timeline,
        Action<IPluginContext> captureSideContext)
    {
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.high", timeline, requires: [typeof(ILowerLayer)]));
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.low", timeline, provides: [typeof(ILowerLayer)]));
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.side",
            timeline,
            onInitialize: (ctx, _) =>
            {
                captureSideContext(ctx);
                return Task.CompletedTask;
            }));
    }
}

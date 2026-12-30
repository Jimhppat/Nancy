using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Kernel.Tests.Fakes;

namespace Nancy.Core.Kernel.Tests;

// 上游重建后的下游重新初始化与局部恢复测试
public sealed class KernelDependencyRecoveryTests
{
    private interface IDriverContract
    {
        int Generation { get; }
    }

    private sealed class DriverService(int generation) : IDriverContract
    {
        public int Generation { get; } = generation;
    }

    private const string ProviderId = "plugin.provider";
    private const string ConsumerId = "plugin.consumer";
    private const string BystanderId = "plugin.bystander";

    private readonly List<string> _timeline = [];
    private int _providerGeneration;
    private Func<int, bool> _providerStartFails = _ => false;
    private IPluginContext? _providerContext;
    private IDriverContract? _heldByConsumer;

    // 验证上游启动失败重建后下游改持新服务
    [Fact]
    public async Task RebuildPluginAsync_WhenUpstreamStartFailed_ShouldReinitializeDownstream()
    {
        _providerStartFails = generation => generation == 1;
        await using var engine = new KernelEngine();
        RegisterProviderAndConsumer(engine);

        await Assert.ThrowsAsync<IOException>(() => engine.StartAsync());
        await engine.RebuildPluginAsync(ProviderId);
        await engine.StartAsync();

        Assert.Same(engine.Services.ResolveRequired<IDriverContract>(), _heldByConsumer);
        Assert.Equal(2, _heldByConsumer!.Generation);
        Assert.Equal(2, _timeline.Count(entry => entry == $"init:{ConsumerId}"));
    }

    // 验证运行期重建只拆下游且无需全量停机即可恢复
    [Fact]
    public async Task RebuildPluginAsync_AfterRuntimeFault_ShouldRestartOnlyAffectedPlugins()
    {
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new RecordingPlugin(BystanderId, _timeline));
        RegisterProviderAndConsumer(engine);
        await engine.StartAsync();

        await _providerContext!.ReportFaultAsync(new IOException("Link lost."));
        _timeline.Clear();
        await engine.RebuildPluginAsync(ProviderId);

        Assert.Equal([$"stop:{ConsumerId}", $"dispose:{ConsumerId}", $"dispose:{ProviderId}"], _timeline);
        Assert.Equal(PluginState.Registered, engine.GetPluginState(ConsumerId));

        await engine.StartAsync();

        Assert.Equal(PluginState.Running, engine.GetPluginState(ConsumerId));
        Assert.Same(engine.Services.ResolveRequired<IDriverContract>(), _heldByConsumer);
        Assert.Equal(PluginState.Running, engine.GetPluginState(BystanderId));
        Assert.DoesNotContain(_timeline, entry => entry.EndsWith(BystanderId, StringComparison.Ordinal));
    }

    // 验证重建沿契约链级联到全部传递下游
    [Fact]
    public async Task RebuildPluginAsync_ShouldCascadeToTransitiveDownstream()
    {
        IPluginContext? lowerContext = null;
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.top", _timeline, requires: [typeof(IMiddleLayer)]));
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.mid",
            _timeline,
            provides: [typeof(IMiddleLayer)],
            requires: [typeof(ILowerLayer)]));
        RegisterLowerLayer(engine, context => lowerContext = context);
        await engine.StartAsync();

        await lowerContext!.ReportFaultAsync(new IOException("Link lost."));
        _timeline.Clear();
        await engine.RebuildPluginAsync("plugin.lower");

        Assert.Equal(
            ["stop:plugin.top", "stop:plugin.mid", "dispose:plugin.top", "dispose:plugin.mid", "dispose:plugin.lower"],
            _timeline);
    }

    // 验证重建集合契约的提供方时收集方一并重建
    [Fact]
    public async Task RebuildPluginAsync_ShouldCascadeToPluginsCollectingTheService()
    {
        IPluginContext? lowerContext = null;
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.collector", _timeline, collects: [typeof(ILowerLayer)]));
        RegisterLowerLayer(engine, context => lowerContext = context);
        await engine.StartAsync();

        await lowerContext!.ReportFaultAsync(new IOException("Link lost."));
        _timeline.Clear();
        await engine.RebuildPluginAsync("plugin.lower");

        Assert.Equal(["stop:plugin.collector", "dispose:plugin.collector", "dispose:plugin.lower"], _timeline);
    }

    // 验证补启动失败时不回滚此前已在运行的插件
    [Fact]
    public async Task StartAsync_WhenRestartedPluginFails_ShouldLeaveRunningPluginsUntouched()
    {
        _providerStartFails = generation => generation == 2;
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new RecordingPlugin(BystanderId, _timeline));
        RegisterProviderAndConsumer(engine);
        await engine.StartAsync();
        await _providerContext!.ReportFaultAsync(new IOException("Link lost."));
        await engine.RebuildPluginAsync(ProviderId);

        await Assert.ThrowsAsync<IOException>(() => engine.StartAsync());

        Assert.Equal(PluginState.Running, engine.GetPluginState(BystanderId));
        Assert.DoesNotContain($"stop:{BystanderId}", _timeline);
    }

    // 验证重建时工厂抛错后可再次重建恢复
    [Fact]
    public async Task RebuildPluginAsync_WhenFactoryThrows_ShouldBeRetryable()
    {
        var factoryCalls = 0;
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => ++factoryCalls switch
        {
            1 => new RecordingPlugin(ProviderId, _timeline, onStart: _ => throw new IOException("Hardware not ready.")),
            2 => throw new InvalidOperationException("Factory failed."),
            _ => new RecordingPlugin(ProviderId, _timeline),
        });

        await Assert.ThrowsAsync<IOException>(() => engine.StartAsync());
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.RebuildPluginAsync(ProviderId));
        Assert.Contains("Factory failed", ex.Message);
        Assert.Equal(PluginState.Disposed, engine.GetPluginState(ProviderId));

        await engine.RebuildPluginAsync(ProviderId);
        await engine.StartAsync();

        Assert.Equal(PluginState.Running, engine.GetPluginState(ProviderId));
    }

    // 验证启动因缺提供方被拒后仍可补注册再启动
    [Fact]
    public async Task RegisterPlugin_AfterStartRejectedMissingProvider_ShouldStillBeAccepted()
    {
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new RecordingPlugin(ConsumerId, _timeline, requires: [typeof(ILowerLayer)]));

        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync());
        engine.RegisterPlugin(() => new RecordingPlugin(ProviderId, _timeline, provides: [typeof(ILowerLayer)]));
        await engine.StartAsync();

        Assert.Equal(PluginState.Running, engine.GetPluginState(ConsumerId));
    }

    // 注册提供下层标记契约并交出其上下文的插件
    private void RegisterLowerLayer(KernelEngine engine, Action<IPluginContext> captureContext) =>
        engine.RegisterPlugin(() => new RecordingPlugin(
            "plugin.lower",
            _timeline,
            provides: [typeof(ILowerLayer)],
            onInitialize: (context, _) =>
            {
                captureContext(context);
                return Task.CompletedTask;
            }));

    // 注册可按代次启动失败的提供方与持有其服务的消费方
    private void RegisterProviderAndConsumer(KernelEngine engine)
    {
        engine.RegisterPlugin(() =>
        {
            var generation = ++_providerGeneration;
            return new RecordingPlugin(
                ProviderId,
                _timeline,
                provides: [typeof(IDriverContract)],
                onInitialize: (context, _) =>
                {
                    _providerContext = context;
                    context.Services.Register<IDriverContract>(new DriverService(generation));
                    return Task.CompletedTask;
                },
                onStart: _ => _providerStartFails(generation)
                    ? throw new IOException("Hardware not ready.")
                    : Task.CompletedTask);
        });
        engine.RegisterPlugin(() => new RecordingPlugin(
            ConsumerId,
            _timeline,
            requires: [typeof(IDriverContract)],
            onInitialize: (context, _) =>
            {
                _heldByConsumer = context.Services.ResolveRequired<IDriverContract>();
                return Task.CompletedTask;
            }));
    }
}

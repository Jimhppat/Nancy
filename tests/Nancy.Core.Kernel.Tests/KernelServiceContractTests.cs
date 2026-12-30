using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Kernel.Tests.Fakes;

namespace Nancy.Core.Kernel.Tests;

// 服务契约声明的顺序推导与注册约束测试
public sealed class KernelServiceContractTests
{
    private interface IDriverContract;

    private sealed class DriverService : IDriverContract;

    private const string ProviderId = "plugin.provider";
    private const string ConsumerId = "plugin.consumer";

    private readonly List<string> _timeline = [];

    // 验证可选契约的提供方后注册时消费方仍能取到
    [Fact]
    public async Task StartAsync_WhenOptionalProviderRegisteredLater_ShouldStillWireConsumer()
    {
        bool? resolved = null;
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => CreateOptionalConsumer(found => resolved = found));
        engine.RegisterPlugin(CreateProvider);

        await engine.StartAsync();

        Assert.True(resolved);
        Assert.Equal([$"init:{ProviderId}", $"init:{ConsumerId}"], _timeline.Take(2).ToArray());
    }

    // 验证可选契约无提供方时消费方照常启动
    [Fact]
    public async Task StartAsync_WhenOptionalProviderAbsent_ShouldStartWithoutService()
    {
        bool? resolved = null;
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => CreateOptionalConsumer(found => resolved = found));

        await engine.StartAsync();

        Assert.False(resolved);
        Assert.Equal(PluginState.Running, engine.GetPluginState(ConsumerId));
    }

    // 验证必需契约无提供方时在任何初始化前拒绝启动
    [Fact]
    public async Task StartAsync_WhenRequiredServiceHasNoProvider_ShouldRejectBeforeAnyInitialization()
    {
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new RecordingPlugin("plugin.other", _timeline));
        engine.RegisterPlugin(() => new RecordingPlugin(ConsumerId, _timeline, requires: [typeof(IDriverContract)]));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync());

        Assert.Contains(nameof(IDriverContract), ex.Message);
        Assert.Empty(_timeline);
    }

    // 验证注册未声明提供的契约会使插件故障
    [Fact]
    public async Task StartAsync_WhenPluginRegistersUndeclaredService_ShouldFaultPlugin()
    {
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new RecordingPlugin(ProviderId, _timeline, onInitialize: RegisterDriver));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync());

        Assert.Contains(nameof(PluginDescriptor.ProvidedServices), ex.Message);
        Assert.Equal(PluginState.Faulted, engine.GetPluginState(ProviderId));
        Assert.False(engine.Services.TryResolve<IDriverContract>(out _));
    }

    // 验证声明提供却未注册时提供方先于消费方故障
    [Fact]
    public async Task StartAsync_WhenDeclaredServiceIsNotRegistered_ShouldFaultProviderBeforeConsumers()
    {
        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new RecordingPlugin(ProviderId, _timeline, provides: [typeof(IDriverContract)]));
        engine.RegisterPlugin(() => CreateOptionalConsumer(_ => { }));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync());

        Assert.Contains(nameof(IDriverContract), ex.Message);
        Assert.Equal(PluginState.Faulted, engine.GetPluginState(ProviderId));
        Assert.DoesNotContain($"init:{ConsumerId}", _timeline);
    }

    // 构建声明并注册驱动契约的提供方
    private RecordingPlugin CreateProvider() =>
        new(ProviderId, _timeline, provides: [typeof(IDriverContract)], onInitialize: RegisterDriver);

    // 构建可选使用驱动契约并回报解析结果的消费方
    private RecordingPlugin CreateOptionalConsumer(Action<bool> onResolved) =>
        new(
            ConsumerId,
            _timeline,
            optional: [typeof(IDriverContract)],
            onInitialize: (context, _) =>
            {
                onResolved(context.Services.TryResolve<IDriverContract>(out var _));
                return Task.CompletedTask;
            });

    // 以当前插件名义注册驱动服务
    private static Task RegisterDriver(IPluginContext context, CancellationToken cancellationToken)
    {
        context.Services.Register<IDriverContract>(new DriverService());
        return Task.CompletedTask;
    }
}

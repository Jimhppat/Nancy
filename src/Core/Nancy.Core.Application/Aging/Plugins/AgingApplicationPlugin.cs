using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Application.Aging.Services;

namespace Nancy.Core.Application.Aging.Plugins;

// 桥接老化应用端口与微内核生命周期的插件
public sealed class AgingApplicationPlugin : IPlugin
{
    public const string DefaultPluginId = "nancy.aging.application";

    private readonly TimeProvider? _timeProvider;
    private readonly int _slotCapacity;
    private readonly int _maxPowerOffAttempts;
    private AgingOrchestrator? _orchestrator;

    // 构建老化应用插件并配置机台定长通道容量
    public AgingApplicationPlugin(
        IEnumerable<string>? dependencies = null,
        TimeProvider? timeProvider = null,
        int slotCapacity = AgingOrchestrator.DefaultSlotCapacity,
        int maxPowerOffAttempts = AgingOrchestrator.DefaultPowerOffAttempts)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotCapacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPowerOffAttempts);

        Descriptor = new PluginDescriptor(
            DefaultPluginId,
            "Nancy Aging Application",
            new Version(1, 0, 0),
            dependencies);
        _timeProvider = timeProvider;
        _slotCapacity = slotCapacity;
        _maxPowerOffAttempts = maxPowerOffAttempts;
    }

    public PluginDescriptor Descriptor { get; }

    // 解析输出端口并向内核注册三大输入端口
    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var powerPort = context.Services.ResolveRequired<IAgingSlotPowerPort>();
        context.Services.TryResolve<IAgingResultSinkPort>(out var resultSink);
        context.Services.TryResolve<IAgingCheckpointPort>(out var checkpointPort);

        var orchestrator = new AgingOrchestrator(
            context.EventBus,
            powerPort,
            resultSink,
            checkpointPort,
            _timeProvider,
            _slotCapacity,
            _maxPowerOffAttempts);
        orchestrator.SetAcceptingSessions(false);

        context.Services.Register<IAgingControlPort>(orchestrator);
        context.Services.Register<IAgingSampleIngressPort>(orchestrator);
        context.Services.Register<IAgingSnapshotQueryPort>(orchestrator);
        _orchestrator = orchestrator;
        return Task.CompletedTask;
    }

    // 启动老化应用插件并开放新工位会话上电
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _orchestrator?.SetAcceptingSessions(true);
        return Task.CompletedTask;
    }

    // 封闭新会话入口并中止运行中工位执行断电
    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_orchestrator is null)
        {
            return Task.CompletedTask;
        }

        _orchestrator.SetAcceptingSessions(false);
        return _orchestrator.AbortAllRunningAsync(cancellationToken).AsTask();
    }

    // 异步等待工位收尾并释放编排器并发资源
    public async ValueTask DisposeAsync()
    {
        var orchestrator = Interlocked.Exchange(ref _orchestrator, null);
        if (orchestrator is not null)
        {
            await orchestrator.DisposeAsync().ConfigureAwait(false);
        }
    }
}

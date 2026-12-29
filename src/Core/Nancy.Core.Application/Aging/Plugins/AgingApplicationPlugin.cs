using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Application.Aging.Services;

namespace Nancy.Core.Application.Aging.Plugins;

// 桥接老化应用端口与微内核生命周期的插件
public sealed class AgingApplicationPlugin : IPlugin
{
    public const string DefaultPluginId = "nancy.aging.application";

    private readonly TimeProvider? _timeProvider;
    private AgingOrchestrator? _orchestrator;

    // 构建老化应用插件并声明前置依赖与时钟
    public AgingApplicationPlugin(
        IEnumerable<string>? dependencies = null,
        TimeProvider? timeProvider = null)
    {
        Descriptor = new PluginDescriptor(
            DefaultPluginId,
            "Nancy Aging Application",
            new Version(1, 0, 0),
            dependencies);
        _timeProvider = timeProvider;
    }

    public PluginDescriptor Descriptor { get; }

    // 解析输出端口并向内核注册三大输入端口
    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var powerPort = context.Services.ResolveRequired<IAgingSlotPowerPort>();
        context.Services.TryResolve<IAgingResultSinkPort>(out var resultSink);

        var orchestrator = new AgingOrchestrator(
            context.EventBus,
            powerPort,
            resultSink,
            _timeProvider);

        context.Services.Register<IAgingControlPort>(orchestrator);
        context.Services.Register<IAgingSampleIngressPort>(orchestrator);
        context.Services.Register<IAgingSnapshotQueryPort>(orchestrator);
        _orchestrator = orchestrator;
        return Task.CompletedTask;
    }

    // 启动老化应用编排插件
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    // 停机时中止全部运行中工位并执行断电保护
    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        return _orchestrator is null
            ? Task.CompletedTask
            : _orchestrator.AbortAllRunningAsync(cancellationToken).AsTask();
    }

    // 释放编排器持有的工位并发同步资源
    public ValueTask DisposeAsync()
    {
        _orchestrator?.Dispose();
        _orchestrator = null;
        return ValueTask.CompletedTask;
    }
}

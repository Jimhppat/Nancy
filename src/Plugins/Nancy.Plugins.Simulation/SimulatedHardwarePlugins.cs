using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Application.Aging.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Hardware;

namespace Nancy.Plugins.Simulation;

// 基于虚拟板卡供电拓扑的开关与急停实现
internal sealed class SimulatedPowerPortAdapter(
    IReadOnlyList<SimulatedIoBoard> boards,
    SimulatedBoardTopology topology) : IAgingSlotPowerPort
{
    private readonly SimulatedIoBoard[] _boards = [.. boards];

    // 按供电拓扑解析目标板卡并闭合继电器
    public ValueTask PowerOnAsync(int slotId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var addr = ResolveRequired(slotId);
        _boards[addr.BoardIndex].CloseOutput(addr.ChannelIndex);
        return ValueTask.CompletedTask;
    }

    // 按供电拓扑解析目标板卡并断开继电器
    public ValueTask PowerOffAsync(int slotId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var addr = ResolveRequired(slotId);
        _boards[addr.BoardIndex].OpenOutput(addr.ChannelIndex);
        return ValueTask.CompletedTask;
    }

    // 触发拓扑绑定的总断路器板卡执行脱扣
    public ValueTask EmergencyTripAsync(int faultedSlotId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var breaker = topology.EmergencyBreakerAddress;
        _boards[breaker.BoardIndex].TripBreaker(breaker.ChannelIndex);
        return ValueTask.CompletedTask;
    }

    // 解析工位供电物理地址，未配置时立即抛出异常
    private SimulatedChannelAddress ResolveRequired(int slotId)
    {
        if (!topology.TryResolvePowerAddress(slotId, out var addr))
        {
            throw new InvalidOperationException($"Slot '{slotId}' has no power binding.");
        }

        return addr;
    }
}

// 注册虚拟板卡供电端口与模块列表的插件
public sealed class SimulatedPowerPlugin : IPlugin
{
    public const string DefaultPluginId = "nancy.simulation.power";

    private readonly SimulatedIoBoard[] _boards;
    private readonly SimulatedPowerPortAdapter _powerPort;

    // 绑定虚拟板卡组与板卡供电拓扑表
    public SimulatedPowerPlugin(
        IReadOnlyList<SimulatedIoBoard> boards,
        SimulatedBoardTopology topology,
        string pluginId = DefaultPluginId)
    {
        ArgumentNullException.ThrowIfNull(boards);
        ArgumentNullException.ThrowIfNull(topology);

        _boards = [.. boards];
        _powerPort = new SimulatedPowerPortAdapter(_boards, topology);
        Descriptor = new PluginDescriptor(pluginId, "Nancy Simulated Power Boards", new Version(1, 0, 0));
    }

    public PluginDescriptor Descriptor { get; }

    // 注册电源端口与已装载硬件模块只读清单
    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        context.Services.Register<IAgingSlotPowerPort>(_powerPort);
        context.Services.Register<IReadOnlyList<IHardwareModule>>(_boards);
        return Task.CompletedTask;
    }

    // 启动虚拟供电板卡插件
    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    // 停止虚拟供电板卡插件
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    // 释放虚拟供电板卡插件资源
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

// 驱动虚拟板卡采集管道对接核心的插件
public sealed class SimulatedAcquisitionPlugin : IPlugin
{
    public const string DefaultPluginId = "nancy.simulation.acquisition";

    private readonly IAcquisitionPipeline _pipeline;
    private IAgingSampleIngressPort? _ingressPort;

    // 绑定采集管道实例并声明对应用层的依赖
    public SimulatedAcquisitionPlugin(
        IAcquisitionPipeline pipeline,
        string pluginId = DefaultPluginId)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        _pipeline = pipeline;
        Descriptor = new PluginDescriptor(
            pluginId,
            "Nancy Simulated Acquisition Pipeline",
            new Version(1, 0, 0),
            [AgingApplicationPlugin.DefaultPluginId]);
    }

    public PluginDescriptor Descriptor { get; }

    // 解析采样入口并注册抽象采集管道契约
    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        _ingressPort = context.Services.ResolveRequired<IAgingSampleIngressPort>();
        if (_pipeline is SimulatedAcquisitionPipeline simPipeline)
        {
            simPipeline.SetCycleFaultHandler(ex => context.EventBus.PublishAsync(
                new SimulatedPipelineFaultEvent(_pipeline.PipelineId, ex, DateTimeOffset.UtcNow),
                CancellationToken.None));
        }

        context.Services.Register<IAcquisitionPipeline>(_pipeline);
        return Task.CompletedTask;
    }

    // 启动采集管道向采样入口投递批次数据
    public Task StartAsync(CancellationToken cancellationToken = default) =>
        _pipeline.StartAsync(_ingressPort!, cancellationToken);

    // 停止采集管道（停机时先于应用层断电）
    public Task StopAsync(CancellationToken cancellationToken = default) =>
        _pipeline.StopAsync(cancellationToken);

    // 销毁并释放采集管道资源
    public ValueTask DisposeAsync() => _pipeline.DisposeAsync();
}

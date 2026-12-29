using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Application.Aging.Ports;

namespace Nancy.Plugins.Simulation;

// 注册虚拟电源与总急停端口的被驱动仿真插件
public sealed class SimulatedPowerPlugin : IPlugin
{
    public const string DefaultPluginId = "nancy.aging.simulation.power";

    private readonly SimulatedCabinetState _cabinetState;

    // 初始化指定通道容量的虚拟老化柜电源插件
    public SimulatedPowerPlugin(
        int slotCapacity = 64,
        int maxItemsPerSlot = SimulatedCabinetState.DefaultMaxItemsPerSlot,
        double defaultNominalValue = 5.0)
    {
        _cabinetState = new SimulatedCabinetState(slotCapacity, maxItemsPerSlot, defaultNominalValue);
        Descriptor = new PluginDescriptor(
            DefaultPluginId,
            "Nancy Simulated Aging Power & Emergency Breaker",
            new Version(1, 0, 0));
    }

    public PluginDescriptor Descriptor { get; }

    // 注册电源控制端口、注入控制器与共享状态
    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        context.Services.Register<IAgingSlotPowerPort>(_cabinetState);
        context.Services.Register<ISimulatedCabinetController>(_cabinetState);
        context.Services.Register<SimulatedCabinetState>(_cabinetState);
        return Task.CompletedTask;
    }

    // 启动虚拟电源插件
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    // 停止虚拟电源插件
    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    // 释放虚拟电源插件资源
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

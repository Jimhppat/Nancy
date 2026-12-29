using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Hardware.Pipeline;
using Nancy.Core.Hardware.Registry;
using Nancy.Core.Hardware.Topology;

namespace Nancy.Core.Hardware.Plugins;

// 校验硬件拓扑并注册多模块电源路由插件
public sealed class HardwareInfrastructurePlugin : IPlugin
{
    public const string DefaultPluginId = "nancy.hardware.infrastructure";

    private readonly HardwareTopologyTable _topology;

    // 绑定硬件拓扑表并声明对模块插件的依赖
    public HardwareInfrastructurePlugin(
        HardwareTopologyTable topology,
        IEnumerable<string>? modulePluginIds = null)
    {
        ArgumentNullException.ThrowIfNull(topology);
        _topology = topology;

        List<string> dependencies = [HardwareRegistryPlugin.DefaultPluginId];
        if (modulePluginIds is not null)
        {
            dependencies.AddRange(modulePluginIds);
        }

        Descriptor = new PluginDescriptor(
            DefaultPluginId,
            "Nancy Hardware Topology & Power Router",
            new Version(1, 0, 0),
            dependencies);
    }

    public PluginDescriptor Descriptor { get; }

    // 校验拓扑接线并注册聚合后的IAgingSlotPowerPort
    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var registry = context.Services.ResolveRequired<IHardwareModuleRegistry>();
        var powerRouter = new HardwarePowerRouter(registry, _topology);

        context.Services.Register(_topology);
        context.Services.Register<IAgingSlotPowerPort>(powerRouter);
        return Task.CompletedTask;
    }

    // 启动硬件拓扑与电源路由插件
    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    // 停止硬件拓扑与电源路由插件
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    // 释放硬件拓扑与电源路由插件资源
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

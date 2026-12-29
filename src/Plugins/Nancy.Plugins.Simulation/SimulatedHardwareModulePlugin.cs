using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Hardware.Modules;
using Nancy.Core.Hardware.Plugins;
using Nancy.Core.Hardware.Registry;

namespace Nancy.Plugins.Simulation;

// 将虚拟硬件功能模块装载入注册表的插件
public sealed class SimulatedHardwareModulePlugin : IPlugin
{
    public const string DefaultPluginId = "nancy.hardware.modules.simulated";

    private readonly IHardwareModule[] _modules;

    // 绑定插件标识与待装载的虚拟硬件模块集
    public SimulatedHardwareModulePlugin(
        IEnumerable<IHardwareModule> modules,
        string pluginId = DefaultPluginId,
        string pluginName = "Nancy Simulated Hardware Modules")
    {
        ArgumentNullException.ThrowIfNull(modules);
        _modules = [.. modules];
        if (_modules.Length == 0)
        {
            throw new ArgumentException("At least one IHardwareModule must be provided.", nameof(modules));
        }

        Descriptor = new PluginDescriptor(
            pluginId,
            pluginName,
            new Version(1, 0, 0),
            [HardwareRegistryPlugin.DefaultPluginId]);
    }

    public PluginDescriptor Descriptor { get; }

    // 初始化阶段将虚拟硬件模块登记至注册表
    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var registry = context.Services.ResolveRequired<IHardwareModuleRegistry>();
        foreach (var module in _modules)
        {
            registry.RegisterModule(module);
        }

        return Task.CompletedTask;
    }

    // 启动虚拟硬件模块插件
    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    // 停止虚拟硬件模块插件
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    // 释放虚拟硬件模块插件资源
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

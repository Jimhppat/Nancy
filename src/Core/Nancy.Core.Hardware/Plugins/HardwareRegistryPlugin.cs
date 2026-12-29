using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Hardware.Registry;

namespace Nancy.Core.Hardware.Plugins;

// 向微内核提供全局硬件模块注册表的基础插件
public sealed class HardwareRegistryPlugin : IPlugin
{
    public const string DefaultPluginId = "nancy.hardware.registry";

    // 初始化零前置依赖的硬件模块注册表插件
    public HardwareRegistryPlugin()
    {
        Descriptor = new PluginDescriptor(
            DefaultPluginId,
            "Nancy Hardware Module Registry",
            new Version(1, 0, 0));
    }

    public PluginDescriptor Descriptor { get; }

    // 创建并向内核服务容器注册IHardwareModuleRegistry
    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        context.Services.Register<IHardwareModuleRegistry>(new HardwareModuleRegistry());
        return Task.CompletedTask;
    }

    // 启动硬件模块注册表插件
    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    // 停止硬件模块注册表插件
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    // 释放硬件模块注册表插件资源
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

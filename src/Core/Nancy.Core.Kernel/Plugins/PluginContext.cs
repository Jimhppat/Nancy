using Nancy.Core.Abstractions.Events;
using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Abstractions.Services;

namespace Nancy.Core.Kernel.Plugins;

// 微内核插件受控运行上下文实现
public sealed class PluginContext : IPluginContext
{
    // 构建插件运行上下文并校验核心组件
    public PluginContext(IServiceRegistry services, IKernelEventBus eventBus)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(eventBus);

        Services = services;
        EventBus = eventBus;
    }

    public IServiceRegistry Services { get; }

    public IKernelEventBus EventBus { get; }
}

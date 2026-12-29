using Nancy.Core.Abstractions.Events;
using Nancy.Core.Abstractions.Services;

namespace Nancy.Core.Abstractions.Plugins;

// 微内核提供给插件的受控运行上下文
public interface IPluginContext
{
    // 服务契约注册与获取入口
    IServiceRegistry Services { get; }

    // 模块间异步事件收发入口
    IKernelEventBus EventBus { get; }
}
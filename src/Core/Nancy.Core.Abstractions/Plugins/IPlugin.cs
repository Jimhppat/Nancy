namespace Nancy.Core.Abstractions.Plugins;

// 微内核软件插件模块生命周期契约
public interface IPlugin : IAsyncDisposable
{
    // 插件元数据与前置依赖声明
    PluginDescriptor Descriptor { get; }

    // 初始化阶段，仅注册服务与订阅事件
    Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default);

    // 启动阶段，开启模块后台任务或工作流
    Task StartAsync(CancellationToken cancellationToken = default);

    // 停止阶段，按依赖逆序安全停机
    Task StopAsync(CancellationToken cancellationToken = default);
}
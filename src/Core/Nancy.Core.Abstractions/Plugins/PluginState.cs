namespace Nancy.Core.Abstractions.Plugins;

// 软件插件模块生命周期状态
public enum PluginState
{
    // 已注册，待初始化
    Registered,

    // 初始化中
    Initializing,

    // 已初始化，待启动
    Initialized,

    // 启动中
    Starting,

    // 运行中
    Running,

    // 停止中
    Stopping,

    // 已停止
    Stopped,

    // 故障隔离
    Faulted,

    // 已销毁释放
    Disposed
}
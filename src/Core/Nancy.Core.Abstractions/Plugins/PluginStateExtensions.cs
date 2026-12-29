namespace Nancy.Core.Abstractions.Plugins;

// 插件状态流转规则与辅助判断
public static class PluginStateExtensions
{
    // 校验当前状态能否合法跳转至目标状态
    public static bool CanTransitionTo(this PluginState current, PluginState next) =>
        (current, next) switch
        {
            (PluginState.Registered, PluginState.Initializing) => true,
            (PluginState.Registered, PluginState.Disposed) => true,

            (PluginState.Initializing, PluginState.Initialized) => true,
            (PluginState.Initializing, PluginState.Faulted) => true,

            (PluginState.Initialized, PluginState.Starting) => true,
            // 前置模块失败时可直接销毁
            (PluginState.Initialized, PluginState.Disposed) => true,

            (PluginState.Starting, PluginState.Running) => true,
            (PluginState.Starting, PluginState.Faulted) => true,

            (PluginState.Running, PluginState.Stopping) => true,
            (PluginState.Running, PluginState.Faulted) => true,

            (PluginState.Stopping, PluginState.Stopped) => true,
            (PluginState.Stopping, PluginState.Faulted) => true,

            (PluginState.Stopped, PluginState.Starting) => true,
            (PluginState.Stopped, PluginState.Disposed) => true,

            // 故障态仅允许销毁，禁止直接重启
            (PluginState.Faulted, PluginState.Disposed) => true,
            _ => false
        };

    // 判断是否处于执行中的过渡状态
    public static bool IsTransient(this PluginState state) =>
        state is PluginState.Initializing
            or PluginState.Starting
            or PluginState.Stopping;
}
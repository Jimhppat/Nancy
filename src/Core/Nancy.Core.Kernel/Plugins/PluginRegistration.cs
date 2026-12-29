using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Plugins;

// 单个已注册插件实例与线程安全状态容器
internal sealed class PluginRegistration
{
    private readonly Lock _stateSync = new();
    private PluginState _state = PluginState.Registered;

    // 绑定插件实例并校验元数据非空
    public PluginRegistration(IPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(plugin.Descriptor);
        Plugin = plugin;
    }

    public IPlugin Plugin { get; }

    public PluginDescriptor Descriptor => Plugin.Descriptor;

    public PluginState State
    {
        get
        {
            lock (_stateSync)
            {
                return _state;
            }
        }
    }

    // 校验状态机流转规则并更新当前状态
    public void TransitionTo(PluginState nextState)
    {
        lock (_stateSync)
        {
            if (!_state.CanTransitionTo(nextState))
            {
                throw new InvalidOperationException(
                    $"Plugin '{Descriptor.Id}' cannot transition from '{_state}' to '{nextState}'.");
            }

            _state = nextState;
        }
    }
}

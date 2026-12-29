using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Plugins;

// 单个插件工厂、当前实例与线程安全状态容器
internal sealed class PluginRegistration
{
    private readonly Lock _stateSync = new();
    private readonly Func<IPlugin> _factory;
    private IPlugin _plugin;
    private PluginState _state = PluginState.Registered;

    // 绑定插件创建工厂并校验初始实例元数据
    public PluginRegistration(Func<IPlugin> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
        _plugin = CreateValidatedInstance(factory, expectedId: null);
    }

    public IPlugin Plugin
    {
        get
        {
            lock (_stateSync)
            {
                return _plugin;
            }
        }
    }

    public PluginDescriptor Descriptor
    {
        get
        {
            lock (_stateSync)
            {
                return _plugin.Descriptor;
            }
        }
    }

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

    // 校验状态流转规则并更新状态，返回旧状态
    public PluginState TransitionTo(PluginState nextState)
    {
        lock (_stateSync)
        {
            if (!_state.CanTransitionTo(nextState))
            {
                throw new InvalidOperationException(
                    $"Plugin '{_plugin.Descriptor.Id}' cannot transition from '{_state}' to '{nextState}'.");
            }

            var previous = _state;
            _state = nextState;
            return previous;
        }
    }

    // 原子尝试切换至目标状态并返回是否成功跃迁
    public bool TryTransitionTo(PluginState nextState, out PluginState previousState)
    {
        lock (_stateSync)
        {
            previousState = _state;
            if (!_state.CanTransitionTo(nextState))
            {
                return false;
            }

            _state = nextState;
            return true;
        }
    }

    // 判断给定实例是否仍为当前在役实例
    public bool IsCurrentInstance(IPlugin instance)
    {
        lock (_stateSync)
        {
            return ReferenceEquals(_plugin, instance);
        }
    }

    // 仅当该实例在役且未故障销毁时原子执行操作
    public bool TryRunWhileActive(IPlugin instance, Action action)
    {
        lock (_stateSync)
        {
            if (!ReferenceEquals(_plugin, instance) || _state is PluginState.Faulted or PluginState.Disposed)
            {
                return false;
            }

            action();
            return true;
        }
    }

    // 已销毁旧实例后用工厂重建新实例并重置状态
    public void RebuildFromFactory()
    {
        lock (_stateSync)
        {
            if (_state != PluginState.Disposed)
            {
                throw new InvalidOperationException(
                    $"Plugin '{_plugin.Descriptor.Id}' must be Disposed before rebuilding.");
            }

            var expectedId = _plugin.Descriptor.Id;
            _plugin = CreateValidatedInstance(_factory, expectedId);
            _state = PluginState.Registered;
        }
    }

    // 调用工厂创建插件实例并校验标识一致性
    private static IPlugin CreateValidatedInstance(Func<IPlugin> factory, string? expectedId)
    {
        var instance = factory()
            ?? throw new InvalidOperationException("Plugin factory returned null.");

        if (instance.Descriptor is null)
        {
            throw new InvalidOperationException("Plugin Descriptor cannot be null.");
        }

        if (expectedId is not null &&
            !string.Equals(instance.Descriptor.Id, expectedId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Rebuilt plugin id '{instance.Descriptor.Id}' does not match '{expectedId}'.");
        }

        return instance;
    }
}

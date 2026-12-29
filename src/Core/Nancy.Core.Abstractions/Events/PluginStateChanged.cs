using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Abstractions.Events;

// 插件生命周期状态变更内核事件
public readonly record struct PluginStateChanged(
    string PluginId,
    PluginState PreviousState,
    PluginState CurrentState,
    DateTimeOffset OccurredAt) : IKernelEvent;

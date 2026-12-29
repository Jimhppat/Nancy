namespace Nancy.Core.Abstractions.Events;

// 插件生命周期执行异常故障内核事件
public readonly record struct PluginFaulted(
    string PluginId,
    Exception Exception,
    DateTimeOffset OccurredAt) : IKernelEvent;

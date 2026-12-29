using Nancy.Core.Abstractions.Events;

namespace Nancy.Core.Hardware.Events;

// 单硬件模块轮询采集异常隔离告警内核事件
public readonly record struct HardwareModulePollFaultEvent(
    string ModuleId,
    Exception Exception,
    DateTimeOffset OccurredAt) : IKernelEvent;

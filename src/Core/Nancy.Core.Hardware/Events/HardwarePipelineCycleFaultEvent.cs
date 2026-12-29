using Nancy.Core.Abstractions.Events;

namespace Nancy.Core.Hardware.Events;

// 硬件采集管道后台周期调度异常上报内核事件
public readonly record struct HardwarePipelineCycleFaultEvent(
    Exception Exception,
    DateTimeOffset OccurredAt) : IKernelEvent;

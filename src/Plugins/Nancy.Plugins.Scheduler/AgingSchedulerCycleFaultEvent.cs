using Nancy.Core.Abstractions.Events;

namespace Nancy.Plugins.Scheduler;

// 后台巡检或检查点单轮执行异常上报内核事件
public readonly record struct AgingSchedulerCycleFaultEvent(
    string WorkerName,
    Exception Exception,
    DateTimeOffset OccurredAt) : IKernelEvent;

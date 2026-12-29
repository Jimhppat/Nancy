using Nancy.Core.Abstractions.Events;

namespace Nancy.Plugins.Simulation;

// 虚拟采集后台轮询单拍异常上报内核事件
public readonly record struct SimulatedDaqCycleFaultEvent(
    Exception Exception,
    DateTimeOffset OccurredAt) : IKernelEvent;

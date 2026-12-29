using Nancy.Core.Abstractions.Events;

namespace Nancy.Plugins.Simulation;

// 虚拟板卡后台采集管道单拍异常上报内核事件
public readonly record struct SimulatedPipelineFaultEvent(
    string PipelineId,
    Exception Exception,
    DateTimeOffset OccurredAt) : IKernelEvent;

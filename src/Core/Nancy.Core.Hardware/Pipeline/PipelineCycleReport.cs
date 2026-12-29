using Nancy.Core.Application.Aging.Models;

namespace Nancy.Core.Hardware.Pipeline;

// 采集管道单轮拉取、推流与分发统计摘要
public readonly record struct PipelineCycleReport(
    int PolledRawCount,
    int PushedDrainedCount,
    int RoutedSampleCount,
    int SilentSkippedCount,
    int UnmappedSkippedCount,
    int DroppedPushCount,
    int OfflineOrFaultedModuleCount,
    BatchIngestReport IngestReport);

namespace Nancy.Core.Application.Aging.Models;

// 工位掉电恢复与断点续跑进度检查点值对象
public readonly record struct AgingSlotCheckpoint(
    int SlotId,
    string ProductId,
    TimeSpan AccumulatedDuration,
    DateTimeOffset OriginalStartedAtUtc,
    DateTimeOffset CheckpointedAtUtc);

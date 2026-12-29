namespace Nancy.Core.Application.Aging.Hardware;

// 硬件采集信号映射至老化核心的逻辑终点坐标
public readonly record struct LogicalChannelTarget(
    int SlotId,
    int ItemIndex);

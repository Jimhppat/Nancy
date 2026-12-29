namespace Nancy.Core.Application.Aging.Models;

// 面向高频采集的零分配单调时钟采样点
public readonly record struct AgingSamplePoint(
    int SlotId,
    int ItemIndex,
    double Value,
    long MonotonicTimestamp);

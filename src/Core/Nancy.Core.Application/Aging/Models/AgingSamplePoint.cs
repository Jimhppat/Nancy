namespace Nancy.Core.Application.Aging.Models;

// 面向高频采集的零分配采样点值对象
public readonly record struct AgingSamplePoint(
    int SlotId,
    int ItemIndex,
    double Value,
    DateTimeOffset SampledAt);

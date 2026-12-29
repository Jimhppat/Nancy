namespace Nancy.Core.Application.Aging.Models;

// 批量采样零分配处理统计摘要
public readonly record struct BatchIngestReport(
    int AcceptedCount,
    int IgnoredOrRejectedCount,
    int ProtectionTripCount);

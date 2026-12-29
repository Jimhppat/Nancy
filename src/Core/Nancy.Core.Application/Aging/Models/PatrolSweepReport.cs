namespace Nancy.Core.Application.Aging.Models;

// 全机台周期看门狗与到期结算巡检统计摘要
public readonly record struct PatrolSweepReport(
    int PassedCount,
    int FailedCount,
    int DeviceFaultCount)
{
    public int TotalTransitionCount => PassedCount + FailedCount + DeviceFaultCount;
}

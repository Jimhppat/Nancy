using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Services;

// 工位状态快照、检查点与单调耗时计算构建器
internal static class AgingSlotSnapshotBuilder
{
    // 计算当前轮次单调耗时并对齐至采样水位线
    public static TimeSpan ClampRunElapsed(
        AgingSession session,
        long runStartTimestamp,
        long nowTimestamp,
        TimeProvider timeProvider)
    {
        var elapsed = nowTimestamp > runStartTimestamp
            ? timeProvider.GetElapsedTime(runStartTimestamp, nowTimestamp)
            : TimeSpan.Zero;

        return session.LastSampledElapsed.HasValue && elapsed < session.LastSampledElapsed.Value
            ? session.LastSampledElapsed.Value
            : elapsed;
    }

    // 根据终态会话构建零分配结算结果值对象
    public static AgingSessionResult BuildResult(
        int slotId,
        AgingSession session,
        DateTimeOffset originalStartedAtUtc,
        DateTimeOffset completedAtUtc) =>
        new(
            slotId,
            session.ProductId,
            session.State,
            session.CompletedTotalElapsed ?? session.PriorAccumulatedDuration,
            session.Specification.TargetDuration,
            originalStartedAtUtc,
            completedAtUtc,
            session.Failure);

    // 为运行中且未锁死工位生成断点续跑检查点
    public static bool TryBuildCheckpoint(
        int slotId,
        AgingSession? session,
        bool isFaultLocked,
        long runStartTimestamp,
        DateTimeOffset originalStartedAtUtc,
        long nowTimestamp,
        DateTimeOffset nowUtc,
        TimeProvider timeProvider,
        out AgingSlotCheckpoint checkpoint)
    {
        if (isFaultLocked || session is not { State: AgingState.Running })
        {
            checkpoint = default;
            return false;
        }

        var runElapsed = ClampRunElapsed(session, runStartTimestamp, nowTimestamp, timeProvider);
        checkpoint = new AgingSlotCheckpoint(
            slotId,
            session.ProductId,
            session.GetTotalElapsed(runElapsed),
            originalStartedAtUtc,
            nowUtc);
        return true;
    }

    // 根据工位会话与锁死标记构建零分配实时快照
    public static bool TryBuildSnapshot(
        int slotId,
        AgingSession? session,
        bool isFaultLocked,
        long runStartTimestamp,
        DateTimeOffset originalStartedAtUtc,
        DateTimeOffset? completedAtUtc,
        long nowTimestamp,
        TimeProvider timeProvider,
        out AgingSlotSnapshot snapshot)
    {
        if (session is null && !isFaultLocked)
        {
            snapshot = default;
            return false;
        }

        if (session is null)
        {
            snapshot = new AgingSlotSnapshot(
                slotId,
                string.Empty,
                AgingState.DeviceFault,
                IsFaultLocked: true,
                TimeSpan.Zero,
                TimeSpan.Zero,
                0,
                false,
                false,
                null,
                null,
                null);
            return true;
        }

        var totalElapsed = session.CompletedTotalElapsed
            ?? session.GetTotalElapsed(ClampRunElapsed(session, runStartTimestamp, nowTimestamp, timeProvider));

        snapshot = new AgingSlotSnapshot(
            slotId,
            session.ProductId,
            session.State,
            isFaultLocked,
            totalElapsed,
            session.Specification.TargetDuration,
            session.Specification.Rules.Count,
            session.AreAllItemsVerified,
            session.HasActiveFailure,
            originalStartedAtUtc,
            completedAtUtc,
            session.Failure);
        return true;
    }
}

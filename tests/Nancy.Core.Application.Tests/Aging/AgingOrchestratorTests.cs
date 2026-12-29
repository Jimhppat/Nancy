using Nancy.Core.Application.Aging.Events;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Services;
using Nancy.Core.Application.Tests.Fakes;
using Nancy.Core.Domain.Aging;
using Nancy.Core.Kernel.Events;

namespace Nancy.Core.Application.Tests.Aging;

// 编排器单调时钟抗跳变与脏数据隔离测试
public sealed class AgingOrchestratorTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 29, 8, 0, 0, TimeSpan.Zero);

    // 验证系统时间跳变不影响单调计时与合格结算
    [Fact]
    public async Task WallClockJumps_ShouldNotAffectMonotonicDebounceOrAgingCompletion()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var powerPort = new FakeSlotPowerPort();
        var resultSink = new FakeResultSinkPort();
        var clock = new ManualTimeProvider(BaseTime);

        await using var orchestrator = new AgingOrchestrator(
            eventBus,
            powerPort,
            resultSink,
            timeProvider: clock,
            slotCapacity: 8);

        var spec = CreateTwoItemSpecification();
        await orchestrator.StartSessionAsync(5, "DUT-105", spec);
        await orchestrator.StartSessionAsync(2, "DUT-102", spec);

        Assert.True(orchestrator.TryResolveItemIndex(2, "Voltage", out var vIdx));
        Assert.True(orchestrator.TryResolveItemIndex(2, "Current", out var cIdx));

        // 模拟系统时间大幅回拨后采样仍正常推进
        clock.JumpWallClock(TimeSpan.FromHours(-5));
        var t1 = clock.Advance(TimeSpan.FromSeconds(10));
        AgingSamplePoint[] batch =
        [
            new(2, vIdx, 5.0, t1),
            new(2, cIdx, 1.2, t1),
            new(5, vIdx, 5.0, t1),
            new(5, cIdx, 1.1, t1)
        ];

        var report = await orchestrator.IngestBatchAsync(batch);
        Assert.Equal(4, report.AcceptedCount);

        // 防抖期日历时间跳变3天不得引发单调时钟误判
        var t2 = clock.Advance(TimeSpan.FromSeconds(2));
        await orchestrator.IngestSampleAsync(new AgingSamplePoint(2, vIdx, 4.2, t2));
        clock.JumpWallClock(TimeSpan.FromDays(3));

        var t3 = clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(
            SampleIngestStatus.Accepted,
            await orchestrator.IngestSampleAsync(new AgingSamplePoint(2, vIdx, 5.0, t3)));

        // 单调耗时未满目标时长时绝不提前判合格
        var earlyPatrol = await orchestrator.PatrolAllSlotsAsync();
        Assert.Equal(0, earlyPatrol.TotalTransitionCount);

        // 单调时钟推进满60秒后正常合格断电
        clock.Advance(TimeSpan.FromSeconds(46));
        var duePatrol = await orchestrator.PatrolAllSlotsAsync();
        Assert.Equal(2, duePatrol.PassedCount);
        Assert.False(powerPort.IsPowered(2));
        Assert.False(powerPort.IsPowered(5));
        Assert.Equal(TimeSpan.FromSeconds(60), resultSink.Results[0].ActualDuration);
    }

    // 验证脏点隔离与旁路异常不拉闸主回路
    [Fact]
    public async Task DirtyBatchAndObserverException_ShouldNeverDisruptOtherSlotsOrPullHealthyPower()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var powerPort = new FakeSlotPowerPort();
        var resultSink = new FakeResultSinkPort();
        var clock = new ManualTimeProvider(BaseTime);

        await using var orchestrator = new AgingOrchestrator(
            eventBus,
            powerPort,
            resultSink,
            timeProvider: clock,
            slotCapacity: 4);

        var spec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [new TestItemRule("Current", 0.5, 2.0, TimeSpan.FromSeconds(5), hardMinValue: 0.0, hardMaxValue: 8.0)]);

        await orchestrator.StartSessionAsync(0, "DUT-TRIP", spec);
        await orchestrator.StartSessionAsync(1, "DUT-HEALTHY", spec);

        var t1 = clock.Advance(TimeSpan.FromSeconds(5));
        AgingSamplePoint[] mixedBatch =
        [
            new(99, 0, 1.0, t1),
            new(1, 9, 1.0, t1),
            new(2, 0, 1.0, t1),
            new(0, 0, 12.0, t1),
            new(0, 0, 1.0, t1),
            new(1, 0, 1.2, t1)
        ];

        var batchReport = await orchestrator.IngestBatchAsync(mixedBatch);
        Assert.Equal(2, batchReport.AcceptedCount);
        Assert.Equal(4, batchReport.IgnoredOrRejectedCount);
        Assert.Equal(1, batchReport.ProtectionTripCount);
        Assert.False(powerPort.IsPowered(0));
        Assert.True(powerPort.IsPowered(1));

        // 旁路订阅异常不得把已正常上电的工位拉闸
        using var buggyObserver = eventBus.Subscribe<AgingSessionStateChangedEvent>((_, _) =>
            throw new InvalidOperationException("UI log viewer crashed."));

        await Assert.ThrowsAsync<AggregateException>(() =>
            orchestrator.StartSessionAsync(2, "DUT-ISOLATED", spec).AsTask());

        Assert.True(powerPort.IsPowered(2));
        Assert.True(orchestrator.TryGetSlotSnapshot(2, out var slot2));
        Assert.Equal(AgingState.Running, slot2.State);
    }

    // 验证定长通道越界拦截、中止与快照升序拷贝
    [Fact]
    public async Task FixedSlotCapacityAndAbort_ShouldRejectOutOfRangeAndCopyOrderedSnapshots()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var powerPort = new FakeSlotPowerPort();
        var resultSink = new FakeResultSinkPort();
        var clock = new ManualTimeProvider(BaseTime);

        await using var orchestrator = new AgingOrchestrator(
            eventBus,
            powerPort,
            resultSink,
            timeProvider: clock,
            slotCapacity: 4);

        var spec = CreateTwoItemSpecification();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            orchestrator.StartSessionAsync(4, "DUT-OOB", spec).AsTask());

        await orchestrator.StartSessionAsync(3, "DUT-003", spec);
        await orchestrator.StartSessionAsync(1, "DUT-001", spec);

        var snapshots = new AgingSlotSnapshot[4];
        Assert.Equal(2, orchestrator.CopySlotSnapshots(snapshots));
        Assert.Equal(1, snapshots[0].SlotId);
        Assert.Equal(3, snapshots[1].SlotId);

        clock.Advance(TimeSpan.FromSeconds(15));
        await orchestrator.AbortSessionAsync(1);
        Assert.False(powerPort.IsPowered(1));
        Assert.Equal(AgingState.Aborted, resultSink.Results[0].FinalState);
    }

    // 构建包含电压与电流两项防抖规则的测试规格
    private static AgingSpecification CreateTwoItemSpecification() =>
        new(
            TimeSpan.FromSeconds(60),
            [
                new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5)),
                new TestItemRule("Current", 0.5, 2.0, TimeSpan.FromSeconds(5))
            ]);
}

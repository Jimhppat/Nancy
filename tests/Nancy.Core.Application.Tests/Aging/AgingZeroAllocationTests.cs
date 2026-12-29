using Nancy.Core.Application.Aging.Events;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Services;
using Nancy.Core.Application.Tests.Fakes;
using Nancy.Core.Domain.Aging;
using Nancy.Core.Kernel.Events;

namespace Nancy.Core.Application.Tests.Aging;

// 老化热路径与温路径零堆内存分配验证测试
public sealed class AgingZeroAllocationTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);

    // 验证采样、脏点拒绝、巡检与快照全程零分配
    [Fact]
    public async Task HotAndWarmPaths_IncludingRejectedDirtySamples_ShouldAllocateZeroBytes()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var powerPort = new FakeSlotPowerPort();
        var clock = new ManualTimeProvider(BaseTime);
        await using var orchestrator = new AgingOrchestrator(
            eventBus,
            powerPort,
            timeProvider: clock,
            slotCapacity: 8);

        var spec = new AgingSpecification(
            TimeSpan.FromHours(24),
            [
                new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5), 3.0, 7.0),
                new TestItemRule("Current", 0.5, 2.0, TimeSpan.FromSeconds(5), 0.0, 8.0)
            ],
            maxSampleSilenceDuration: TimeSpan.FromSeconds(10));

        await orchestrator.StartSessionAsync(0, "DUT-000", spec);
        await orchestrator.StartSessionAsync(1, "DUT-001", spec);

        var batchBuffer = new AgingSamplePoint[6];
        var slotSnapshots = new AgingSlotSnapshot[4];
        var itemStatuses = new AgingItemStatus[2];
        var checkpoints = new AgingSlotCheckpoint[4];

        // 预热一次消除首次JIT编译带来的元数据分配
        var warmupTick = clock.Advance(TimeSpan.FromMilliseconds(50));
        await orchestrator.IngestSampleAsync(new AgingSamplePoint(0, 0, 5.0, warmupTick));
        await orchestrator.IngestSampleAsync(new AgingSamplePoint(99, 0, 5.0, warmupTick));
        FillBatchWithValidAndDirtyPoints(batchBuffer, warmupTick);
        await orchestrator.IngestBatchAsync(batchBuffer);
        await orchestrator.PatrolAllSlotsAsync();
        orchestrator.TryGetSlotSnapshot(0, out _);
        orchestrator.CopySlotSnapshots(slotSnapshots);
        orchestrator.CopyItemStatuses(0, itemStatuses);
        orchestrator.CopyCheckpoints(checkpoints);

        var beforeBytes = GC.GetAllocatedBytesForCurrentThread();

        for (var iteration = 0; iteration < 500; iteration++)
        {
            var tick = clock.Advance(TimeSpan.FromMilliseconds(50));
            await orchestrator.IngestSampleAsync(new AgingSamplePoint(0, 0, 5.0, tick));
            await orchestrator.IngestSampleAsync(new AgingSamplePoint(99, 0, 5.0, tick));
            FillBatchWithValidAndDirtyPoints(batchBuffer, tick);
            await orchestrator.IngestBatchAsync(batchBuffer);
            await orchestrator.PatrolAllSlotsAsync();
            orchestrator.TryGetSlotSnapshot(0, out _);
            orchestrator.CopySlotSnapshots(slotSnapshots);
            orchestrator.CopyItemStatuses(0, itemStatuses);
            orchestrator.CopyCheckpoints(checkpoints);
        }

        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        Assert.Equal(0, allocatedBytes);
    }

    // 验证值类型内核事件在同步订阅下发布零GC分配
    [Fact]
    public async Task StructKernelEvent_WithSynchronousSubscriber_ShouldAllocateZeroBytes()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var receivedCount = 0;

        using var subscription = eventBus.Subscribe<AgingSessionStateChangedEvent>((_, _) =>
        {
            receivedCount++;
            return ValueTask.CompletedTask;
        });

        var sampleEvent = new AgingSessionStateChangedEvent(
            0,
            "DUT-000",
            AgingState.Pending,
            AgingState.Running,
            BaseTime);

        await eventBus.PublishAsync(sampleEvent);

        var beforeBytes = GC.GetAllocatedBytesForCurrentThread();

        for (var iteration = 0; iteration < 500; iteration++)
        {
            await eventBus.PublishAsync(sampleEvent);
        }

        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        Assert.Equal(0, allocatedBytes);
        Assert.Equal(501, receivedCount);
    }

    // 原地填充含有效点与越界脏通道的复用缓冲区
    private static void FillBatchWithValidAndDirtyPoints(
        AgingSamplePoint[] batchBuffer,
        long monotonicTick)
    {
        batchBuffer[0] = new AgingSamplePoint(0, 1, 1.2, monotonicTick);
        batchBuffer[1] = new AgingSamplePoint(1, 0, 5.01, monotonicTick);
        batchBuffer[2] = new AgingSamplePoint(1, 1, 1.18, monotonicTick);
        batchBuffer[3] = new AgingSamplePoint(0, 0, 4.99, monotonicTick);
        batchBuffer[4] = new AgingSamplePoint(999, 0, 5.0, monotonicTick);
        batchBuffer[5] = new AgingSamplePoint(0, 99, 5.0, monotonicTick);
    }
}

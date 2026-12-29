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

    // 验证高频采样、到期扫描与快照拷贝全程零分配
    [Fact]
    public async Task HotAndWarmPaths_AfterWarmup_ShouldAllocateZeroBytes()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var powerPort = new FakeSlotPowerPort();
        var clock = new ManualTimeProvider(BaseTime);
        using var orchestrator = new AgingOrchestrator(eventBus, powerPort, timeProvider: clock);

        var spec = new AgingSpecification(
            TimeSpan.FromHours(24),
            [
                new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5)),
                new TestItemRule("Current", 0.5, 2.0, TimeSpan.FromSeconds(5))
            ]);

        await orchestrator.StartSessionAsync(0, "DUT-000", spec);
        await orchestrator.StartSessionAsync(1, "DUT-001", spec);

        var batchBuffer = new AgingSamplePoint[4];
        var slotSnapshots = new AgingSlotSnapshot[2];
        var itemStatuses = new AgingItemStatus[2];

        // 预热一次消除首次JIT编译带来的元数据分配
        var warmupTime = clock.Advance(TimeSpan.FromMilliseconds(50));
        await orchestrator.IngestSampleAsync(new AgingSamplePoint(0, 0, 5.0, warmupTime));
        FillBatch(batchBuffer, warmupTime);
        await orchestrator.IngestBatchAsync(batchBuffer);
        await orchestrator.SettleDueSessionsAsync();
        orchestrator.TryGetSlotSnapshot(0, out _);
        orchestrator.CopySlotSnapshots(slotSnapshots);
        orchestrator.CopyItemStatuses(0, itemStatuses);

        var beforeBytes = GC.GetAllocatedBytesForCurrentThread();

        for (var iteration = 0; iteration < 500; iteration++)
        {
            var now = clock.Advance(TimeSpan.FromMilliseconds(50));
            await orchestrator.IngestSampleAsync(new AgingSamplePoint(0, 0, 5.0, now));
            FillBatch(batchBuffer, now);
            await orchestrator.IngestBatchAsync(batchBuffer);
            await orchestrator.SettleDueSessionsAsync();
            orchestrator.TryGetSlotSnapshot(0, out _);
            orchestrator.CopySlotSnapshots(slotSnapshots);
            orchestrator.CopyItemStatuses(0, itemStatuses);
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

    // 原地填充复用批量采样缓冲区
    private static void FillBatch(AgingSamplePoint[] batchBuffer, DateTimeOffset sampledAt)
    {
        batchBuffer[0] = new AgingSamplePoint(0, 1, 1.2, sampledAt);
        batchBuffer[1] = new AgingSamplePoint(1, 0, 5.01, sampledAt);
        batchBuffer[2] = new AgingSamplePoint(1, 1, 1.18, sampledAt);
        batchBuffer[3] = new AgingSamplePoint(0, 0, 4.99, sampledAt);
    }
}

using Nancy.Core.Application.Aging.Events;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Services;
using Nancy.Core.Application.Tests.Fakes;
using Nancy.Core.Domain.Aging;
using Nancy.Core.Kernel.Events;

namespace Nancy.Core.Application.Tests.Aging;

// 工控断电重试、锁死急停、看门狗与续跑测试
public sealed class AgingIndustrialSafetyTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);

    // 验证分闸重试恢复与触点粘连锁死触发总急停
    [Fact]
    public async Task PowerOffRetryAndContactorWeld_ShouldRetryLockSlotAndTripEmergencyStop()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var powerPort = new FakeSlotPowerPort();
        var resultSink = new FakeResultSinkPort();
        var clock = new ManualTimeProvider(BaseTime);
        var hwFaults = new List<AgingSlotHardwareFaultEvent>();

        using var sub = eventBus.Subscribe<AgingSlotHardwareFaultEvent>((evt, _) =>
        {
            hwFaults.Add(evt);
            return ValueTask.CompletedTask;
        });

        await using var orchestrator = new AgingOrchestrator(
            eventBus,
            powerPort,
            resultSink,
            timeProvider: clock,
            slotCapacity: 4,
            maxPowerOffAttempts: 3);

        var spec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [new TestItemRule("Current", 0.5, 2.0, TimeSpan.Zero)]);

        // 首次分闸干扰失败后重试成功，不触发锁死
        await orchestrator.StartSessionAsync(0, "DUT-RETRY-OK", spec);
        powerPort.RemainingPowerOffFailures = 1;
        var t1 = clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(
            SampleIngestStatus.TriggeredFailure,
            await orchestrator.IngestSampleAsync(new AgingSamplePoint(0, 0, 5.0, t1)));

        Assert.False(powerPort.IsPowered(0));
        Assert.Empty(powerPort.EmergencyTrippedSlots);
        Assert.True(orchestrator.TryGetSlotSnapshot(0, out var slot0));
        Assert.False(slot0.IsFaultLocked);

        // 连续分闸失败判定触点粘连，锁死并拉总急停
        await orchestrator.StartSessionAsync(1, "DUT-WELDED", spec);
        powerPort.RemainingPowerOffFailures = 5;
        var t2 = clock.Advance(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAsync<IOException>(() =>
            orchestrator.IngestSampleAsync(new AgingSamplePoint(1, 0, 6.0, t2)).AsTask());

        Assert.Equal([1], powerPort.EmergencyTrippedSlots);
        Assert.Single(hwFaults);
        Assert.True(orchestrator.TryGetSlotSnapshot(1, out var lockedSnap));
        Assert.True(lockedSnap.IsFaultLocked);

        // 锁死工位禁止上电，人工解锁后方可重新启用
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orchestrator.StartSessionAsync(1, "DUT-BLOCKED", spec).AsTask());
        Assert.Equal(
            SampleIngestStatus.SlotFaultLocked,
            await orchestrator.IngestSampleAsync(new AgingSamplePoint(1, 0, 1.0, t2)));

        orchestrator.UnlockFaultedSlot(1);
        powerPort.RemainingPowerOffFailures = 0;
        await orchestrator.StartSessionAsync(1, "DUT-UNLOCKED", spec);
        Assert.True(powerPort.IsPowered(1));
    }

    // 验证周期巡检主动拦截通信失联与传感器断线
    [Fact]
    public async Task PatrolAllSlots_ShouldCutPowerOnCommunicationSilenceAndSensorFault()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var powerPort = new FakeSlotPowerPort();
        var resultSink = new FakeResultSinkPort();
        var checkpointPort = new FakeCheckpointPort();
        var clock = new ManualTimeProvider(BaseTime);

        await using var orchestrator = new AgingOrchestrator(
            eventBus,
            powerPort,
            resultSink,
            checkpointPort,
            clock,
            slotCapacity: 4);

        var spec = new AgingSpecification(
            TimeSpan.FromHours(12),
            [new TestItemRule("Temperature", 20.0, 85.0, TimeSpan.FromSeconds(5))],
            maxSampleSilenceDuration: TimeSpan.FromSeconds(10));

        await orchestrator.StartSessionAsync(0, "DUT-SILENT", spec);
        await orchestrator.StartSessionAsync(1, "DUT-NAN", spec);

        var t1 = clock.Advance(TimeSpan.FromSeconds(2));
        await orchestrator.IngestSampleAsync(new AgingSamplePoint(0, 0, 60.0, t1));

        // 传感器断线立即判设备故障断电并保留检查点
        Assert.Equal(
            SampleIngestStatus.TriggeredDeviceFault,
            await orchestrator.IngestSampleAsync(new AgingSamplePoint(1, 0, double.NaN, t1)));
        Assert.False(powerPort.IsPowered(1));
        Assert.True(checkpointPort.Saved.ContainsKey(1));

        // 失联超看门狗阈值后由周期巡检主动保护断电
        clock.Advance(TimeSpan.FromSeconds(12));
        var sweep = await orchestrator.PatrolAllSlotsAsync();
        Assert.Equal(1, sweep.DeviceFaultCount);
        Assert.False(powerPort.IsPowered(0));
    }

    // 验证老化检查点落盘、掉电重启续跑与完结清理
    [Fact]
    public async Task CheckpointFlushAndResume_ShouldPreserve47HoursAcrossReboot()
    {
        var checkpointPort = new FakeCheckpointPort();
        var spec = new AgingSpecification(
            TimeSpan.FromHours(48),
            [new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5))]);

        // 掉电前运行47小时并将累计进度刷入检查点
        {
            using var bus1 = new InMemoryKernelEventBus();
            var power1 = new FakeSlotPowerPort();
            var clock1 = new ManualTimeProvider(BaseTime);
            await using var orc1 = new AgingOrchestrator(
                bus1,
                power1,
                checkpointPort: checkpointPort,
                timeProvider: clock1,
                slotCapacity: 4);

            await orc1.StartSessionAsync(2, "DUT-48H", spec);
            var tick = clock1.Advance(TimeSpan.FromHours(47));
            await orc1.IngestSampleAsync(new AgingSamplePoint(2, 0, 5.0, tick));
            Assert.Equal(1, await orc1.FlushCheckpointsAsync());
        }

        // 重启后加载检查点续跑剩余1小时即完结清理
        using var bus2 = new InMemoryKernelEventBus();
        var power2 = new FakeSlotPowerPort();
        var sink2 = new FakeResultSinkPort();
        var clock2 = new ManualTimeProvider(BaseTime.AddHours(47.5));
        await using var orc2 = new AgingOrchestrator(
            bus2,
            power2,
            sink2,
            checkpointPort,
            clock2,
            slotCapacity: 4);

        var savedCheckpoint = checkpointPort.Saved[2];
        await orc2.ResumeSessionAsync(savedCheckpoint, spec);

        var resumeTick = clock2.Advance(TimeSpan.FromHours(1));
        await orc2.IngestSampleAsync(new AgingSamplePoint(2, 0, 5.01, resumeTick));

        var sweep = await orc2.PatrolAllSlotsAsync();
        Assert.Equal(1, sweep.PassedCount);
        Assert.Equal(TimeSpan.FromHours(48), sink2.Results[0].ActualDuration);
        Assert.Equal(BaseTime, sink2.Results[0].StartedAtUtc);
        Assert.Empty(checkpointPort.Saved);
    }
}

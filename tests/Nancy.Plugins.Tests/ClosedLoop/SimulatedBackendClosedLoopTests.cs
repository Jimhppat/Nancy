using Nancy.Core.Application.Aging.Events;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Domain.Aging;
using Nancy.Core.Kernel;
using Nancy.Plugins.Scheduler;
using Nancy.Plugins.Simulation;
using Nancy.Plugins.Storage;

namespace Nancy.Plugins.Tests.ClosedLoop;

// 五插件无硬件闭环运行、掉电续跑与零分配测试
public sealed class SimulatedBackendClosedLoopTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        $"nancy-closedloop-{Guid.NewGuid():N}");

    // 清理测试生成的本地临时归档目录
    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    // 验证自动采集、短路瞬断、看门狗与合格落盘
    [Fact]
    public async Task FivePluginAutonomousLoop_ShouldSettlePassTripShortCircuitAndCatchSilence()
    {
        var allDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminalCount = 0;

        await using var engine = new KernelEngine();
        RegisterFullSimulatedStack(
            engine,
            slotCapacity: 8,
            autoScanInterval: TimeSpan.FromMilliseconds(15),
            patrolInterval: TimeSpan.FromMilliseconds(20),
            checkpointInterval: TimeSpan.FromMilliseconds(60));

        using var sub = engine.EventBus.Subscribe<AgingSessionStateChangedEvent>((evt, _) =>
        {
            if (evt.CurrentState.IsTerminal() && Interlocked.Increment(ref terminalCount) == 3)
            {
                allDone.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });

        await engine.StartAsync();

        var cabinet = engine.Services.ResolveRequired<ISimulatedCabinetController>();
        var control = engine.Services.ResolveRequired<IAgingControlPort>();
        var query = engine.Services.ResolveRequired<IAgingSnapshotQueryPort>();

        cabinet.ConfigureChannel(0, 0, nominalValue: 5.0, rippleAmplitude: 0.04);
        cabinet.ConfigureChannel(0, 1, nominalValue: 1.2, rippleAmplitude: 0.05);
        cabinet.ConfigureChannel(1, 0, nominalValue: 5.0);
        cabinet.ConfigureChannel(1, 1, nominalValue: 1.2);
        cabinet.ConfigureChannel(2, 0, nominalValue: 5.0);
        cabinet.ConfigureChannel(2, 1, nominalValue: 1.2);

        var spec = new AgingSpecification(
            targetDuration: TimeSpan.FromMilliseconds(140),
            rules:
            [
                new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(2), 3.0, 7.0),
                new TestItemRule("Current", 0.5, 2.0, TimeSpan.FromSeconds(2), 0.0, 8.0)
            ],
            maxSampleSilenceDuration: TimeSpan.FromMilliseconds(90));

        await control.StartSessionAsync(0, "DUT-AUTO-PASS", spec);
        await control.StartSessionAsync(1, "DUT-AUTO-SHORT", spec);
        await control.StartSessionAsync(2, "DUT-AUTO-SILENT", spec);

        // 工位1注入15A短路，工位2模拟RS485掉线静默
        cabinet.InjectFaultReading(1, 1, 15.0);
        cabinet.SetSlotSilent(2, isSilent: true);

        await allDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await engine.StopAsync();

        Assert.True(query.TryGetSlotSnapshot(0, out var snap0));
        Assert.True(query.TryGetSlotSnapshot(1, out var snap1));
        Assert.True(query.TryGetSlotSnapshot(2, out var snap2));

        Assert.Equal(AgingState.Passed, snap0.State);
        Assert.Equal(AgingState.Failed, snap1.State);
        Assert.Equal(AgingFaultKind.HardLimitInstantTrip, snap1.Failure?.FaultKind);
        Assert.Equal(AgingState.DeviceFault, snap2.State);
        Assert.Equal(AgingFaultKind.SampleSilenceTimeout, snap2.Failure?.FaultKind);

        Assert.False(cabinet.IsSlotPowered(0));
        Assert.False(cabinet.IsSlotPowered(1));
        Assert.False(cabinet.IsSlotPowered(2));

        var resultFile = Path.Combine(_tempDir, JsonLinesResultSinkStore.DefaultFileName);
        var archivedLines = await File.ReadAllLinesAsync(resultFile);
        Assert.Equal(3, archivedLines.Length);
    }

    // 验证重启后从磁盘检查点加载并续跑完结
    [Fact]
    public async Task RebootRecovery_ShouldReloadDiskCheckpointsAndFinishRemainingAging()
    {
        var spec = new AgingSpecification(
            TimeSpan.FromMilliseconds(120),
            [new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(2))]);

        // 第一代引擎刷写磁盘检查点后模拟断电退出
        await using (var firstBoot = new KernelEngine())
        {
            RegisterFullSimulatedStack(firstBoot, slotCapacity: 4);
            await firstBoot.StartAsync();

            var control1 = firstBoot.Services.ResolveRequired<IAgingControlPort>();
            var scanner1 = firstBoot.Services.ResolveRequired<ISimulatedDaqScanner>();

            await control1.StartSessionAsync(1, "DUT-REBOOT", spec);
            await Task.Delay(70);
            await scanner1.ScanOnceAsync();
            Assert.Equal(1, await control1.FlushCheckpointsAsync());
        }

        // 第二代引擎加载磁盘检查点并续跑剩余时长
        await using var secondBoot = new KernelEngine();
        RegisterFullSimulatedStack(secondBoot, slotCapacity: 4);
        await secondBoot.StartAsync();

        var reader = secondBoot.Services.ResolveRequired<IAgingCheckpointReaderPort>();
        var control2 = secondBoot.Services.ResolveRequired<IAgingControlPort>();
        var scanner2 = secondBoot.Services.ResolveRequired<ISimulatedDaqScanner>();

        var surviving = await reader.LoadCheckpointsAsync();
        var checkpoint = Assert.Single(surviving);
        Assert.Equal("DUT-REBOOT", checkpoint.ProductId);

        await control2.ResumeSessionAsync(checkpoint, spec);
        await Task.Delay(70);
        await scanner2.ScanOnceAsync();

        Assert.Equal(AgingState.Passed, await control2.PatrolSlotAsync(1));
        Assert.Empty(await reader.LoadCheckpointsAsync());
    }

    // 验证虚拟采集扫描多工位全链路保持零堆分配
    [Fact]
    public async Task SimulatedDaqScanner_ScanOnceAsync_ShouldAllocateZeroBytes()
    {
        await using var engine = new KernelEngine();
        RegisterFullSimulatedStack(engine, slotCapacity: 8);
        await engine.StartAsync();

        var cabinet = engine.Services.ResolveRequired<ISimulatedCabinetController>();
        var control = engine.Services.ResolveRequired<IAgingControlPort>();
        var scanner = engine.Services.ResolveRequired<ISimulatedDaqScanner>();

        cabinet.ConfigureChannel(0, 0, 5.0, rippleAmplitude: 0.02);
        cabinet.ConfigureChannel(0, 1, 1.2, rippleAmplitude: 0.05);
        cabinet.ConfigureChannel(1, 0, 5.0, rippleAmplitude: 0.02);
        cabinet.ConfigureChannel(1, 1, 1.2, rippleAmplitude: 0.05);

        var spec = new AgingSpecification(
            TimeSpan.FromHours(24),
            [
                new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5)),
                new TestItemRule("Current", 0.5, 2.0, TimeSpan.FromSeconds(5))
            ]);

        await control.StartSessionAsync(0, "DUT-GC0", spec);
        await control.StartSessionAsync(1, "DUT-GC1", spec);

        // 预热一次消除首次JIT编译分配
        await scanner.ScanOnceAsync();

        var beforeBytes = GC.GetAllocatedBytesForCurrentThread();

        for (var iteration = 0; iteration < 500; iteration++)
        {
            await scanner.ScanOnceAsync();
        }

        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        Assert.Equal(0, allocatedBytes);
    }

    // 向内核引擎注册完整五插件无硬件闭环拓扑栈
    private void RegisterFullSimulatedStack(
        KernelEngine engine,
        int slotCapacity,
        TimeSpan? autoScanInterval = null,
        TimeSpan? patrolInterval = null,
        TimeSpan? checkpointInterval = null)
    {
        engine.RegisterPlugin(() => new LocalStoragePlugin(_tempDir));
        engine.RegisterPlugin(() => new SimulatedPowerPlugin(slotCapacity));
        engine.RegisterPlugin(() => new AgingApplicationPlugin(
            dependencies:
            [
                LocalStoragePlugin.DefaultPluginId,
                SimulatedPowerPlugin.DefaultPluginId
            ],
            slotCapacity: slotCapacity));
        engine.RegisterPlugin(() => new SimulatedDaqPlugin(autoScanInterval));

        if (patrolInterval.HasValue && checkpointInterval.HasValue)
        {
            var options = new AgingSchedulerOptions(patrolInterval.Value, checkpointInterval.Value);
            engine.RegisterPlugin(() => new AgingSchedulerPlugin(options));
        }
    }
}

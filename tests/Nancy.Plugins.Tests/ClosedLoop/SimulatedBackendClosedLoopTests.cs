using Nancy.Core.Application.Aging.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Domain.Aging;
using Nancy.Core.Hardware;
using Nancy.Core.Kernel;
using Nancy.Plugins.Scheduler;
using Nancy.Plugins.Simulation;
using Nancy.Plugins.Storage;

namespace Nancy.Plugins.Tests.ClosedLoop;

// 虚拟板卡模块实现抽象管道的闭环测试
public sealed class SimulatedBackendClosedLoopTests : IDisposable
{
    private readonly string _tempDir;

    // 创建每次测试独占的临时持久化目录
    public SimulatedBackendClosedLoopTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "nancy-closedloop-tests",
            Guid.NewGuid().ToString("N"));
    }

    // 清理测试结束后残留的临时目录与文件
    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    // 验证虚拟板卡下合格、瞬断与看门狗闭环
    [Fact]
    public async Task AutonomousClosedLoop_ShouldCompletePassTripHardLimitAndCatchSilentChannel()
    {
        var board = CreateConfiguredFourSlotBoard();
        await using var engine = BuildSimulatedStack(
            board,
            pollInterval: TimeSpan.FromMilliseconds(15),
            schedulerOptions: new AgingSchedulerOptions(
                TimeSpan.FromMilliseconds(20),
                TimeSpan.FromMilliseconds(30)));
        await engine.StartAsync();

        var control = engine.Services.ResolveRequired<IAgingControlPort>();
        var query = engine.Services.ResolveRequired<IAgingSnapshotQueryPort>();

        var spec = new AgingSpecification(
            TimeSpan.FromMilliseconds(110),
            [
                new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(1), 4.2, 5.8),
                new TestItemRule("Current", 0.5, 1.5, TimeSpan.FromSeconds(1), 0.0, 2.5)
            ],
            TimeSpan.FromMilliseconds(85));

        await control.StartSessionAsync(0, "DUT-PASS", spec);
        await control.StartSessionAsync(1, "DUT-SHORT", spec);
        await control.StartSessionAsync(2, "DUT-SILENT", spec);

        board.InjectInputFault(channelIndex: 3, rawOverride: 3800.0);
        board.InjectInputFault(channelIndex: 4, state: SimulatedSignalState.Silent);
        board.InjectInputFault(channelIndex: 5, state: SimulatedSignalState.Silent);

        var completed = await WaitUntilAllTerminalAsync(query, [0, 1, 2], TimeSpan.FromSeconds(4));
        Assert.True(completed);

        Assert.True(query.TryGetSlotSnapshot(0, out var snap0));
        Assert.True(query.TryGetSlotSnapshot(1, out var snap1));
        Assert.True(query.TryGetSlotSnapshot(2, out var snap2));

        Assert.Equal(AgingState.Passed, snap0.State);
        Assert.Equal(AgingState.Failed, snap1.State);
        Assert.Equal(AgingFaultKind.HardLimitInstantTrip, snap1.Failure!.FaultKind);
        Assert.Equal(AgingState.DeviceFault, snap2.State);
        Assert.Equal(AgingFaultKind.SampleSilenceTimeout, snap2.Failure!.FaultKind);

        Assert.False(board.IsOutputClosed(0));
        Assert.False(board.IsOutputClosed(1));
        Assert.False(board.IsOutputClosed(2));
    }

    // 验证重启加载检查点并经板卡管道续跑
    [Fact]
    public async Task RebootRecovery_ShouldReloadDiskCheckpointsAndFinishRemainingAging()
    {
        var spec = new AgingSpecification(
            TimeSpan.FromMilliseconds(120),
            [
                new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(2)),
                new TestItemRule("Current", 0.5, 1.5, TimeSpan.FromSeconds(2))
            ]);

        await using (var firstBoot = BuildSimulatedStack(CreateConfiguredFourSlotBoard(), null, null))
        {
            await firstBoot.StartAsync();
            var control1 = firstBoot.Services.ResolveRequired<IAgingControlPort>();
            var ingress1 = firstBoot.Services.ResolveRequired<IAgingSampleIngressPort>();
            var pipe1 = firstBoot.Services.ResolveRequired<IAcquisitionPipeline>();

            await control1.StartSessionAsync(1, "DUT-REBOOT", spec);
            await Task.Delay(70);
            await pipe1.StepOnceAsync(ingress1);
            Assert.Equal(1, await control1.FlushCheckpointsAsync());
        }

        await using var secondBoot = BuildSimulatedStack(CreateConfiguredFourSlotBoard(), null, null);
        await secondBoot.StartAsync();

        var reader = secondBoot.Services.ResolveRequired<IAgingCheckpointReaderPort>();
        var control2 = secondBoot.Services.ResolveRequired<IAgingControlPort>();
        var ingress2 = secondBoot.Services.ResolveRequired<IAgingSampleIngressPort>();
        var pipe2 = secondBoot.Services.ResolveRequired<IAcquisitionPipeline>();

        var checkpoint = Assert.Single(await reader.LoadCheckpointsAsync());
        Assert.Equal("DUT-REBOOT", checkpoint.ProductId);

        await control2.ResumeSessionAsync(checkpoint, spec);
        await Task.Delay(70);
        await pipe2.StepOnceAsync(ingress2);

        Assert.Equal(AgingState.Passed, await control2.PatrolSlotAsync(1));
        Assert.Empty(await reader.LoadCheckpointsAsync());
    }

    // 验证虚拟板卡ref struct帧解码管道500轮零堆内存分配
    [Fact]
    public async Task SimulatedAcquisitionPipeline_StepOnceAsync_ShouldAllocateZeroBytes()
    {
        await using var engine = BuildSimulatedStack(CreateConfiguredFourSlotBoard(), null, null);
        await engine.StartAsync();

        var control = engine.Services.ResolveRequired<IAgingControlPort>();
        var ingress = engine.Services.ResolveRequired<IAgingSampleIngressPort>();
        var pipeline = engine.Services.ResolveRequired<IAcquisitionPipeline>();

        var spec = new AgingSpecification(
            TimeSpan.FromHours(24),
            [
                new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5)),
                new TestItemRule("Current", 0.5, 1.5, TimeSpan.FromSeconds(5))
            ]);
        await control.StartSessionAsync(0, "DUT-0GC", spec);

        for (var warm = 0; warm < 15; warm++)
        {
            await pipeline.StepOnceAsync(ingress);
        }

        var accepted = 0;
        var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 500; i++)
        {
            var rep = await pipeline.StepOnceAsync(ingress);
            accepted += rep.AcceptedCount;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        Assert.Equal(0, allocated);
        Assert.Equal(1000, accepted);
    }

    // 创建配置额定波形的4工位虚拟板卡
    private static SimulatedIoBoard CreateConfiguredFourSlotBoard()
    {
        var board = new SimulatedIoBoard("sim.board.0", inputChannelCount: 8, outputChannelCount: 5);
        for (var ch = 0; ch < 8; ch += 2)
        {
            board.ConfigureInput(ch, nominalRaw: 5000.0, rippleRaw: 15.0);
            board.ConfigureInput(ch + 1, nominalRaw: 1000.0, rippleRaw: 20.0);
        }

        return board;
    }

    // 装配存储、板卡电源与采集及调度插件
    private KernelEngine BuildSimulatedStack(
        SimulatedIoBoard board,
        TimeSpan? pollInterval,
        AgingSchedulerOptions? schedulerOptions)
    {
        var powerBindings = new List<SimulatedPowerBinding>(4);
        var inputBindings = new List<SimulatedInputBinding>(8);

        for (var slot = 0; slot < 4; slot++)
        {
            powerBindings.Add(new SimulatedPowerBinding(slot, new SimulatedChannelAddress(0, slot)));
            inputBindings.Add(new SimulatedInputBinding(
                new SimulatedChannelAddress(0, slot * 2),
                new LogicalChannelTarget(slot, 0),
                ScaleFactor: 0.001));
            inputBindings.Add(new SimulatedInputBinding(
                new SimulatedChannelAddress(0, slot * 2 + 1),
                new LogicalChannelTarget(slot, 1),
                ScaleFactor: 0.001));
        }

        SimulatedIoBoard[] boards = [board];
        var topology = new SimulatedBoardTopology(
            slotCapacity: 4,
            boards,
            emergencyBreakerAddress: new SimulatedChannelAddress(0, 4),
            powerBindings,
            inputBindings);

        var engine = new KernelEngine();
        engine.RegisterPlugin(() => new LocalStoragePlugin(_tempDir));
        engine.RegisterPlugin(() => new SimulatedPowerPlugin(boards, topology));
        engine.RegisterPlugin(() => new AgingApplicationPlugin(
            dependencies: [LocalStoragePlugin.DefaultPluginId, SimulatedPowerPlugin.DefaultPluginId],
            slotCapacity: 4));
        engine.RegisterPlugin(() => new SimulatedAcquisitionPlugin(
            new SimulatedAcquisitionPipeline(boards, topology, pollInterval)));

        if (schedulerOptions is not null)
        {
            engine.RegisterPlugin(() => new AgingSchedulerPlugin(schedulerOptions));
        }

        return engine;
    }

    // 等待指定工位全部进入终态或超时退出
    private static async Task<bool> WaitUntilAllTerminalAsync(
        IAgingSnapshotQueryPort query,
        int[] slotIds,
        TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var allDone = true;
            foreach (var slotId in slotIds)
            {
                if (!query.TryGetSlotSnapshot(slotId, out var snap) || !snap.State.IsTerminal())
                {
                    allDone = false;
                    break;
                }
            }

            if (allDone)
            {
                return true;
            }

            await Task.Delay(20);
        }

        return false;
    }
}

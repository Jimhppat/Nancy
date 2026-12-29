using Nancy.Core.Application.Aging.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Domain.Aging;
using Nancy.Core.Hardware.Modules;
using Nancy.Core.Hardware.Pipeline;
using Nancy.Core.Hardware.Plugins;
using Nancy.Core.Hardware.Topology;
using Nancy.Core.Kernel;
using Nancy.Plugins.Scheduler;
using Nancy.Plugins.Simulation;
using Nancy.Plugins.Storage;

namespace Nancy.Plugins.Tests.ClosedLoop;

// 基于硬件模块契约与拓扑管道的闭环测试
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

    // 验证多模块拓扑下合格、瞬断与看门狗闭环
    [Fact]
    public async Task AutonomousClosedLoop_ShouldCompletePassTripHardLimitAndCatchSilentChannel()
    {
        var relay = new SimulatedRelayPowerModule("sim.relay", outputChannelCount: 4);
        var adc = new SimulatedPolledAdcModule("sim.adc", inputChannelCount: 8);
        for (var ch = 0; ch < 8; ch += 2)
        {
            adc.ConfigureChannel(ch, nominalRawValue: 5000.0, rippleRawAmplitude: 15.0);
            adc.ConfigureChannel(ch + 1, nominalRawValue: 1000.0, rippleRawAmplitude: 20.0);
        }

        await using var engine = BuildFullStackEngine(
            relay,
            adc,
            autoPoll: TimeSpan.FromMilliseconds(15),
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

        // 通道3注入硬短路码值，工位2通道置为静默
        adc.InjectRawOverride(physicalChannel: 3, rawOverrideValue: 3800.0);
        adc.SetChannelQuality(physicalChannel: 4, RawChannelQuality.ChannelSilent);
        adc.SetChannelQuality(physicalChannel: 5, RawChannelQuality.ChannelSilent);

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

        Assert.False(relay.IsChannelClosed(0));
        Assert.False(relay.IsChannelClosed(1));
        Assert.False(relay.IsChannelClosed(2));

        var resultFile = Path.Combine(_tempDir, JsonLinesResultSinkStore.DefaultFileName);
        var archivedLines = await File.ReadAllLinesAsync(resultFile);
        Assert.Equal(3, archivedLines.Length);
    }

    // 验证重启加载检查点并经硬件管道续跑完结
    [Fact]
    public async Task RebootRecovery_ShouldReloadDiskCheckpointsAndFinishRemainingAging()
    {
        var spec = new AgingSpecification(
            TimeSpan.FromMilliseconds(120),
            [
                new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(2)),
                new TestItemRule("Current", 0.5, 1.5, TimeSpan.FromSeconds(2))
            ]);

        await using (var firstBoot = BuildDeterministicStack())
        {
            await firstBoot.StartAsync();
            var control1 = firstBoot.Services.ResolveRequired<IAgingControlPort>();
            var pipe1 = firstBoot.Services.ResolveRequired<IHardwareAcquisitionPipeline>();

            await control1.StartSessionAsync(1, "DUT-REBOOT", spec);
            await Task.Delay(70);
            await pipe1.RunCycleAsync();
            Assert.Equal(1, await control1.FlushCheckpointsAsync());
        }

        await using var secondBoot = BuildDeterministicStack();
        await secondBoot.StartAsync();

        var reader = secondBoot.Services.ResolveRequired<IAgingCheckpointReaderPort>();
        var control2 = secondBoot.Services.ResolveRequired<IAgingControlPort>();
        var pipe2 = secondBoot.Services.ResolveRequired<IHardwareAcquisitionPipeline>();

        var surviving = await reader.LoadCheckpointsAsync();
        var checkpoint = Assert.Single(surviving);
        Assert.Equal("DUT-REBOOT", checkpoint.ProductId);

        await control2.ResumeSessionAsync(checkpoint, spec);
        await Task.Delay(70);
        await pipe2.RunCycleAsync();

        Assert.Equal(AgingState.Passed, await control2.PatrolSlotAsync(1));
        Assert.Empty(await reader.LoadCheckpointsAsync());
    }

    // 构建手动步进的4工位硬件拓扑微内核栈
    private KernelEngine BuildDeterministicStack()
    {
        var relay = new SimulatedRelayPowerModule("sim.relay", outputChannelCount: 4);
        var adc = new SimulatedPolledAdcModule("sim.adc", inputChannelCount: 8);
        for (var ch = 0; ch < 8; ch += 2)
        {
            adc.ConfigureChannel(ch, 5000.0);
            adc.ConfigureChannel(ch + 1, 1000.0);
        }

        return BuildFullStackEngine(relay, adc, autoPoll: null, schedulerOptions: null);
    }

    // 装配存储、注册表、模块、拓扑与管道插件
    private KernelEngine BuildFullStackEngine(
        SimulatedRelayPowerModule relay,
        SimulatedPolledAdcModule adc,
        TimeSpan? autoPoll,
        AgingSchedulerOptions? schedulerOptions)
    {
        var scale = new LinearSignalScale(0.001, 0.0);
        var powerBindings = new List<SlotPowerBinding>(4);
        var sampleBindings = new List<SampleChannelBinding>(8);

        for (var slot = 0; slot < 4; slot++)
        {
            powerBindings.Add(new SlotPowerBinding(slot, "sim.relay", slot));
            sampleBindings.Add(new SampleChannelBinding("sim.adc", slot * 2, slot, 0, scale));
            sampleBindings.Add(new SampleChannelBinding("sim.adc", slot * 2 + 1, slot, 1, scale));
        }

        var topology = new HardwareTopologyTable(
            slotCapacity: 4,
            powerBindings,
            [new EmergencyBreakerBinding("sim.relay", 3)],
            sampleBindings);

        var engine = new KernelEngine();
        const string modPluginId = SimulatedHardwareModulePlugin.DefaultPluginId;

        engine.RegisterPlugin(() => new LocalStoragePlugin(_tempDir));
        engine.RegisterPlugin(() => new HardwareRegistryPlugin());
        engine.RegisterPlugin(() => new SimulatedHardwareModulePlugin([relay, adc], modPluginId));
        engine.RegisterPlugin(() => new HardwareInfrastructurePlugin(topology, [modPluginId]));
        engine.RegisterPlugin(() => new AgingApplicationPlugin(
            dependencies: [LocalStoragePlugin.DefaultPluginId, HardwareInfrastructurePlugin.DefaultPluginId],
            slotCapacity: 4));
        engine.RegisterPlugin(() => new HardwarePipelinePlugin(autoPollInterval: autoPoll));

        if (schedulerOptions is not null)
        {
            engine.RegisterPlugin(() => new AgingSchedulerPlugin(schedulerOptions));
        }

        return engine;
    }

    // 等待指定工位集合全部进入终态或超时退出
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

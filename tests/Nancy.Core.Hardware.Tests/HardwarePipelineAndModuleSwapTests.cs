using Nancy.Core.Application.Aging.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Domain.Aging;
using Nancy.Core.Hardware.Events;
using Nancy.Core.Hardware.Modules;
using Nancy.Core.Hardware.Pipeline;
using Nancy.Core.Hardware.Plugins;
using Nancy.Core.Hardware.Topology;
using Nancy.Core.Kernel;
using Nancy.Plugins.Simulation;

namespace Nancy.Core.Hardware.Tests;

// 推拉双模采集管道、跨项目换模块与零分配测试
public sealed class HardwarePipelineAndModuleSwapTests
{
    // 验证推拉汇聚、线性标定、断线与故障隔离
    [Fact]
    public async Task Pipeline_ShouldConvergePullAndPushApplyLinearScaleAndIsolateFaultedModule()
    {
        var relay = new SimulatedRelayPowerModule("pwr.1", outputChannelCount: 4);
        var adcGood = new SimulatedPolledAdcModule("adc.4_20ma", inputChannelCount: 4);
        var adcFlaky = new SimulatedPolledAdcModule("adc.flaky", inputChannelCount: 2);
        var canPush = new SimulatedPushedTelemetryModule("can.push", inputChannelCount: 4);

        // 4~20mA变送器输出12.0mA，经(6.25*x - 25)标定应为50.0°C
        adcGood.ConfigureChannel(0, nominalRawValue: 12.0);
        adcFlaky.ConfigureChannel(0, nominalRawValue: 5000.0);

        var topology = new HardwareTopologyTable(
            slotCapacity: 4,
            powerBindings:
            [
                new SlotPowerBinding(0, "pwr.1", 0),
                new SlotPowerBinding(1, "pwr.1", 1)
            ],
            emergencyBindings: [new EmergencyBreakerBinding("pwr.1", 3)],
            sampleBindings:
            [
                new SampleChannelBinding("adc.4_20ma", 0, slotId: 0, itemIndex: 0, new LinearSignalScale(6.25, -25.0)),
                new SampleChannelBinding("can.push", 2, slotId: 0, itemIndex: 1, new LinearSignalScale(0.001, 0.0)),
                new SampleChannelBinding("adc.flaky", 0, slotId: 1, itemIndex: 0, new LinearSignalScale(0.001, 0.0))
            ]);

        await using var engine = BuildPipelineEngine(topology, [relay, adcGood, adcFlaky, canPush]);
        await engine.StartAsync();

        var pollFaults = 0;
        using var sub = engine.EventBus.Subscribe<HardwareModulePollFaultEvent>((_, _) =>
        {
            pollFaults++;
            return ValueTask.CompletedTask;
        });

        var control = engine.Services.ResolveRequired<IAgingControlPort>();
        var query = engine.Services.ResolveRequired<IAgingSnapshotQueryPort>();
        var pipeline = engine.Services.ResolveRequired<IHardwareAcquisitionPipeline>();

        var spec0 = new AgingSpecification(
            TimeSpan.FromHours(1),
            [
                new TestItemRule("Temp", 20.0, 80.0, TimeSpan.FromSeconds(2)),
                new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(2))
            ]);
        var spec1 = new AgingSpecification(
            TimeSpan.FromHours(1),
            [new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(2))]);

        await control.StartSessionAsync(0, "DUT-MIXED", spec0);
        await control.StartSessionAsync(1, "DUT-FLAKY", spec1);

        // 注入adc.flaky单次总线异常，同时can.push主动推入5010mV
        adcFlaky.InjectNextPollException(new IOException("RS485 CRC timeout"));
        Assert.True(canPush.EmitSample(new RawChannelSample(2, 5010.0)));

        var report = await pipeline.RunCycleAsync();
        Assert.Equal(1, pollFaults);
        Assert.Equal(1, report.OfflineOrFaultedModuleCount);
        Assert.Equal(2, report.IngestReport.AcceptedCount);

        var items = new AgingItemStatus[2];
        Assert.Equal(2, query.CopyItemStatuses(0, items));
        Assert.Equal(50.0, items[0].LastValue!.Value, precision: 3);
        Assert.Equal(5.01, items[1].LastValue!.Value, precision: 3);

        // 开路质量码转为NaN，触发设备故障而非不良
        adcGood.SetChannelQuality(0, RawChannelQuality.SensorOpenOrFault);
        await pipeline.RunCycleAsync();
        Assert.True(query.TryGetSlotSnapshot(0, out var faultSnap));
        Assert.Equal(AgingState.DeviceFault, faultSnap.State);
    }

    // 验证换项目与换硬件模块时框架零改运行
    [Fact]
    public async Task SwappingProjectsAndModules_ShouldRunWithoutChangingFrameworkCode()
    {
        // 项目A：2项电源老化，采用轮询ADC模块+独立继电器模块
        {
            var relayA = new SimulatedRelayPowerModule("projA.relay", 2);
            var adcA = new SimulatedPolledAdcModule("projA.adc", 4);
            adcA.ConfigureChannel(0, 12000.0);
            adcA.ConfigureChannel(1, 2500.0);

            var topoA = new HardwareTopologyTable(
                slotCapacity: 2,
                powerBindings: [new SlotPowerBinding(0, "projA.relay", 0)],
                emergencyBindings: [new EmergencyBreakerBinding("projA.relay", 1)],
                sampleBindings:
                [
                    new SampleChannelBinding("projA.adc", 0, 0, 0, new LinearSignalScale(0.001)),
                    new SampleChannelBinding("projA.adc", 1, 0, 1, new LinearSignalScale(0.001))
                ]);

            await using var kernelA = BuildPipelineEngine(topoA, [relayA, adcA]);
            await kernelA.StartAsync();

            var specA = new AgingSpecification(
                TimeSpan.FromMilliseconds(40),
                [
                    new TestItemRule("Vout12V", 11.5, 12.5, TimeSpan.FromSeconds(1)),
                    new TestItemRule("Iout", 2.0, 3.0, TimeSpan.FromSeconds(1))
                ]);

            var ctrlA = kernelA.Services.ResolveRequired<IAgingControlPort>();
            var pipeA = kernelA.Services.ResolveRequired<IHardwareAcquisitionPipeline>();

            await ctrlA.StartSessionAsync(0, "PSU-12V-01", specA);
            await pipeA.RunCycleAsync();
            await Task.Delay(50);
            Assert.Equal(AgingState.Passed, await ctrlA.PatrolSlotAsync(0));
        }

        // 项目B：4项光模块老化，换为CAN推流板
        {
            var boardPwrB = new SimulatedRelayPowerModule("projB.smartpwr", 4);
            var canOpticB = new SimulatedPushedTelemetryModule("projB.optic.can", 8);

            var topoB = new HardwareTopologyTable(
                slotCapacity: 2,
                powerBindings: [new SlotPowerBinding(1, "projB.smartpwr", 2)],
                emergencyBindings: [new EmergencyBreakerBinding("projB.smartpwr", 3)],
                sampleBindings:
                [
                    new SampleChannelBinding("projB.optic.can", 4, 1, 0, new LinearSignalScale(0.001)),
                    new SampleChannelBinding("projB.optic.can", 5, 1, 1, new LinearSignalScale(0.1)),
                    new SampleChannelBinding("projB.optic.can", 6, 1, 2, new LinearSignalScale(0.01, -40.0)),
                    new SampleChannelBinding("projB.optic.can", 7, 1, 3, new LinearSignalScale(0.1))
                ]);

            await using var kernelB = BuildPipelineEngine(topoB, [boardPwrB, canOpticB]);
            await kernelB.StartAsync();

            var specB = new AgingSpecification(
                TimeSpan.FromMilliseconds(40),
                [
                    new TestItemRule("Vcc", 3.15, 3.45, TimeSpan.FromSeconds(1)),
                    new TestItemRule("LaserBiasMa", 20.0, 60.0, TimeSpan.FromSeconds(1)),
                    new TestItemRule("TxPowerDbm", -3.0, 2.0, TimeSpan.FromSeconds(1)),
                    new TestItemRule("CaseTemp", 15.0, 70.0, TimeSpan.FromSeconds(1))
                ]);

            var ctrlB = kernelB.Services.ResolveRequired<IAgingControlPort>();
            var pipeB = kernelB.Services.ResolveRequired<IHardwareAcquisitionPipeline>();

            await ctrlB.StartSessionAsync(1, "SFP-800G-09", specB);
            ReadOnlySpan<RawChannelSample> frames =
            [
                new(4, 3300.0),
                new(5, 385.0),
                new(6, 3950.0),
                new(7, 482.0)
            ];
            Assert.Equal(4, canOpticB.EmitBatch(frames));

            await pipeB.RunCycleAsync();
            await Task.Delay(50);
            Assert.Equal(AgingState.Passed, await ctrlB.PatrolSlotAsync(1));
        }
    }

    // 验证推拉、标定与拓扑路由500轮零堆分配
    [Fact]
    public async Task HardwareAcquisitionPipeline_RunCycleAsync_ShouldAllocateZeroBytes()
    {
        var relay = new SimulatedRelayPowerModule("pwr.0gc", 4);
        var adc = new SimulatedPolledAdcModule("adc.0gc", 8);
        var push = new SimulatedPushedTelemetryModule("push.0gc", 4);

        adc.ConfigureChannel(0, 5000.0, 20.0);
        adc.ConfigureChannel(1, 1200.0, 30.0);

        var topology = new HardwareTopologyTable(
            slotCapacity: 4,
            powerBindings: [new SlotPowerBinding(0, "pwr.0gc", 0)],
            emergencyBindings: [new EmergencyBreakerBinding("pwr.0gc", 3)],
            sampleBindings:
            [
                new SampleChannelBinding("adc.0gc", 0, 0, 0, new LinearSignalScale(0.001)),
                new SampleChannelBinding("adc.0gc", 1, 0, 1, new LinearSignalScale(0.001)),
                new SampleChannelBinding("push.0gc", 0, 0, 2, new LinearSignalScale(0.1))
            ]);

        await using var engine = BuildPipelineEngine(topology, [relay, adc, push]);
        await engine.StartAsync();

        var control = engine.Services.ResolveRequired<IAgingControlPort>();
        var pipeline = engine.Services.ResolveRequired<IHardwareAcquisitionPipeline>();

        var spec = new AgingSpecification(
            TimeSpan.FromHours(24),
            [
                new TestItemRule("V", 4.8, 5.2, TimeSpan.FromSeconds(5)),
                new TestItemRule("I", 0.9, 1.5, TimeSpan.FromSeconds(5)),
                new TestItemRule("T", 20.0, 75.0, TimeSpan.FromSeconds(5))
            ]);
        await control.StartSessionAsync(0, "DUT-0GC-PIPE", spec);

        var pushedSample = new RawChannelSample(0, 450.0);
        for (var warmup = 0; warmup < 20; warmup++)
        {
            push.EmitSample(pushedSample);
            await pipeline.RunCycleAsync();
        }

        var totalAccepted = 0;
        var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (var iter = 0; iter < 500; iter++)
        {
            push.EmitSample(pushedSample);
            var report = await pipeline.RunCycleAsync();
            totalAccepted += report.IngestReport.AcceptedCount;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        Assert.Equal(0, allocated);
        Assert.Equal(1500, totalAccepted);
    }

    // 装配确定性硬件契约与采集管道内核实例
    private static KernelEngine BuildPipelineEngine(
        HardwareTopologyTable topology,
        IReadOnlyList<IHardwareModule> modules)
    {
        var engine = new KernelEngine();
        const string modPluginId = SimulatedHardwareModulePlugin.DefaultPluginId;

        engine.RegisterPlugin(() => new HardwareRegistryPlugin());
        engine.RegisterPlugin(() => new SimulatedHardwareModulePlugin(modules, modPluginId));
        engine.RegisterPlugin(() => new HardwareInfrastructurePlugin(topology, [modPluginId]));
        engine.RegisterPlugin(() => new AgingApplicationPlugin(
            dependencies: [HardwareInfrastructurePlugin.DefaultPluginId],
            slotCapacity: topology.SlotCapacity));
        engine.RegisterPlugin(() => new HardwarePipelinePlugin(autoPollInterval: null));
        return engine;
    }
}

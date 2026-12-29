using Nancy.Core.Domain.Aging;
using Nancy.Core.Hardware.Modules;
using Nancy.Core.Hardware.Topology;
using Nancy.Plugins.Simulation;

namespace Nancy.Host.Desktop.Runtime;

// 构建多模块分区默认虚拟柜项目画像工厂
public static class DefaultSimulatedProfileFactory
{
    private const int SlotsPerZone = 8;
    private const int ItemsPerSlot = 3;

    // 按容量创建多继电器板与多ADC卡拓扑画像
    public static AgingProjectProfile Create(int slotCapacity = 16)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotCapacity);

        var zoneCount = (slotCapacity + SlotsPerZone - 1) / SlotsPerZone;
        var relayModules = new List<SimulatedRelayPowerModule>(zoneCount);
        var adcModules = new List<SimulatedPolledAdcModule>(zoneCount);
        var allModules = new List<IHardwareModule>(zoneCount * 2 + 1);

        var mainBreaker = new SimulatedRelayPowerModule(
            "sim.breaker.main",
            outputChannelCount: 1,
            supportsEmergencyBreaker: true,
            modelName: "Virtual Main Contactor Breaker");
        allModules.Add(mainBreaker);

        var powerBindings = new List<SlotPowerBinding>(slotCapacity);
        var sampleBindings = new List<SampleChannelBinding>(slotCapacity * ItemsPerSlot);

        var mvToVoltScale = new LinearSignalScale(0.001, 0.0);
        var maToAmpScale = new LinearSignalScale(0.001, 0.0);
        var deciToTempScale = new LinearSignalScale(0.1, 0.0);

        for (var zone = 0; zone < zoneCount; zone++)
        {
            var relayId = $"sim.relay.zone{zone + 1}";
            var adcId = $"sim.adc.zone{zone + 1}";
            var relay = new SimulatedRelayPowerModule(relayId, SlotsPerZone, supportsEmergencyBreaker: false);
            var adc = new SimulatedPolledAdcModule(adcId, SlotsPerZone * ItemsPerSlot);

            relayModules.Add(relay);
            adcModules.Add(adc);
            allModules.Add(relay);
            allModules.Add(adc);

            BindZoneChannels(
                zone,
                slotCapacity,
                relayId,
                adc,
                mvToVoltScale,
                maToAmpScale,
                deciToTempScale,
                powerBindings,
                sampleBindings);
        }

        var topology = new HardwareTopologyTable(
            slotCapacity,
            powerBindings,
            [new EmergencyBreakerBinding("sim.breaker.main", 0)],
            sampleBindings);

        var drillAdapter = new SimulatedTopologyDrillAdapter(topology, adcModules, relayModules, mainBreaker);
        const string pluginId = SimulatedHardwareModulePlugin.DefaultPluginId;

        return new AgingProjectProfile(
            projectName: "NANCY 工业老化框架 (默认多模块虚拟柜画像)",
            testItems: CreateDefaultRules(),
            itemUnits: new Dictionary<string, string>
            {
                ["Voltage"] = "V",
                ["Current"] = "A",
                ["Temperature"] = "°C"
            },
            topology: topology,
            modulePluginIds: [pluginId],
            modulePluginFactories: [() => new SimulatedHardwareModulePlugin(allModules, pluginId)],
            maxSilenceDuration: TimeSpan.FromSeconds(2.5),
            faultDrillController: drillAdapter);
    }

    // 为分区内工位建立物理开关与ADC标定绑定
    private static void BindZoneChannels(
        int zone,
        int slotCapacity,
        string relayId,
        SimulatedPolledAdcModule adc,
        LinearSignalScale voltScale,
        LinearSignalScale ampScale,
        LinearSignalScale tempScale,
        List<SlotPowerBinding> powerBindings,
        List<SampleChannelBinding> sampleBindings)
    {
        var adcId = adc.ModuleDescriptor.ModuleId;
        var baseSlot = zone * SlotsPerZone;
        var countInZone = Math.Min(SlotsPerZone, slotCapacity - baseSlot);

        for (var local = 0; local < countInZone; local++)
        {
            var slotId = baseSlot + local;
            powerBindings.Add(new SlotPowerBinding(slotId, relayId, local));

            var chV = local * ItemsPerSlot;
            var chI = chV + 1;
            var chT = chV + 2;

            // 模拟采集卡输出毫伏、毫安与十分度原始值
            adc.ConfigureChannel(chV, nominalRawValue: 5000.0, rippleRawAmplitude: 40.0);
            adc.ConfigureChannel(chI, nominalRawValue: 1150.0, rippleRawAmplitude: 50.0);
            adc.ConfigureChannel(chT, nominalRawValue: 450.0, rippleRawAmplitude: 12.0);

            sampleBindings.Add(new SampleChannelBinding(adcId, chV, slotId, 0, voltScale));
            sampleBindings.Add(new SampleChannelBinding(adcId, chI, slotId, 1, ampScale));
            sampleBindings.Add(new SampleChannelBinding(adcId, chT, slotId, 2, tempScale));
        }
    }

    // 创建示例画像电压、电流与温度双层规则
    private static TestItemRule[] CreateDefaultRules() =>
    [
        new("Voltage", 4.75, 5.25, TimeSpan.FromSeconds(1.5), 4.20, 5.80),
        new("Current", 0.80, 1.50, TimeSpan.FromSeconds(1.5), 0.10, 2.50),
        new("Temperature", 20.0, 75.0, TimeSpan.FromSeconds(2.0), 0.0, 95.0)
    ];
}

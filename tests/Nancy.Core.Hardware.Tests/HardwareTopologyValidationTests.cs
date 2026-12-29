using Nancy.Core.Hardware.Modules;
using Nancy.Core.Hardware.Pipeline;
using Nancy.Core.Hardware.Registry;
using Nancy.Core.Hardware.Topology;
using Nancy.Plugins.Simulation;

namespace Nancy.Core.Hardware.Tests;

// 硬件拓扑快败校验与多模块电源急停路由测试
public sealed class HardwareTopologyValidationTests
{
    // 验证通道越界、缺失模块与重绑上电前快败
    [Fact]
    public void ValidateAgainstRegistry_ShouldFailFastOnMissingModuleOrChannelOverflow()
    {
        var registry = new HardwareModuleRegistry();
        registry.RegisterModule(new SimulatedRelayPowerModule("relay.8ch", outputChannelCount: 8));
        registry.RegisterModule(new SimulatedPolledAdcModule("adc.4ch", inputChannelCount: 4));

        // 重复绑定同一逻辑工位电源在构建期直接拒绝
        Assert.Throws<InvalidOperationException>(() => new HardwareTopologyTable(
            slotCapacity: 8,
            powerBindings:
            [
                new SlotPowerBinding(0, "relay.8ch", 0),
                new SlotPowerBinding(0, "relay.8ch", 1)
            ],
            emergencyBindings: [new EmergencyBreakerBinding("relay.8ch", 7)],
            sampleBindings: []));

        // 映射超出模块物理通道数的接线在校验拦截
        var overflowTopology = new HardwareTopologyTable(
            slotCapacity: 8,
            powerBindings: [new SlotPowerBinding(0, "relay.8ch", 0)],
            emergencyBindings: [new EmergencyBreakerBinding("relay.8ch", 7)],
            sampleBindings: [new SampleChannelBinding("adc.4ch", physicalChannel: 6, slotId: 0, itemIndex: 0)]);

        Assert.Throws<InvalidOperationException>(() => overflowTopology.ValidateAgainstRegistry(registry));

        // 引用未注册模块标识的拓扑在校验期拦截
        var missingModTopology = new HardwareTopologyTable(
            slotCapacity: 8,
            powerBindings: [new SlotPowerBinding(0, "relay.missing", 0)],
            emergencyBindings: [new EmergencyBreakerBinding("relay.8ch", 7)],
            sampleBindings: []);

        Assert.Throws<InvalidOperationException>(() => missingModTopology.ValidateAgainstRegistry(registry));
    }

    // 验证多模块分区路由、离线拒合闸与双区急停
    [Fact]
    public async Task HardwarePowerRouter_ShouldRouteAcrossModulesAndTripAllZoneBreakers()
    {
        var registry = new HardwareModuleRegistry();
        var relayZoneA = new SimulatedRelayPowerModule("relay.A", outputChannelCount: 4);
        var relayZoneB = new SimulatedRelayPowerModule("relay.B", outputChannelCount: 4);
        registry.RegisterModule(relayZoneA);
        registry.RegisterModule(relayZoneB);

        var topology = new HardwareTopologyTable(
            slotCapacity: 8,
            powerBindings:
            [
                new SlotPowerBinding(slotId: 1, "relay.A", physicalChannel: 2),
                new SlotPowerBinding(slotId: 5, "relay.B", physicalChannel: 0)
            ],
            emergencyBindings:
            [
                new EmergencyBreakerBinding("relay.A", physicalChannel: 3),
                new EmergencyBreakerBinding("relay.B", physicalChannel: 3)
            ],
            sampleBindings: []);

        var router = new HardwarePowerRouter(registry, topology);

        await router.PowerOnAsync(1);
        await router.PowerOnAsync(5);
        Assert.True(relayZoneA.IsChannelClosed(2));
        Assert.True(relayZoneB.IsChannelClosed(0));

        // 模块离线时严禁闭合新工位供电
        relayZoneB.SetHealth(HardwareModuleHealth.Offline);
        await Assert.ThrowsAsync<IOException>(() => router.PowerOnAsync(5).AsTask());

        // 分闸失败触发双分区断路器同时脱扣切断
        await router.EmergencyTripAsync(faultedSlotId: 5);
        Assert.True(relayZoneA.IsBreakerTripped);
        Assert.True(relayZoneB.IsBreakerTripped);
        Assert.False(relayZoneA.IsChannelClosed(2));
    }
}

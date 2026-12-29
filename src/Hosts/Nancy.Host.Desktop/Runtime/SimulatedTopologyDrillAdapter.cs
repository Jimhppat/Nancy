using Nancy.Core.Hardware.Modules;
using Nancy.Core.Hardware.Topology;
using Nancy.Plugins.Simulation;

namespace Nancy.Host.Desktop.Runtime;

// 按拓扑反查物理通道注入故障的演练适配器
internal sealed class SimulatedTopologyDrillAdapter : IFaultDrillController
{
    private readonly Dictionary<string, SimulatedPolledAdcModule> _adcById;
    private readonly Dictionary<string, SimulatedRelayPowerModule> _relayById;
    private readonly SimulatedRelayPowerModule _mainBreaker;
    private readonly HardwareTopologyTable _topology;

    // 绑定拓扑表与底层多块虚拟采集及开关板
    public SimulatedTopologyDrillAdapter(
        HardwareTopologyTable topology,
        IEnumerable<SimulatedPolledAdcModule> adcModules,
        IEnumerable<SimulatedRelayPowerModule> relayModules,
        SimulatedRelayPowerModule mainBreaker)
    {
        _topology = topology;
        _mainBreaker = mainBreaker;
        _adcById = adcModules.ToDictionary(m => m.ModuleDescriptor.ModuleId, StringComparer.OrdinalIgnoreCase);
        _relayById = relayModules.ToDictionary(m => m.ModuleDescriptor.ModuleId, StringComparer.OrdinalIgnoreCase);
    }

    public bool IsEmergencyTripped => _mainBreaker.IsBreakerTripped;

    // 复位虚拟总断路器模块的急停脱扣锁死状态
    public void ResetEmergencyTrip() => _mainBreaker.ResetBreaker();

    // 按拓扑定位工位全部物理通道并清除注入故障
    public void RestoreSlotNominal(int slotId)
    {
        foreach (var b in _topology.SampleBindings)
        {
            if (b.SlotId == slotId && _adcById.TryGetValue(b.ModuleId, out var adc))
            {
                adc.ClearChannelFault(b.PhysicalChannel);
            }
        }

        if (TryFindPowerRoute(slotId, out var relay, out var powerCh))
        {
            relay.InjectSwitchOffFailures(powerCh, 0);
        }
    }

    // 向工位电流对应ADC物理通道注入软过流原始码值
    public void InjectSoftFault(int slotId)
    {
        if (TryFindSampleRoute(slotId, itemIndex: 1, out var adc, out var ch))
        {
            adc.InjectRawOverride(ch, 1850.0);
        }
    }

    // 向工位电流对应ADC物理通道注入硬短路原始码值
    public void InjectHardFault(int slotId)
    {
        if (TryFindSampleRoute(slotId, itemIndex: 1, out var adc, out var ch))
        {
            adc.InjectRawOverride(ch, 3200.0);
        }
    }

    // 向工位温度对应ADC物理通道注入传感器断线质量
    public void InjectSensorBreak(int slotId)
    {
        if (TryFindSampleRoute(slotId, itemIndex: 2, out var adc, out var ch))
        {
            adc.SetChannelQuality(ch, RawChannelQuality.SensorOpenOrFault);
        }
    }

    // 将工位关联物理采集通道切换为静默或正常
    public void SetSlotSilent(int slotId, bool isSilent)
    {
        var quality = isSilent ? RawChannelQuality.ChannelSilent : RawChannelQuality.Good;
        foreach (var b in _topology.SampleBindings)
        {
            if (b.SlotId == slotId && _adcById.TryGetValue(b.ModuleId, out var adc))
            {
                adc.SetChannelQuality(b.PhysicalChannel, quality);
            }
        }
    }

    // 向工位绑定的物理继电器通道注入粘连
    public void InjectContactorWeld(int slotId)
    {
        if (TryFindPowerRoute(slotId, out var relay, out var ch))
        {
            relay.InjectSwitchOffFailures(ch, 3);
        }
    }

    // 查找工位指定测试项绑定的物理采集通道
    private bool TryFindSampleRoute(
        int slotId,
        int itemIndex,
        out SimulatedPolledAdcModule adc,
        out int physicalChannel)
    {
        foreach (var b in _topology.SampleBindings)
        {
            if (b.SlotId == slotId && b.ItemIndex == itemIndex &&
                _adcById.TryGetValue(b.ModuleId, out adc!))
            {
                physicalChannel = b.PhysicalChannel;
                return true;
            }
        }

        adc = null!;
        physicalChannel = -1;
        return false;
    }

    // 查找工位绑定的物理继电器模块与通道
    private bool TryFindPowerRoute(
        int slotId,
        out SimulatedRelayPowerModule relay,
        out int physicalChannel)
    {
        foreach (var p in _topology.PowerBindings)
        {
            if (p.SlotId == slotId && _relayById.TryGetValue(p.ModuleId, out relay!))
            {
                physicalChannel = p.PhysicalChannel;
                return true;
            }
        }

        relay = null!;
        physicalChannel = -1;
        return false;
    }
}

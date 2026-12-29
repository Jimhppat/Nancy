using Nancy.Plugins.Simulation;

namespace Nancy.Host.Desktop.Runtime;

// 按板卡拓扑反查通道注入故障的演练器
internal sealed class SimulatedTopologyDrillAdapter(
    IReadOnlyList<SimulatedIoBoard> boards,
    SimulatedBoardTopology topology,
    IReadOnlyList<SimulatedInputBinding> inputBindings) : IFaultDrillController
{
    private readonly SimulatedIoBoard[] _boards = [.. boards];

    public bool IsEmergencyTripped =>
        _boards[topology.EmergencyBreakerAddress.BoardIndex].IsBreakerTripped;

    // 复位总断路器虚拟板卡的急停脱扣状态
    public void ResetEmergencyTrip() =>
        _boards[topology.EmergencyBreakerAddress.BoardIndex].ResetBreaker();

    // 恢复指定工位映射物理通道的额定原始信号
    public void RestoreSlotNominal(int slotId)
    {
        foreach (var b in inputBindings)
        {
            if (b.Target.SlotId == slotId)
            {
                _boards[b.Address.BoardIndex].InjectInputFault(b.Address.ChannelIndex);
            }
        }

        if (topology.TryResolvePowerAddress(slotId, out var pwr))
        {
            _boards[pwr.BoardIndex].InjectSwitchOffFailures(pwr.ChannelIndex, 0);
        }
    }

    // 向工位电流对应板卡通道注入软过流原始值
    public void InjectSoftFault(int slotId)
    {
        if (TryFindInput(slotId, itemIndex: 1, out var addr))
        {
            _boards[addr.BoardIndex].InjectInputFault(addr.ChannelIndex, rawOverride: 1850.0);
        }
    }

    // 向工位电流对应板卡通道注入硬短路原始值
    public void InjectHardFault(int slotId)
    {
        if (TryFindInput(slotId, itemIndex: 1, out var addr))
        {
            _boards[addr.BoardIndex].InjectInputFault(addr.ChannelIndex, rawOverride: 3200.0);
        }
    }

    // 向工位温度对应板卡通道注入传感器断线状态
    public void InjectSensorBreak(int slotId)
    {
        if (TryFindInput(slotId, itemIndex: 2, out var addr))
        {
            _boards[addr.BoardIndex].InjectInputFault(
                addr.ChannelIndex,
                state: SimulatedSignalState.OpenSensor);
        }
    }

    // 将工位关联物理采集通道切换为静默或正常
    public void SetSlotSilent(int slotId, bool isSilent)
    {
        var state = isSilent ? SimulatedSignalState.Silent : SimulatedSignalState.Normal;
        foreach (var b in inputBindings)
        {
            if (b.Target.SlotId == slotId)
            {
                _boards[b.Address.BoardIndex].InjectInputFault(b.Address.ChannelIndex, state: state);
            }
        }
    }

    // 向工位绑定的物理继电器通道预埋触点粘连
    public void InjectContactorWeld(int slotId)
    {
        if (topology.TryResolvePowerAddress(slotId, out var pwr))
        {
            _boards[pwr.BoardIndex].InjectSwitchOffFailures(pwr.ChannelIndex, 3);
        }
    }

    // 查找工位指定测试项对应的虚拟板卡物理地址
    private bool TryFindInput(int slotId, int itemIndex, out SimulatedChannelAddress address)
    {
        foreach (var b in inputBindings)
        {
            if (b.Target.SlotId == slotId && b.Target.ItemIndex == itemIndex)
            {
                address = b.Address;
                return true;
            }
        }

        address = default;
        return false;
    }
}

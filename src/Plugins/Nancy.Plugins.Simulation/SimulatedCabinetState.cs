using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;

namespace Nancy.Plugins.Simulation;

// 定长预分配数组的虚拟老化柜电源状态机
public sealed class SimulatedCabinetState : IAgingSlotPowerPort, ISimulatedCabinetController
{
    public const int DefaultMaxItemsPerSlot = 8;

    private readonly Lock _sync = new();
    private readonly bool[] _powered;
    private readonly bool[] _silent;
    private readonly int[] _powerOffFailures;
    private readonly SimulatedChannelConfig[] _channels;
    private long _scanSequence;
    private bool _emergencyTripped;

    // 按固定工位数与通道上限预分配仿真状态表
    public SimulatedCabinetState(
        int slotCapacity = 64,
        int maxItemsPerSlot = DefaultMaxItemsPerSlot,
        double defaultNominalValue = 5.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotCapacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxItemsPerSlot);

        SlotCapacity = slotCapacity;
        MaxItemsPerSlot = maxItemsPerSlot;
        _powered = new bool[slotCapacity];
        _silent = new bool[slotCapacity];
        _powerOffFailures = new int[slotCapacity];
        _channels = new SimulatedChannelConfig[slotCapacity * maxItemsPerSlot];

        Array.Fill(_channels, new SimulatedChannelConfig(defaultNominalValue));
    }

    public int SlotCapacity { get; }

    public int MaxItemsPerSlot { get; }

    public bool IsEmergencyTripped
    {
        get
        {
            lock (_sync)
            {
                return _emergencyTripped;
            }
        }
    }

    // 查询指定物理工位当前是否处于带电状态
    public bool IsSlotPowered(int slotId)
    {
        EnsureValidSlot(slotId);
        lock (_sync)
        {
            return _powered[slotId];
        }
    }

    // 闭合工位供电回路，总急停未复位时拒绝合闸
    public ValueTask PowerOnAsync(int slotId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureValidSlot(slotId);

        lock (_sync)
        {
            if (_emergencyTripped)
            {
                throw new InvalidOperationException(
                    "Cannot power on slot while master emergency trip is engaged.");
            }

            _powered[slotId] = true;
        }

        return ValueTask.CompletedTask;
    }

    // 切断工位供电回路，支持模拟分闸干扰或粘连
    public ValueTask PowerOffAsync(int slotId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureValidSlot(slotId);

        lock (_sync)
        {
            if (_powerOffFailures[slotId] > 0)
            {
                _powerOffFailures[slotId]--;
                throw new IOException($"Simulated contactor fault on slot '{slotId}'.");
            }

            _powered[slotId] = false;
        }

        return ValueTask.CompletedTask;
    }

    // 触发整柜总急停并瞬间切断全部工位电源
    public ValueTask EmergencyTripAsync(int faultedSlotId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            _emergencyTripped = true;
            Array.Clear(_powered);
        }

        return ValueTask.CompletedTask;
    }

    // 配置指定通道的基准额定值与纹波幅值
    public void ConfigureChannel(int slotId, int itemIndex, double nominalValue, double rippleAmplitude = 0.0)
    {
        var flatIndex = GetFlatChannelIndex(slotId, itemIndex);
        lock (_sync)
        {
            var existing = _channels[flatIndex];
            _channels[flatIndex] = new SimulatedChannelConfig(
                nominalValue,
                rippleAmplitude,
                existing.FaultOverrideValue);
        }
    }

    // 向指定通道注入固定故障值以模拟超限或断线
    public void InjectFaultReading(int slotId, int itemIndex, double faultValue)
    {
        var flatIndex = GetFlatChannelIndex(slotId, itemIndex);
        lock (_sync)
        {
            var existing = _channels[flatIndex];
            _channels[flatIndex] = existing with { FaultOverrideValue = faultValue };
        }
    }

    // 清除指定通道注入的故障读数并恢复正常输出
    public void ClearFaultReading(int slotId, int itemIndex)
    {
        var flatIndex = GetFlatChannelIndex(slotId, itemIndex);
        lock (_sync)
        {
            var existing = _channels[flatIndex];
            _channels[flatIndex] = existing with { FaultOverrideValue = null };
        }
    }

    // 设置指定工位是否处于通信掉线静默状态
    public void SetSlotSilent(int slotId, bool isSilent)
    {
        EnsureValidSlot(slotId);
        lock (_sync)
        {
            _silent[slotId] = isSilent;
        }
    }

    // 注入指定工位后续分闸指令的连续失败次数
    public void InjectPowerOffFailures(int slotId, int failureCount)
    {
        EnsureValidSlot(slotId);
        ArgumentOutOfRangeException.ThrowIfNegative(failureCount);

        lock (_sync)
        {
            _powerOffFailures[slotId] = failureCount;
        }
    }

    // 复位整柜总接触器脱扣锁定状态
    public void ResetEmergencyTrip()
    {
        lock (_sync)
        {
            _emergencyTripped = false;
        }
    }

    // 为带电未静默工位批量生成零分配模拟采样点
    internal int AppendSlotSamples(
        int slotId,
        int itemCount,
        long monotonicTimestamp,
        Span<AgingSamplePoint> destination)
    {
        if ((uint)slotId >= (uint)SlotCapacity || itemCount <= 0)
        {
            return 0;
        }

        lock (_sync)
        {
            if (!_powered[slotId] || _silent[slotId])
            {
                return 0;
            }

            var sequence = ++_scanSequence;
            var limit = Math.Min(Math.Min(itemCount, MaxItemsPerSlot), destination.Length);
            var baseOffset = slotId * MaxItemsPerSlot;

            for (var itemIndex = 0; itemIndex < limit; itemIndex++)
            {
                var cfg = _channels[baseOffset + itemIndex];
                var value = ComputeReading(cfg, sequence, slotId, itemIndex);
                destination[itemIndex] = new AgingSamplePoint(slotId, itemIndex, value, monotonicTimestamp);
            }

            return limit;
        }
    }

    // 计算确定性零分配三角纹波或故障覆盖读数
    private static double ComputeReading(
        in SimulatedChannelConfig config,
        long sequence,
        int slotId,
        int itemIndex)
    {
        if (config.FaultOverrideValue.HasValue)
        {
            return config.FaultOverrideValue.Value;
        }

        if (config.RippleAmplitude == 0.0)
        {
            return config.NominalValue;
        }

        var step = ((sequence + slotId + itemIndex) % 5) - 2;
        return config.NominalValue + (step * 0.5 * config.RippleAmplitude);
    }

    // 校验工位与通道索引并换算为一维数组下标
    private int GetFlatChannelIndex(int slotId, int itemIndex)
    {
        EnsureValidSlot(slotId);
        if ((uint)itemIndex >= (uint)MaxItemsPerSlot)
        {
            throw new ArgumentOutOfRangeException(nameof(itemIndex));
        }

        return (slotId * MaxItemsPerSlot) + itemIndex;
    }

    // 校验物理工位编号未超出虚拟老化柜容量
    private void EnsureValidSlot(int slotId)
    {
        if ((uint)slotId >= (uint)SlotCapacity)
        {
            throw new ArgumentOutOfRangeException(nameof(slotId));
        }
    }
}

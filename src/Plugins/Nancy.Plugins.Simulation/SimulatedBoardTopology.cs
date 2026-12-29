using Nancy.Core.Hardware;

namespace Nancy.Plugins.Simulation;

// 虚拟板卡输入通道映射与工程量换算绑定项
public readonly record struct SimulatedInputBinding(
    SimulatedChannelAddress Address,
    LogicalChannelTarget Target,
    double ScaleFactor = 1.0,
    double Offset = 0.0);

// 虚拟板卡继电器通道到逻辑工位的供电绑定项
public readonly record struct SimulatedPowerBinding(
    int SlotId,
    SimulatedChannelAddress Address);

// 实现框架泛型拓扑契约的虚拟板卡O(1)路由表
public sealed class SimulatedBoardTopology :
    IChannelTopology<SimulatedChannelAddress>,
    ISlotPowerTopology<SimulatedChannelAddress>
{
    private readonly record struct InputEntry(
        bool IsMapped,
        LogicalChannelTarget Target,
        double ScaleFactor,
        double Offset);

    private readonly record struct PowerEntry(
        bool IsMapped,
        SimulatedChannelAddress Address);

    private readonly InputEntry[][] _inputsByBoard;
    private readonly PowerEntry[] _powerBySlot;

    // 按虚拟板卡规格校验边界并预编译查找表
    public SimulatedBoardTopology(
        int slotCapacity,
        IReadOnlyList<SimulatedIoBoard> boards,
        SimulatedChannelAddress emergencyBreakerAddress,
        IEnumerable<SimulatedPowerBinding> powerBindings,
        IEnumerable<SimulatedInputBinding> inputBindings)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotCapacity);
        ArgumentNullException.ThrowIfNull(boards);
        ArgumentNullException.ThrowIfNull(powerBindings);
        ArgumentNullException.ThrowIfNull(inputBindings);

        ValidateOutputAddress(boards, emergencyBreakerAddress);
        EmergencyBreakerAddress = emergencyBreakerAddress;

        _inputsByBoard = new InputEntry[boards.Count][];
        for (var b = 0; b < boards.Count; b++)
        {
            _inputsByBoard[b] = new InputEntry[boards[b].InputChannelCount];
        }

        _powerBySlot = new PowerEntry[slotCapacity];
        foreach (var p in powerBindings)
        {
            if ((uint)p.SlotId >= (uint)slotCapacity)
            {
                throw new ArgumentOutOfRangeException(nameof(powerBindings));
            }

            ValidateOutputAddress(boards, p.Address);
            if (_powerBySlot[p.SlotId].IsMapped)
            {
                throw new InvalidOperationException($"Duplicate power binding on slot '{p.SlotId}'.");
            }

            _powerBySlot[p.SlotId] = new PowerEntry(true, p.Address);
        }

        var count = 0;
        foreach (var item in inputBindings)
        {
            if ((uint)item.Target.SlotId >= (uint)slotCapacity || item.Target.ItemIndex < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(inputBindings));
            }

            ValidateInputAddress(boards, item.Address);
            ref var slotEntry = ref _inputsByBoard[item.Address.BoardIndex][item.Address.ChannelIndex];
            if (slotEntry.IsMapped)
            {
                throw new InvalidOperationException($"Duplicate input address '{item.Address}'.");
            }

            slotEntry = new InputEntry(true, item.Target, item.ScaleFactor, item.Offset);
            count++;
        }

        MappedInputCount = Math.Max(1, count);
    }

    public SimulatedChannelAddress EmergencyBreakerAddress { get; }

    public int MappedInputCount { get; }

    // 解析板卡输入地址对应的逻辑工位坐标
    public bool TryResolveTarget(
        in SimulatedChannelAddress moduleAddress,
        out LogicalChannelTarget target) =>
        TryResolveScaledTarget(in moduleAddress, out target, out _, out _);

    // 解析逻辑工位对应的虚拟板卡继电器输出地址
    public bool TryResolvePowerAddress(
        int slotId,
        out SimulatedChannelAddress moduleAddress)
    {
        if ((uint)slotId < (uint)_powerBySlot.Length && _powerBySlot[slotId].IsMapped)
        {
            moduleAddress = _powerBySlot[slotId].Address;
            return true;
        }

        moduleAddress = default;
        return false;
    }

    // O(1)读取输入通道绑定的坐标及换算参数
    internal bool TryResolveScaledTarget(
        in SimulatedChannelAddress address,
        out LogicalChannelTarget target,
        out double scaleFactor,
        out double offset)
    {
        if ((uint)address.BoardIndex < (uint)_inputsByBoard.Length)
        {
            var boardEntries = _inputsByBoard[address.BoardIndex];
            if ((uint)address.ChannelIndex < (uint)boardEntries.Length &&
                boardEntries[address.ChannelIndex].IsMapped)
            {
                ref readonly var entry = ref boardEntries[address.ChannelIndex];
                target = entry.Target;
                scaleFactor = entry.ScaleFactor;
                offset = entry.Offset;
                return true;
            }
        }

        target = default;
        scaleFactor = 1.0;
        offset = 0.0;
        return false;
    }

    // 校验输出通道地址在虚拟板卡规格边界内
    private static void ValidateOutputAddress(
        IReadOnlyList<SimulatedIoBoard> boards,
        SimulatedChannelAddress address)
    {
        if ((uint)address.BoardIndex >= (uint)boards.Count ||
            (uint)address.ChannelIndex >= (uint)boards[address.BoardIndex].OutputChannelCount)
        {
            throw new InvalidOperationException($"Invalid output address '{address}'.");
        }
    }

    // 校验输入通道地址在虚拟板卡规格边界内
    private static void ValidateInputAddress(
        IReadOnlyList<SimulatedIoBoard> boards,
        SimulatedChannelAddress address)
    {
        if ((uint)address.BoardIndex >= (uint)boards.Count ||
            (uint)address.ChannelIndex >= (uint)boards[address.BoardIndex].InputChannelCount)
        {
            throw new InvalidOperationException($"Invalid input address '{address}'.");
        }
    }
}

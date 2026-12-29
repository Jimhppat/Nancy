using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Hardware;

namespace Nancy.Plugins.Simulation;

// 实现C# 14 ref struct抽象解码契约的虚拟帧解码器
public sealed class SimulatedFrameDecoder : IFrameDecodeStage<SimulatedRawFrame>
{
    private readonly SimulatedBoardTopology _topology;

    // 绑定虚拟板卡预编译通道拓扑表
    public SimulatedFrameDecoder(SimulatedBoardTopology topology)
    {
        ArgumentNullException.ThrowIfNull(topology);
        _topology = topology;
    }

    // 零分配解码栈上原始帧并写入核心采样缓冲
    public int Decode(scoped in SimulatedRawFrame rawFrame, Span<AgingSamplePoint> destination)
    {
        if (destination.IsEmpty)
        {
            return 0;
        }

        var readings = rawFrame.Readings;
        var written = 0;

        for (var i = 0; i < readings.Length && written < destination.Length; i++)
        {
            ref readonly var r = ref readings[i];
            if (r.SignalState == SimulatedSignalState.Silent)
            {
                continue;
            }

            var address = new SimulatedChannelAddress(rawFrame.BoardIndex, r.ChannelIndex);
            if (!_topology.TryResolveScaledTarget(in address, out var target, out var scale, out var offset))
            {
                continue;
            }

            var value = r.SignalState == SimulatedSignalState.OpenSensor
                ? double.NaN
                : Math.FusedMultiplyAdd(r.RawValue, scale, offset);

            destination[written++] = new AgingSamplePoint(
                target.SlotId,
                target.ItemIndex,
                value,
                rawFrame.MonotonicTimestamp);
        }

        return written;
    }
}

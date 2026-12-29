using System.Buffers.Binary;
using Nancy.Core.Application.Aging.Hardware;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;

namespace Nancy.Core.Application.Tests.Aging.Hardware;

// 模块类型A：从站与寄存器寻址结构
internal readonly record struct RegisterAddress(byte SlaveId, ushort Register);

// 模块类型B：CAN标识符与字节偏移寻址结构
internal readonly record struct CanSignalAddress(uint CobId, byte ByteOffset);

// 模块类型B：CAN总线8字节原始报文结构
internal readonly record struct RawCanPacket(uint CobId, ulong Payload, long Timestamp);

// 寄存器寻址模块类型的双向通道拓扑表
internal sealed class RegisterTopology(
    Dictionary<RegisterAddress, LogicalChannelTarget> inputMap,
    Dictionary<int, RegisterAddress> powerMap) :
    IChannelTopology<RegisterAddress>,
    ISlotPowerTopology<RegisterAddress>
{
    // 解析寄存器地址对应的逻辑工位与测试项
    public bool TryResolveTarget(in RegisterAddress moduleAddress, out LogicalChannelTarget target) =>
        inputMap.TryGetValue(moduleAddress, out target);

    // 解析逻辑工位对应的开关线圈寄存器地址
    public bool TryResolvePowerAddress(int slotId, out RegisterAddress moduleAddress) =>
        powerMap.TryGetValue(slotId, out moduleAddress);
}

// 解码栈上字节切片的零分配二进制报文解码段
internal sealed class BinaryPacketDecoder(
    IChannelTopology<RegisterAddress> topology,
    TimeProvider clock) : IFrameDecodeStage<ReadOnlySpan<byte>>
{
    // 解析6字节报文帧并写入有效采样点切片
    public int Decode(scoped in ReadOnlySpan<byte> rawFrame, Span<AgingSamplePoint> destination)
    {
        var ticks = clock.GetTimestamp();
        var written = 0;

        for (var offset = 0; offset + 6 <= rawFrame.Length && written < destination.Length; offset += 6)
        {
            var status = rawFrame[offset + 3];
            if (status == 2)
            {
                continue;
            }

            var addr = new RegisterAddress(
                rawFrame[offset],
                BinaryPrimitives.ReadUInt16BigEndian(rawFrame.Slice(offset + 1, 2)));
            if (!topology.TryResolveTarget(in addr, out var target))
            {
                continue;
            }

            var rawVal = BinaryPrimitives.ReadInt16BigEndian(rawFrame.Slice(offset + 4, 2));
            var engVal = status == 1 ? double.NaN : rawVal * 0.01;
            destination[written++] = new AgingSamplePoint(target.SlotId, target.ItemIndex, engVal, ticks);
        }

        return written;
    }
}

// 读写共用半双工总线的串口模块管道测试桩
internal sealed class HalfDuplexPacketPipeline(
    RegisterTopology topology,
    TimeProvider clock) : IHardwareModule, IAcquisitionPipeline, IAgingSlotPowerPort
{
    private readonly BinaryPacketDecoder _decoder = new(topology, clock);
    private readonly AgingSamplePoint[] _batchScratch = new AgingSamplePoint[8];
    private readonly byte[] _wireFrame = new byte[12];
    private readonly HashSet<RegisterAddress> _closedCoils = [];

    public string ModuleId => "bus.rs485.port1";

    public string ModuleType => "HalfDuplexPacketBus";

    public HardwareModuleHealth Health => HardwareModuleHealth.Online;

    public string PipelineId => "pipeline.rs485.port1";

    // 写入下一轮总线读取的模拟原始字节帧
    public void SetWirePacket(int frameIndex, byte slave, ushort reg, byte status, short rawCode)
    {
        var pos = frameIndex * 6;
        _wireFrame[pos] = slave;
        BinaryPrimitives.WriteUInt16BigEndian(_wireFrame.AsSpan(pos + 1, 2), reg);
        _wireFrame[pos + 3] = status;
        BinaryPrimitives.WriteInt16BigEndian(_wireFrame.AsSpan(pos + 4, 2), rawCode);
    }

    // 启动半双工报文采集管道
    public Task StartAsync(IAgingSampleIngressPort destination, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    // 零分配解码字节流并投递至业务采样入口
    public ValueTask<BatchIngestReport> StepOnceAsync(
        IAgingSampleIngressPort destination,
        CancellationToken cancellationToken = default)
    {
        ReadOnlySpan<byte> span = _wireFrame;
        var count = _decoder.Decode(in span, _batchScratch);
        return count == 0
            ? ValueTask.FromResult(default(BatchIngestReport))
            : destination.IngestBatchAsync(_batchScratch.AsMemory(0, count), cancellationToken);
    }

    // 停止半双工报文采集管道
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    // 释放半双工报文采集管道资源
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    // 按寄存器拓扑闭合对应从站线圈供电
    public ValueTask PowerOnAsync(int slotId, CancellationToken cancellationToken = default)
    {
        if (!topology.TryResolvePowerAddress(slotId, out var coil))
        {
            throw new InvalidOperationException();
        }

        _closedCoils.Add(coil);
        return ValueTask.CompletedTask;
    }

    // 按寄存器拓扑断开对应从站线圈供电
    public ValueTask PowerOffAsync(int slotId, CancellationToken cancellationToken = default)
    {
        if (topology.TryResolvePowerAddress(slotId, out var coil))
        {
            _closedCoils.Remove(coil);
        }

        return ValueTask.CompletedTask;
    }

    // 急停时清空当前总线上全部已闭合从站线圈
    public ValueTask EmergencyTripAsync(int faultedSlotId, CancellationToken cancellationToken = default)
    {
        _closedCoils.Clear();
        return ValueTask.CompletedTask;
    }
}

// CAN报文寻址模块类型的采集拓扑表
internal sealed class SimpleCanTopology(
    Dictionary<CanSignalAddress, LogicalChannelTarget> map) : IChannelTopology<CanSignalAddress>
{
    // 解析CAN标识符与偏移对应的业务工位目标
    public bool TryResolveTarget(in CanSignalAddress moduleAddress, out LogicalChannelTarget target) =>
        map.TryGetValue(moduleAddress, out target);
}

// 解码CAN结构报文的异构模块管道测试桩
internal sealed class CanModulePipeline(
    IChannelTopology<CanSignalAddress> topology) :
    IAcquisitionPipeline,
    IAgingSlotPowerPort,
    IFrameDecodeStage<RawCanPacket>
{
    private readonly AgingSamplePoint[] _scratch = new AgingSamplePoint[4];
    private RawCanPacket _latestPacket;

    public string PipelineId => "pipeline.can.bus0";

    // 更新最新收到的CAN总线8字节报文
    public void ReceiveCanFrame(uint cobId, ushort ch0Raw, ushort ch1Raw, long timestamp)
    {
        var payload = ((ulong)ch1Raw << 16) | ch0Raw;
        _latestPacket = new RawCanPacket(cobId, payload, timestamp);
    }

    // 按字节偏移解码CAN报文负载为采样点
    public int Decode(scoped in RawCanPacket rawFrame, Span<AgingSamplePoint> destination)
    {
        var written = 0;
        for (byte offset = 0; offset <= 2 && written < destination.Length; offset += 2)
        {
            var addr = new CanSignalAddress(rawFrame.CobId, offset);
            if (!topology.TryResolveTarget(in addr, out var target))
            {
                continue;
            }

            var raw = (ushort)((rawFrame.Payload >> (offset * 8)) & 0xFFFFUL);
            destination[written++] = new AgingSamplePoint(
                target.SlotId,
                target.ItemIndex,
                raw * 0.001,
                rawFrame.Timestamp);
        }

        return written;
    }

    // 启动CAN模块采集管道
    public Task StartAsync(IAgingSampleIngressPort destination, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    // 单步解码最新CAN报文帧并投递
    public ValueTask<BatchIngestReport> StepOnceAsync(
        IAgingSampleIngressPort destination,
        CancellationToken cancellationToken = default)
    {
        var count = Decode(in _latestPacket, _scratch);
        return destination.IngestBatchAsync(_scratch.AsMemory(0, count), cancellationToken);
    }

    // 停止CAN模块采集管道
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    // 释放CAN模块采集管道
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    // 模拟CAN电源节点上电指令
    public ValueTask PowerOnAsync(int slotId, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    // 模拟CAN电源节点断电指令
    public ValueTask PowerOffAsync(int slotId, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    // 模拟CAN广播总急停脱扣指令
    public ValueTask EmergencyTripAsync(int faultedSlotId, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
}

namespace Nancy.Plugins.Simulation;

// 虚拟板卡模块类型的板号与通道二维寻址结构
public readonly record struct SimulatedChannelAddress(
    int BoardIndex,
    int ChannelIndex);

// 虚拟板卡单通道模拟信号状态枚举
public enum SimulatedSignalState : byte
{
    // 信号有效并输出原始波形码值
    Normal = 0,

    // 模拟传感器断线开路故障
    OpenSensor = 1,

    // 模拟通道掉线无数据返回
    Silent = 2
}

// 虚拟板卡产出的单物理通道原始读数结构
public readonly record struct SimulatedRawReading(
    int ChannelIndex,
    double RawValue,
    SimulatedSignalState SignalState);

// 仅驻留栈上的虚拟板卡批量原始采集帧结构
public readonly ref struct SimulatedRawFrame(
    int boardIndex,
    long monotonicTimestamp,
    ReadOnlySpan<SimulatedRawReading> readings)
{
    public int BoardIndex { get; } = boardIndex;

    public long MonotonicTimestamp { get; } = monotonicTimestamp;

    public ReadOnlySpan<SimulatedRawReading> Readings { get; } = readings;
}

namespace Nancy.Core.Hardware.Modules;

// 硬件模块产出的零分配单通道原始采样值结构
public readonly record struct RawChannelSample(
    int PhysicalChannel,
    double RawValue,
    RawChannelQuality Quality = RawChannelQuality.Good,
    long MonotonicTimestamp = 0);

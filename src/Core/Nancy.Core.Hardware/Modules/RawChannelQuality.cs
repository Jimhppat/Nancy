namespace Nancy.Core.Hardware.Modules;

// 硬件物理采集通道单点原始信号质量等级
public enum RawChannelQuality : byte
{
    // 原始信号有效，可经标定换算为工程物理量
    Good = 0,

    // 传感器断线、开路或量程溢出等硬件采集异常
    SensorOpenOrFault = 1,

    // 通道无响应，不产点交由看门狗判定失联
    ChannelSilent = 2
}

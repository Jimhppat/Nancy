namespace Nancy.Core.Hardware.Modules;

// 硬件模块支持的采集与控制能力位标志
[Flags]
public enum HardwareModuleCapabilities
{
    // 未声明任何硬件输入输出能力
    None = 0,

    // 支持由框架管道主动轮询批量拉取通道采样
    PolledAcquisition = 1,

    // 支持由模块主动向框架环形缓冲推入采样
    PushedAcquisition = 2,

    // 支持按物理输出通道闭合或切断工位供电
    PowerSwitching = 4,

    // 支持触发总接触器或分区断路器脱扣急停
    EmergencyBreaker = 8
}

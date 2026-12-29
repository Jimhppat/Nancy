namespace Nancy.Core.Application.Aging.Models;

// 热路径单点采样无异常录入结果状态码
public enum SampleIngestStatus
{
    // 采样有效且工位维持运行态
    Accepted,

    // 触发被测品不良并已执行保护断电
    TriggeredFailure,

    // 触发传感器异常并已执行设备故障断电
    TriggeredDeviceFault,

    // 工位未挂载运行态会话而被安全忽略
    IgnoredInactive,

    // 工位编号超出机台定长物理通道范围
    InvalidSlotId,

    // 测试项索引超出当前老化规格范围
    InvalidItemIndex,

    // 采样单调时间戳早于起点或发生回退
    TimestampRegression,

    // 工位处于硬件断电故障锁死态拒绝采样
    SlotFaultLocked
}

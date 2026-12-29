namespace Nancy.Core.Domain.Aging;

// 老化异常断电触发类别
public enum AgingFaultKind
{
    // 软阈值连续超限达到防抖时长
    SoftLimitTimeout,

    // 触碰安全硬极限零延迟瞬断
    HardLimitInstantTrip,

    // 传感器断线或非有限数值读数
    SensorInvalidReading,

    // 采样看门狗通信静默失联超时
    SampleSilenceTimeout
}

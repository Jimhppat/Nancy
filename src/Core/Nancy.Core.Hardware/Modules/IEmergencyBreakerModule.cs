namespace Nancy.Core.Hardware.Modules;

// 控制整柜或分区脱扣的安全急停模块契约
public interface IEmergencyBreakerModule : IHardwareModule
{
    // 触发指定物理急停通道脱扣切断主电源回路
    ValueTask TripBreakerAsync(
        int physicalChannel,
        int faultedSlotId,
        CancellationToken cancellationToken = default);
}

namespace Nancy.Core.Application.Aging.Ports;

// 工位供电通断与整机总急停硬件控制输出端口
public interface IAgingSlotPowerPort
{
    // 闭合指定工位供电或负载回路
    ValueTask PowerOnAsync(int slotId, CancellationToken cancellationToken = default);

    // 切断指定工位供电或负载回路
    ValueTask PowerOffAsync(int slotId, CancellationToken cancellationToken = default);

    // 单工位分闸失败时触发整柜总电源脱扣急停
    ValueTask EmergencyTripAsync(int faultedSlotId, CancellationToken cancellationToken = default);
}

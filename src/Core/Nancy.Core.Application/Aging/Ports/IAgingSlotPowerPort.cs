namespace Nancy.Core.Application.Aging.Ports;

// 工位供电与负载通断硬件控制输出端口
public interface IAgingSlotPowerPort
{
    // 闭合指定工位供电或负载回路
    ValueTask PowerOnAsync(int slotId, CancellationToken cancellationToken = default);

    // 切断指定工位供电或负载回路
    ValueTask PowerOffAsync(int slotId, CancellationToken cancellationToken = default);
}

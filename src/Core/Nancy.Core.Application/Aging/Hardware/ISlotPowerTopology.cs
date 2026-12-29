namespace Nancy.Core.Application.Aging.Hardware;

// 逻辑工位供电解析为模块寻址的拓扑契约
public interface ISlotPowerTopology<TAddress>
{
    // 按工位号解析对应开关模块的内部寻址
    bool TryResolvePowerAddress(int slotId, out TAddress moduleAddress);
}

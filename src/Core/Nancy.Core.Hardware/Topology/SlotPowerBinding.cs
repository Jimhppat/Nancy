namespace Nancy.Core.Hardware.Topology;

// 逻辑工位供电到开关模块物理通道的映射
public sealed class SlotPowerBinding
{
    // 绑定逻辑工位号与开关模块物理输出通道
    public SlotPowerBinding(int slotId, string moduleId, int physicalChannel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slotId);
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentOutOfRangeException.ThrowIfNegative(physicalChannel);

        SlotId = slotId;
        ModuleId = moduleId.Trim();
        PhysicalChannel = physicalChannel;
    }

    public int SlotId { get; }

    public string ModuleId { get; }

    public int PhysicalChannel { get; }
}

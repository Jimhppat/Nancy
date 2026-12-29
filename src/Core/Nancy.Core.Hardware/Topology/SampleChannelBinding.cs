namespace Nancy.Core.Hardware.Topology;

// 物理输入通道到业务工位测试项的映射项
public sealed class SampleChannelBinding
{
    // 绑定模块物理输入通道、目标工位测试项与标定
    public SampleChannelBinding(
        string moduleId,
        int physicalChannel,
        int slotId,
        int itemIndex,
        LinearSignalScale? scale = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentOutOfRangeException.ThrowIfNegative(physicalChannel);
        ArgumentOutOfRangeException.ThrowIfNegative(slotId);
        ArgumentOutOfRangeException.ThrowIfNegative(itemIndex);

        var resolvedScale = scale ?? LinearSignalScale.Identity;
        if (!double.IsFinite(resolvedScale.Gain) || !double.IsFinite(resolvedScale.Offset))
        {
            throw new ArgumentException("LinearSignalScale Gain and Offset must be finite.", nameof(scale));
        }

        ModuleId = moduleId.Trim();
        PhysicalChannel = physicalChannel;
        SlotId = slotId;
        ItemIndex = itemIndex;
        Scale = resolvedScale;
    }

    public string ModuleId { get; }

    public int PhysicalChannel { get; }

    public int SlotId { get; }

    public int ItemIndex { get; }

    public LinearSignalScale Scale { get; }
}

namespace Nancy.Core.Hardware.Topology;

// 急停脱扣信号到安全模块物理通道的映射
public sealed class EmergencyBreakerBinding
{
    // 绑定安全断路器模块标识与物理通道号
    public EmergencyBreakerBinding(string moduleId, int physicalChannel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentOutOfRangeException.ThrowIfNegative(physicalChannel);

        ModuleId = moduleId.Trim();
        PhysicalChannel = physicalChannel;
    }

    public string ModuleId { get; }

    public int PhysicalChannel { get; }
}

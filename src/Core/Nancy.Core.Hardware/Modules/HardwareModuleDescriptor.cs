namespace Nancy.Core.Hardware.Modules;

// 硬件功能模块的唯一标识与物理通道规格描述
public sealed class HardwareModuleDescriptor
{
    // 校验并封装模块标识、型号、能力与通道容量
    public HardwareModuleDescriptor(
        string moduleId,
        string modelName,
        HardwareModuleCapabilities capabilities,
        int inputChannelCount,
        int outputChannelCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelName);
        ArgumentOutOfRangeException.ThrowIfNegative(inputChannelCount);
        ArgumentOutOfRangeException.ThrowIfNegative(outputChannelCount);

        ModuleId = moduleId.Trim();
        ModelName = modelName.Trim();
        Capabilities = capabilities;
        InputChannelCount = inputChannelCount;
        OutputChannelCount = outputChannelCount;
    }

    public string ModuleId { get; }

    public string ModelName { get; }

    public HardwareModuleCapabilities Capabilities { get; }

    public int InputChannelCount { get; }

    public int OutputChannelCount { get; }
}

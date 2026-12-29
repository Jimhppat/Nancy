namespace Nancy.Core.Hardware.Modules;

// 按物理通道控制供电通断的开关模块契约
public interface IPowerSwitchModule : IHardwareModule
{
    // 闭合指定物理输出通道电源或负载回路
    ValueTask SwitchOnAsync(int physicalChannel, CancellationToken cancellationToken = default);

    // 切断指定物理输出通道电源或负载回路
    ValueTask SwitchOffAsync(int physicalChannel, CancellationToken cancellationToken = default);
}

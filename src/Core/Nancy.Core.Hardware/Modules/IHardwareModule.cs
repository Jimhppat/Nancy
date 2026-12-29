namespace Nancy.Core.Hardware.Modules;

// 接入框架的所有硬件功能模块基础契约
public interface IHardwareModule
{
    // 模块静态标识与物理输入输出通道规格
    HardwareModuleDescriptor ModuleDescriptor { get; }

    // 模块当前实时在线与健康状态
    HardwareModuleHealth Health { get; }
}

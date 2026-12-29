namespace Nancy.Core.Application.Aging.Hardware;

// 接入框架的所有硬件功能模块基础身份契约
public interface IHardwareModule
{
    // 模块在当前机台拓扑中的唯一标识
    string ModuleId { get; }

    // 模块类型标识（如串口总线、CAN或板卡类型）
    string ModuleType { get; }

    // 模块当前实时在线与健康状态
    HardwareModuleHealth Health { get; }
}

namespace Nancy.Core.Application.Aging.Hardware;

// 硬件功能模块运行期通信与在线健康状态
public enum HardwareModuleHealth
{
    // 模块未连接或总线通信完全中断
    Offline = 0,

    // 模块通信与通道整体工作正常
    Online = 1,

    // 模块在线但存在局部告警或通信降级
    Degraded = 2,

    // 模块发生硬件级故障且不可继续受控
    Faulted = 3
}

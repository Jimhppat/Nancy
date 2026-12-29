using System.Diagnostics.CodeAnalysis;
using Nancy.Core.Hardware.Modules;

namespace Nancy.Core.Hardware.Registry;

// 管理全机台已装载硬件功能模块的注册表契约
public interface IHardwareModuleRegistry
{
    // 当前已注册硬件功能模块只读列表
    IReadOnlyList<IHardwareModule> Modules { get; }

    // 注册硬件模块并返回热路径零分配整数句柄
    int RegisterModule(IHardwareModule module);

    // 按模块标识查找硬件模块及其热路径整数句柄
    bool TryGetModule(
        string moduleId,
        [NotNullWhen(true)] out IHardwareModule? module,
        out int moduleHandle);

    // 按整数句柄快速寻址已注册的硬件模块实例
    IHardwareModule GetByHandle(int moduleHandle);
}

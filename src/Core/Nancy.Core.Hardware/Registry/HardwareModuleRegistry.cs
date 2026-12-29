using System.Diagnostics.CodeAnalysis;
using Nancy.Core.Hardware.Modules;

namespace Nancy.Core.Hardware.Registry;

// 线程安全的硬件模块注册与整数句柄分配表
public sealed class HardwareModuleRegistry : IHardwareModuleRegistry
{
    private readonly Lock _sync = new();
    private readonly List<IHardwareModule> _modules = [];
    private readonly Dictionary<string, int> _handlesById = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<IHardwareModule> Modules
    {
        get
        {
            lock (_sync)
            {
                return [.. _modules];
            }
        }
    }

    // 注册硬件模块并校验标识唯一性，返回句柄下标
    public int RegisterModule(IHardwareModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        var moduleId = module.ModuleDescriptor.ModuleId;

        lock (_sync)
        {
            if (_handlesById.ContainsKey(moduleId))
            {
                throw new InvalidOperationException(
                    $"Hardware module '{moduleId}' is already registered.");
            }

            var handle = _modules.Count;
            _modules.Add(module);
            _handlesById[moduleId] = handle;
            return handle;
        }
    }

    // 按模块标识查找硬件模块实例与整数句柄
    public bool TryGetModule(
        string moduleId,
        [NotNullWhen(true)] out IHardwareModule? module,
        out int moduleHandle)
    {
        if (string.IsNullOrWhiteSpace(moduleId))
        {
            module = null;
            moduleHandle = -1;
            return false;
        }

        lock (_sync)
        {
            if (_handlesById.TryGetValue(moduleId.Trim(), out moduleHandle))
            {
                module = _modules[moduleHandle];
                return true;
            }
        }

        module = null;
        moduleHandle = -1;
        return false;
    }

    // 按预编译整数句柄直接按数组下标读取模块
    public IHardwareModule GetByHandle(int moduleHandle)
    {
        lock (_sync)
        {
            if ((uint)moduleHandle >= (uint)_modules.Count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(moduleHandle),
                    $"Module handle '{moduleHandle}' is out of range.");
            }

            return _modules[moduleHandle];
        }
    }
}

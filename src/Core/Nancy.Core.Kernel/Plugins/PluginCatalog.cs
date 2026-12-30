using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Plugins;

// 线程安全的插件登记表及其依赖拓扑顺序
internal sealed class PluginCatalog
{
    private readonly Lock _sync = new();
    private readonly List<PluginRegistration> _registrations = [];
    private readonly Dictionary<string, PluginRegistration> _registrationMap = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<PluginRegistration>? _startupOrder;

    // 登记插件，顺序解析成功后禁止追加
    public void Add(PluginRegistration registration, Action ensureAccepting)
    {
        lock (_sync)
        {
            // 加锁后复核，避免与内核销毁竞态漏销毁
            ensureAccepting();

            if (_startupOrder is not null)
            {
                throw new InvalidOperationException("Cannot register plugins after the kernel has started.");
            }

            if (!_registrationMap.TryAdd(registration.Descriptor.Id, registration))
            {
                throw new InvalidOperationException(
                    $"Plugin '{registration.Descriptor.Id}' is already registered.");
            }

            _registrations.Add(registration);
        }
    }

    // 按插件标识查找登记项，不存在则抛异常
    public PluginRegistration GetRequired(string pluginId)
    {
        lock (_sync)
        {
            if (_registrationMap.TryGetValue(pluginId.Trim(), out var registration))
            {
                return registration;
            }
        }

        throw new KeyNotFoundException($"Plugin '{pluginId}' is not registered.");
    }

    // 按当前描述解析拓扑正序，校验通过后冻结登记表
    public IReadOnlyList<PluginRegistration> ResolveStartupOrder(Func<Type, int> countHostProvided)
    {
        lock (_sync)
        {
            var descriptors = _registrations.Select(item => item.Descriptor).ToArray();
            var sorted = PluginDependencyResolver.ResolveStartupOrder(descriptors, countHostProvided);

            _startupOrder = [.. sorted.Select(descriptor => _registrationMap[descriptor.Id])];
            return _startupOrder;
        }
    }

    // 取最近解析的拓扑正序，从未解析则取登记顺序
    public IReadOnlyList<PluginRegistration> GetLifecycleOrder()
    {
        lock (_sync)
        {
            return _startupOrder ?? [.. _registrations];
        }
    }

    // 按拓扑正序取目标及其已初始化过的传递下游
    public List<PluginRegistration> CollectRebuildTargets(PluginRegistration target)
    {
        var ordered = GetLifecycleOrder();
        var dependentIds = PluginDependencyResolver.CollectTransitiveDependentIds(
            ordered.Select(item => item.Descriptor),
            target.Descriptor);

        return
        [
            target,
            .. ordered.Where(item =>
                dependentIds.Contains(item.Descriptor.Id) && item.State != PluginState.Registered),
        ];
    }
}

using System.Runtime.ExceptionServices;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Hardware.Modules;
using Nancy.Core.Hardware.Registry;
using Nancy.Core.Hardware.Topology;

namespace Nancy.Core.Hardware.Pipeline;

// 按拓扑表将开关电与急停分发至多模块
public sealed class HardwarePowerRouter : IAgingSlotPowerPort
{
    private readonly record struct PowerRoute(
        IPowerSwitchModule? Module,
        int PhysicalChannel);

    private readonly record struct BreakerRoute(
        IEmergencyBreakerModule Module,
        int PhysicalChannel);

    private readonly PowerRoute[] _slotRoutes;
    private readonly BreakerRoute[] _breakerRoutes;

    // 预编译逻辑工位与急停到物理模块的路由
    public HardwarePowerRouter(
        IHardwareModuleRegistry registry,
        HardwareTopologyTable topology)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(topology);

        topology.ValidateAgainstRegistry(registry);

        _slotRoutes = new PowerRoute[topology.SlotCapacity];
        foreach (var power in topology.PowerBindings)
        {
            registry.TryGetModule(power.ModuleId, out var module, out _);
            _slotRoutes[power.SlotId] = new PowerRoute(
                (IPowerSwitchModule)module!,
                power.PhysicalChannel);
        }

        _breakerRoutes = new BreakerRoute[topology.EmergencyBindings.Count];
        for (var i = 0; i < topology.EmergencyBindings.Count; i++)
        {
            var binding = topology.EmergencyBindings[i];
            registry.TryGetModule(binding.ModuleId, out var module, out _);
            _breakerRoutes[i] = new BreakerRoute(
                (IEmergencyBreakerModule)module!,
                binding.PhysicalChannel);
        }
    }

    // 校验开关模块在线状态并闭合对应通道
    public ValueTask PowerOnAsync(int slotId, CancellationToken cancellationToken = default)
    {
        ref readonly var route = ref GetValidatedSlotRoute(slotId);
        if (route.Module!.Health is HardwareModuleHealth.Offline or HardwareModuleHealth.Faulted)
        {
            throw new IOException(
                $"Power module '{route.Module.ModuleDescriptor.ModuleId}' for slot '{slotId}' is {route.Module.Health}.");
        }

        return route.Module.SwitchOnAsync(route.PhysicalChannel, cancellationToken);
    }

    // 路由至目标开关模块切断对应物理通道
    public ValueTask PowerOffAsync(int slotId, CancellationToken cancellationToken = default)
    {
        ref readonly var route = ref GetValidatedSlotRoute(slotId);
        return route.Module!.SwitchOffAsync(route.PhysicalChannel, cancellationToken);
    }

    // 联动全部已绑定断路器模块执行急停脱扣
    public async ValueTask EmergencyTripAsync(
        int faultedSlotId,
        CancellationToken cancellationToken = default)
    {
        List<Exception>? errors = null;

        for (var i = 0; i < _breakerRoutes.Length; i++)
        {
            var breaker = _breakerRoutes[i];
            try
            {
                await breaker.Module
                    .TripBreakerAsync(breaker.PhysicalChannel, faultedSlotId, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                errors ??= [];
                errors.Add(ex);
            }
        }

        if (errors is null || errors.Count == 0)
        {
            return;
        }

        if (errors.Count == 1)
        {
            ExceptionDispatchInfo.Capture(errors[0]).Throw();
        }

        throw new AggregateException(errors);
    }

    // O(1)读取工位绑定的开关模块路由，未接线直接拒绝
    private ref readonly PowerRoute GetValidatedSlotRoute(int slotId)
    {
        if ((uint)slotId >= (uint)_slotRoutes.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slotId),
                $"SlotId '{slotId}' is outside router capacity [0, {_slotRoutes.Length - 1}].");
        }

        ref readonly var route = ref _slotRoutes[slotId];
        if (route.Module is null)
        {
            throw new InvalidOperationException(
                $"Slot '{slotId}' has no SlotPowerBinding configured in HardwareTopologyTable.");
        }

        return ref route;
    }
}

using Nancy.Core.Hardware.Modules;
using Nancy.Core.Hardware.Registry;

namespace Nancy.Core.Hardware.Topology;

// 描述物理模块通道与业务工位映射拓扑表
public sealed class HardwareTopologyTable
{
    // 构建并执行静态唯一性校验的拓扑路由表
    public HardwareTopologyTable(
        int slotCapacity,
        IEnumerable<SlotPowerBinding> powerBindings,
        IEnumerable<EmergencyBreakerBinding> emergencyBindings,
        IEnumerable<SampleChannelBinding> sampleBindings)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotCapacity);
        ArgumentNullException.ThrowIfNull(powerBindings);
        ArgumentNullException.ThrowIfNull(emergencyBindings);
        ArgumentNullException.ThrowIfNull(sampleBindings);

        SlotCapacity = slotCapacity;
        PowerBindings = [.. powerBindings];
        EmergencyBindings = [.. emergencyBindings];
        SampleBindings = [.. sampleBindings];

        ValidateStaticConstraints();
    }

    public int SlotCapacity { get; }

    public IReadOnlyList<SlotPowerBinding> PowerBindings { get; }

    public IReadOnlyList<EmergencyBreakerBinding> EmergencyBindings { get; }

    public IReadOnlyList<SampleChannelBinding> SampleBindings { get; }

    // 上电前对照已注册模块执行快败接线校验
    public void ValidateAgainstRegistry(IHardwareModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        foreach (var power in PowerBindings)
        {
            ValidatePowerBinding(registry, power);
        }

        foreach (var breaker in EmergencyBindings)
        {
            ValidateEmergencyBinding(registry, breaker);
        }

        foreach (var sample in SampleBindings)
        {
            ValidateSampleBinding(registry, sample);
        }
    }

    // 校验拓扑表自身的工位容量边界与绑定冲突
    private void ValidateStaticConstraints()
    {
        if (EmergencyBindings.Count == 0)
        {
            throw new InvalidOperationException(
                "HardwareTopologyTable requires at least one EmergencyBreakerBinding.");
        }

        var assignedPowerSlots = new HashSet<int>();
        foreach (var power in PowerBindings)
        {
            if (power.SlotId >= SlotCapacity)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(PowerBindings),
                    $"Power binding slot '{power.SlotId}' exceeds capacity '{SlotCapacity}'.");
            }

            if (!assignedPowerSlots.Add(power.SlotId))
            {
                throw new InvalidOperationException(
                    $"Duplicate power binding detected for slot '{power.SlotId}'.");
            }
        }

        var assignedInputs = new HashSet<(string, int)>();
        var assignedTargets = new HashSet<(int, int)>();
        foreach (var sample in SampleBindings)
        {
            if (sample.SlotId >= SlotCapacity)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(SampleBindings),
                    $"Sample binding slot '{sample.SlotId}' exceeds capacity '{SlotCapacity}'.");
            }

            var inputKey = (sample.ModuleId.ToUpperInvariant(), sample.PhysicalChannel);
            if (!assignedInputs.Add(inputKey))
            {
                throw new InvalidOperationException(
                    $"Duplicate physical input binding '{sample.ModuleId}:{sample.PhysicalChannel}'.");
            }

            if (!assignedTargets.Add((sample.SlotId, sample.ItemIndex)))
            {
                throw new InvalidOperationException(
                    $"Duplicate target binding for slot '{sample.SlotId}', item '{sample.ItemIndex}'.");
            }
        }
    }

    // 校验工位电源绑定对应的开关模块与输出通道
    private static void ValidatePowerBinding(
        IHardwareModuleRegistry registry,
        SlotPowerBinding binding)
    {
        if (!registry.TryGetModule(binding.ModuleId, out var module, out _))
        {
            throw new InvalidOperationException(
                $"Power module '{binding.ModuleId}' for slot '{binding.SlotId}' is not registered.");
        }

        if (module is not IPowerSwitchModule)
        {
            throw new InvalidOperationException(
                $"Module '{binding.ModuleId}' does not implement IPowerSwitchModule.");
        }

        if (binding.PhysicalChannel >= module.ModuleDescriptor.OutputChannelCount)
        {
            throw new InvalidOperationException(
                $"Output channel '{binding.PhysicalChannel}' exceeds '{binding.ModuleId}' capacity.");
        }
    }

    // 校验总急停绑定对应的安全断路器模块与通道
    private static void ValidateEmergencyBinding(
        IHardwareModuleRegistry registry,
        EmergencyBreakerBinding binding)
    {
        if (!registry.TryGetModule(binding.ModuleId, out var module, out _))
        {
            throw new InvalidOperationException(
                $"Emergency breaker module '{binding.ModuleId}' is not registered.");
        }

        if (module is not IEmergencyBreakerModule)
        {
            throw new InvalidOperationException(
                $"Module '{binding.ModuleId}' does not implement IEmergencyBreakerModule.");
        }

        if (binding.PhysicalChannel >= module.ModuleDescriptor.OutputChannelCount)
        {
            throw new InvalidOperationException(
                $"Breaker channel '{binding.PhysicalChannel}' exceeds '{binding.ModuleId}' capacity.");
        }
    }

    // 校验采集绑定对应的模块能力与通道边界
    private static void ValidateSampleBinding(
        IHardwareModuleRegistry registry,
        SampleChannelBinding binding)
    {
        if (!registry.TryGetModule(binding.ModuleId, out var module, out _))
        {
            throw new InvalidOperationException(
                $"Acquisition module '{binding.ModuleId}' is not registered.");
        }

        if (module is not IPolledAcquisitionModule and not IPushedAcquisitionModule)
        {
            throw new InvalidOperationException(
                $"Module '{binding.ModuleId}' is neither polled nor pushed acquisition module.");
        }

        if (binding.PhysicalChannel >= module.ModuleDescriptor.InputChannelCount)
        {
            throw new InvalidOperationException(
                $"Input channel '{binding.PhysicalChannel}' exceeds '{binding.ModuleId}' capacity.");
        }
    }
}

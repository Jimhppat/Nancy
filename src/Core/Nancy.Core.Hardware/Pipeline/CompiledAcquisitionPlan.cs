using Nancy.Core.Hardware.Modules;
using Nancy.Core.Hardware.Registry;
using Nancy.Core.Hardware.Topology;

namespace Nancy.Core.Hardware.Pipeline;

// 预编译的单物理采集通道O(1)标定路由表项
internal readonly record struct CompiledChannelRoute(
    bool IsMapped,
    int SlotId,
    int ItemIndex,
    LinearSignalScale Scale);

// 预编译的轮询型采集模块调度计划项
internal readonly record struct PolledModuleEntry(
    int ModuleHandle,
    IPolledAcquisitionModule Module,
    int InputChannelCount);

// 预编译的推流型采集模块绑定项
internal readonly record struct PushedModuleEntry(
    int ModuleHandle,
    IPushedAcquisitionModule Module);

// 开机预编译为定长数组的采集路由计划
internal sealed class CompiledAcquisitionPlan
{
    // 将声明式拓扑与注册表编译为O(1)定长查找数组
    public CompiledAcquisitionPlan(
        IHardwareModuleRegistry registry,
        HardwareTopologyTable topology)
    {
        topology.ValidateAgainstRegistry(registry);

        var modules = registry.Modules;
        RoutesByModuleHandle = new CompiledChannelRoute[modules.Count][];

        var polled = new List<PolledModuleEntry>();
        var pushed = new List<PushedModuleEntry>();
        var maxInputChannels = 1;

        for (var handle = 0; handle < modules.Count; handle++)
        {
            var module = modules[handle];
            var inputCount = module.ModuleDescriptor.InputChannelCount;
            RoutesByModuleHandle[handle] = inputCount > 0
                ? new CompiledChannelRoute[inputCount]
                : [];

            if (inputCount > maxInputChannels)
            {
                maxInputChannels = inputCount;
            }

            if (module is IPolledAcquisitionModule polledMod && inputCount > 0)
            {
                polled.Add(new PolledModuleEntry(handle, polledMod, inputCount));
            }

            if (module is IPushedAcquisitionModule pushedMod && inputCount > 0)
            {
                pushed.Add(new PushedModuleEntry(handle, pushedMod));
            }
        }

        foreach (var binding in topology.SampleBindings)
        {
            registry.TryGetModule(binding.ModuleId, out _, out var handle);
            RoutesByModuleHandle[handle][binding.PhysicalChannel] = new CompiledChannelRoute(
                IsMapped: true,
                binding.SlotId,
                binding.ItemIndex,
                binding.Scale);
        }

        PolledModules = [.. polled];
        PushedModules = [.. pushed];
        MaxModuleInputChannels = maxInputChannels;
        TotalMappedChannels = Math.Max(1, topology.SampleBindings.Count);
    }

    public CompiledChannelRoute[][] RoutesByModuleHandle { get; }

    public PolledModuleEntry[] PolledModules { get; }

    public PushedModuleEntry[] PushedModules { get; }

    public int MaxModuleInputChannels { get; }

    public int TotalMappedChannels { get; }
}

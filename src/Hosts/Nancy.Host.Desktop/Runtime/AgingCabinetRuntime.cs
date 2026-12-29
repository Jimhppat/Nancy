using Nancy.Core.Abstractions.Events;
using Nancy.Core.Application.Aging.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Hardware.Pipeline;
using Nancy.Core.Hardware.Plugins;
using Nancy.Core.Hardware.Registry;
using Nancy.Core.Kernel;
using Nancy.Plugins.Scheduler;
using Nancy.Plugins.Storage;

namespace Nancy.Host.Desktop.Runtime;

// 按项目画像装配微内核与管道的宿主运行时
public sealed class AgingCabinetRuntime : IAsyncDisposable
{
    private readonly KernelEngine _engine;
    private int _started;
    private int _disposed;

    // 按项目画像装载模块、拓扑与0GC采集管道
    public AgingCabinetRuntime(
        AgingCabinetHostOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        Options = options ?? new AgingCabinetHostOptions();
        var profile = Options.Profile;
        var clock = timeProvider ?? TimeProvider.System;
        _engine = new KernelEngine();

        _engine.RegisterPlugin(() => new LocalStoragePlugin(Options.StorageDirectory));
        _engine.RegisterPlugin(() => new HardwareRegistryPlugin());

        foreach (var moduleFactory in profile.ModulePluginFactories)
        {
            _engine.RegisterPlugin(moduleFactory);
        }

        _engine.RegisterPlugin(() => new HardwareInfrastructurePlugin(
            profile.Topology,
            profile.ModulePluginIds));
        _engine.RegisterPlugin(() => new AgingApplicationPlugin(
            dependencies: [LocalStoragePlugin.DefaultPluginId, HardwareInfrastructurePlugin.DefaultPluginId],
            timeProvider: clock,
            slotCapacity: profile.Topology.SlotCapacity));
        _engine.RegisterPlugin(() => new HardwarePipelinePlugin(
            autoPollInterval: Options.EnableAutoBackgroundLoops ? Options.DaqScanInterval : null,
            timeProvider: clock));

        if (Options.EnableAutoBackgroundLoops)
        {
            var schedulerOptions = new AgingSchedulerOptions(
                Options.PatrolInterval,
                Options.CheckpointFlushInterval);
            _engine.RegisterPlugin(() => new AgingSchedulerPlugin(schedulerOptions, clock));
        }
    }

    public AgingCabinetHostOptions Options { get; }

    public AgingProjectProfile Profile => Options.Profile;

    public IKernelEventBus EventBus => _engine.EventBus;

    public IHardwareModuleRegistry ModuleRegistry { get; private set; } = null!;

    public IHardwareAcquisitionPipeline Pipeline { get; private set; } = null!;

    public IAgingControlPort Control { get; private set; } = null!;

    public IAgingSnapshotQueryPort SnapshotQuery { get; private set; } = null!;

    public IAgingCheckpointReaderPort CheckpointReader { get; private set; } = null!;

    public IFaultDrillController? FaultDrills => Profile.FaultDrillController;

    // 启动微内核插件拓扑并解析框架标准契约端口
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        await _engine.StartAsync(cancellationToken).ConfigureAwait(false);

        ModuleRegistry = _engine.Services.ResolveRequired<IHardwareModuleRegistry>();
        Pipeline = _engine.Services.ResolveRequired<IHardwareAcquisitionPipeline>();
        Control = _engine.Services.ResolveRequired<IAgingControlPort>();
        SnapshotQuery = _engine.Services.ResolveRequired<IAgingSnapshotQueryPort>();
        CheckpointReader = _engine.Services.ResolveRequired<IAgingCheckpointReaderPort>();
    }

    // 逆序停管道、断电存检查点并释放微内核
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _engine.DisposeAsync().ConfigureAwait(false);
    }
}

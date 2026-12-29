using Nancy.Core.Abstractions.Events;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Hardware;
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

    // 按画像装载模块插件、应用层与调度器
    public AgingCabinetRuntime(
        AgingCabinetHostOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        Options = options ?? new AgingCabinetHostOptions();
        var profile = Options.Profile;
        var clock = timeProvider ?? TimeProvider.System;
        _engine = new KernelEngine();

        _engine.RegisterPlugin(() => new LocalStoragePlugin(Options.StorageDirectory));

        var pollInterval = Options.EnableAutoBackgroundLoops ? Options.DaqScanInterval : (TimeSpan?)null;
        foreach (var factory in profile.HardwarePluginBuilder(pollInterval, clock))
        {
            _engine.RegisterPlugin(factory);
        }

        List<string> appDeps = [LocalStoragePlugin.DefaultPluginId, .. profile.PowerProviderPluginIds];
        _engine.RegisterPlugin(() => new AgingApplicationPlugin(
            dependencies: appDeps,
            timeProvider: clock,
            slotCapacity: profile.SlotCapacity));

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

    public IReadOnlyList<IHardwareModule> Modules { get; private set; } = [];

    public IAcquisitionPipeline Pipeline { get; private set; } = null!;

    public IAgingSampleIngressPort SampleIngress { get; private set; } = null!;

    public IAgingControlPort Control { get; private set; } = null!;

    public IAgingSnapshotQueryPort SnapshotQuery { get; private set; } = null!;

    public IAgingCheckpointReaderPort CheckpointReader { get; private set; } = null!;

    public IFaultDrillController? FaultDrills => Profile.FaultDrillController;

    // 启动微内核并解析抽象硬件与业务端口
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        await _engine.StartAsync(cancellationToken).ConfigureAwait(false);

        if (_engine.Services.TryResolve<IReadOnlyList<IHardwareModule>>(out var modules) &&
            modules is not null)
        {
            Modules = modules;
        }

        Pipeline = _engine.Services.ResolveRequired<IAcquisitionPipeline>();
        SampleIngress = _engine.Services.ResolveRequired<IAgingSampleIngressPort>();
        Control = _engine.Services.ResolveRequired<IAgingControlPort>();
        SnapshotQuery = _engine.Services.ResolveRequired<IAgingSnapshotQueryPort>();
        CheckpointReader = _engine.Services.ResolveRequired<IAgingCheckpointReaderPort>();
    }

    // 单步驱动当前采集管道执行一次投递
    public ValueTask<BatchIngestReport> StepPipelineOnceAsync(
        CancellationToken cancellationToken = default) =>
        Pipeline.StepOnceAsync(SampleIngress, cancellationToken);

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

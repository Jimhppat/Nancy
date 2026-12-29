using Nancy.Core.Abstractions.Events;
using Nancy.Core.Application.Aging.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Kernel;
using Nancy.Plugins.Scheduler;
using Nancy.Plugins.Simulation;
using Nancy.Plugins.Storage;

namespace Nancy.Host.Desktop.Runtime;

// 负责装配微内核与五大老化插件的宿主运行时
public sealed class AgingCabinetRuntime : IAsyncDisposable
{
    public const int SimulatedChannelCount = 3;

    private readonly KernelEngine _engine;
    private int _started;
    private int _disposed;

    // 按宿主配置注册存储、电源、应用、采集与调度插件
    public AgingCabinetRuntime(
        AgingCabinetHostOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        Options = options ?? new AgingCabinetHostOptions();
        var clock = timeProvider ?? TimeProvider.System;
        _engine = new KernelEngine();

        _engine.RegisterPlugin(() => new LocalStoragePlugin(Options.StorageDirectory));
        _engine.RegisterPlugin(() => new SimulatedPowerPlugin(
            slotCapacity: Options.SlotCapacity,
            maxItemsPerSlot: SimulatedChannelCount,
            defaultNominalValue: 5.0));
        _engine.RegisterPlugin(() => new AgingApplicationPlugin(
            dependencies: [LocalStoragePlugin.DefaultPluginId, SimulatedPowerPlugin.DefaultPluginId],
            timeProvider: clock,
            slotCapacity: Options.SlotCapacity));
        _engine.RegisterPlugin(() => new SimulatedDaqPlugin(
            autoScanInterval: Options.EnableAutoBackgroundLoops ? Options.DaqScanInterval : null,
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

    public IKernelEventBus EventBus => _engine.EventBus;

    public IAgingControlPort Control { get; private set; } = null!;

    public IAgingSnapshotQueryPort SnapshotQuery { get; private set; } = null!;

    public IAgingCheckpointReaderPort CheckpointReader { get; private set; } = null!;

    public ISimulatedCabinetController CabinetController { get; private set; } = null!;

    public ISimulatedDaqScanner DaqScanner { get; private set; } = null!;

    // 启动微内核插件拓扑并初始化三通道标称波形
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        await _engine.StartAsync(cancellationToken).ConfigureAwait(false);

        Control = _engine.Services.ResolveRequired<IAgingControlPort>();
        SnapshotQuery = _engine.Services.ResolveRequired<IAgingSnapshotQueryPort>();
        CheckpointReader = _engine.Services.ResolveRequired<IAgingCheckpointReaderPort>();
        CabinetController = _engine.Services.ResolveRequired<ISimulatedCabinetController>();
        DaqScanner = _engine.Services.ResolveRequired<ISimulatedDaqScanner>();

        InitializeNominalCabinetWaveforms();
    }

    // 逆序安全停止全部插件并释放微内核引擎
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _engine.DisposeAsync().ConfigureAwait(false);
    }

    // 为所有物理工位初始化电压、电流与温度纹波
    private void InitializeNominalCabinetWaveforms()
    {
        for (var slotId = 0; slotId < Options.SlotCapacity; slotId++)
        {
            CabinetController.ConfigureChannel(slotId, 0, nominalValue: 5.00, rippleAmplitude: 0.04);
            CabinetController.ConfigureChannel(slotId, 1, nominalValue: 1.15, rippleAmplitude: 0.05);
            CabinetController.ConfigureChannel(slotId, 2, nominalValue: 45.0, rippleAmplitude: 1.20);
        }
    }
}

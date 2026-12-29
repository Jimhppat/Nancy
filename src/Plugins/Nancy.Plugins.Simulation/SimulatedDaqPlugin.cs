using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Domain.Aging;

namespace Nancy.Plugins.Simulation;

// 复用定长缓冲批量推送模拟采样的驱动插件
public sealed class SimulatedDaqPlugin : IPlugin, ISimulatedDaqScanner
{
    public const string DefaultPluginId = "nancy.aging.simulation.daq";

    private readonly TimeSpan? _autoScanInterval;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _bufferSync = new();

    private IPluginContext? _context;
    private SimulatedCabinetState? _cabinet;
    private IAgingSampleIngressPort? _ingressPort;
    private IAgingSnapshotQueryPort? _snapshotPort;
    private AgingSlotSnapshot[] _slotSnapshots = [];
    private AgingSamplePoint[] _sampleBatch = [];
    private CancellationTokenSource? _stoppingCts;
    private PeriodicTimer? _scanTimer;
    private Task? _scanTask;

    // 构建虚拟采集插件，可选开启后台自动周期扫描
    public SimulatedDaqPlugin(
        TimeSpan? autoScanInterval = null,
        TimeProvider? timeProvider = null)
    {
        if (autoScanInterval.HasValue && autoScanInterval.Value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(autoScanInterval),
                "AutoScanInterval must be greater than zero when enabled.");
        }

        _autoScanInterval = autoScanInterval;
        _timeProvider = timeProvider ?? TimeProvider.System;
        Descriptor = new PluginDescriptor(
            DefaultPluginId,
            "Nancy Zero-Allocation Simulated DAQ Scanner",
            new Version(1, 0, 0),
            [SimulatedPowerPlugin.DefaultPluginId, AgingApplicationPlugin.DefaultPluginId]);
    }

    public PluginDescriptor Descriptor { get; }

    // 解析输入端口并一次性预分配采样复用缓冲
    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var cabinet = context.Services.ResolveRequired<SimulatedCabinetState>();
        var ingress = context.Services.ResolveRequired<IAgingSampleIngressPort>();
        var query = context.Services.ResolveRequired<IAgingSnapshotQueryPort>();

        _context = context;
        _cabinet = cabinet;
        _ingressPort = ingress;
        _snapshotPort = query;
        _slotSnapshots = new AgingSlotSnapshot[cabinet.SlotCapacity];
        _sampleBatch = new AgingSamplePoint[cabinet.SlotCapacity * cabinet.MaxItemsPerSlot];

        context.Services.Register<ISimulatedDaqScanner>(this);
        return Task.CompletedTask;
    }

    // 启动可选的零分配后台周期自动采集任务
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_autoScanInterval.HasValue)
        {
            return Task.CompletedTask;
        }

        var cts = new CancellationTokenSource();
        var timer = new PeriodicTimer(_autoScanInterval.Value, _timeProvider);
        _stoppingCts = cts;
        _scanTimer = timer;
        _scanTask = RunScanLoopAsync(timer, cts.Token);
        return Task.CompletedTask;
    }

    // 停止后台采集循环并释放定时器与令牌资源
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        var cts = Interlocked.Exchange(ref _stoppingCts, null);
        if (cts is null)
        {
            return;
        }

        await cts.CancelAsync().ConfigureAwait(false);
        Interlocked.Exchange(ref _scanTimer, null)?.Dispose();

        try
        {
            var runningTask = Interlocked.Exchange(ref _scanTask, null);
            if (runningTask is not null)
            {
                await runningTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            cts.Dispose();
        }
    }

    // 确保采集后台定时器与令牌在销毁时完整释放
    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
    }

    // 零分配扫描带电运行工位并批量推入核心层
    public ValueTask<BatchIngestReport> ScanOnceAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_cabinet is null || _ingressPort is null || _snapshotPort is null)
        {
            throw new InvalidOperationException("SimulatedDaqPlugin is not initialized.");
        }

        int pointCount;
        lock (_bufferSync)
        {
            pointCount = BuildBatchIntoReusableBuffer();
            return pointCount == 0
                ? ValueTask.FromResult(default(BatchIngestReport))
                : _ingressPort.IngestBatchAsync(_sampleBatch.AsMemory(0, pointCount), cancellationToken);
        }
    }

    // 在复用缓冲区内填充当前轮次模拟采样点
    private int BuildBatchIntoReusableBuffer()
    {
        var slotCount = _snapshotPort!.CopySlotSnapshots(_slotSnapshots);
        if (slotCount == 0)
        {
            return 0;
        }

        var nowTicks = _timeProvider.GetTimestamp();
        var written = 0;

        for (var i = 0; i < slotCount; i++)
        {
            ref readonly var snap = ref _slotSnapshots[i];
            if (snap.State != AgingState.Running)
            {
                continue;
            }

            written += _cabinet!.AppendSlotSamples(
                snap.SlotId,
                snap.ItemCount,
                nowTicks,
                _sampleBatch.AsSpan(written));
        }

        return written;
    }

    // 循环执行周期采集并将单拍异常通过事件上报
    private async Task RunScanLoopAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await ExecuteScanTickSafeAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 收到正常停机取消信号后退出自动采集循环
        }
        catch (Exception fatalEx)
        {
            await _context!.ReportFaultAsync(fatalEx, CancellationToken.None).ConfigureAwait(false);
        }
    }

    // 执行单帧扫描并隔离非取消异常以保持在线
    private async ValueTask ExecuteScanTickSafeAsync(CancellationToken stoppingToken)
    {
        try
        {
            await ScanOnceAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ObjectDisposedException disposedEx)
        {
            await _context!.ReportFaultAsync(disposedEx, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            var evt = new SimulatedDaqCycleFaultEvent(ex, _timeProvider.GetUtcNow());
            await _context!.EventBus.PublishAsync(evt, CancellationToken.None).ConfigureAwait(false);
        }
    }
}

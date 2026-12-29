using Nancy.Core.Abstractions.Events;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Hardware.Events;
using Nancy.Core.Hardware.Modules;
using Nancy.Core.Hardware.Registry;
using Nancy.Core.Hardware.Topology;

namespace Nancy.Core.Hardware.Pipeline;

// 零分配推拉汇聚、标定路由与入库管道
public sealed class HardwareAcquisitionPipeline :
    IHardwareAcquisitionPipeline,
    IHardwareSampleSink,
    IDisposable
{
    public const int DefaultPushRingCapacity = 2048;

    private readonly CompiledAcquisitionPlan _plan;
    private readonly IAgingSampleIngressPort _ingressPort;
    private readonly IKernelEventBus _eventBus;
    private readonly TimeProvider _timeProvider;
    private readonly RawPushRingBuffer _pushRing;
    private readonly RawSignalConditioner _conditioner;
    private readonly RawChannelSample[] _pollBuffer;
    private readonly SemaphoreSlim _cycleGate = new(1, 1);
    private int _disposed;

    // 预编译拓扑计划并预分配轮询与推流缓冲
    public HardwareAcquisitionPipeline(
        IHardwareModuleRegistry registry,
        HardwareTopologyTable topology,
        IAgingSampleIngressPort ingressPort,
        IKernelEventBus eventBus,
        TimeProvider? timeProvider = null,
        int pushRingCapacity = DefaultPushRingCapacity)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(ingressPort);
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pushRingCapacity);

        _plan = new CompiledAcquisitionPlan(registry, topology);
        _ingressPort = ingressPort;
        _eventBus = eventBus;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _pushRing = new RawPushRingBuffer(pushRingCapacity);
        _conditioner = new RawSignalConditioner(_plan, _pushRing);
        _pollBuffer = new RawChannelSample[_plan.MaxModuleInputChannels];
    }

    // 绑定所有主动推流模块至当前管道接收端
    public void BindPushModules()
    {
        foreach (var entry in _plan.PushedModules)
        {
            entry.Module.BindSampleSink(entry.ModuleHandle, this);
        }
    }

    // 解绑所有主动推流模块接收端引用
    public void UnbindPushModules()
    {
        foreach (var entry in _plan.PushedModules)
        {
            entry.Module.BindSampleSink(entry.ModuleHandle, null);
        }
    }

    // 按模块句柄将单帧原始采样写入环形缓冲
    public bool TryPushRawSample(int moduleHandle, RawChannelSample sample)
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            (uint)moduleHandle >= (uint)_plan.RoutesByModuleHandle.Length)
        {
            return false;
        }

        return _pushRing.TryEnqueue(moduleHandle, in sample);
    }

    // 按模块句柄批量推入原始采样至环形缓冲
    public int PushRawBatch(int moduleHandle, ReadOnlySpan<RawChannelSample> samples)
    {
        if (Volatile.Read(ref _disposed) != 0 || (uint)moduleHandle >= (uint)_plan.RoutesByModuleHandle.Length)
        {
            return 0;
        }

        return _pushRing.EnqueueBatch(moduleHandle, samples);
    }

    // 执行单轮全模块采集、标定与批量入库
    public ValueTask<PipelineCycleReport> RunCycleAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var gateTask = _cycleGate.WaitAsync(cancellationToken);
        return gateTask.IsCompletedSuccessfully
            ? ExecuteHoldingGateSyncOrAsync(cancellationToken)
            : RunContendedCycleAsync(gateTask, cancellationToken);
    }

    // 解绑推流模块并释放并发门控信号量
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        UnbindPushModules();
        _cycleGate.Dispose();
    }

    // 门控发生竞争时异步等待执行采集周期
    private async ValueTask<PipelineCycleReport> RunContendedCycleAsync(
        Task gateTask,
        CancellationToken cancellationToken)
    {
        await gateTask.ConfigureAwait(false);
        return await ExecuteHoldingGateSyncOrAsync(cancellationToken).ConfigureAwait(false);
    }

    // 同步快路径保持0GC，遇到异步I/O模块无缝切异步
    private ValueTask<PipelineCycleReport> ExecuteHoldingGateSyncOrAsync(CancellationToken cancellationToken)
    {
        var stats = new PipelineCycleStats(_timeProvider.GetTimestamp());
        var polled = _plan.PolledModules;

        try
        {
            for (var i = 0; i < polled.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ref readonly var entry = ref polled[i];
                if (!IsModulePollable(entry.Module))
                {
                    stats.OfflineOrFaultedModules++;
                    continue;
                }

                var pollTask = SafeStartPoll(in entry, cancellationToken, out var syncError);
                if (syncError is not null || !pollTask.IsCompletedSuccessfully)
                {
                    return ContinueCycleAsync(i, stats, pollTask, syncError, cancellationToken);
                }

                var rawSlice = _pollBuffer.AsSpan(0, pollTask.GetAwaiter().GetResult());
                _conditioner.ConditionPolledSlice(entry.ModuleHandle, rawSlice, ref stats);
            }

            _conditioner.DrainAndConditionPushed(ref stats);
            if (stats.Routed == 0)
            {
                _cycleGate.Release();
                return ValueTask.FromResult(stats.BuildReport(default));
            }

            var ingestTask = _ingressPort.IngestBatchAsync(_conditioner.GetRoutedSlice(stats.Routed), cancellationToken);
            if (!ingestTask.IsCompletedSuccessfully)
            {
                return AwaitFinalIngestAsync(stats, ingestTask);
            }

            var report = stats.BuildReport(ingestTask.GetAwaiter().GetResult());
            _cycleGate.Release();
            return ValueTask.FromResult(report);
        }
        catch
        {
            _cycleGate.Release();
            throw;
        }
    }

    // 异步完成剩余模块轮询、异常隔离上报与入库
    private async ValueTask<PipelineCycleReport> ContinueCycleAsync(
        int currentIndex,
        PipelineCycleStats stats,
        ValueTask<int> currentPoll,
        Exception? currentSyncError,
        CancellationToken cancellationToken)
    {
        try
        {
            stats = await CompleteSinglePollAsync(currentIndex, currentPoll, currentSyncError, stats)
                .ConfigureAwait(false);

            var polled = _plan.PolledModules;
            for (var i = currentIndex + 1; i < polled.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = polled[i];
                if (!IsModulePollable(entry.Module))
                {
                    stats.OfflineOrFaultedModules++;
                    continue;
                }

                var task = SafeStartPoll(in entry, cancellationToken, out var startErr);
                stats = await CompleteSinglePollAsync(i, task, startErr, stats).ConfigureAwait(false);
            }

            _conditioner.DrainAndConditionPushed(ref stats);
            var ingest = stats.Routed > 0
                ? await _ingressPort
                    .IngestBatchAsync(_conditioner.GetRoutedSlice(stats.Routed), cancellationToken)
                    .ConfigureAwait(false)
                : default;

            return stats.BuildReport(ingest);
        }
        finally
        {
            _cycleGate.Release();
        }
    }

    // 等待异步批量入库完成后释放门控信号量
    private async ValueTask<PipelineCycleReport> AwaitFinalIngestAsync(
        PipelineCycleStats stats,
        ValueTask<BatchIngestReport> ingestTask)
    {
        try
        {
            var ingest = await ingestTask.ConfigureAwait(false);
            return stats.BuildReport(ingest);
        }
        finally
        {
            _cycleGate.Release();
        }
    }

    // 安全发起单模块轮询并捕获同步抛出异常
    private ValueTask<int> SafeStartPoll(
        in PolledModuleEntry entry,
        CancellationToken cancellationToken,
        out Exception? syncError)
    {
        try
        {
            syncError = null;
            return entry.Module.PollChannelsAsync(
                _pollBuffer.AsMemory(0, entry.InputChannelCount),
                cancellationToken);
        }
        catch (Exception ex)
        {
            syncError = ex;
            return default;
        }
    }

    // 完成单模块异步轮询并隔离单模块异常
    private async ValueTask<PipelineCycleStats> CompleteSinglePollAsync(
        int polledIndex,
        ValueTask<int> pollTask,
        Exception? startError,
        PipelineCycleStats stats)
    {
        var entry = _plan.PolledModules[polledIndex];
        if (startError is not null)
        {
            stats.OfflineOrFaultedModules++;
            await PublishModuleFaultAsync(entry.Module, startError).ConfigureAwait(false);
            return stats;
        }

        try
        {
            var count = await pollTask.ConfigureAwait(false);
            _conditioner.ConditionPolledSlice(entry.ModuleHandle, _pollBuffer.AsSpan(0, count), ref stats);
        }
        catch (Exception ex)
        {
            stats.OfflineOrFaultedModules++;
            await PublishModuleFaultAsync(entry.Module, ex).ConfigureAwait(false);
        }

        return stats;
    }

    // 发布单模块轮询异常事件供监控记录
    private ValueTask PublishModuleFaultAsync(IHardwareModule module, Exception ex)
    {
        var evt = new HardwareModulePollFaultEvent(
            module.ModuleDescriptor.ModuleId,
            ex,
            _timeProvider.GetUtcNow());
        return _eventBus.PublishAsync(evt, CancellationToken.None);
    }

    // 判断模块当前在线健康状态是否允许执行轮询
    private static bool IsModulePollable(IHardwareModule module) =>
        module.Health is HardwareModuleHealth.Online or HardwareModuleHealth.Degraded;
}

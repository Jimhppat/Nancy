using Nancy.Core.Abstractions.Events;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Services;

// 老化测试定长通道编排与零分配调度核心
public sealed class AgingOrchestrator :
    IAgingControlPort,
    IAgingSampleIngressPort,
    IAgingSnapshotQueryPort,
    IDisposable,
    IAsyncDisposable
{
    public const int DefaultSlotCapacity = 64;
    public const int DefaultPowerOffAttempts = 3;

    private readonly AgingSlotRegistry _slots;
    private readonly AgingHardwareActuator _actuator;
    private readonly AgingSampleIngressEngine _ingressEngine;
    private readonly AgingPatrolCoordinator _patrolCoordinator;
    private readonly AgingCheckpointCoordinator _checkpointCoordinator;
    private readonly TimeProvider _timeProvider;
    private int _acceptingSessions = 1;
    private int _disposed;

    // 按固定通道容量与断电重试策略初始化编排器
    public AgingOrchestrator(
        IKernelEventBus eventBus,
        IAgingSlotPowerPort powerPort,
        IAgingResultSinkPort? resultSink = null,
        IAgingCheckpointPort? checkpointPort = null,
        TimeProvider? timeProvider = null,
        int slotCapacity = DefaultSlotCapacity,
        int maxPowerOffAttempts = DefaultPowerOffAttempts)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(powerPort);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotCapacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPowerOffAttempts);

        _timeProvider = timeProvider ?? TimeProvider.System;
        _slots = new AgingSlotRegistry(slotCapacity);
        _actuator = new AgingHardwareActuator(
            eventBus,
            powerPort,
            resultSink,
            checkpointPort,
            maxPowerOffAttempts);
        _ingressEngine = new AgingSampleIngressEngine(_slots, _actuator, _timeProvider);
        _patrolCoordinator = new AgingPatrolCoordinator(_slots, _actuator, _timeProvider);
        _checkpointCoordinator = new AgingCheckpointCoordinator(_slots, checkpointPort, _timeProvider);
    }

    public int SlotCapacity => _slots.Capacity;

    public int ConfiguredSlotCount => _slots.CountConfiguredSlots();

    // 在指定物理工位上电并启动全新产品老化会话
    public ValueTask StartSessionAsync(
        int slotId,
        string productId,
        AgingSpecification specification,
        CancellationToken cancellationToken = default) =>
        StartOrResumeCoreAsync(slotId, productId, specification, TimeSpan.Zero, null, cancellationToken);

    // 从掉电检查点恢复累计时长并重新上电续跑
    public ValueTask ResumeSessionAsync(
        AgingSlotCheckpoint checkpoint,
        AgingSpecification specification,
        CancellationToken cancellationToken = default) =>
        StartOrResumeCoreAsync(
            checkpoint.SlotId,
            checkpoint.ProductId,
            specification,
            checkpoint.AccumulatedDuration,
            checkpoint.OriginalStartedAtUtc,
            cancellationToken);

    // 中止指定工位正在运行的老化并安全切断电源
    public async ValueTask AbortSessionAsync(int slotId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var slot = _slots.GetRequiredSlot(slotId);
        await slot.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            ThrowIfDisposed();
            var result = slot.AbortRunning(_timeProvider.GetTimestamp(), _timeProvider.GetUtcNow(), _timeProvider);
            await _actuator.ExecuteTerminalSideEffectsAsync(slot, result, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            slot.LifecycleGate.Release();
        }
    }

    // 批量中止全部运行中工位并执行安全断电保护
    public ValueTask AbortAllRunningAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _patrolCoordinator.AbortAllSlotsAsync(cancellationToken);
    }

    // 人工排障确认后解除指定工位的硬件故障锁死
    public void UnlockFaultedSlot(int slotId)
    {
        ThrowIfDisposed();
        _slots.GetRequiredSlot(slotId).UnlockHardwareFault();
    }

    // 主动巡检单个工位的看门狗与到期合格状态
    public ValueTask<AgingState> PatrolSlotAsync(int slotId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _patrolCoordinator.PatrolSingleAsync(slotId, cancellationToken);
    }

    // 零分配巡检全机台工位看门狗与到期合格状态
    public ValueTask<PatrolSweepReport> PatrolAllSlotsAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _patrolCoordinator.PatrolAllAsync(cancellationToken);
    }

    // 利用预分配缓冲将运行中进度刷入检查点端口
    public ValueTask<int> FlushCheckpointsAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _checkpointCoordinator.FlushAsync(cancellationToken);
    }

    // 将工位测试项名称解析为热路径整数索引
    public bool TryResolveItemIndex(int slotId, string itemId, out int itemIndex)
    {
        ThrowIfDisposed();
        if (_slots.TryGetSlot(slotId, out var slot))
        {
            return slot.TryResolveItemIndex(itemId, out itemIndex);
        }

        itemIndex = -1;
        return false;
    }

    // 热路径无异常录入单点采样并返回通道状态码
    public ValueTask<SampleIngestStatus> IngestSampleAsync(
        AgingSamplePoint sample,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _ingressEngine.IngestSingleAsync(sample, cancellationToken);
    }

    // 热路径零分配批量采样，脏数据不中断整批
    public ValueTask<BatchIngestReport> IngestBatchAsync(
        ReadOnlyMemory<AgingSamplePoint> samples,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _ingressEngine.IngestBatchAsync(samples, cancellationToken);
    }

    // 按工位编号读取单个老化实时状态快照
    public bool TryGetSlotSnapshot(int slotId, out AgingSlotSnapshot snapshot)
    {
        ThrowIfDisposed();
        if (_slots.TryGetSlot(slotId, out var slot))
        {
            return slot.TryCreateSnapshot(_timeProvider.GetTimestamp(), _timeProvider, out snapshot);
        }

        snapshot = default;
        return false;
    }

    // 按工位升序批量拷贝快照至预分配缓冲区
    public int CopySlotSnapshots(Span<AgingSlotSnapshot> destination)
    {
        ThrowIfDisposed();
        return _slots.CopySnapshots(_timeProvider.GetTimestamp(), _timeProvider, destination);
    }

    // 批量拷贝指定工位各测试项最新判定状态
    public int CopyItemStatuses(int slotId, Span<AgingItemStatus> destination)
    {
        ThrowIfDisposed();
        return _slots.GetRequiredSlot(slotId).CopyItemStatuses(destination);
    }

    // 批量提取全部运行中工位的断点续跑检查点
    public int CopyCheckpoints(Span<AgingSlotCheckpoint> destination)
    {
        ThrowIfDisposed();
        return _checkpointCoordinator.CopyCheckpoints(destination);
    }

    // 异步等待全部工位收尾后安全销毁编排器
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Volatile.Write(ref _acceptingSessions, 0);
        await _slots.DisposeAsync().ConfigureAwait(false);
        _checkpointCoordinator.Dispose();
    }

    // 同步销毁编排器并释放全部工位并发同步资源
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Volatile.Write(ref _acceptingSessions, 0);
        _slots.Dispose();
        _checkpointCoordinator.Dispose();
    }

    // 切换是否允许启动新工位老化会话的门控开关
    internal void SetAcceptingSessions(bool enabled) =>
        Volatile.Write(ref _acceptingSessions, enabled ? 1 : 0);

    // 停机断电保护并保存运行中最新检查点
    internal ValueTask SuspendRunningForShutdownAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _patrolCoordinator.AbortAllSlotsAsync(cancellationToken, preserveCheckpoints: true);
    }

    // 统一执行新启动或断点续跑工位上电流程
    private async ValueTask StartOrResumeCoreAsync(
        int slotId,
        string productId,
        AgingSpecification specification,
        TimeSpan priorAccumulated,
        DateTimeOffset? resumeStartedAtUtc,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        EnsureAcceptingSessions();
        var slot = _slots.GetRequiredSlot(slotId);
        var session = new AgingSession(productId, specification, priorAccumulated);

        await slot.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            ThrowIfDisposed();
            EnsureAcceptingSessions();
            await _actuator
                .StartSlotAsync(slot, session, resumeStartedAtUtc, _timeProvider, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            slot.LifecycleGate.Release();
        }
    }

    // 校验当前编排器处于允许上电启动状态
    private void EnsureAcceptingSessions()
    {
        if (Volatile.Read(ref _acceptingSessions) == 0)
        {
            throw new InvalidOperationException(
                "AgingOrchestrator is not accepting new sessions while stopped.");
        }
    }

    // 校验编排器实例尚未被销毁
    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
}

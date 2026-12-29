using Nancy.Core.Abstractions.Events;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Services;

// 老化测试六边形端口编排与零分配调度核心
public sealed class AgingOrchestrator :
    IAgingControlPort,
    IAgingSampleIngressPort,
    IAgingSnapshotQueryPort,
    IDisposable,
    IAsyncDisposable
{
    private readonly AgingSlotRegistry _slots = new();
    private readonly AgingTransitionExecutor _transitionExecutor;
    private readonly TimeProvider _timeProvider;
    private int _acceptingSessions = 1;
    private int _disposed;

    // 初始化老化编排器及输出端口与时钟依赖
    public AgingOrchestrator(
        IKernelEventBus eventBus,
        IAgingSlotPowerPort powerPort,
        IAgingResultSinkPort? resultSink = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        ArgumentNullException.ThrowIfNull(powerPort);

        _transitionExecutor = new AgingTransitionExecutor(eventBus, powerPort, resultSink);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public int SlotCount => _slots.Count;

    // 在指定工位上电并启动新的产品老化会话
    public async ValueTask StartSessionAsync(
        int slotId,
        string productId,
        AgingSpecification specification,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureAcceptingSessions();
        ArgumentOutOfRangeException.ThrowIfNegative(slotId);
        var session = new AgingSession(productId, specification);
        var slot = _slots.GetOrCreate(slotId);

        await slot.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            ThrowIfDisposed();
            EnsureAcceptingSessions();
            var isFirst = await _transitionExecutor
                .StartSlotAsync(slot, session, _timeProvider, cancellationToken)
                .ConfigureAwait(false);

            if (isFirst)
            {
                _slots.PublishVisibleSlot(slot);
            }
        }
        finally
        {
            slot.LifecycleGate.Release();
        }
    }

    // 中止指定工位正在运行的老化并安全断电
    public async ValueTask AbortSessionAsync(int slotId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var slot = _slots.GetRequiredConfigured(slotId);

        await slot.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            ThrowIfDisposed();
            var result = slot.AbortRunning(_timeProvider.GetUtcNow());
            await _transitionExecutor
                .ExecuteTerminalSideEffectsAsync(slot, result, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            slot.LifecycleGate.Release();
        }
    }

    // 批量中止全部运行中工位并执行安全断电
    public ValueTask AbortAllRunningAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _transitionExecutor.AbortAllSlotsAsync(
            _slots.OrderedSnapshot,
            _timeProvider.GetUtcNow(),
            cancellationToken);
    }

    // 结算指定工位到期进度，达标时断电完结
    public ValueTask<bool> TrySettleSlotAsync(int slotId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        var slot = _slots.GetRequiredConfigured(slotId);
        return slot.TrySettle(_timeProvider.GetUtcNow(), out var passedResult)
            ? _transitionExecutor.CompleteTransitionAsync(slot, passedResult, true, cancellationToken)
            : ValueTask.FromResult(false);
    }

    // 批量扫描运行中工位并结算到期合格会话
    public ValueTask<int> SettleDueSessionsAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        var snapshot = _slots.OrderedSnapshot;
        var evaluatedAt = _timeProvider.GetUtcNow();

        for (var index = 0; index < snapshot.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slot = snapshot[index];
            if (slot.TrySettle(evaluatedAt, out var passedResult))
            {
                return _transitionExecutor.ContinueSettleAfterPassAsync(
                    snapshot,
                    index + 1,
                    evaluatedAt,
                    slot,
                    passedResult,
                    cancellationToken);
            }
        }

        return ValueTask.FromResult(0);
    }

    // 将工位测试项名称解析为热路径整数索引
    public bool TryResolveItemIndex(int slotId, string itemId, out int itemIndex)
    {
        ThrowIfDisposed();
        if (_slots.TryGetConfigured(slotId, out var slot))
        {
            return slot.TryResolveItemIndex(itemId, out itemIndex);
        }

        itemIndex = -1;
        return false;
    }

    // 录入单点采样，超限触发不良断电与事件
    public ValueTask<AgingState> IngestSampleAsync(
        AgingSamplePoint sample,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        var slot = _slots.GetRequiredConfigured(sample.SlotId);
        var nextState = slot.EvaluateSample(sample, out _, out var transitioned, out var failureResult);

        return transitioned
            ? _transitionExecutor.CompleteTransitionAsync(slot, failureResult, AgingState.Failed, cancellationToken)
            : ValueTask.FromResult(nextState);
    }

    // 批量录入采样点，正常路径保持零堆分配
    public ValueTask<int> IngestBatchAsync(
        ReadOnlyMemory<AgingSamplePoint> samples,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        var span = samples.Span;
        var processed = 0;

        for (var index = 0; index < span.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ref readonly var sample = ref span[index];
            var slot = _slots.GetRequiredConfigured(sample.SlotId);

            slot.EvaluateSample(sample, out var evaluated, out var transitioned, out var failureResult);
            if (evaluated)
            {
                processed++;
            }

            if (transitioned)
            {
                return _transitionExecutor.ContinueBatchAfterFailureAsync(
                    _slots,
                    samples,
                    index + 1,
                    processed,
                    slot,
                    failureResult,
                    cancellationToken);
            }
        }

        return ValueTask.FromResult(processed);
    }

    // 按工位编号读取单个老化实时状态快照
    public bool TryGetSlotSnapshot(int slotId, out AgingSlotSnapshot snapshot)
    {
        ThrowIfDisposed();
        if (_slots.TryGetConfigured(slotId, out var slot))
        {
            return slot.TryCreateSnapshot(_timeProvider.GetUtcNow(), out snapshot);
        }

        snapshot = default;
        return false;
    }

    // 按工位升序批量拷贝快照至预分配缓冲区
    public int CopySlotSnapshots(Span<AgingSlotSnapshot> destination)
    {
        ThrowIfDisposed();
        return _slots.CopySnapshots(_timeProvider.GetUtcNow(), destination);
    }

    // 批量拷贝指定工位各测试项最新判定状态
    public int CopyItemStatuses(int slotId, Span<AgingItemStatus> destination)
    {
        ThrowIfDisposed();
        return _slots.GetRequiredConfigured(slotId).CopyItemStatuses(destination);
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
    }

    // 销毁编排器并释放全部工位并发同步资源
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Volatile.Write(ref _acceptingSessions, 0);
        _slots.Dispose();
    }

    // 切换是否允许启动新工位老化会话的门控开关
    internal void SetAcceptingSessions(bool enabled) =>
        Volatile.Write(ref _acceptingSessions, enabled ? 1 : 0);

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
    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    }
}

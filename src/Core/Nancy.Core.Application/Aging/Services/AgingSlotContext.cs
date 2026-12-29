using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Services;

// 单工位定长预分配状态、门控与故障锁死容器
internal sealed class AgingSlotContext : IDisposable, IAsyncDisposable
{
    private readonly Lock _sync = new();
    private AgingSession? _session;
    private long _runStartTimestamp;
    private DateTimeOffset _originalStartedAtUtc;
    private DateTimeOffset? _completedAtUtc;
    private bool _isFinalizing;
    private bool _isFaultLocked;
    private int _disposed;

    // 初始化指定物理通道编号的工位上下文
    public AgingSlotContext(int slotId) => SlotId = slotId;

    public int SlotId { get; }

    public SemaphoreSlim LifecycleGate { get; } = new(1, 1);

    public bool IsConfigured
    {
        get
        {
            lock (_sync)
            {
                return _session is not null || _isFaultLocked;
            }
        }
    }

    // 校验当前工位未锁死且无运行中的会话
    public void EnsureCanStart()
    {
        lock (_sync)
        {
            if (_isFaultLocked)
            {
                throw new InvalidOperationException(
                    $"Aging slot '{SlotId}' is hardware fault-locked and requires manual unlock.");
            }

            if (_isFinalizing || (_session is not null && !_session.State.IsTerminal()))
            {
                throw new InvalidOperationException($"Aging slot '{SlotId}' already has an active session.");
            }
        }
    }

    // 挂载并启动会话，记录单调时钟与日历起点
    public void AttachRunningSession(AgingSession session, long startTimestamp, DateTimeOffset originalStartedAtUtc)
    {
        lock (_sync)
        {
            session.Start();
            _runStartTimestamp = startTimestamp;
            _originalStartedAtUtc = originalStartedAtUtc;
            _completedAtUtc = null;
            _isFinalizing = false;
            Volatile.Write(ref _session, session);
        }
    }

    // 将工位置为分闸失败硬件故障永久锁死态
    public void LockHardwareFault()
    {
        lock (_sync)
        {
            _isFaultLocked = true;
        }
    }

    // 人工排障确认后解除工位的硬件故障锁死态
    public void UnlockHardwareFault()
    {
        lock (_sync)
        {
            if (_isFinalizing || (_session is not null && !_session.State.IsTerminal()))
            {
                throw new InvalidOperationException($"Cannot unlock aging slot '{SlotId}' while active.");
            }

            _isFaultLocked = false;
        }
    }

    // 解析当前工位规格中的测试项整数索引
    public bool TryResolveItemIndex(string itemId, out int itemIndex)
    {
        lock (_sync)
        {
            if (_session is null)
            {
                itemIndex = -1;
                return false;
            }

            return _session.Specification.TryGetItemIndex(itemId, out itemIndex);
        }
    }

    // 热路径无异常评估单调采样点并捕获断电跃迁
    public SampleIngestStatus EvaluateSample(
        in AgingSamplePoint sample,
        TimeProvider timeProvider,
        out bool transitioned,
        out AgingSessionResult terminalResult)
    {
        lock (_sync)
        {
            transitioned = false;
            terminalResult = default;

            if (_isFaultLocked)
            {
                return SampleIngestStatus.SlotFaultLocked;
            }

            if (_session is not { State: AgingState.Running } session)
            {
                return SampleIngestStatus.IgnoredInactive;
            }

            if (sample.MonotonicTimestamp < _runStartTimestamp)
            {
                return SampleIngestStatus.TimestampRegression;
            }

            var runElapsed = timeProvider.GetElapsedTime(_runStartTimestamp, sample.MonotonicTimestamp);
            if (!session.TryRecordSample(sample.ItemIndex, sample.Value, runElapsed, out var rejectReason))
            {
                return rejectReason == SampleRejectReason.InvalidItemIndex
                    ? SampleIngestStatus.InvalidItemIndex
                    : SampleIngestStatus.TimestampRegression;
            }

            if (session.State == AgingState.Running)
            {
                return SampleIngestStatus.Accepted;
            }

            terminalResult = MarkTerminalUnsafe(session, timeProvider.GetUtcNow());
            transitioned = true;
            return session.State == AgingState.DeviceFault
                ? SampleIngestStatus.TriggeredDeviceFault
                : SampleIngestStatus.TriggeredFailure;
        }
    }

    // 主动巡检看门狗失联、防抖超时与满时长合格
    public bool TryEvaluatePatrol(
        long nowTimestamp,
        DateTimeOffset nowUtc,
        TimeProvider timeProvider,
        out AgingState state,
        out bool transitioned,
        out AgingSessionResult terminalResult)
    {
        lock (_sync)
        {
            transitioned = false;
            terminalResult = default;

            if (_session is null)
            {
                state = AgingState.Pending;
                return false;
            }

            if (_session.State != AgingState.Running)
            {
                state = _session.State;
                return true;
            }

            var runElapsed = AgingSlotSnapshotBuilder.ClampRunElapsed(_session, _runStartTimestamp, nowTimestamp, timeProvider);
            state = _session.EvaluatePatrol(runElapsed);

            if (state != AgingState.Running)
            {
                terminalResult = MarkTerminalUnsafe(_session, nowUtc);
                transitioned = true;
            }

            return true;
        }
    }

    // 将运行中会话标记为中止并生成终态结果快照
    public AgingSessionResult AbortRunning(long nowTimestamp, DateTimeOffset nowUtc, TimeProvider timeProvider)
    {
        lock (_sync)
        {
            var session = GetRequiredSessionUnsafe();
            session.Abort(AgingSlotSnapshotBuilder.ClampRunElapsed(session, _runStartTimestamp, nowTimestamp, timeProvider));
            return MarkTerminalUnsafe(session, nowUtc);
        }
    }

    // 仅当工位处于运行态时执行安全中止
    public bool TryAbortIfRunning(
        long nowTimestamp,
        DateTimeOffset nowUtc,
        TimeProvider timeProvider,
        out AgingSessionResult terminalResult)
    {
        lock (_sync)
        {
            if (_session is not { State: AgingState.Running } session)
            {
                terminalResult = default;
                return false;
            }

            session.Abort(AgingSlotSnapshotBuilder.ClampRunElapsed(session, _runStartTimestamp, nowTimestamp, timeProvider));
            terminalResult = MarkTerminalUnsafe(session, nowUtc);
            return true;
        }
    }

    // 清除终态收尾标记以释放工位生命周期锁定
    public void CompleteFinalization()
    {
        lock (_sync)
        {
            _isFinalizing = false;
        }
    }

    // 生成当前工位零分配实时监控状态快照
    public bool TryCreateSnapshot(long nowTimestamp, TimeProvider timeProvider, out AgingSlotSnapshot snapshot)
    {
        lock (_sync)
        {
            return AgingSlotSnapshotBuilder.TryBuildSnapshot(
                SlotId, _session, _isFaultLocked, _runStartTimestamp, _originalStartedAtUtc, _completedAtUtc, nowTimestamp, timeProvider, out snapshot);
        }
    }

    // 为运行中工位生成零分配断点续跑检查点快照
    public bool TryCreateCheckpoint(long nowTimestamp, DateTimeOffset nowUtc, TimeProvider timeProvider, out AgingSlotCheckpoint checkpoint)
    {
        lock (_sync)
        {
            return AgingSlotSnapshotBuilder.TryBuildCheckpoint(
                SlotId, _session, _isFaultLocked, _runStartTimestamp, _originalStartedAtUtc, nowTimestamp, nowUtc, timeProvider, out checkpoint);
        }
    }

    // 批量拷贝工位各测试项零分配状态快照
    public int CopyItemStatuses(Span<AgingItemStatus> destination)
    {
        lock (_sync)
        {
            return GetRequiredSessionUnsafe().CopyItemStatuses(destination);
        }
    }

    // 等待在途门控操作完成后异步销毁信号量
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await LifecycleGate.WaitAsync().ConfigureAwait(false);
        LifecycleGate.Release();
        LifecycleGate.Dispose();
    }

    // 幂等释放工位持有的生命周期信号量
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            LifecycleGate.Dispose();
        }
    }

    // 获取已挂载会话，未配置时抛出异常
    private AgingSession GetRequiredSessionUnsafe() =>
        _session ?? throw new KeyNotFoundException($"Aging slot '{SlotId}' has no configured session.");

    // 记录终态完成日历时间并构建结算结果值对象
    private AgingSessionResult MarkTerminalUnsafe(AgingSession session, DateTimeOffset completedAtUtc)
    {
        _completedAtUtc = completedAtUtc;
        _isFinalizing = true;
        return AgingSlotSnapshotBuilder.BuildResult(SlotId, session, _originalStartedAtUtc, completedAtUtc);
    }
}

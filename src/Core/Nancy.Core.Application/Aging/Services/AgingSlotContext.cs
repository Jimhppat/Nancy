using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Services;

// 单工位并发门控与老化会话状态容器
internal sealed class AgingSlotContext : IDisposable, IAsyncDisposable
{
    private readonly Lock _sync = new();
    private AgingSession? _session;
    private bool _isFinalizing;
    private int _disposed;

    // 初始化指定编号的工位运行上下文
    public AgingSlotContext(int slotId)
    {
        SlotId = slotId;
    }

    public int SlotId { get; }

    public SemaphoreSlim LifecycleGate { get; } = new(1, 1);

    public bool HasSession => Volatile.Read(ref _session) is not null;

    // 校验当前工位允许启动新的老化会话
    public void EnsureCanStart()
    {
        lock (_sync)
        {
            if (_isFinalizing || (_session is not null && !_session.State.IsTerminal()))
            {
                throw new InvalidOperationException(
                    $"Aging slot '{SlotId}' already has an active session.");
            }
        }
    }

    // 挂载已启动会话并返回是否首次激活
    public bool AttachRunningSession(AgingSession session)
    {
        lock (_sync)
        {
            var isFirstActivation = _session is null;
            Volatile.Write(ref _session, session);
            _isFinalizing = false;
            return isFirstActivation;
        }
    }

    // 启动事件发布失败时回滚会话为中止态
    public void AbortOnStartupFailure(DateTimeOffset abortedAt)
    {
        lock (_sync)
        {
            if (_session is { State: AgingState.Running } session)
            {
                session.Abort(ClampToWatermark(session, abortedAt));
            }

            _isFinalizing = false;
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

    // 线程安全评估单点采样并捕获不良跃迁
    public AgingState EvaluateSample(
        in AgingSamplePoint sample,
        out bool evaluated,
        out bool transitionedToFailed,
        out AgingSessionResult terminalResult)
    {
        lock (_sync)
        {
            var session = GetRequiredSessionUnsafe();
            if (session.State != AgingState.Running)
            {
                evaluated = false;
                transitionedToFailed = false;
                terminalResult = default;
                return session.State;
            }

            evaluated = true;
            var nextState = session.RecordSample(sample.ItemIndex, sample.Value, sample.SampledAt);
            if (nextState != AgingState.Failed)
            {
                transitionedToFailed = false;
                terminalResult = default;
                return nextState;
            }

            _isFinalizing = true;
            transitionedToFailed = true;
            terminalResult = CreateResult(session);
            return nextState;
        }
    }

    // 线程安全校验到期条件并兼容采集时钟偏斜
    public bool TrySettle(DateTimeOffset evaluatedAt, out AgingSessionResult terminalResult)
    {
        lock (_sync)
        {
            if (_session is not { State: AgingState.Running } session)
            {
                terminalResult = default;
                return false;
            }

            if (IsBehindSessionWatermark(session, evaluatedAt))
            {
                terminalResult = default;
                return false;
            }

            if (!session.TryComplete(evaluatedAt))
            {
                terminalResult = default;
                return false;
            }

            _isFinalizing = true;
            terminalResult = CreateResult(session);
            return true;
        }
    }

    // 将运行中会话标记为中止并兼容采集时钟偏斜
    public AgingSessionResult AbortRunning(DateTimeOffset abortedAt)
    {
        lock (_sync)
        {
            var session = GetRequiredSessionUnsafe();
            session.Abort(ClampToWatermark(session, abortedAt));
            _isFinalizing = true;
            return CreateResult(session);
        }
    }

    // 仅当会话处于运行态时执行安全中止
    public bool TryAbortIfRunning(DateTimeOffset abortedAt, out AgingSessionResult terminalResult)
    {
        lock (_sync)
        {
            if (_session is not { State: AgingState.Running } session)
            {
                terminalResult = default;
                return false;
            }

            session.Abort(ClampToWatermark(session, abortedAt));
            _isFinalizing = true;
            terminalResult = CreateResult(session);
            return true;
        }
    }

    // 清除终态收尾标记以允许后续复用工位
    public void CompleteFinalization()
    {
        lock (_sync)
        {
            _isFinalizing = false;
        }
    }

    // 生成当前工位零分配实时监控状态快照
    public bool TryCreateSnapshot(DateTimeOffset observedAt, out AgingSlotSnapshot snapshot)
    {
        lock (_sync)
        {
            if (_session is null)
            {
                snapshot = default;
                return false;
            }

            var elapsed = ComputeElapsed(_session, observedAt);
            snapshot = new AgingSlotSnapshot(
                SlotId,
                _session.ProductId,
                _session.State,
                elapsed,
                _session.Specification.TargetDuration,
                _session.Specification.Rules.Count,
                _session.AreAllItemsVerified,
                _session.HasActiveFailure,
                _session.StartedAt,
                _session.CompletedAt,
                _session.Failure);
            return true;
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
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        LifecycleGate.Dispose();
    }

    // 获取已挂载会话，未配置时抛出异常
    private AgingSession GetRequiredSessionUnsafe() =>
        _session ?? throw new KeyNotFoundException($"Aging slot '{SlotId}' has no configured session.");

    // 判断观测时间是否落后于启动或最新采样时间
    private static bool IsBehindSessionWatermark(AgingSession session, DateTimeOffset observedAt) =>
        observedAt < session.StartedAt!.Value ||
        (session.LastSampledAt.HasValue && observedAt < session.LastSampledAt.Value);

    // 将时间戳对齐至不早于启动与最新采样水位线
    private static DateTimeOffset ClampToWatermark(AgingSession session, DateTimeOffset candidate)
    {
        var floor = session.StartedAt ?? candidate;
        if (session.LastSampledAt.HasValue && session.LastSampledAt.Value > floor)
        {
            floor = session.LastSampledAt.Value;
        }

        return candidate < floor ? floor : candidate;
    }

    // 计算当前老化会话累计已运行时长
    private static TimeSpan ComputeElapsed(AgingSession session, DateTimeOffset observedAt)
    {
        if (!session.StartedAt.HasValue)
        {
            return TimeSpan.Zero;
        }

        var endTimestamp = session.CompletedAt ?? observedAt;
        var delta = endTimestamp - session.StartedAt.Value;
        return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
    }

    // 根据终态会话构建零分配结算结果值对象
    private AgingSessionResult CreateResult(AgingSession session) =>
        new(
            SlotId,
            session.ProductId,
            session.State,
            session.StartedAt!.Value,
            session.CompletedAt!.Value,
            session.Specification.TargetDuration,
            session.Failure);
}

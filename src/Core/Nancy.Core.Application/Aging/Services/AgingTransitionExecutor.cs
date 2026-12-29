using System.Runtime.ExceptionServices;
using Nancy.Core.Abstractions.Events;
using Nancy.Core.Application.Aging.Events;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Services;

// 工位硬件动作、结果归档与事件派发执行器
internal sealed class AgingTransitionExecutor
{
    private readonly IKernelEventBus _eventBus;
    private readonly IAgingSlotPowerPort _powerPort;
    private readonly IAgingResultSinkPort? _resultSink;

    // 绑定事件总线及硬件控制与结果输出端口
    public AgingTransitionExecutor(
        IKernelEventBus eventBus,
        IAgingSlotPowerPort powerPort,
        IAgingResultSinkPort? resultSink)
    {
        _eventBus = eventBus;
        _powerPort = powerPort;
        _resultSink = resultSink;
    }

    // 执行工位上电并发布会话进入运行态事件
    public async ValueTask<bool> StartSlotAsync(
        AgingSlotContext slot,
        AgingSession session,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        slot.EnsureCanStart();
        await _powerPort.PowerOnAsync(slot.SlotId, cancellationToken).ConfigureAwait(false);

        var startedAt = timeProvider.GetUtcNow();
        session.Start(startedAt);
        var isFirstActivation = slot.AttachRunningSession(session);

        try
        {
            var startedEvent = new AgingSessionStateChangedEvent(
                slot.SlotId,
                session.ProductId,
                AgingState.Pending,
                AgingState.Running,
                startedAt);
            await _eventBus.PublishAsync(startedEvent, cancellationToken).ConfigureAwait(false);
            return isFirstActivation;
        }
        catch (Exception publishError)
        {
            slot.AbortOnStartupFailure(startedAt);
            await RollbackPowerOffAsync(slot.SlotId, publishError).ConfigureAwait(false);
            throw;
        }
    }

    // 占锁完成单次终态收尾并返回指定结果值
    public async ValueTask<TResult> CompleteTransitionAsync<TResult>(
        AgingSlotContext slot,
        AgingSessionResult result,
        TResult returnValue,
        CancellationToken cancellationToken)
    {
        await FinalizeWithGateAsync(slot, result, cancellationToken).ConfigureAwait(false);
        return returnValue;
    }

    // 占锁执行终态断电、结果归档与事件广播
    public async ValueTask FinalizeWithGateAsync(
        AgingSlotContext slot,
        AgingSessionResult result,
        CancellationToken cancellationToken)
    {
        await slot.LifecycleGate.WaitAsync().ConfigureAwait(false);

        try
        {
            await ExecuteTerminalSideEffectsAsync(slot, result, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            slot.LifecycleGate.Release();
        }
    }

    // 批量中止运行中工位并执行断电与异常聚合
    public async ValueTask AbortAllSlotsAsync(
        AgingSlotContext[] snapshot,
        DateTimeOffset abortedAt,
        CancellationToken cancellationToken)
    {
        List<Exception>? errors = null;

        for (var index = 0; index < snapshot.Length; index++)
        {
            var slot = snapshot[index];
            await slot.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                if (slot.TryAbortIfRunning(abortedAt, out var result))
                {
                    await ExecuteTerminalSideEffectsAsync(slot, result, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                errors ??= [];
                errors.Add(ex);
            }
            finally
            {
                slot.LifecycleGate.Release();
            }
        }

        ThrowIfErrors(errors);
    }

    // 在已持锁上下文中执行终态外部副作用
    public async ValueTask ExecuteTerminalSideEffectsAsync(
        AgingSlotContext slot,
        AgingSessionResult result,
        CancellationToken cancellationToken)
    {
        List<Exception>? errors = null;

        try
        {
            try
            {
                await _powerPort.PowerOffAsync(slot.SlotId, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                errors ??= [];
                errors.Add(ex);
            }

            if (_resultSink is not null)
            {
                try
                {
                    await _resultSink.RecordResultAsync(result, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    errors ??= [];
                    errors.Add(ex);
                }
            }

            try
            {
                var changedEvent = new AgingSessionStateChangedEvent(
                    result.SlotId,
                    result.ProductId,
                    AgingState.Running,
                    result.FinalState,
                    result.CompletedAt,
                    result.Failure);
                await _eventBus.PublishAsync(changedEvent, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                errors ??= [];
                errors.Add(ex);
            }
        }
        finally
        {
            slot.CompleteFinalization();
        }

        ThrowIfErrors(errors);
    }

    // 首次触发不良跃迁后异步续跑剩余采样点
    public async ValueTask<int> ContinueBatchAfterFailureAsync(
        AgingSlotRegistry slots,
        ReadOnlyMemory<AgingSamplePoint> samples,
        int nextIndex,
        int processed,
        AgingSlotContext failedSlot,
        AgingSessionResult failureResult,
        CancellationToken cancellationToken)
    {
        await FinalizeWithGateAsync(failedSlot, failureResult, cancellationToken).ConfigureAwait(false);

        for (var index = nextIndex; index < samples.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sample = samples.Span[index];
            var slot = slots.GetRequiredConfigured(sample.SlotId);

            slot.EvaluateSample(sample, out var evaluated, out var transitioned, out var nextFailure);
            if (evaluated)
            {
                processed++;
            }

            if (transitioned)
            {
                await FinalizeWithGateAsync(slot, nextFailure, cancellationToken).ConfigureAwait(false);
            }
        }

        return processed;
    }

    // 首次触发合格跃迁后异步续跑剩余工位结算
    public async ValueTask<int> ContinueSettleAfterPassAsync(
        AgingSlotContext[] snapshot,
        int nextIndex,
        DateTimeOffset evaluatedAt,
        AgingSlotContext passedSlot,
        AgingSessionResult passedResult,
        CancellationToken cancellationToken)
    {
        var settledCount = 1;
        await FinalizeWithGateAsync(passedSlot, passedResult, cancellationToken).ConfigureAwait(false);

        for (var index = nextIndex; index < snapshot.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slot = snapshot[index];
            if (slot.TrySettle(evaluatedAt, out var nextResult))
            {
                settledCount++;
                await FinalizeWithGateAsync(slot, nextResult, cancellationToken).ConfigureAwait(false);
            }
        }

        return settledCount;
    }

    // 启动阶段事件发布异常时强制回滚断电
    private async ValueTask RollbackPowerOffAsync(int slotId, Exception startupError)
    {
        try
        {
            await _powerPort.PowerOffAsync(slotId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception powerOffError)
        {
            throw new AggregateException(
                "Aging startup failed and emergency power-off encountered an error.",
                startupError,
                powerOffError);
        }
    }

    // 保留原始堆栈抛出单异常或聚合多异常
    public static void ThrowIfErrors(List<Exception>? errors)
    {
        if (errors is null || errors.Count == 0)
        {
            return;
        }

        if (errors.Count == 1)
        {
            ExceptionDispatchInfo.Capture(errors[0]).Throw();
        }

        throw new AggregateException(errors);
    }
}

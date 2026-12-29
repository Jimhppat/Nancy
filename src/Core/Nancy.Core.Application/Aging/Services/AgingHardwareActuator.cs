using System.Runtime.ExceptionServices;
using Nancy.Core.Abstractions.Events;
using Nancy.Core.Application.Aging.Events;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Services;

// 工位上下电重试、故障锁死急停与检查点执行器
internal sealed class AgingHardwareActuator
{
    private readonly IKernelEventBus _eventBus;
    private readonly IAgingSlotPowerPort _powerPort;
    private readonly IAgingResultSinkPort? _resultSink;
    private readonly IAgingCheckpointPort? _checkpointPort;
    private readonly int _maxPowerOffAttempts;

    // 绑定硬件、归档与检查点端口及重试次数
    public AgingHardwareActuator(
        IKernelEventBus eventBus,
        IAgingSlotPowerPort powerPort,
        IAgingResultSinkPort? resultSink,
        IAgingCheckpointPort? checkpointPort,
        int maxPowerOffAttempts)
    {
        _eventBus = eventBus;
        _powerPort = powerPort;
        _resultSink = resultSink;
        _checkpointPort = checkpointPort;
        _maxPowerOffAttempts = maxPowerOffAttempts;
    }

    // 闭合电源启动会话，隔离旁路事件订阅异常
    public async ValueTask StartSlotAsync(
        AgingSlotContext slot,
        AgingSession session,
        DateTimeOffset? resumeStartedAtUtc,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        slot.EnsureCanStart();
        await _powerPort.PowerOnAsync(slot.SlotId, cancellationToken).ConfigureAwait(false);

        var startTicks = timeProvider.GetTimestamp();
        var nowUtc = timeProvider.GetUtcNow();
        var originalStartedAt = resumeStartedAtUtc ?? nowUtc;

        // 物理已上电，旁路订阅异常不拉闸回滚主回路
        slot.AttachRunningSession(session, startTicks, originalStartedAt);

        var startedEvent = new AgingSessionStateChangedEvent(
            slot.SlotId,
            session.ProductId,
            AgingState.Pending,
            AgingState.Running,
            nowUtc);
        await _eventBus.PublishAsync(startedEvent, cancellationToken).ConfigureAwait(false);
    }

    // 占锁完成单次终态断电收尾并返回指定状态值
    public async ValueTask<TResult> CompleteTransitionAsync<TResult>(
        AgingSlotContext slot,
        AgingSessionResult result,
        TResult returnValue,
        CancellationToken cancellationToken)
    {
        await FinalizeWithGateAsync(slot, result, cancellationToken).ConfigureAwait(false);
        return returnValue;
    }

    // 占锁执行终态断电、检查点维护、归档与事件广播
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

    // 隔离执行单工位断电收尾并收集非致命异常
    public async ValueTask<List<Exception>?> FinalizeIsolatedAsync(
        AgingSlotContext slot,
        AgingSessionResult result,
        List<Exception>? errors,
        CancellationToken cancellationToken)
    {
        try
        {
            await FinalizeWithGateAsync(slot, result, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            errors ??= [];
            errors.Add(ex);
        }

        return errors;
    }

    // 在持锁上下文中执行断电重试、急停与归档
    public async ValueTask ExecuteTerminalSideEffectsAsync(
        AgingSlotContext slot,
        AgingSessionResult result,
        CancellationToken cancellationToken,
        bool preserveCheckpoint = false)
    {
        var errors = new List<Exception>();

        try
        {
            await ExecutePowerOffWithEscalationAsync(slot, result.ProductId, errors).ConfigureAwait(false);
            await SyncCheckpointOnTerminalAsync(result, errors, preserveCheckpoint, cancellationToken)
                .ConfigureAwait(false);
            await RecordResultSafeAsync(result, errors, cancellationToken).ConfigureAwait(false);
            await PublishStateChangedSafeAsync(result, errors, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            slot.CompleteFinalization();
        }

        ThrowIfErrors(errors);
    }

    // 重试切断电源，彻底失败时锁死并触发总急停
    private async ValueTask ExecutePowerOffWithEscalationAsync(
        AgingSlotContext slot,
        string productId,
        List<Exception> errors)
    {
        Exception? lastError = null;

        for (var attempt = 0; attempt < _maxPowerOffAttempts; attempt++)
        {
            try
            {
                await _powerPort.PowerOffAsync(slot.SlotId, CancellationToken.None).ConfigureAwait(false);
                return;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        slot.LockHardwareFault();
        errors.Add(lastError!);

        try
        {
            await _powerPort.EmergencyTripAsync(slot.SlotId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception tripError)
        {
            errors.Add(tripError);
        }

        try
        {
            var faultEvent = new AgingSlotHardwareFaultEvent(
                slot.SlotId,
                productId,
                lastError!,
                DateTimeOffset.UtcNow);
            await _eventBus.PublishAsync(faultEvent, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception publishError)
        {
            errors.Add(publishError);
        }
    }

    // 停机或设备故障保留检查点，其余终态执行清理
    private async ValueTask SyncCheckpointOnTerminalAsync(
        AgingSessionResult result,
        List<Exception> errors,
        bool preserveCheckpoint,
        CancellationToken cancellationToken)
    {
        if (_checkpointPort is null)
        {
            return;
        }

        try
        {
            if (preserveCheckpoint || result.FinalState == AgingState.DeviceFault)
            {
                AgingSlotCheckpoint[] snapshot =
                [
                    new(
                        result.SlotId,
                        result.ProductId,
                        result.ActualDuration,
                        result.StartedAtUtc,
                        result.CompletedAtUtc)
                ];
                await _checkpointPort.SaveCheckpointsAsync(snapshot, cancellationToken).ConfigureAwait(false);
                return;
            }

            await _checkpointPort.ClearCheckpointAsync(result.SlotId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            errors.Add(ex);
        }
    }

    // 归档终态结果并隔离归档异常
    private async ValueTask RecordResultSafeAsync(
        AgingSessionResult result,
        List<Exception>? errors,
        CancellationToken cancellationToken)
    {
        if (_resultSink is null)
        {
            return;
        }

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

    // 广播状态变更事件并隔离订阅方异常
    private async ValueTask PublishStateChangedSafeAsync(
        AgingSessionResult result,
        List<Exception>? errors,
        CancellationToken cancellationToken)
    {
        try
        {
            var changedEvent = new AgingSessionStateChangedEvent(
                result.SlotId,
                result.ProductId,
                AgingState.Running,
                result.FinalState,
                result.CompletedAtUtc,
                result.Failure);
            await _eventBus.PublishAsync(changedEvent, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            errors ??= [];
            errors.Add(ex);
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

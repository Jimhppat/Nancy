using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Services;

// 全机台看门狗巡检、到期结算与停机协调器
internal sealed class AgingPatrolCoordinator
{
    private readonly AgingSlotRegistry _slots;
    private readonly AgingHardwareActuator _actuator;
    private readonly TimeProvider _timeProvider;

    // 绑定定长工位表、硬件动作执行器与单调时钟源
    public AgingPatrolCoordinator(
        AgingSlotRegistry slots,
        AgingHardwareActuator actuator,
        TimeProvider timeProvider)
    {
        _slots = slots;
        _actuator = actuator;
        _timeProvider = timeProvider;
    }

    // 主动巡检单个工位的看门狗与到期合格状态
    public ValueTask<AgingState> PatrolSingleAsync(int slotId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var slot = _slots.GetRequiredSlot(slotId);
        if (!slot.TryEvaluatePatrol(
                _timeProvider.GetTimestamp(),
                _timeProvider.GetUtcNow(),
                _timeProvider,
                out var state,
                out var transitioned,
                out var terminalResult))
        {
            throw new KeyNotFoundException($"Aging slot '{slotId}' has no configured session.");
        }

        return transitioned
            ? _actuator.CompleteTransitionAsync(slot, terminalResult, state, cancellationToken)
            : ValueTask.FromResult(state);
    }

    // 零分配巡检全机台工位看门狗与到期合格状态
    public ValueTask<PatrolSweepReport> PatrolAllAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var rawSlots = _slots.RawSlots;
        var nowTimestamp = _timeProvider.GetTimestamp();
        var nowUtc = _timeProvider.GetUtcNow();

        for (var index = 0; index < rawSlots.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slot = rawSlots[index];
            if (slot.TryEvaluatePatrol(
                    nowTimestamp,
                    nowUtc,
                    _timeProvider,
                    out var state,
                    out var transitioned,
                    out var firstResult) && transitioned)
            {
                return ContinuePatrolAsync(
                    index + 1,
                    nowTimestamp,
                    nowUtc,
                    slot,
                    state,
                    firstResult,
                    cancellationToken);
            }
        }

        return ValueTask.FromResult(default(PatrolSweepReport));
    }

    // 批量中止全部运行中工位并隔离单通道异常
    public async ValueTask AbortAllSlotsAsync(
        CancellationToken cancellationToken,
        bool preserveCheckpoints = false)
    {
        var rawSlots = _slots.RawSlots;
        var nowTimestamp = _timeProvider.GetTimestamp();
        var nowUtc = _timeProvider.GetUtcNow();
        List<Exception>? errors = null;

        for (var index = 0; index < rawSlots.Length; index++)
        {
            var slot = rawSlots[index];
            await slot.LifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                if (slot.TryAbortIfRunning(nowTimestamp, nowUtc, _timeProvider, out var result))
                {
                    await _actuator
                        .ExecuteTerminalSideEffectsAsync(slot, result, cancellationToken, preserveCheckpoints)
                        .ConfigureAwait(false);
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

        AgingHardwareActuator.ThrowIfErrors(errors);
    }

    // 巡检首次触发跃迁后异步隔离续跑其余工位
    private async ValueTask<PatrolSweepReport> ContinuePatrolAsync(
        int nextIndex,
        long nowTimestamp,
        DateTimeOffset nowUtc,
        AgingSlotContext firstSlot,
        AgingState firstState,
        AgingSessionResult firstResult,
        CancellationToken cancellationToken)
    {
        int passed = 0, failed = 0, deviceFault = 0;
        AccumulateState(firstState, ref passed, ref failed, ref deviceFault);

        List<Exception>? errors = null;
        errors = await FinalizeIsolatedAsync(firstSlot, firstResult, errors, cancellationToken)
            .ConfigureAwait(false);

        var rawSlots = _slots.RawSlots;
        for (var index = nextIndex; index < rawSlots.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slot = rawSlots[index];

            if (!slot.TryEvaluatePatrol(
                    nowTimestamp,
                    nowUtc,
                    _timeProvider,
                    out var state,
                    out var transitioned,
                    out var nextResult) || !transitioned)
            {
                continue;
            }

            AccumulateState(state, ref passed, ref failed, ref deviceFault);
            errors = await FinalizeIsolatedAsync(slot, nextResult, errors, cancellationToken)
                .ConfigureAwait(false);
        }

        AgingHardwareActuator.ThrowIfErrors(errors);
        return new PatrolSweepReport(passed, failed, deviceFault);
    }

    // 隔离执行单工位断电收尾以防阻断其余工位
    private async ValueTask<List<Exception>?> FinalizeIsolatedAsync(
        AgingSlotContext slot,
        AgingSessionResult result,
        List<Exception>? errors,
        CancellationToken cancellationToken)
    {
        try
        {
            await _actuator.FinalizeWithGateAsync(slot, result, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            errors ??= [];
            errors.Add(ex);
        }

        return errors;
    }

    // 分类累加巡检触发的合格、不良与设备故障计数
    private static void AccumulateState(
        AgingState state,
        ref int passed,
        ref int failed,
        ref int deviceFault)
    {
        if (state == AgingState.Passed)
        {
            passed++;
        }
        else if (state == AgingState.Failed)
        {
            failed++;
        }
        else if (state == AgingState.DeviceFault)
        {
            deviceFault++;
        }
    }
}

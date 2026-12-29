using Nancy.Core.Application.Aging.Models;

namespace Nancy.Core.Application.Aging.Services;

// 热路径零分配单点与批量采样录入执行引擎
internal sealed class AgingSampleIngressEngine
{
    private readonly AgingSlotRegistry _slots;
    private readonly AgingHardwareActuator _actuator;
    private readonly TimeProvider _timeProvider;

    // 绑定定长工位表、硬件动作执行器与单调时钟源
    public AgingSampleIngressEngine(
        AgingSlotRegistry slots,
        AgingHardwareActuator actuator,
        TimeProvider timeProvider)
    {
        _slots = slots;
        _actuator = actuator;
        _timeProvider = timeProvider;
    }

    // 热路径无异常录入单点采样并返回通道状态码
    public ValueTask<SampleIngestStatus> IngestSingleAsync(
        in AgingSamplePoint sample,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_slots.TryGetSlot(sample.SlotId, out var slot))
        {
            return ValueTask.FromResult(SampleIngestStatus.InvalidSlotId);
        }

        var status = slot.EvaluateSample(sample, _timeProvider, out var transitioned, out var result);
        return transitioned
            ? _actuator.CompleteTransitionAsync(slot, result, status, cancellationToken)
            : ValueTask.FromResult(status);
    }

    // 热路径零分配批量采样，脏数据不中断整批
    public ValueTask<BatchIngestReport> IngestBatchAsync(
        ReadOnlyMemory<AgingSamplePoint> samples,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var span = samples.Span;
        int accepted = 0, rejected = 0, trips = 0;

        for (var index = 0; index < span.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ref readonly var sample = ref span[index];

            if (!_slots.TryGetSlot(sample.SlotId, out var slot))
            {
                rejected++;
                continue;
            }

            var status = slot.EvaluateSample(sample, _timeProvider, out var transitioned, out var result);
            AccumulateStatus(status, ref accepted, ref rejected, ref trips);

            if (transitioned)
            {
                return ContinueAfterTripAsync(
                    samples,
                    index + 1,
                    accepted,
                    rejected,
                    trips,
                    slot,
                    result,
                    cancellationToken);
            }
        }

        return ValueTask.FromResult(new BatchIngestReport(accepted, rejected, trips));
    }

    // 首次触发保护断电后异步隔离续跑剩余采样点
    private async ValueTask<BatchIngestReport> ContinueAfterTripAsync(
        ReadOnlyMemory<AgingSamplePoint> samples,
        int nextIndex,
        int accepted,
        int rejected,
        int trips,
        AgingSlotContext trippedSlot,
        AgingSessionResult firstResult,
        CancellationToken cancellationToken)
    {
        List<Exception>? errors = null;
        errors = await FinalizeIsolatedAsync(trippedSlot, firstResult, errors, cancellationToken)
            .ConfigureAwait(false);

        for (var index = nextIndex; index < samples.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sample = samples.Span[index];

            if (!_slots.TryGetSlot(sample.SlotId, out var slot))
            {
                rejected++;
                continue;
            }

            var status = slot.EvaluateSample(sample, _timeProvider, out var transitioned, out var nextResult);
            AccumulateStatus(status, ref accepted, ref rejected, ref trips);

            if (transitioned)
            {
                errors = await FinalizeIsolatedAsync(slot, nextResult, errors, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        AgingHardwareActuator.ThrowIfErrors(errors);
        return new BatchIngestReport(accepted, rejected, trips);
    }

    // 隔离执行单工位断电收尾以防阻断其余通道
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

    // 分类累加单点采样的接收、拒绝或保护动作计数
    private static void AccumulateStatus(
        SampleIngestStatus status,
        ref int accepted,
        ref int rejected,
        ref int trips)
    {
        switch (status)
        {
            case SampleIngestStatus.Accepted:
                accepted++;
                break;
            case SampleIngestStatus.TriggeredFailure:
            case SampleIngestStatus.TriggeredDeviceFault:
                accepted++;
                trips++;
                break;
            default:
                rejected++;
                break;
        }
    }
}

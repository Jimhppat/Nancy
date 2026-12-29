using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Hardware.Modules;

namespace Nancy.Core.Hardware.Pipeline;

// 单轮采集周期零分配栈上统计累加结构
internal struct PipelineCycleStats(long fallbackTimestamp)
{
    public readonly long FallbackTimestamp = fallbackTimestamp;
    public int PolledRaw;
    public int PushedDrained;
    public int Routed;
    public int SilentSkipped;
    public int UnmappedSkipped;
    public int DroppedPush;
    public int OfflineOrFaultedModules;

    // 汇总构建当前周期不可变管道统计报告
    public readonly PipelineCycleReport BuildReport(BatchIngestReport ingest) =>
        new(
            PolledRaw,
            PushedDrained,
            Routed,
            SilentSkipped,
            UnmappedSkipped,
            DroppedPush,
            OfflineOrFaultedModules,
            ingest);
}

// 执行O(1)拓扑查表、质量分级与标定调理
internal sealed class RawSignalConditioner
{
    private readonly CompiledChannelRoute[][] _routesByHandle;
    private readonly RawPushRingBuffer _pushRing;
    private readonly PushedRawEnvelope[] _pushDrainBuffer;
    private readonly AgingSamplePoint[] _ingestBatchBuffer;

    // 绑定路由表与推流队列并预分配批次缓冲
    public RawSignalConditioner(
        CompiledAcquisitionPlan plan,
        RawPushRingBuffer pushRing)
    {
        _routesByHandle = plan.RoutesByModuleHandle;
        _pushRing = pushRing;

        var maxDrain = Math.Min(pushRing.Capacity, Math.Max(64, plan.TotalMappedChannels * 4));
        _pushDrainBuffer = new PushedRawEnvelope[maxDrain];
        _ingestBatchBuffer = new AgingSamplePoint[plan.TotalMappedChannels * 2 + maxDrain];
    }

    // 获取本轮已标定路由的待入库采样切片
    public ReadOnlyMemory<AgingSamplePoint> GetRoutedSlice(int count) =>
        _ingestBatchBuffer.AsMemory(0, count);

    // 批量调理并路由单个轮询模块的原始采样切片
    public void ConditionPolledSlice(
        int moduleHandle,
        ReadOnlySpan<RawChannelSample> rawSamples,
        ref PipelineCycleStats stats)
    {
        for (var i = 0; i < rawSamples.Length; i++)
        {
            ConditionSingle(moduleHandle, in rawSamples[i], ref stats);
        }

        stats.PolledRaw += rawSamples.Length;
    }

    // 排空推流环形缓冲并完成全部帧的标定与路由
    public void DrainAndConditionPushed(ref PipelineCycleStats stats)
    {
        var drained = _pushRing.DrainTo(_pushDrainBuffer, out var dropped);
        stats.DroppedPush += dropped;
        stats.PushedDrained += drained;

        for (var i = 0; i < drained; i++)
        {
            ref readonly var env = ref _pushDrainBuffer[i];
            var sample = env.Sample;
            ConditionSingle(env.ModuleHandle, in sample, ref stats);
        }
    }

    // 对单帧原始通道采样执行质量映射与线性标定
    private void ConditionSingle(
        int moduleHandle,
        in RawChannelSample raw,
        ref PipelineCycleStats stats)
    {
        var routes = _routesByHandle[moduleHandle];
        if ((uint)raw.PhysicalChannel >= (uint)routes.Length)
        {
            stats.UnmappedSkipped++;
            return;
        }

        ref readonly var route = ref routes[raw.PhysicalChannel];
        if (!route.IsMapped)
        {
            stats.UnmappedSkipped++;
            return;
        }

        if (raw.Quality == RawChannelQuality.ChannelSilent)
        {
            stats.SilentSkipped++;
            return;
        }

        if (stats.Routed >= _ingestBatchBuffer.Length)
        {
            stats.DroppedPush++;
            return;
        }

        var timestamp = raw.MonotonicTimestamp != 0 ? raw.MonotonicTimestamp : stats.FallbackTimestamp;
        var engValue = raw.Quality == RawChannelQuality.SensorOpenOrFault
            ? double.NaN
            : route.Scale.Apply(raw.RawValue);

        _ingestBatchBuffer[stats.Routed++] = new AgingSamplePoint(
            route.SlotId,
            route.ItemIndex,
            engValue,
            timestamp);
    }
}

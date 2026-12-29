using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;

namespace Nancy.Core.Application.Aging.Hardware;

// 具体模块类型实现的采集与投递管道契约
public interface IAcquisitionPipeline : IAsyncDisposable
{
    // 采集管道唯一标识
    string PipelineId { get; }

    // 绑定业务采样入口并启动自驱动采集
    Task StartAsync(
        IAgingSampleIngressPort destination,
        CancellationToken cancellationToken = default);

    // 执行单步采集解码并批量投递至业务采样入口
    ValueTask<BatchIngestReport> StepOnceAsync(
        IAgingSampleIngressPort destination,
        CancellationToken cancellationToken = default);

    // 停止该模块类型的后台采集调度
    Task StopAsync(CancellationToken cancellationToken = default);
}

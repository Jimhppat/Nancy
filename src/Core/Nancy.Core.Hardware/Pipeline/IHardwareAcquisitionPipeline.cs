namespace Nancy.Core.Hardware.Pipeline;

// 驱动全机台模块采样汇聚与标定的管道契约
public interface IHardwareAcquisitionPipeline
{
    // 执行单轮轮询、推流排空、标定与入库
    ValueTask<PipelineCycleReport> RunCycleAsync(CancellationToken cancellationToken = default);
}

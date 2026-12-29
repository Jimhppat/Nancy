using Nancy.Core.Application.Aging.Models;

namespace Nancy.Core.Application.Aging.Ports;

// 面向采集适配器的零分配无异常采样输入端口
public interface IAgingSampleIngressPort
{
    // 将工位测试项名称解析为热路径整数索引
    bool TryResolveItemIndex(int slotId, string itemId, out int itemIndex);

    // 无异常录入单点采样并返回通道处理状态码
    ValueTask<SampleIngestStatus> IngestSampleAsync(
        AgingSamplePoint sample,
        CancellationToken cancellationToken = default);

    // 无异常批量录入采样点并返回分类统计摘要
    ValueTask<BatchIngestReport> IngestBatchAsync(
        ReadOnlyMemory<AgingSamplePoint> samples,
        CancellationToken cancellationToken = default);
}

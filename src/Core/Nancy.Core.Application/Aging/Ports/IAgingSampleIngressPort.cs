using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Ports;

// 面向采集适配器的零分配采样输入端口
public interface IAgingSampleIngressPort
{
    // 将工位测试项名称解析为热路径整数索引
    bool TryResolveItemIndex(int slotId, string itemId, out int itemIndex);

    // 录入单点采样，超限触发不良断电与事件
    ValueTask<AgingState> IngestSampleAsync(
        AgingSamplePoint sample,
        CancellationToken cancellationToken = default);

    // 批量录入缓冲区采样点并返回有效处理数
    ValueTask<int> IngestBatchAsync(
        ReadOnlyMemory<AgingSamplePoint> samples,
        CancellationToken cancellationToken = default);
}

using Nancy.Core.Application.Aging.Models;

namespace Nancy.Core.Application.Aging.Ports;

// 工位老化终态结算结果归档输出端口
public interface IAgingResultSinkPort
{
    // 持久化或上报单个工位老化终态结果
    ValueTask RecordResultAsync(
        AgingSessionResult result,
        CancellationToken cancellationToken = default);
}

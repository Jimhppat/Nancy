using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Ports;

// 工位老化启动、中止与进度结算输入端口
public interface IAgingControlPort
{
    // 在指定工位上电并启动产品老化会话
    ValueTask StartSessionAsync(
        int slotId,
        string productId,
        AgingSpecification specification,
        CancellationToken cancellationToken = default);

    // 中止指定工位运行中的老化并安全断电
    ValueTask AbortSessionAsync(int slotId, CancellationToken cancellationToken = default);

    // 结算指定工位进度，达标时自动断电完结
    ValueTask<bool> TrySettleSlotAsync(int slotId, CancellationToken cancellationToken = default);

    // 批量扫描运行中工位并结算到期合格会话
    ValueTask<int> SettleDueSessionsAsync(CancellationToken cancellationToken = default);
}

using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Ports;

// 工位老化启停、断点续跑、巡检与解锁输入端口
public interface IAgingControlPort
{
    // 在指定工位上电并启动全新产品老化会话
    ValueTask StartSessionAsync(
        int slotId,
        string productId,
        AgingSpecification specification,
        CancellationToken cancellationToken = default);

    // 从掉电检查点恢复累计时长并重新上电续跑
    ValueTask ResumeSessionAsync(
        AgingSlotCheckpoint checkpoint,
        AgingSpecification specification,
        CancellationToken cancellationToken = default);

    // 中止指定工位运行中的老化并安全断电
    ValueTask AbortSessionAsync(int slotId, CancellationToken cancellationToken = default);

    // 对单个工位执行看门狗与满时长合格主动巡检
    ValueTask<AgingState> PatrolSlotAsync(int slotId, CancellationToken cancellationToken = default);

    // 批量巡检全机台工位的看门狗超时与到期结算
    ValueTask<PatrolSweepReport> PatrolAllSlotsAsync(CancellationToken cancellationToken = default);

    // 将全部运行中工位进度刷入检查点输出端口
    ValueTask<int> FlushCheckpointsAsync(CancellationToken cancellationToken = default);

    // 人工确认排障后解除指定工位的硬件故障锁死
    void UnlockFaultedSlot(int slotId);
}

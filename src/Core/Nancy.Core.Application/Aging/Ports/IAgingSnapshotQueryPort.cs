using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Ports;

// 面向监控层的零分配状态与检查点查询端口
public interface IAgingSnapshotQueryPort
{
    // 机台预分配的固定物理工位总容量
    int SlotCapacity { get; }

    // 当前已挂载会话或锁死工位的数量
    int ConfiguredSlotCount { get; }

    // 按工位编号读取单个老化实时状态快照
    bool TryGetSlotSnapshot(int slotId, out AgingSlotSnapshot snapshot);

    // 按工位升序将有效快照拷贝至预分配缓冲区
    int CopySlotSnapshots(Span<AgingSlotSnapshot> destination);

    // 批量拷贝指定工位各测试项最新判定状态
    int CopyItemStatuses(int slotId, Span<AgingItemStatus> destination);

    // 批量提取全部运行中工位的断点续跑检查点
    int CopyCheckpoints(Span<AgingSlotCheckpoint> destination);
}

using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Domain.Aging;

namespace Nancy.Core.Application.Aging.Ports;

// 面向监控层的零分配状态快照查询端口
public interface IAgingSnapshotQueryPort
{
    // 当前已分配工位的总数量
    int SlotCount { get; }

    // 按工位编号读取单个老化状态快照
    bool TryGetSlotSnapshot(int slotId, out AgingSlotSnapshot snapshot);

    // 按工位升序将快照拷贝至预分配缓冲区
    int CopySlotSnapshots(Span<AgingSlotSnapshot> destination);

    // 批量拷贝指定工位各测试项最新判定状态
    int CopyItemStatuses(int slotId, Span<AgingItemStatus> destination);
}

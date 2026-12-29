using Nancy.Core.Application.Aging.Models;

namespace Nancy.Core.Application.Aging.Ports;

// 运行期老化进度掉电检查点读写持久化端口
public interface IAgingCheckpointPort
{
    // 读取持久化介质中校验有效的活跃工位检查点
    ValueTask<IReadOnlyList<AgingSlotCheckpoint>> LoadCheckpointsAsync(
        CancellationToken cancellationToken = default);

    // 批量持久化运行中工位的累计老化进度检查点
    ValueTask SaveCheckpointsAsync(
        ReadOnlyMemory<AgingSlotCheckpoint> checkpoints,
        CancellationToken cancellationToken = default);

    // 清理已正常完结或报废工位的持久化检查点
    ValueTask ClearCheckpointAsync(int slotId, CancellationToken cancellationToken = default);
}

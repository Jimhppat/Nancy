using Nancy.Core.Application.Aging.Models;

namespace Nancy.Plugins.Storage;

// 开机加载未完结掉电恢复检查点的读取端口
public interface IAgingCheckpointReaderPort
{
    // 读取磁盘中校验通过的全部活跃工位检查点
    ValueTask<IReadOnlyList<AgingSlotCheckpoint>> LoadCheckpointsAsync(
        CancellationToken cancellationToken = default);
}

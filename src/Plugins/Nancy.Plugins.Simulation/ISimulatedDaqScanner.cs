using Nancy.Core.Application.Aging.Models;

namespace Nancy.Plugins.Simulation;

// 虚拟采集板卡手动或周期单帧扫描触发接口
public interface ISimulatedDaqScanner
{
    // 零分配扫描带电工位并批量推入核心层
    ValueTask<BatchIngestReport> ScanOnceAsync(CancellationToken cancellationToken = default);
}

using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;

namespace Nancy.Core.Application.Aging.Services;

// 复用预分配缓冲区的检查点串行落盘协调器
internal sealed class AgingCheckpointCoordinator : IDisposable
{
    private readonly AgingSlotRegistry _slots;
    private readonly IAgingCheckpointPort? _checkpointPort;
    private readonly TimeProvider _timeProvider;
    private readonly AgingSlotCheckpoint[] _buffer;
    private readonly SemaphoreSlim _flushGate = new(1, 1);

    // 初始化定长检查点复用缓冲区与并发同步门控
    public AgingCheckpointCoordinator(
        AgingSlotRegistry slots,
        IAgingCheckpointPort? checkpointPort,
        TimeProvider timeProvider)
    {
        _slots = slots;
        _checkpointPort = checkpointPort;
        _timeProvider = timeProvider;
        _buffer = new AgingSlotCheckpoint[slots.Capacity];
    }

    // 批量提取运行中工位的检查点至目标缓冲区
    public int CopyCheckpoints(Span<AgingSlotCheckpoint> destination) =>
        _slots.CopyCheckpoints(
            _timeProvider.GetTimestamp(),
            _timeProvider.GetUtcNow(),
            _timeProvider,
            destination);

    // 利用预分配缓冲将运行中进度刷入检查点端口
    public async ValueTask<int> FlushAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_checkpointPort is null)
        {
            return 0;
        }

        await _flushGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var count = CopyCheckpoints(_buffer);
            if (count > 0)
            {
                await _checkpointPort
                    .SaveCheckpointsAsync(_buffer.AsMemory(0, count), cancellationToken)
                    .ConfigureAwait(false);
            }

            return count;
        }
        finally
        {
            _flushGate.Release();
        }
    }

    // 释放检查点刷盘并发门控信号量
    public void Dispose() => _flushGate.Dispose();
}

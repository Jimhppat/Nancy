using System.Diagnostics.CodeAnalysis;
using Nancy.Core.Application.Aging.Models;

namespace Nancy.Core.Application.Aging.Services;

// 按机台通道容量开机一次性预分配的工位表
internal sealed class AgingSlotRegistry : IDisposable, IAsyncDisposable
{
    private readonly AgingSlotContext[] _slots;

    // 按指定机台物理工位总数预分配定长连续数组
    public AgingSlotRegistry(int slotCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotCapacity);

        _slots = new AgingSlotContext[slotCapacity];
        for (var slotId = 0; slotId < slotCapacity; slotId++)
        {
            _slots[slotId] = new AgingSlotContext(slotId);
        }
    }

    public int Capacity => _slots.Length;

    public AgingSlotContext[] RawSlots => _slots;

    // 统计当前已挂载会话或处于锁死态的工位数
    public int CountConfiguredSlots()
    {
        var count = 0;
        for (var index = 0; index < _slots.Length; index++)
        {
            if (_slots[index].IsConfigured)
            {
                count++;
            }
        }

        return count;
    }

    // 按数组下标零分配寻址物理工位，越界返回假
    public bool TryGetSlot(int slotId, [NotNullWhen(true)] out AgingSlotContext? slot)
    {
        if ((uint)slotId < (uint)_slots.Length)
        {
            slot = _slots[slotId];
            return true;
        }

        slot = null;
        return false;
    }

    // 获取有效物理通道上下文，越界时抛出参数异常
    public AgingSlotContext GetRequiredSlot(int slotId)
    {
        if (TryGetSlot(slotId, out var slot))
        {
            return slot;
        }

        throw new ArgumentOutOfRangeException(
            nameof(slotId),
            $"SlotId '{slotId}' is outside machine capacity [0, {_slots.Length - 1}].");
    }

    // 按工位升序将有效快照拷贝至预分配缓冲区
    public int CopySnapshots(
        long nowTimestamp,
        TimeProvider timeProvider,
        Span<AgingSlotSnapshot> destination)
    {
        if (destination.IsEmpty)
        {
            return 0;
        }

        var written = 0;
        for (var index = 0; index < _slots.Length && written < destination.Length; index++)
        {
            if (_slots[index].TryCreateSnapshot(nowTimestamp, timeProvider, out var snapshot))
            {
                destination[written++] = snapshot;
            }
        }

        return written;
    }

    // 按工位升序将运行中检查点拷贝至目标缓冲区
    public int CopyCheckpoints(
        long nowTimestamp,
        DateTimeOffset nowUtc,
        TimeProvider timeProvider,
        Span<AgingSlotCheckpoint> destination)
    {
        if (destination.IsEmpty)
        {
            return 0;
        }

        var written = 0;
        for (var index = 0; index < _slots.Length && written < destination.Length; index++)
        {
            if (_slots[index].TryCreateCheckpoint(nowTimestamp, nowUtc, timeProvider, out var checkpoint))
            {
                destination[written++] = checkpoint;
            }
        }

        return written;
    }

    // 异步等待各工位在途硬件动作完成后释放资源
    public async ValueTask DisposeAsync()
    {
        for (var index = 0; index < _slots.Length; index++)
        {
            await _slots[index].DisposeAsync().ConfigureAwait(false);
        }
    }

    // 同步释放全部预分配工位持有的信号量资源
    public void Dispose()
    {
        for (var index = 0; index < _slots.Length; index++)
        {
            _slots[index].Dispose();
        }
    }
}

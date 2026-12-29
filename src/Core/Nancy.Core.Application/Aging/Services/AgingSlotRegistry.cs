using System.Collections.Concurrent;
using Nancy.Core.Application.Aging.Models;

namespace Nancy.Core.Application.Aging.Services;

// 线程安全工位上下文索引与有序快照注册表
internal sealed class AgingSlotRegistry : IDisposable, IAsyncDisposable
{
    private readonly ConcurrentDictionary<int, AgingSlotContext> _slotMap = new();
    private readonly Lock _tableSync = new();
    private AgingSlotContext[] _orderedSlots = [];

    public int Count => Volatile.Read(ref _orderedSlots).Length;

    public AgingSlotContext[] OrderedSnapshot => Volatile.Read(ref _orderedSlots);

    // 获取或延迟创建指定编号的工位上下文
    public AgingSlotContext GetOrCreate(int slotId) =>
        _slotMap.GetOrAdd(slotId, static id => new AgingSlotContext(id));

    // 尝试获取已挂载老化会话的工位上下文
    public bool TryGetConfigured(int slotId, out AgingSlotContext slot)
    {
        if (_slotMap.TryGetValue(slotId, out var found) && found.HasSession)
        {
            slot = found;
            return true;
        }

        slot = null!;
        return false;
    }

    // 获取必需的已配置工位上下文，缺失抛异常
    public AgingSlotContext GetRequiredConfigured(int slotId)
    {
        if (TryGetConfigured(slotId, out var slot))
        {
            return slot;
        }

        throw new KeyNotFoundException($"Aging slot '{slotId}' has no configured session.");
    }

    // 将首次激活的工位按编号升序并入快照数组
    public void PublishVisibleSlot(AgingSlotContext newSlot)
    {
        lock (_tableSync)
        {
            var current = _orderedSlots;
            for (var index = 0; index < current.Length; index++)
            {
                if (ReferenceEquals(current[index], newSlot))
                {
                    return;
                }
            }

            AgingSlotContext[] updated = [.. current, newSlot];
            Array.Sort(updated, static (left, right) => left.SlotId.CompareTo(right.SlotId));
            Volatile.Write(ref _orderedSlots, updated);
        }
    }

    // 按工位升序将快照拷贝至调用方预分配缓冲区
    public int CopySnapshots(DateTimeOffset observedAt, Span<AgingSlotSnapshot> destination)
    {
        if (destination.IsEmpty)
        {
            return 0;
        }

        var slots = Volatile.Read(ref _orderedSlots);
        var written = 0;

        for (var index = 0; index < slots.Length && written < destination.Length; index++)
        {
            if (slots[index].TryCreateSnapshot(observedAt, out var snapshot))
            {
                destination[written++] = snapshot;
            }
        }

        return written;
    }

    // 异步等待各工位收尾后释放全部上下文资源
    public async ValueTask DisposeAsync()
    {
        foreach (var slot in _slotMap.Values)
        {
            await slot.DisposeAsync().ConfigureAwait(false);
        }

        _slotMap.Clear();
        Volatile.Write(ref _orderedSlots, []);
    }

    // 释放全部工位上下文并清空快照索引表
    public void Dispose()
    {
        foreach (var slot in _slotMap.Values)
        {
            slot.Dispose();
        }

        _slotMap.Clear();
        Volatile.Write(ref _orderedSlots, []);
    }
}

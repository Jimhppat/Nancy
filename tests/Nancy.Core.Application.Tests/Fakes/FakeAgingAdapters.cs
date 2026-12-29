using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;

namespace Nancy.Core.Application.Tests.Fakes;

// 分离单调时钟与日历时钟的双轨测试时钟源
internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow;
    private long _monotonicTicks;

    // 使用指定初始日历时间构建双轨测试时钟
    public ManualTimeProvider(DateTimeOffset initialUtcNow)
    {
        _utcNow = initialUtcNow;
        _monotonicTicks = TimeSpan.FromHours(1).Ticks;
    }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    // 读取当前系统日历UTC时间戳
    public override DateTimeOffset GetUtcNow() => _utcNow;

    // 读取不受系统校时影响的单调硬件计数值
    public override long GetTimestamp() => _monotonicTicks;

    // 同步向前推进单调硬件时钟与日历时钟
    public long Advance(TimeSpan delta)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delta, TimeSpan.Zero);
        _monotonicTicks += delta.Ticks;
        _utcNow = _utcNow.Add(delta);
        return _monotonicTicks;
    }

    // 模拟NTP校时或人为修改系统日历时间跳变
    public void JumpWallClock(TimeSpan wallClockOffset)
    {
        _utcNow = _utcNow.Add(wallClockOffset);
    }
}

// 支持模拟分闸重试与总急停的虚拟电源端口
internal sealed class FakeSlotPowerPort : IAgingSlotPowerPort
{
    private readonly HashSet<int> _poweredSlots = [];

    public List<string> Operations { get; } = [];

    public List<int> EmergencyTrippedSlots { get; } = [];

    public Exception? NextPowerOnException { get; set; }

    public int RemainingPowerOffFailures { get; set; }

    // 模拟闭合工位电源并记录操作轨迹
    public ValueTask PowerOnAsync(int slotId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (NextPowerOnException is not null)
        {
            var error = NextPowerOnException;
            NextPowerOnException = null;
            throw error;
        }

        _poweredSlots.Add(slotId);
        Operations.Add($"on:{slotId}");
        return ValueTask.CompletedTask;
    }

    // 模拟切断工位电源，支持注入连续分闸失败次数
    public ValueTask PowerOffAsync(int slotId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (RemainingPowerOffFailures > 0)
        {
            RemainingPowerOffFailures--;
            Operations.Add($"off-fail:{slotId}");
            throw new IOException($"Slot {slotId} contactor stuck or RS485 CRC timeout.");
        }

        _poweredSlots.Remove(slotId);
        Operations.Add($"off:{slotId}");
        return ValueTask.CompletedTask;
    }

    // 模拟触发整柜总接触器脱扣急停动作
    public ValueTask EmergencyTripAsync(int faultedSlotId, CancellationToken cancellationToken = default)
    {
        _poweredSlots.Clear();
        EmergencyTrippedSlots.Add(faultedSlotId);
        Operations.Add($"estop:{faultedSlotId}");
        return ValueTask.CompletedTask;
    }

    // 查询指定工位当前是否处于带电状态
    public bool IsPowered(int slotId) => _poweredSlots.Contains(slotId);
}

// 收集终态结算结果的内存虚拟归档端口
internal sealed class FakeResultSinkPort : IAgingResultSinkPort
{
    public List<AgingSessionResult> Results { get; } = [];

    // 记录单次工位终态结算结果快照
    public ValueTask RecordResultAsync(
        AgingSessionResult result,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Results.Add(result);
        return ValueTask.CompletedTask;
    }
}

// 存储掉电恢复检查点的内存虚拟持久化端口
internal sealed class FakeCheckpointPort : IAgingCheckpointPort
{
    public Dictionary<int, AgingSlotCheckpoint> Saved { get; } = [];

    // 返回内存中已持久化的全部检查点快照列表
    public ValueTask<IReadOnlyList<AgingSlotCheckpoint>> LoadCheckpointsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyList<AgingSlotCheckpoint>>([.. Saved.Values]);
    }

    // 批量写入或覆盖各工位最新老化进度检查点
    public ValueTask SaveCheckpointsAsync(
        ReadOnlyMemory<AgingSlotCheckpoint> checkpoints,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var item in checkpoints.Span)
        {
            Saved[item.SlotId] = item;
        }

        return ValueTask.CompletedTask;
    }

    // 移除指定已完结工位的检查点记录
    public ValueTask ClearCheckpointAsync(int slotId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Saved.Remove(slotId);
        return ValueTask.CompletedTask;
    }
}

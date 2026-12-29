using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;

namespace Nancy.Core.Application.Tests.Fakes;

// 可控步进的测试用虚拟时钟提供器
internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow;

    // 使用指定初始UTC时间构建虚拟时钟
    public ManualTimeProvider(DateTimeOffset initialUtcNow)
    {
        _utcNow = initialUtcNow;
    }

    // 读取当前受控的UTC时间戳
    public override DateTimeOffset GetUtcNow() => _utcNow;

    // 将当前时钟向前推进指定时长
    public DateTimeOffset Advance(TimeSpan delta)
    {
        _utcNow = _utcNow.Add(delta);
        return _utcNow;
    }
}

// 记录上下电动作与模拟故障的虚拟硬件端口
internal sealed class FakeSlotPowerPort : IAgingSlotPowerPort
{
    private readonly HashSet<int> _poweredSlots = [];

    public List<string> Operations { get; } = [];

    public Exception? NextPowerOnException { get; set; }

    public Exception? NextPowerOffException { get; set; }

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

    // 模拟切断工位电源并记录操作轨迹
    public ValueTask PowerOffAsync(int slotId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _poweredSlots.Remove(slotId);
        Operations.Add($"off:{slotId}");

        if (NextPowerOffException is not null)
        {
            var error = NextPowerOffException;
            NextPowerOffException = null;
            throw error;
        }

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

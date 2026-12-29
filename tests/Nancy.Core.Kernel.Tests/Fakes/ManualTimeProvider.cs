namespace Nancy.Core.Kernel.Tests.Fakes;

// 手动推进并触发单次定时器的测试时钟源
internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly Lock _sync = new();
    private readonly List<ManualTimer> _pending = [];
    private DateTimeOffset _utcNow;

    // 以指定初始日历时间构建测试时钟
    public ManualTimeProvider(DateTimeOffset initialUtcNow)
    {
        _utcNow = initialUtcNow;
    }

    // 读取当前手动日历时间
    public override DateTimeOffset GetUtcNow()
    {
        lock (_sync)
        {
            return _utcNow;
        }
    }

    // 创建仅随手动推进触发的单次定时器
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    // 推进时钟并回调全部到期定时器
    public void Advance(TimeSpan delta)
    {
        ManualTimer[] due;
        lock (_sync)
        {
            _utcNow = _utcNow.Add(delta);
            due = [.. _pending.Where(timer => timer.DueAt <= _utcNow)];
            _pending.RemoveAll(timer => timer.DueAt <= _utcNow);
        }

        foreach (var timer in due)
        {
            timer.Fire();
        }
    }

    // 登记定时器到期时刻，无限时长则仅撤销
    private void Schedule(ManualTimer timer, TimeSpan dueTime)
    {
        lock (_sync)
        {
            _pending.Remove(timer);
            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                return;
            }

            timer.DueAt = _utcNow.Add(dueTime);
            _pending.Add(timer);
        }
    }

    // 由测试时钟手动触发的单次定时器
    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset DueAt { get; set; }

        // 执行定时器回调
        public void Fire() => callback(state);

        // 重设到期时刻，不支持周期触发
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (period != Timeout.InfiniteTimeSpan)
            {
                throw new NotSupportedException("ManualTimeProvider only supports one-shot timers.");
            }

            owner.Schedule(this, dueTime);
            return true;
        }

        // 撤销尚未触发的定时器
        public void Dispose() => owner.Schedule(this, Timeout.InfiniteTimeSpan);

        // 异步撤销尚未触发的定时器
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

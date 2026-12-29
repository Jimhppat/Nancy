namespace Nancy.Plugins.Scheduler;

// 老化周期看门狗巡检与检查点落盘调度参数
public readonly record struct AgingSchedulerOptions
{
    public static readonly AgingSchedulerOptions Default = new(
        PatrolInterval: TimeSpan.FromMilliseconds(200),
        CheckpointFlushInterval: TimeSpan.FromSeconds(30));

    // 构建调度周期配置并校验时间间隔必须为正数
    public AgingSchedulerOptions(TimeSpan PatrolInterval, TimeSpan CheckpointFlushInterval)
    {
        if (PatrolInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(PatrolInterval),
                "PatrolInterval must be greater than zero.");
        }

        if (CheckpointFlushInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(CheckpointFlushInterval),
                "CheckpointFlushInterval must be greater than zero.");
        }

        this.PatrolInterval = PatrolInterval;
        this.CheckpointFlushInterval = CheckpointFlushInterval;
    }

    public TimeSpan PatrolInterval { get; }

    public TimeSpan CheckpointFlushInterval { get; }
}

namespace Nancy.Core.Kernel;

// 内核各生命周期阶段的时限配置
public sealed record KernelOptions
{
    // 运行时定时器可接受的最大时限
    private static readonly TimeSpan MaxTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    // 单插件初始化与启动各自的时限，可设为无限
    public TimeSpan PluginStartupTimeout
    {
        get;
        init => field = value == Timeout.InfiniteTimeSpan
            ? value
            : RequireBounded(value, nameof(PluginStartupTimeout));
    } = TimeSpan.FromSeconds(30);

    // 单插件停止与销毁各自的硬时限
    public TimeSpan PluginShutdownTimeout
    {
        get;
        init => field = RequireBounded(value, nameof(PluginShutdownTimeout));
    } = TimeSpan.FromSeconds(10);

    // 单次状态或故障通知的派发时限
    public TimeSpan NotificationTimeout
    {
        get;
        init => field = RequireBounded(value, nameof(NotificationTimeout));
    } = TimeSpan.FromSeconds(10);

    // 校验时限为正且不超过定时器上限
    private static TimeSpan RequireBounded(TimeSpan value, string optionName)
    {
        if (value <= TimeSpan.Zero || value > MaxTimeout)
        {
            throw new ArgumentOutOfRangeException(
                optionName,
                value,
                $"{optionName} must be greater than zero and at most {MaxTimeout}.");
        }

        return value;
    }
}

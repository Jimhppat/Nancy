namespace Nancy.Host.Desktop.Runtime;

// 宿主存储目录、项目画像与定时节拍配置
public sealed class AgingCabinetHostOptions
{
    // 初始化目录、可插拔项目画像与调度周期
    public AgingCabinetHostOptions(
        string? storageDirectory = null,
        int slotCapacity = 16,
        AgingProjectProfile? projectProfile = null,
        TimeSpan? uiRefreshInterval = null,
        TimeSpan? daqScanInterval = null,
        TimeSpan? patrolInterval = null,
        TimeSpan? checkpointFlushInterval = null,
        TimeSpan? defaultTargetDuration = null,
        bool enableAutoBackgroundLoops = true)
    {
        Profile = projectProfile ?? DefaultSimulatedProfileFactory.Create(slotCapacity);
        SlotCapacity = Profile.Topology.SlotCapacity;

        StorageDirectory = string.IsNullOrWhiteSpace(storageDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Nancy",
                "CabinetData")
            : storageDirectory;
        UiRefreshInterval = ValidatePositive(uiRefreshInterval ?? TimeSpan.FromMilliseconds(150), nameof(uiRefreshInterval));
        DaqScanInterval = ValidatePositive(daqScanInterval ?? TimeSpan.FromMilliseconds(100), nameof(daqScanInterval));
        PatrolInterval = ValidatePositive(patrolInterval ?? TimeSpan.FromMilliseconds(200), nameof(patrolInterval));
        CheckpointFlushInterval = ValidatePositive(checkpointFlushInterval ?? TimeSpan.FromSeconds(2), nameof(checkpointFlushInterval));
        DefaultTargetDuration = ValidatePositive(defaultTargetDuration ?? TimeSpan.FromSeconds(60), nameof(defaultTargetDuration));
        EnableAutoBackgroundLoops = enableAutoBackgroundLoops;
    }

    public AgingProjectProfile Profile { get; }

    public string StorageDirectory { get; }

    public int SlotCapacity { get; }

    public TimeSpan UiRefreshInterval { get; }

    public TimeSpan DaqScanInterval { get; }

    public TimeSpan PatrolInterval { get; }

    public TimeSpan CheckpointFlushInterval { get; }

    public TimeSpan DefaultTargetDuration { get; }

    public bool EnableAutoBackgroundLoops { get; }

    // 校验时间间隔参数必须严格大于零
    private static TimeSpan ValidatePositive(TimeSpan value, string paramName)
    {
        if (value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(paramName, "Interval must be greater than zero.");
        }

        return value;
    }
}

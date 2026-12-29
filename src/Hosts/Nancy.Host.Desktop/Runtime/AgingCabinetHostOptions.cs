using Nancy.Core.Domain.Aging;

namespace Nancy.Host.Desktop.Runtime;

// 上位机老化柜宿主运行时装配与节拍参数
public sealed class AgingCabinetHostOptions
{
    // 初始化上位机老化柜容量、目录与定时节拍
    public AgingCabinetHostOptions(
        string? storageDirectory = null,
        int slotCapacity = 16,
        TimeSpan? uiRefreshInterval = null,
        TimeSpan? daqScanInterval = null,
        TimeSpan? patrolInterval = null,
        TimeSpan? checkpointFlushInterval = null,
        TimeSpan? defaultTargetDuration = null,
        bool enableAutoBackgroundLoops = true)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotCapacity);

        StorageDirectory = string.IsNullOrWhiteSpace(storageDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Nancy",
                "CabinetData")
            : storageDirectory;
        SlotCapacity = slotCapacity;
        UiRefreshInterval = ValidatePositive(uiRefreshInterval ?? TimeSpan.FromMilliseconds(150), nameof(uiRefreshInterval));
        DaqScanInterval = ValidatePositive(daqScanInterval ?? TimeSpan.FromMilliseconds(100), nameof(daqScanInterval));
        PatrolInterval = ValidatePositive(patrolInterval ?? TimeSpan.FromMilliseconds(200), nameof(patrolInterval));
        CheckpointFlushInterval = ValidatePositive(checkpointFlushInterval ?? TimeSpan.FromSeconds(2), nameof(checkpointFlushInterval));
        DefaultTargetDuration = ValidatePositive(defaultTargetDuration ?? TimeSpan.FromSeconds(60), nameof(defaultTargetDuration));
        EnableAutoBackgroundLoops = enableAutoBackgroundLoops;
    }

    public string StorageDirectory { get; }

    public int SlotCapacity { get; }

    public TimeSpan UiRefreshInterval { get; }

    public TimeSpan DaqScanInterval { get; }

    public TimeSpan PatrolInterval { get; }

    public TimeSpan CheckpointFlushInterval { get; }

    public TimeSpan DefaultTargetDuration { get; }

    public bool EnableAutoBackgroundLoops { get; }

    // 构建包含电压、电流与温度双层阈值的规格
    public static AgingSpecification CreateStandardSpecification(
        TimeSpan targetDuration,
        TimeSpan? maxSilenceDuration = null)
    {
        TestItemRule[] rules =
        [
            new(
                "Voltage",
                minValue: 4.75,
                maxValue: 5.25,
                maxContinuousFailureDuration: TimeSpan.FromSeconds(1.5),
                hardMinValue: 4.20,
                hardMaxValue: 5.80),
            new(
                "Current",
                minValue: 0.80,
                maxValue: 1.50,
                maxContinuousFailureDuration: TimeSpan.FromSeconds(1.5),
                hardMinValue: 0.10,
                hardMaxValue: 2.50),
            new(
                "Temperature",
                minValue: 20.0,
                maxValue: 75.0,
                maxContinuousFailureDuration: TimeSpan.FromSeconds(2.0),
                hardMinValue: 0.0,
                hardMaxValue: 95.0)
        ];

        return new AgingSpecification(
            targetDuration,
            rules,
            maxSilenceDuration ?? TimeSpan.FromSeconds(2.5));
    }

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

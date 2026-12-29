namespace Nancy.Core.Domain.Aging;

// 单次采样数值分级评估结果
public enum SampleReadingGrade
{
    // 位于软阈值合格区间内
    InBounds,

    // 超出软阈值但未触及安全硬极限
    SoftOutOfBounds,

    // 触及安全硬极限需零延迟瞬断
    HardOutOfBounds,

    // 非有限数值表示传感器或链路异常
    SensorInvalid
}

// 单个测试项的双层保护区间与防抖规则
public sealed class TestItemRule
{
    // 构建测试项软硬双层阈值与防抖时长规则
    public TestItemRule(
        string itemId,
        double minValue,
        double maxValue,
        TimeSpan maxContinuousFailureDuration = default,
        double hardMinValue = double.NegativeInfinity,
        double hardMaxValue = double.PositiveInfinity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        ValidateThresholds(minValue, maxValue, hardMinValue, hardMaxValue);

        if (maxContinuousFailureDuration < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxContinuousFailureDuration),
                "Continuous failure duration cannot be negative.");
        }

        ItemId = itemId.Trim();
        MinValue = minValue;
        MaxValue = maxValue;
        MaxContinuousFailureDuration = maxContinuousFailureDuration;
        HardMinValue = hardMinValue;
        HardMaxValue = hardMaxValue;
    }

    public string ItemId { get; }

    public double MinValue { get; }

    public double MaxValue { get; }

    public double HardMinValue { get; }

    public double HardMaxValue { get; }

    public TimeSpan MaxContinuousFailureDuration { get; }

    // 判定单次采样值是否落入软阈值合格区间
    public bool IsSatisfiedBy(double value) =>
        EvaluateReading(value) == SampleReadingGrade.InBounds;

    // 按传感器有效性与硬软阈值对采样值分级
    public SampleReadingGrade EvaluateReading(double value)
    {
        if (!double.IsFinite(value))
        {
            return SampleReadingGrade.SensorInvalid;
        }

        if (value < HardMinValue || value > HardMaxValue)
        {
            return SampleReadingGrade.HardOutOfBounds;
        }

        if (value < MinValue || value > MaxValue)
        {
            return SampleReadingGrade.SoftOutOfBounds;
        }

        return SampleReadingGrade.InBounds;
    }

    // 校验软硬阈值非空且硬极限包裹软区间
    private static void ValidateThresholds(
        double minValue,
        double maxValue,
        double hardMinValue,
        double hardMaxValue)
    {
        if (double.IsNaN(minValue) || double.IsNaN(maxValue) ||
            double.IsNaN(hardMinValue) || double.IsNaN(hardMaxValue))
        {
            throw new ArgumentException("Threshold values cannot be NaN.");
        }

        if (minValue > maxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(minValue),
                "MinValue cannot be greater than MaxValue.");
        }

        if (hardMinValue > minValue || hardMaxValue < maxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(hardMinValue),
                "Hard limits must enclose the soft threshold range [MinValue, MaxValue].");
        }
    }
}

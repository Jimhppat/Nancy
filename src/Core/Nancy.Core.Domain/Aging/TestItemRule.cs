namespace Nancy.Core.Domain.Aging;

// 单个测试项的合格区间与连续不良防抖规则
public sealed class TestItemRule
{
    // 构建测试项规则并校验区间与防抖时长
    public TestItemRule(
        string itemId,
        double minValue,
        double maxValue,
        TimeSpan maxContinuousFailureDuration = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);

        if (double.IsNaN(minValue) || double.IsNaN(maxValue))
        {
            throw new ArgumentException("Threshold values cannot be NaN.");
        }

        if (minValue > maxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(minValue),
                "MinValue cannot be greater than MaxValue.");
        }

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
    }

    public string ItemId { get; }

    public double MinValue { get; }

    public double MaxValue { get; }

    public TimeSpan MaxContinuousFailureDuration { get; }

    // 判定单次采样数值是否落入合格区间
    public bool IsSatisfiedBy(double value) =>
        !double.IsNaN(value) && value >= MinValue && value <= MaxValue;
}

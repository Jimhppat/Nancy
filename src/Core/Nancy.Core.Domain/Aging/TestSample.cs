namespace Nancy.Core.Domain.Aging;

// 单次测试项采样数值与时间戳值对象
public readonly record struct TestSample
{
    // 构建采样记录并校验测试项标识非空
    public TestSample(string itemId, double value, DateTimeOffset sampledAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);

        ItemId = itemId.Trim();
        Value = value;
        SampledAt = sampledAt;
    }

    public string ItemId { get; }

    public double Value { get; }

    public DateTimeOffset SampledAt { get; }
}

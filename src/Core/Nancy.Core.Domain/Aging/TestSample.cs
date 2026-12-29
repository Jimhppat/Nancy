namespace Nancy.Core.Domain.Aging;

// 单次测试项采样数值与单调相对耗时值对象
public readonly record struct TestSample
{
    // 构建采样记录并校验标识非空与单调耗时
    public TestSample(string itemId, double value, TimeSpan elapsed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);

        if (elapsed < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(elapsed),
                "Sample monotonic elapsed duration cannot be negative.");
        }

        ItemId = itemId.Trim();
        Value = value;
        Elapsed = elapsed;
    }

    public string ItemId { get; }

    public double Value { get; }

    public TimeSpan Elapsed { get; }
}

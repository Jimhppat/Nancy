using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Tests.Plugins;

// 插件只读元数据与契约声明校验单元测试
public sealed class PluginDescriptorTests
{
    private interface IPowerContract;

    private interface IChamberContract;

    private static readonly Version DefaultVersion = new(1, 0, 0);

    // 验证空白标识或空白名称均被拦截并抛异常
    [Theory]
    [InlineData("", "ValidName")]
    [InlineData("   ", "ValidName")]
    [InlineData("valid.id", "")]
    [InlineData("valid.id", "   ")]
    public void Constructor_BlankIdOrName_ShouldThrowArgumentException(string id, string name)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            new PluginDescriptor(id, name, DefaultVersion));
    }

    // 验证空版本号与空契约项均被拦截
    [Fact]
    public void Constructor_NullVersionOrNullContract_ShouldThrow()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new PluginDescriptor("nancy.core", "Core", null!));

        Assert.Throws<ArgumentException>(() =>
            new PluginDescriptor("nancy.core", "Core", DefaultVersion, requiredServices: [null!]));
    }

    // 验证首尾空白裁剪、契约去重与缺省为空
    [Fact]
    public void Constructor_ShouldTrimDeduplicateAndDefaultToEmptyContracts()
    {
        var descriptor = new PluginDescriptor(
            "  nancy.aging  ",
            "  Aging Module  ",
            DefaultVersion,
            providedServices: [typeof(IChamberContract), typeof(IChamberContract)],
            requiredServices: [typeof(IPowerContract), typeof(IPowerContract)]);

        Assert.Equal("nancy.aging", descriptor.Id);
        Assert.Equal("Aging Module", descriptor.Name);
        Assert.Equal([typeof(IChamberContract)], descriptor.ProvidedServices);
        Assert.Equal([typeof(IPowerContract)], descriptor.RequiredServices);
        Assert.Empty(descriptor.OptionalServices);
        Assert.Empty(descriptor.CollectedServices);
    }

    // 验证同一契约不能出现在任意两类声明中
    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 2)]
    [InlineData(0, 3)]
    [InlineData(1, 2)]
    [InlineData(1, 3)]
    [InlineData(2, 3)]
    public void Constructor_ContractDeclaredInTwoKinds_ShouldThrowNamingBothKinds(int firstKind, int secondKind)
    {
        string[] kindNames =
        [
            nameof(PluginDescriptor.ProvidedServices),
            nameof(PluginDescriptor.RequiredServices),
            nameof(PluginDescriptor.OptionalServices),
            nameof(PluginDescriptor.CollectedServices),
        ];
        var declarations = new Type[]?[4];
        declarations[firstKind] = [typeof(IPowerContract)];
        declarations[secondKind] = [typeof(IPowerContract)];

        var ex = Assert.Throws<ArgumentException>(() => new PluginDescriptor(
            "nancy.power",
            "Power",
            DefaultVersion,
            declarations[0],
            declarations[1],
            declarations[2],
            declarations[3]));

        Assert.Contains(kindNames[firstKind], ex.Message);
        Assert.Contains(kindNames[secondKind], ex.Message);
    }
}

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
    }

    // 验证同一契约不能出现在两类互斥声明中
    [Fact]
    public void Constructor_OverlappingDeclarations_ShouldThrowArgumentException()
    {
        Type[] power = [typeof(IPowerContract)];

        Assert.Throws<ArgumentException>(() =>
            new PluginDescriptor("nancy.power", "Power", DefaultVersion, providedServices: power, requiredServices: power));
        Assert.Throws<ArgumentException>(() =>
            new PluginDescriptor("nancy.power", "Power", DefaultVersion, providedServices: power, optionalServices: power));
        Assert.Throws<ArgumentException>(() =>
            new PluginDescriptor("nancy.power", "Power", DefaultVersion, requiredServices: power, optionalServices: power));
    }
}

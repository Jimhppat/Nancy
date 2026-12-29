using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Tests.Plugins;

// 插件只读元数据校验与规范化单元测试
public sealed class PluginDescriptorTests
{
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

    // 验证空版本号与空依赖项标识均被拦截
    [Fact]
    public void Constructor_NullVersionOrBlankDependency_ShouldThrow()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new PluginDescriptor("nancy.core", "Core", null!));

        Assert.ThrowsAny<ArgumentException>(() =>
            new PluginDescriptor("nancy.core", "Core", DefaultVersion, ["  "]));
    }

    // 验证首尾空白裁剪、忽略大小写去重与空依赖
    [Fact]
    public void Constructor_ShouldTrimDeduplicateAndHandleNullDependencies()
    {
        var descriptor = new PluginDescriptor(
            "  nancy.aging  ",
            "  Aging Module  ",
            DefaultVersion,
            [" nancy.power ", "NANCY.POWER", "nancy.chamber"]);

        Assert.Equal("nancy.aging", descriptor.Id);
        Assert.Equal("Aging Module", descriptor.Name);
        Assert.Equal(["nancy.power", "nancy.chamber"], descriptor.Dependencies);

        var withoutDeps = new PluginDescriptor("nancy.solo", "Solo", DefaultVersion, dependencies: null);
        Assert.Empty(withoutDeps.Dependencies);
    }

    // 验证插件元数据拦截自身循环依赖声明
    [Fact]
    public void Constructor_SelfDependency_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new PluginDescriptor(
                "nancy.power",
                "Power",
                DefaultVersion,
                ["  NANCY.POWER  "]));
    }
}

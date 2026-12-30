using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Kernel.Plugins;

namespace Nancy.Core.Kernel.Tests.Plugins;

// 契约供需推导的拓扑排序与异常拦截单元测试
public sealed class PluginDependencyResolverTests
{
    private interface ITransport;

    private interface IPower;

    private interface IChamber;

    private static readonly Version DefaultVersion = new(1, 0, 0);

    // 验证多级契约依赖按提供方优先的拓扑顺序输出
    [Fact]
    public void ResolveStartupOrder_ValidDag_ShouldReturnTopologicalOrder()
    {
        var scheduler = Describe("nancy.scheduler", requires: [typeof(IPower), typeof(IChamber)]);
        var chamber = Describe("nancy.chamber", provides: [typeof(IChamber)], requires: [typeof(ITransport)]);
        var power = Describe("nancy.power", provides: [typeof(IPower)], requires: [typeof(ITransport)]);
        var transport = Describe("nancy.transport", provides: [typeof(ITransport)]);

        var orderedIds = Resolve(scheduler, chamber, power, transport);

        Assert.Equal(["nancy.transport", "nancy.chamber", "nancy.power", "nancy.scheduler"], orderedIds);
    }

    // 验证必需契约无提供方时报出插件与契约
    [Fact]
    public void ResolveStartupOrder_MissingRequiredService_ShouldThrowNamingPluginAndContract()
    {
        var scheduler = Describe("nancy.scheduler", requires: [typeof(IPower)]);

        var ex = Assert.Throws<InvalidOperationException>(() => Resolve(scheduler));

        Assert.Contains("nancy.scheduler", ex.Message);
        Assert.Contains(nameof(IPower), ex.Message);
    }

    // 验证必需契约由宿主提供时无需插件提供方
    [Fact]
    public void ResolveStartupOrder_RequiredServiceProvidedByHost_ShouldSucceed()
    {
        var scheduler = Describe("nancy.scheduler", requires: [typeof(IPower)]);

        var ordered = PluginDependencyResolver.ResolveStartupOrder(
            [scheduler],
            contract => contract == typeof(IPower));

        Assert.Single(ordered);
    }

    // 验证可选契约有提供方则排其后，无提供方则忽略
    [Fact]
    public void ResolveStartupOrder_OptionalService_ShouldOrderAfterProviderOnlyWhenPresent()
    {
        var consumer = Describe("nancy.consumer", optional: [typeof(IPower)]);
        var power = Describe("nancy.power", provides: [typeof(IPower)]);

        Assert.Equal(["nancy.power", "nancy.consumer"], Resolve(consumer, power));
        Assert.Equal(["nancy.consumer"], Resolve(consumer));
    }

    // 验证同一契约出现两个提供方时被拦截
    [Fact]
    public void ResolveStartupOrder_DuplicateProvider_ShouldThrowNamingBothPlugins()
    {
        var first = Describe("nancy.power.a", provides: [typeof(IPower)]);
        var second = Describe("nancy.power.b", provides: [typeof(IPower)]);

        var ex = Assert.Throws<InvalidOperationException>(() => Resolve(first, second));

        Assert.Contains("nancy.power.a", ex.Message);
        Assert.Contains("nancy.power.b", ex.Message);
    }

    // 验证循环依赖报错只列出环上的插件
    [Fact]
    public void ResolveStartupOrder_CircularDependency_ShouldReportOnlyTheCycle()
    {
        var alpha = Describe("plugin.alpha", provides: [typeof(ITransport)], requires: [typeof(IPower)]);
        var beta = Describe("plugin.beta", provides: [typeof(IPower)], requires: [typeof(ITransport)]);
        var bystander = Describe("plugin.bystander", requires: [typeof(ITransport)]);

        var ex = Assert.Throws<InvalidOperationException>(() => Resolve(bystander, alpha, beta));

        Assert.Contains("plugin.alpha -> plugin.beta -> plugin.alpha", ex.Message);
        Assert.DoesNotContain("plugin.bystander", ex.Message);
    }

    // 构建仅含契约供需声明的插件描述
    private static PluginDescriptor Describe(
        string id,
        Type[]? provides = null,
        Type[]? requires = null,
        Type[]? optional = null) =>
        new(id, id, DefaultVersion, provides, requires, optional);

    // 在宿主不提供任何契约的前提下解析启动顺序
    private static string[] Resolve(params PluginDescriptor[] descriptors) =>
        [.. PluginDependencyResolver.ResolveStartupOrder(descriptors, _ => false).Select(item => item.Id)];
}

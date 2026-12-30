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
            contract => contract == typeof(IPower) ? 1 : 0);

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

    // 验证必需契约有两个提供方时报出消费方与全部提供方
    [Fact]
    public void ResolveStartupOrder_RequiredServiceWithTwoProviders_ShouldThrowNamingConsumerAndProviders()
    {
        var first = Describe("nancy.power.a", provides: [typeof(IPower)]);
        var second = Describe("nancy.power.b", provides: [typeof(IPower)]);
        var consumer = Describe("nancy.consumer", requires: [typeof(IPower)]);

        var ex = Assert.Throws<InvalidOperationException>(() => Resolve(first, second, consumer));

        Assert.Contains("nancy.consumer", ex.Message);
        Assert.Contains("nancy.power.a", ex.Message);
        Assert.Contains("nancy.power.b", ex.Message);
    }

    // 验证可选契约有两个提供方时同样被拦截
    [Fact]
    public void ResolveStartupOrder_OptionalServiceWithTwoProviders_ShouldThrow()
    {
        var first = Describe("nancy.power.a", provides: [typeof(IPower)]);
        var second = Describe("nancy.power.b", provides: [typeof(IPower)]);
        var consumer = Describe("nancy.consumer", optional: [typeof(IPower)]);

        Assert.Throws<InvalidOperationException>(() => Resolve(first, second, consumer));
    }

    // 验证宿主实例与插件提供方合计超过一个时被拦截
    [Fact]
    public void ResolveStartupOrder_RequiredServiceFromHostAndPlugin_ShouldThrowNamingHost()
    {
        var power = Describe("nancy.power", provides: [typeof(IPower)]);
        var consumer = Describe("nancy.consumer", requires: [typeof(IPower)]);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            PluginDependencyResolver.ResolveStartupOrder([power, consumer], _ => 1));

        Assert.Contains("the host", ex.Message);
    }

    // 验证集合契约接受任意个提供方并排在全部提供方之后
    [Fact]
    public void ResolveStartupOrder_CollectedService_ShouldOrderAfterEveryProvider()
    {
        var collector = Describe("nancy.collector", collects: [typeof(IPower)]);
        var first = Describe("nancy.power.a", provides: [typeof(IPower)]);
        var second = Describe("nancy.power.b", provides: [typeof(IPower)]);

        Assert.Equal(["nancy.power.a", "nancy.power.b", "nancy.collector"], Resolve(collector, first, second));
        Assert.Equal(["nancy.collector"], Resolve(collector));
    }

    // 验证无人要求唯一时同一契约可有多个提供方
    [Fact]
    public void ResolveStartupOrder_TwoProvidersWithoutSingleConsumer_ShouldSucceed()
    {
        var first = Describe("nancy.power.a", provides: [typeof(IPower)]);
        var second = Describe("nancy.power.b", provides: [typeof(IPower)]);

        Assert.Equal(["nancy.power.a", "nancy.power.b"], Resolve(first, second));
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
        Type[]? optional = null,
        Type[]? collects = null) =>
        new(id, id, DefaultVersion, provides, requires, optional, collects);

    // 在宿主不提供任何契约的前提下解析启动顺序
    private static string[] Resolve(params PluginDescriptor[] descriptors) =>
        [.. PluginDependencyResolver.ResolveStartupOrder(descriptors, _ => 0).Select(item => item.Id)];
}

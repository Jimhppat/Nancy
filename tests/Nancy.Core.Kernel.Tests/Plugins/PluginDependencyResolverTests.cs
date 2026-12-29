using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Kernel.Plugins;

namespace Nancy.Core.Kernel.Tests.Plugins;

// 插件依赖拓扑排序与异常拦截单元测试
public sealed class PluginDependencyResolverTests
{
    private static readonly Version DefaultVersion = new(1, 0, 0);

    // 验证多级依赖按被依赖优先的拓扑顺序输出
    [Fact]
    public void ResolveStartupOrder_ValidDag_ShouldReturnTopologicalOrder()
    {
        var scheduler = new PluginDescriptor("nancy.scheduler", "Scheduler", DefaultVersion, ["nancy.power", "nancy.chamber"]);
        var chamber = new PluginDescriptor("nancy.chamber", "Chamber", DefaultVersion, ["nancy.transport"]);
        var power = new PluginDescriptor("nancy.power", "Power", DefaultVersion, ["nancy.transport"]);
        var transport = new PluginDescriptor("nancy.transport", "Transport", DefaultVersion);

        var ordered = PluginDependencyResolver.ResolveStartupOrder([scheduler, chamber, power, transport]);
        var orderedIds = ordered.Select(item => item.Id).ToArray();

        Assert.Equal(["nancy.transport", "nancy.chamber", "nancy.power", "nancy.scheduler"], orderedIds);
    }

    // 验证缺失前置依赖时抛出异常
    [Fact]
    public void ResolveStartupOrder_MissingDependency_ShouldThrowInvalidOperationException()
    {
        var scheduler = new PluginDescriptor("nancy.scheduler", "Scheduler", DefaultVersion, ["nancy.missing"]);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            PluginDependencyResolver.ResolveStartupOrder([scheduler]));

        Assert.Contains("nancy.missing", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // 验证循环依赖被检测并拦截
    [Fact]
    public void ResolveStartupOrder_CircularDependency_ShouldThrowInvalidOperationException()
    {
        var alpha = new PluginDescriptor("plugin.a", "A", DefaultVersion, ["plugin.c"]);
        var beta = new PluginDescriptor("plugin.b", "B", DefaultVersion, ["plugin.a"]);
        var gamma = new PluginDescriptor("plugin.c", "C", DefaultVersion, ["plugin.b"]);

        Assert.Throws<InvalidOperationException>(() =>
            PluginDependencyResolver.ResolveStartupOrder([alpha, beta, gamma]));
    }
}

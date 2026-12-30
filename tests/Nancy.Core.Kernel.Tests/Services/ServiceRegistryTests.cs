using Nancy.Core.Kernel.Services;

namespace Nancy.Core.Kernel.Tests.Services;

// 多实例服务契约注册表单元测试
public sealed class ServiceRegistryTests
{
    private interface ISamplePort
    {
        string Name { get; }
    }

    private sealed class SampleAdapter(string name) : ISamplePort
    {
        public string Name { get; } = name;
    }

    // 验证服务单例注册与正常解析
    [Fact]
    public void RegisterAndResolve_ShouldReturnSameInstance()
    {
        var registry = new ServiceRegistry();
        var adapter = new SampleAdapter("Primary");

        registry.Register<ISamplePort>(adapter);

        Assert.True(registry.TryResolve<ISamplePort>(out var resolved));
        Assert.Same(adapter, resolved);
        Assert.Same(adapter, registry.ResolveRequired<ISamplePort>());
    }

    // 验证同一契约可注册多个实例并按注册顺序全部取回
    [Fact]
    public void ResolveAll_MultipleInstances_ShouldReturnAllInRegistrationOrder()
    {
        var registry = new ServiceRegistry();
        registry.Register<ISamplePort>(new SampleAdapter("First"));
        registry.Register<ISamplePort>(new SampleAdapter("Second"));

        var all = registry.ResolveAll<ISamplePort>();

        Assert.Equal(["First", "Second"], all.Select(item => item.Name).ToArray());
    }

    // 验证契约有多个实例时按唯一解析会抛异常而非任选其一
    [Fact]
    public void ResolveSingle_MultipleInstances_ShouldThrowInsteadOfPickingOne()
    {
        var registry = new ServiceRegistry();
        registry.Register<ISamplePort>(new SampleAdapter("First"));
        registry.Register<ISamplePort>(new SampleAdapter("Second"));

        var ex = Assert.Throws<InvalidOperationException>(() => registry.TryResolve<ISamplePort>(out _));

        Assert.Contains(nameof(ServiceRegistry.ResolveAll), ex.Message);
        Assert.Throws<InvalidOperationException>(() => registry.ResolveRequired<ISamplePort>());
    }

    // 验证解析未注册服务时的返回与异常行为
    [Fact]
    public void Resolve_UnregisteredService_ShouldFailGracefullyOrThrow()
    {
        var registry = new ServiceRegistry();

        Assert.False(registry.TryResolve<ISamplePort>(out var missing));
        Assert.Null(missing);
        Assert.Throws<InvalidOperationException>(() => registry.ResolveRequired<ISamplePort>());
        Assert.Empty(registry.ResolveAll<ISamplePort>());
    }
}

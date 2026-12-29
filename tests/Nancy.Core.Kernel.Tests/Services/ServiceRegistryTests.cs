using Nancy.Core.Kernel.Services;

namespace Nancy.Core.Kernel.Tests.Services;

// 服务契约注册表单元测试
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

    // 验证重复注册同一服务契约时抛出异常
    [Fact]
    public void Register_DuplicateService_ShouldThrowInvalidOperationException()
    {
        var registry = new ServiceRegistry();
        registry.Register<ISamplePort>(new SampleAdapter("First"));

        Assert.Throws<InvalidOperationException>(() =>
            registry.Register<ISamplePort>(new SampleAdapter("Second")));
    }

    // 验证解析未注册服务时的返回与异常行为
    [Fact]
    public void Resolve_UnregisteredService_ShouldFailGracefullyOrThrow()
    {
        var registry = new ServiceRegistry();

        Assert.False(registry.TryResolve<ISamplePort>(out var missing));
        Assert.Null(missing);
        Assert.Throws<InvalidOperationException>(() => registry.ResolveRequired<ISamplePort>());
    }
}

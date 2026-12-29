using Nancy.Core.Abstractions.Events;
using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Abstractions.Services;

namespace Nancy.Core.Kernel.Plugins;

// 微内核插件受控运行上下文实现
public sealed class PluginContext : IPluginContext
{
    private readonly Func<Exception, CancellationToken, ValueTask>? _faultReporter;

    // 构建插件运行上下文并绑定可选报障委托
    public PluginContext(
        IServiceRegistry services,
        IKernelEventBus eventBus,
        Func<Exception, CancellationToken, ValueTask>? faultReporter = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(eventBus);

        Services = services;
        EventBus = eventBus;
        _faultReporter = faultReporter;
    }

    public IServiceRegistry Services { get; }

    public IKernelEventBus EventBus { get; }

    // 上报运行期未恢复故障并触发内核状态隔离
    public ValueTask ReportFaultAsync(Exception exception, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exception);
        cancellationToken.ThrowIfCancellationRequested();

        return _faultReporter is null
            ? ValueTask.CompletedTask
            : _faultReporter(exception, cancellationToken);
    }
}

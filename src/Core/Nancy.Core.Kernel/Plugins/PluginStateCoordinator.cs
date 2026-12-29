using Nancy.Core.Abstractions.Events;
using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Abstractions.Services;
using Nancy.Core.Kernel.Services;

namespace Nancy.Core.Kernel.Plugins;

// 插件状态流转、服务归属清理与故障事件协调器
internal sealed class PluginStateCoordinator
{
    private readonly IServiceRegistry _rootServices;
    private readonly ServiceRegistry? _ownedRegistry;
    private readonly IKernelEventBus _eventBus;

    // 绑定根服务注册表与内核事件总线
    public PluginStateCoordinator(IServiceRegistry rootServices, IKernelEventBus eventBus)
    {
        _rootServices = rootServices;
        _ownedRegistry = rootServices as ServiceRegistry;
        _eventBus = eventBus;
    }

    // 构建带依赖权限边界与报障通道的插件上下文
    public IPluginContext CreateContextFor(PluginRegistration registration)
    {
        var descriptor = registration.Descriptor;
        IServiceRegistry scopedServices = _ownedRegistry is null
            ? _rootServices
            : new PluginScopedServiceRegistry(_ownedRegistry, descriptor.Id, descriptor.Dependencies);

        return new PluginContext(
            scopedServices,
            _eventBus,
            (exception, _) => HandleFaultAsync(registration, exception));
    }

    // 执行插件状态跃迁、清理失效服务并发布事件
    public async ValueTask TransitionAsync(PluginRegistration registration, PluginState nextState)
    {
        var pluginId = registration.Descriptor.Id;
        var previousState = registration.TransitionTo(nextState);

        if (nextState is PluginState.Faulted or PluginState.Disposed)
        {
            _ownedRegistry?.RemoveServicesOwnedBy(pluginId);
        }

        var changedEvent = new PluginStateChanged(
            pluginId,
            previousState,
            nextState,
            DateTimeOffset.UtcNow);
        await _eventBus.PublishAsync(changedEvent, CancellationToken.None).ConfigureAwait(false);
    }

    // 尝试切换故障态、清理归属服务并广播故障事件
    public async ValueTask HandleFaultAsync(
        PluginRegistration registration,
        Exception exception,
        List<Exception>? collector = null)
    {
        var pluginId = registration.Descriptor.Id;

        if (registration.TryTransitionTo(PluginState.Faulted, out var previousState))
        {
            _ownedRegistry?.RemoveServicesOwnedBy(pluginId);
            var changedEvent = new PluginStateChanged(
                pluginId,
                previousState,
                PluginState.Faulted,
                DateTimeOffset.UtcNow);
            await CapturePublishAsync(
                    () => _eventBus.PublishAsync(changedEvent, CancellationToken.None),
                    collector)
                .ConfigureAwait(false);
        }

        var faultedEvent = new PluginFaulted(pluginId, exception, DateTimeOffset.UtcNow);
        await CapturePublishAsync(
                () => _eventBus.PublishAsync(faultedEvent, CancellationToken.None),
                collector)
            .ConfigureAwait(false);
    }

    // 执行通知动作并将衍生异常并入聚合列表
    private static async ValueTask CapturePublishAsync(
        Func<ValueTask> action,
        List<Exception>? collector)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception ex) when (collector is not null)
        {
            collector.Add(ex);
        }
    }
}

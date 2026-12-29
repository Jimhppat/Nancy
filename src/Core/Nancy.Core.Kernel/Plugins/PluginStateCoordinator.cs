using Nancy.Core.Abstractions.Events;
using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Kernel.Services;

namespace Nancy.Core.Kernel.Plugins;

// 插件状态流转、服务归属清理与故障事件协调器
internal sealed class PluginStateCoordinator
{
    private readonly ServiceRegistry _services;
    private readonly IKernelEventBus _eventBus;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _notificationTimeout;

    // 绑定服务注册表、事件总线、时间源与通知时限
    public PluginStateCoordinator(
        ServiceRegistry services,
        IKernelEventBus eventBus,
        TimeProvider timeProvider,
        TimeSpan notificationTimeout)
    {
        _services = services;
        _eventBus = eventBus;
        _timeProvider = timeProvider;
        _notificationTimeout = notificationTimeout;
    }

    // 构建带依赖权限边界与报障通道的插件上下文
    public IPluginContext CreateContextFor(PluginRegistration registration)
    {
        var descriptor = registration.Descriptor;
        var scopedServices = new PluginScopedServiceRegistry(_services, descriptor.Id, descriptor.Dependencies);

        return new PluginContext(
            scopedServices,
            _eventBus,
            (exception, _) => HandleFaultAsync(registration, exception));
    }

    // 执行状态跃迁并隔离通知，订阅异常入收集器
    public async ValueTask TransitionAsync(
        PluginRegistration registration,
        PluginState nextState,
        List<Exception> notificationErrors)
    {
        var pluginId = registration.Descriptor.Id;
        var previousState = registration.TransitionTo(nextState);

        if (nextState is PluginState.Faulted or PluginState.Disposed)
        {
            _services.RemoveServicesOwnedBy(pluginId);
        }

        var changedEvent = new PluginStateChanged(
            pluginId,
            previousState,
            nextState,
            _timeProvider.GetUtcNow());
        await NotifyIsolatedAsync(changedEvent, notificationErrors).ConfigureAwait(false);
    }

    // 切换故障态、清理归属服务并隔离广播故障事件
    public async ValueTask HandleFaultAsync(
        PluginRegistration registration,
        Exception exception,
        List<Exception>? collector = null)
    {
        var pluginId = registration.Descriptor.Id;
        var notificationErrors = collector ?? [];

        if (registration.TryTransitionTo(PluginState.Faulted, out var previousState))
        {
            _services.RemoveServicesOwnedBy(pluginId);
            var changedEvent = new PluginStateChanged(
                pluginId,
                previousState,
                PluginState.Faulted,
                _timeProvider.GetUtcNow());
            await NotifyIsolatedAsync(changedEvent, notificationErrors).ConfigureAwait(false);
        }

        var faultedEvent = new PluginFaulted(pluginId, exception, _timeProvider.GetUtcNow());
        await NotifyIsolatedAsync(faultedEvent, notificationErrors).ConfigureAwait(false);

        // 运行期报障的通知异常交还上报方
        if (collector is null)
        {
            PluginLifecycleRunner.ThrowIfErrors(notificationErrors);
        }
    }

    // 限时发布通知并将订阅方异常并入收集器
    private async ValueTask NotifyIsolatedAsync<TEvent>(
        TEvent kernelEvent,
        List<Exception> notificationErrors)
        where TEvent : IKernelEvent
    {
        using var timeoutCts = new CancellationTokenSource(_notificationTimeout, _timeProvider);

        try
        {
            await _eventBus
                .PublishAsync(kernelEvent, timeoutCts.Token)
                .AsTask()
                .WaitAsync(timeoutCts.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            notificationErrors.Add(new TimeoutException(
                $"Subscribers of '{typeof(TEvent).Name}' did not complete within {_notificationTimeout}."));
        }
        catch (Exception ex)
        {
            notificationErrors.Add(ex);
        }
    }
}

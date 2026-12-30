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

    // 构建绑定当前实例的受限服务视图与报障通道
    public IPluginContext CreateContextFor(PluginRegistration registration)
    {
        var instance = registration.Plugin;
        var scopedServices = new PluginScopedServiceRegistry(
            _services,
            instance.Descriptor,
            register => registration.TryRunWhileActive(instance, register));

        // 实例被重建替换后其迟到报障不再生效
        return new PluginContext(
            scopedServices,
            _eventBus,
            (exception, _) => registration.IsCurrentInstance(instance)
                ? ReportRuntimeFaultAsync(registration, exception)
                : ValueTask.CompletedTask);
    }

    // 校验插件已注册其声明提供的全部服务
    public void EnsureProvidedServicesRegistered(PluginRegistration registration)
    {
        var descriptor = registration.Descriptor;
        var unregistered = descriptor.ProvidedServices
            .FirstOrDefault(contract => !_services.IsOwnedBy(contract, descriptor.Id));

        if (unregistered is not null)
        {
            throw new InvalidOperationException(
                $"Plugin '{descriptor.Id}' declares service '{unregistered.FullName}' in ProvidedServices but did not register it during {nameof(IPlugin.InitializeAsync)}.");
        }
    }

    // 执行状态跃迁并隔离通知，订阅异常入收集器
    public async ValueTask TransitionAsync(
        PluginRegistration registration,
        PluginState nextState,
        List<Exception> notificationErrors,
        NotificationCircuit circuit)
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
        await NotifyIsolatedAsync(changedEvent, notificationErrors, circuit).ConfigureAwait(false);
    }

    // 切换故障态、清理归属服务并隔离广播故障事件
    public async ValueTask HandleFaultAsync(
        PluginRegistration registration,
        Exception exception,
        List<Exception> notificationErrors,
        NotificationCircuit circuit)
    {
        var pluginId = registration.Descriptor.Id;

        if (registration.TryTransitionTo(PluginState.Faulted, out var previousState))
        {
            _services.RemoveServicesOwnedBy(pluginId);
            var changedEvent = new PluginStateChanged(
                pluginId,
                previousState,
                PluginState.Faulted,
                _timeProvider.GetUtcNow());
            await NotifyIsolatedAsync(changedEvent, notificationErrors, circuit).ConfigureAwait(false);
        }

        var faultedEvent = new PluginFaulted(pluginId, exception, _timeProvider.GetUtcNow());
        await NotifyIsolatedAsync(faultedEvent, notificationErrors, circuit).ConfigureAwait(false);
    }

    // 处理运行期报障并将通知异常交还上报方
    private async ValueTask ReportRuntimeFaultAsync(PluginRegistration registration, Exception exception)
    {
        var notificationErrors = new List<Exception>();
        await HandleFaultAsync(registration, exception, notificationErrors, new NotificationCircuit())
            .ConfigureAwait(false);
        LifecycleErrors.ThrowIfAny(notificationErrors);
    }

    // 限时发布通知，订阅方超时后熔断同类通知
    private async ValueTask NotifyIsolatedAsync<TEvent>(
        TEvent kernelEvent,
        List<Exception> notificationErrors,
        NotificationCircuit circuit)
        where TEvent : IKernelEvent
    {
        if (circuit.IsTripped<TEvent>())
        {
            return;
        }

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
            circuit.Trip<TEvent>();
            notificationErrors.Add(new TimeoutException(
                $"Subscribers of '{typeof(TEvent).Name}' did not complete within {_notificationTimeout}; " +
                "later notifications of this type are skipped for the rest of this operation."));
        }
        catch (Exception ex)
        {
            notificationErrors.Add(ex);
        }
    }
}

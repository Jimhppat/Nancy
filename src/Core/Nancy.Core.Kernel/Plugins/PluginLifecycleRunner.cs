using System.Runtime.ExceptionServices;
using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Plugins;

// 有序插件集合的初始化、启停与超时保护执行器
internal static class PluginLifecycleRunner
{
    // 两阶段启动全部插件并返回期间的通知异常
    public static async Task<List<Exception>> InitializeAndStartAsync(
        IReadOnlyList<PluginRegistration> ordered,
        PluginStateCoordinator coordinator,
        TimeSpan shutdownTimeout,
        CancellationToken cancellationToken)
    {
        var notificationErrors = new List<Exception>();

        try
        {
            await InitializeAllAsync(ordered, coordinator, notificationErrors, cancellationToken)
                .ConfigureAwait(false);
            await StartAllWithRollbackAsync(
                    ordered,
                    coordinator,
                    shutdownTimeout,
                    notificationErrors,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (notificationErrors.Count > 0)
        {
            // 启动失败时一并带出此前的通知异常
            throw new AggregateException(
                "Kernel startup failed and state-change subscribers also failed.",
                [ex, .. notificationErrors]);
        }

        return notificationErrors;
    }

    // 按逆序带超时停止插件以防阻塞底层安全断电
    public static async Task<List<Exception>> StopRunningReverseAsync(
        IReadOnlyList<PluginRegistration> ordered,
        PluginStateCoordinator coordinator,
        TimeSpan shutdownTimeout,
        CancellationToken cancellationToken)
    {
        var errors = new List<Exception>();

        for (var index = ordered.Count - 1; index >= 0; index--)
        {
            var registration = ordered[index];
            if (registration.State != PluginState.Running)
            {
                continue;
            }

            try
            {
                await coordinator.TransitionAsync(registration, PluginState.Stopping, errors).ConfigureAwait(false);
                await RunBoundedStopAsync(registration.Plugin, shutdownTimeout, cancellationToken)
                    .ConfigureAwait(false);
                await coordinator.TransitionAsync(registration, PluginState.Stopped, errors).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
                await coordinator.HandleFaultAsync(registration, ex, errors).ConfigureAwait(false);
            }
        }

        return errors;
    }

    // 按逆序带硬超时释放全部尚未销毁的插件实例
    public static async Task<List<Exception>> DisposeAllReverseAsync(
        IReadOnlyList<PluginRegistration> ordered,
        PluginStateCoordinator coordinator,
        TimeSpan shutdownTimeout)
    {
        var errors = new List<Exception>();

        for (var index = ordered.Count - 1; index >= 0; index--)
        {
            var registration = ordered[index];
            if (registration.State == PluginState.Disposed)
            {
                continue;
            }

            await DisposeSingleAsync(registration, coordinator, shutdownTimeout, errors).ConfigureAwait(false);
        }

        return errors;
    }

    // 带超时保护销毁单个插件并上报衍生故障
    public static async Task DisposeSingleAsync(
        PluginRegistration registration,
        PluginStateCoordinator coordinator,
        TimeSpan shutdownTimeout,
        List<Exception> errors)
    {
        try
        {
            await registration.Plugin.DisposeAsync().AsTask().WaitAsync(shutdownTimeout).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            errors.Add(ex);
            await coordinator.HandleFaultAsync(registration, ex, errors).ConfigureAwait(false);
        }

        try
        {
            await coordinator.TransitionAsync(registration, PluginState.Disposed, errors).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            errors.Add(ex);
        }
    }

    // 保留原始堆栈抛出单异常或聚合异常
    public static void ThrowIfErrors(IReadOnlyList<Exception> errors)
    {
        if (errors.Count == 0)
        {
            return;
        }

        if (errors.Count == 1)
        {
            ExceptionDispatchInfo.Capture(errors[0]).Throw();
        }

        throw new AggregateException(errors);
    }

    // 按拓扑正序初始化全部待初始化插件
    private static async Task InitializeAllAsync(
        IReadOnlyList<PluginRegistration> ordered,
        PluginStateCoordinator coordinator,
        List<Exception> notificationErrors,
        CancellationToken cancellationToken)
    {
        foreach (var registration in ordered)
        {
            if (registration.State != PluginState.Registered)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            await coordinator
                .TransitionAsync(registration, PluginState.Initializing, notificationErrors)
                .ConfigureAwait(false);
            var context = coordinator.CreateContextFor(registration);

            try
            {
                await registration.Plugin.InitializeAsync(context, cancellationToken).ConfigureAwait(false);
                await coordinator
                    .TransitionAsync(registration, PluginState.Initialized, notificationErrors)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                List<Exception> errors = [ex];
                await coordinator.HandleFaultAsync(registration, ex, errors).ConfigureAwait(false);
                ThrowIfErrors(errors);
            }
        }
    }

    // 按序启动插件，中途失败自动带超时逆序回滚
    private static async Task StartAllWithRollbackAsync(
        IReadOnlyList<PluginRegistration> ordered,
        PluginStateCoordinator coordinator,
        TimeSpan shutdownTimeout,
        List<Exception> notificationErrors,
        CancellationToken cancellationToken)
    {
        var started = new List<PluginRegistration>(ordered.Count);

        foreach (var registration in ordered)
        {
            var startErrors = await TryStartSingleAsync(
                    registration,
                    coordinator,
                    notificationErrors,
                    cancellationToken)
                .ConfigureAwait(false);
            if (startErrors is null)
            {
                started.Add(registration);
                continue;
            }

            // 逆序回滚已启动插件且单插件受停机超时约束
            var rollbackErrors = await StopRunningReverseAsync(
                    started,
                    coordinator,
                    shutdownTimeout,
                    CancellationToken.None)
                .ConfigureAwait(false);
            if (rollbackErrors.Count == 0)
            {
                ThrowIfErrors(startErrors);
            }

            List<Exception> allErrors = [.. startErrors, .. rollbackErrors];
            throw new AggregateException("Plugin startup failed and rollback encountered errors.", allErrors);
        }
    }

    // 使用联动超时令牌与硬超时等待单插件停机
    private static async Task RunBoundedStopAsync(
        IPlugin plugin,
        TimeSpan shutdownTimeout,
        CancellationToken externalToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        timeoutCts.CancelAfter(shutdownTimeout);
        await plugin.StopAsync(timeoutCts.Token).WaitAsync(shutdownTimeout, externalToken).ConfigureAwait(false);
    }

    // 启动单个插件并在异常时触发故障状态上报
    private static async Task<List<Exception>?> TryStartSingleAsync(
        PluginRegistration registration,
        PluginStateCoordinator coordinator,
        List<Exception> notificationErrors,
        CancellationToken cancellationToken)
    {
        if (registration.State == PluginState.Running)
        {
            return null;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await coordinator
                .TransitionAsync(registration, PluginState.Starting, notificationErrors)
                .ConfigureAwait(false);
            await registration.Plugin.StartAsync(cancellationToken).ConfigureAwait(false);
            await coordinator
                .TransitionAsync(registration, PluginState.Running, notificationErrors)
                .ConfigureAwait(false);
            return null;
        }
        catch (Exception ex)
        {
            List<Exception> errors = [ex];
            if (registration.State == PluginState.Starting)
            {
                await coordinator.HandleFaultAsync(registration, ex, errors).ConfigureAwait(false);
            }

            return errors;
        }
    }
}

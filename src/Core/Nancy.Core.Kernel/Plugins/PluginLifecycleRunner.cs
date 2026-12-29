using System.Runtime.ExceptionServices;
using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Plugins;

// 有序插件集合的初始化、启停与回滚执行器
internal static class PluginLifecycleRunner
{
    // 按拓扑正序初始化全部待初始化插件
    public static async Task InitializeAllAsync(
        IReadOnlyList<PluginRegistration> ordered,
        PluginStateCoordinator coordinator,
        CancellationToken cancellationToken)
    {
        foreach (var registration in ordered)
        {
            if (registration.State != PluginState.Registered)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            await coordinator.TransitionAsync(registration, PluginState.Initializing).ConfigureAwait(false);
            var context = coordinator.CreateContextFor(registration.Descriptor);

            try
            {
                await registration.Plugin.InitializeAsync(context, cancellationToken).ConfigureAwait(false);
                await coordinator.TransitionAsync(registration, PluginState.Initialized).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                List<Exception> errors = [ex];
                await coordinator.HandleFaultAsync(registration, ex, errors).ConfigureAwait(false);
                ThrowIfErrors(errors);
            }
        }
    }

    // 按序启动插件，中途失败自动逆序回滚
    public static async Task StartAllWithRollbackAsync(
        IReadOnlyList<PluginRegistration> ordered,
        PluginStateCoordinator coordinator,
        CancellationToken cancellationToken)
    {
        var started = new List<PluginRegistration>(ordered.Count);

        foreach (var registration in ordered)
        {
            var startErrors = await TryStartSingleAsync(registration, coordinator, cancellationToken)
                .ConfigureAwait(false);
            if (startErrors is null)
            {
                started.Add(registration);
                continue;
            }

            // 逆序回滚本次已启动的插件
            var rollbackErrors = await StopRunningReverseAsync(started, coordinator, CancellationToken.None)
                .ConfigureAwait(false);
            if (rollbackErrors.Count == 0)
            {
                ThrowIfErrors(startErrors);
            }

            List<Exception> allErrors = [.. startErrors, .. rollbackErrors];
            throw new AggregateException("Plugin startup failed and rollback encountered errors.", allErrors);
        }
    }

    // 按逆序停止指定集合中的运行态插件
    public static async Task<List<Exception>> StopRunningReverseAsync(
        IReadOnlyList<PluginRegistration> ordered,
        PluginStateCoordinator coordinator,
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
                await coordinator.TransitionAsync(registration, PluginState.Stopping).ConfigureAwait(false);
                await registration.Plugin.StopAsync(cancellationToken).ConfigureAwait(false);
                await coordinator.TransitionAsync(registration, PluginState.Stopped).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
                await coordinator.HandleFaultAsync(registration, ex, errors).ConfigureAwait(false);
            }
        }

        return errors;
    }

    // 按逆序释放全部尚未销毁的插件实例
    public static async Task<List<Exception>> DisposeAllReverseAsync(
        IReadOnlyList<PluginRegistration> ordered,
        PluginStateCoordinator coordinator)
    {
        var errors = new List<Exception>();

        for (var index = ordered.Count - 1; index >= 0; index--)
        {
            var registration = ordered[index];
            if (registration.State == PluginState.Disposed)
            {
                continue;
            }

            await DisposeSingleAsync(registration, coordinator, errors).ConfigureAwait(false);
        }

        return errors;
    }

    // 销毁单个插件实例并发布故障与状态变更事件
    public static async Task DisposeSingleAsync(
        PluginRegistration registration,
        PluginStateCoordinator coordinator,
        List<Exception> errors)
    {
        try
        {
            await registration.Plugin.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            errors.Add(ex);
            await coordinator.HandleFaultAsync(registration, ex, errors).ConfigureAwait(false);
        }

        try
        {
            await coordinator.TransitionAsync(registration, PluginState.Disposed).ConfigureAwait(false);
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

    // 启动单个插件并在异常时触发故障状态上报
    private static async Task<List<Exception>?> TryStartSingleAsync(
        PluginRegistration registration,
        PluginStateCoordinator coordinator,
        CancellationToken cancellationToken)
    {
        if (registration.State == PluginState.Running)
        {
            return null;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await coordinator.TransitionAsync(registration, PluginState.Starting).ConfigureAwait(false);
            await registration.Plugin.StartAsync(cancellationToken).ConfigureAwait(false);
            await coordinator.TransitionAsync(registration, PluginState.Running).ConfigureAwait(false);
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

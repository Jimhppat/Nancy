using System.Runtime.ExceptionServices;
using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Plugins;

// 有序插件集合的初始化、启停与回滚执行器
internal static class PluginLifecycleRunner
{
    // 按拓扑正序初始化全部待初始化插件
    public static async Task InitializeAllAsync(
        IReadOnlyList<PluginRegistration> ordered,
        IPluginContext context,
        CancellationToken cancellationToken)
    {
        foreach (var registration in ordered)
        {
            if (registration.State != PluginState.Registered)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            registration.TransitionTo(PluginState.Initializing);

            try
            {
                await registration.Plugin.InitializeAsync(context, cancellationToken).ConfigureAwait(false);
                registration.TransitionTo(PluginState.Initialized);
            }
            catch
            {
                registration.TransitionTo(PluginState.Faulted);
                throw;
            }
        }
    }

    // 按序启动插件，中途失败自动逆序回滚
    public static async Task StartAllWithRollbackAsync(
        IReadOnlyList<PluginRegistration> ordered,
        CancellationToken cancellationToken)
    {
        var started = new List<PluginRegistration>(ordered.Count);

        foreach (var registration in ordered)
        {
            var startError = await TryStartSingleAsync(registration, cancellationToken).ConfigureAwait(false);
            if (startError is null)
            {
                started.Add(registration);
                continue;
            }

            // 逆序回滚本次已启动的插件
            var rollbackErrors = await StopRunningReverseAsync(started, CancellationToken.None).ConfigureAwait(false);
            if (rollbackErrors.Count == 0)
            {
                ExceptionDispatchInfo.Capture(startError).Throw();
            }

            List<Exception> allErrors = [startError, .. rollbackErrors];
            throw new AggregateException("Plugin startup failed and rollback encountered errors.", allErrors);
        }
    }

    // 按逆序停止指定集合中的运行态插件
    public static async Task<List<Exception>> StopRunningReverseAsync(
        IReadOnlyList<PluginRegistration> ordered,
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
                registration.TransitionTo(PluginState.Stopping);
                await registration.Plugin.StopAsync(cancellationToken).ConfigureAwait(false);
                registration.TransitionTo(PluginState.Stopped);
            }
            catch (Exception ex)
            {
                registration.TransitionTo(PluginState.Faulted);
                errors.Add(ex);
            }
        }

        return errors;
    }

    // 按逆序释放全部尚未销毁的插件实例
    public static async Task<List<Exception>> DisposeAllReverseAsync(
        IReadOnlyList<PluginRegistration> ordered)
    {
        var errors = new List<Exception>();

        for (var index = ordered.Count - 1; index >= 0; index--)
        {
            var registration = ordered[index];
            if (registration.State == PluginState.Disposed)
            {
                continue;
            }

            try
            {
                await registration.Plugin.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
            finally
            {
                registration.TransitionTo(PluginState.Disposed);
            }
        }

        return errors;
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

    // 启动单个插件并在异常时标记为故障态
    private static async Task<Exception?> TryStartSingleAsync(
        PluginRegistration registration,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            registration.TransitionTo(PluginState.Starting);
            await registration.Plugin.StartAsync(cancellationToken).ConfigureAwait(false);
            registration.TransitionTo(PluginState.Running);
            return null;
        }
        catch (Exception ex)
        {
            if (registration.State == PluginState.Starting)
            {
                registration.TransitionTo(PluginState.Faulted);
            }

            return ex;
        }
    }
}

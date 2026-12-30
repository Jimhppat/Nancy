using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Plugins;

// 有序插件集合的初始化、启停与限时保护执行器
internal sealed class PluginLifecycleRunner
{
    private readonly PluginStateCoordinator _coordinator;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _startupTimeout;
    private readonly TimeSpan _shutdownTimeout;

    // 绑定状态协调器、时间源与启停阶段时限
    public PluginLifecycleRunner(
        PluginStateCoordinator coordinator,
        TimeProvider timeProvider,
        KernelOptions options)
    {
        _coordinator = coordinator;
        _timeProvider = timeProvider;
        _startupTimeout = options.PluginStartupTimeout;
        _shutdownTimeout = options.PluginShutdownTimeout;
    }

    // 两阶段启动全部插件并返回期间的通知异常
    public async Task<List<Exception>> InitializeAndStartAsync(
        IReadOnlyList<PluginRegistration> ordered,
        CancellationToken cancellationToken)
    {
        var notificationErrors = new List<Exception>();
        var circuit = new NotificationCircuit();

        try
        {
            await InitializeAllAsync(ordered, notificationErrors, circuit, cancellationToken).ConfigureAwait(false);
            await StartAllWithRollbackAsync(ordered, notificationErrors, circuit, cancellationToken)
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

    // 按逆序限时停止插件以防阻塞底层安全断电
    public async Task<List<Exception>> StopRunningReverseAsync(
        IReadOnlyList<PluginRegistration> ordered,
        NotificationCircuit circuit,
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
                await _coordinator
                    .TransitionAsync(registration, PluginState.Stopping, errors, circuit)
                    .ConfigureAwait(false);
                await RunBoundedAsync(
                        registration,
                        nameof(IPlugin.StopAsync),
                        static (plugin, token) => plugin.StopAsync(token),
                        _shutdownTimeout,
                        cancellationToken)
                    .ConfigureAwait(false);
                await _coordinator
                    .TransitionAsync(registration, PluginState.Stopped, errors, circuit)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
                await _coordinator.HandleFaultAsync(registration, ex, errors, circuit).ConfigureAwait(false);
            }
        }

        return errors;
    }

    // 按逆序限时释放全部尚未销毁的插件实例
    public async Task<List<Exception>> DisposeAllReverseAsync(
        IReadOnlyList<PluginRegistration> ordered,
        NotificationCircuit circuit)
    {
        var errors = new List<Exception>();

        for (var index = ordered.Count - 1; index >= 0; index--)
        {
            var registration = ordered[index];
            if (registration.State == PluginState.Disposed)
            {
                continue;
            }

            await DisposeSingleAsync(registration, errors, circuit).ConfigureAwait(false);
        }

        return errors;
    }

    // 限时销毁单个插件并上报衍生故障
    public async Task DisposeSingleAsync(
        PluginRegistration registration,
        List<Exception> errors,
        NotificationCircuit circuit)
    {
        try
        {
            await RunBoundedAsync(
                    registration,
                    nameof(IAsyncDisposable.DisposeAsync),
                    static (plugin, _) => plugin.DisposeAsync().AsTask(),
                    _shutdownTimeout,
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            errors.Add(ex);
            await _coordinator.HandleFaultAsync(registration, ex, errors, circuit).ConfigureAwait(false);
        }

        try
        {
            await _coordinator
                .TransitionAsync(registration, PluginState.Disposed, errors, circuit)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            errors.Add(ex);
        }
    }

    // 按拓扑正序限时初始化全部待初始化插件
    private async Task InitializeAllAsync(
        IReadOnlyList<PluginRegistration> ordered,
        List<Exception> notificationErrors,
        NotificationCircuit circuit,
        CancellationToken cancellationToken)
    {
        foreach (var registration in ordered)
        {
            if (registration.State != PluginState.Registered)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            await _coordinator
                .TransitionAsync(registration, PluginState.Initializing, notificationErrors, circuit)
                .ConfigureAwait(false);
            var context = _coordinator.CreateContextFor(registration);

            try
            {
                await RunBoundedAsync(
                        registration,
                        nameof(IPlugin.InitializeAsync),
                        (plugin, token) => plugin.InitializeAsync(context, token),
                        _startupTimeout,
                        cancellationToken)
                    .ConfigureAwait(false);
                _coordinator.EnsureProvidedServicesRegistered(registration);
                await _coordinator
                    .TransitionAsync(registration, PluginState.Initialized, notificationErrors, circuit)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                List<Exception> errors = [ex];
                await _coordinator.HandleFaultAsync(registration, ex, errors, circuit).ConfigureAwait(false);
                LifecycleErrors.ThrowIfAny(errors);
            }
        }
    }

    // 按序启动插件，中途失败自动限时逆序回滚
    private async Task StartAllWithRollbackAsync(
        IReadOnlyList<PluginRegistration> ordered,
        List<Exception> notificationErrors,
        NotificationCircuit circuit,
        CancellationToken cancellationToken)
    {
        var started = new List<PluginRegistration>(ordered.Count);

        foreach (var registration in ordered)
        {
            // 本次启动前已在运行的插件不参与回滚
            if (registration.State == PluginState.Running)
            {
                continue;
            }

            var startErrors = await TryStartSingleAsync(registration, notificationErrors, circuit, cancellationToken)
                .ConfigureAwait(false);
            if (startErrors is null)
            {
                started.Add(registration);
                continue;
            }

            // 逆序回滚已启动插件且单插件受停机时限约束
            var rollbackErrors = await StopRunningReverseAsync(started, circuit, CancellationToken.None)
                .ConfigureAwait(false);
            if (rollbackErrors.Count == 0)
            {
                LifecycleErrors.ThrowIfAny(startErrors);
            }

            List<Exception> allErrors = [.. startErrors, .. rollbackErrors];
            throw new AggregateException("Plugin startup failed and rollback encountered errors.", allErrors);
        }
    }

    // 限时启动单个插件并在异常时触发故障上报
    private async Task<List<Exception>?> TryStartSingleAsync(
        PluginRegistration registration,
        List<Exception> notificationErrors,
        NotificationCircuit circuit,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _coordinator
                .TransitionAsync(registration, PluginState.Starting, notificationErrors, circuit)
                .ConfigureAwait(false);
            await RunBoundedAsync(
                    registration,
                    nameof(IPlugin.StartAsync),
                    static (plugin, token) => plugin.StartAsync(token),
                    _startupTimeout,
                    cancellationToken)
                .ConfigureAwait(false);
            await _coordinator
                .TransitionAsync(registration, PluginState.Running, notificationErrors, circuit)
                .ConfigureAwait(false);
            return null;
        }
        catch (Exception ex)
        {
            List<Exception> errors = [ex];
            if (registration.State == PluginState.Starting)
            {
                await _coordinator.HandleFaultAsync(registration, ex, errors, circuit).ConfigureAwait(false);
            }

            return errors;
        }
    }

    // 以联动限时令牌执行插件阶段并归一超时异常
    private async Task RunBoundedAsync(
        PluginRegistration registration,
        string phaseName,
        Func<IPlugin, CancellationToken, Task> phase,
        TimeSpan timeout,
        CancellationToken externalToken)
    {
        using var timeoutCts = new CancellationTokenSource(timeout, _timeProvider);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalToken, timeoutCts.Token);

        try
        {
            await phase(registration.Plugin, linkedCts.Token)
                .WaitAsync(linkedCts.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
            when (timeoutCts.IsCancellationRequested && !externalToken.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"Plugin '{registration.Descriptor.Id}' did not complete {phaseName} within {timeout}.");
        }
    }
}

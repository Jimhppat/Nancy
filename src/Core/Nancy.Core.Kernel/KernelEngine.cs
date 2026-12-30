using Nancy.Core.Abstractions.Events;
using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Abstractions.Services;
using Nancy.Core.Kernel.Events;
using Nancy.Core.Kernel.Plugins;
using Nancy.Core.Kernel.Services;

namespace Nancy.Core.Kernel;

// 串行编排插件启停、销毁与故障重建的微内核引擎
public sealed class KernelEngine : IAsyncDisposable
{
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly PluginCatalog _catalog = new();
    private readonly ServiceRegistry _services;
    private readonly IDisposable? _ownedEventBus;
    private readonly PluginLifecycleRunner _runner;
    private int _disposed;

    // 初始化内核引擎并绑定时间源与阶段时限
    public KernelEngine(
        ServiceRegistry? services = null,
        IKernelEventBus? eventBus = null,
        TimeProvider? timeProvider = null,
        KernelOptions? options = null)
    {
        var clock = timeProvider ?? TimeProvider.System;
        var resolvedOptions = options ?? new KernelOptions();
        _services = services ?? new ServiceRegistry();

        if (eventBus is null)
        {
            var defaultBus = new InMemoryKernelEventBus();
            EventBus = defaultBus;
            _ownedEventBus = defaultBus;
        }
        else
        {
            EventBus = eventBus;
        }

        var coordinator = new PluginStateCoordinator(
            _services,
            EventBus,
            clock,
            resolvedOptions.NotificationTimeout);
        _runner = new PluginLifecycleRunner(coordinator, clock, resolvedOptions);
    }

    public IServiceRegistry Services => _services;

    public IKernelEventBus EventBus { get; }

    // 通过工厂注册插件，首次启动校验通过后禁止追加
    public void RegisterPlugin(Func<IPlugin> pluginFactory)
    {
        ThrowIfDisposed();
        _catalog.Add(new PluginRegistration(pluginFactory), ThrowIfDisposed);
    }

    // 销毁故障插件及其传递下游并用工厂重建至初始态
    public async Task RebuildPluginAsync(
        string pluginId,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            ThrowIfDisposed();
            var registration = _catalog.GetRequired(pluginId);

            // 上次重建时工厂失败会停在已销毁态，允许重试
            if (registration.State is not (PluginState.Faulted or PluginState.Disposed))
            {
                throw new InvalidOperationException(
                    $"Plugin '{registration.Descriptor.Id}' must be in Faulted state to rebuild, but is '{registration.State}'.");
            }

            // 下游先停先毁，停机时仍可调用上游旧服务
            var targets = _catalog.CollectRebuildTargets(registration);
            var circuit = new NotificationCircuit();
            var errors = await _runner
                .StopRunningReverseAsync(targets, circuit, CancellationToken.None)
                .ConfigureAwait(false);
            errors.AddRange(await _runner.DisposeAllReverseAsync(targets, circuit).ConfigureAwait(false));
            RecreateFromFactories(targets, errors);

            LifecycleErrors.ThrowIfAny(errors);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    // 查询指定标识插件的当前运行状态
    public PluginState GetPluginState(string pluginId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        return _catalog.GetRequired(pluginId).State;
    }

    // 按拓扑顺序两阶段拉起全部尚未运行的插件
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            ThrowIfDisposed();
            var ordered = _catalog.ResolveStartupOrder(_services.CountHostProvided);
            EnsureNoFaultedPlugins(ordered);

            var notificationErrors = await _runner
                .InitializeAndStartAsync(ordered, cancellationToken)
                .ConfigureAwait(false);

            if (notificationErrors.Count > 0)
            {
                throw new AggregateException(
                    "Kernel started, but state-change subscribers failed.",
                    notificationErrors);
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    // 按依赖逆序带超时保护安全停止运行中插件
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            ThrowIfDisposed();
            var errors = await _runner
                .StopRunningReverseAsync(_catalog.GetLifecycleOrder(), new NotificationCircuit(), cancellationToken)
                .ConfigureAwait(false);
            LifecycleErrors.ThrowIfAny(errors);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    // 逆序带超时停机并释放全部插件与内核资源
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _lifecycleGate.WaitAsync().ConfigureAwait(false);

        try
        {
            var targets = _catalog.GetLifecycleOrder();
            var circuit = new NotificationCircuit();
            var stopErrors = await _runner
                .StopRunningReverseAsync(targets, circuit, CancellationToken.None)
                .ConfigureAwait(false);

            var disposeErrors = await _runner.DisposeAllReverseAsync(targets, circuit).ConfigureAwait(false);
            List<Exception> combined = [.. stopErrors, .. disposeErrors];
            LifecycleErrors.ThrowIfAny(combined);
        }
        finally
        {
            _ownedEventBus?.Dispose();
            _lifecycleGate.Release();
            _lifecycleGate.Dispose();
        }
    }

    // 拦截存在故障插件时的非法启动请求
    private static void EnsureNoFaultedPlugins(IReadOnlyList<PluginRegistration> registrations)
    {
        var faulted = registrations.FirstOrDefault(item => item.State == PluginState.Faulted);
        if (faulted is not null)
        {
            throw new InvalidOperationException(
                $"Cannot start kernel because plugin '{faulted.Descriptor.Id}' is faulted.");
        }
    }

    // 逐个用工厂重建已销毁实例并收集工厂异常
    private static void RecreateFromFactories(List<PluginRegistration> targets, List<Exception> errors)
    {
        foreach (var target in targets)
        {
            try
            {
                target.RebuildFromFactory();
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        }
    }

    // 校验内核实例是否已销毁
    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    }
}

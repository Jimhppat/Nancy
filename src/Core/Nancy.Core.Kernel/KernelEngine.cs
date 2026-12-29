using Nancy.Core.Abstractions.Events;
using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Abstractions.Services;
using Nancy.Core.Kernel.Events;
using Nancy.Core.Kernel.Plugins;
using Nancy.Core.Kernel.Services;

namespace Nancy.Core.Kernel;

// 微内核插件注册、故障重建与生命周期编排引擎
public sealed class KernelEngine : IAsyncDisposable
{
    public static readonly TimeSpan DefaultPluginShutdownTimeout = TimeSpan.FromSeconds(10);

    private readonly Lock _registrySync = new();
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly List<PluginRegistration> _registrations = [];
    private readonly Dictionary<string, PluginRegistration> _registrationMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly IDisposable? _ownedEventBus;
    private readonly PluginStateCoordinator _coordinator;
    private readonly TimeSpan _pluginShutdownTimeout;

    private IReadOnlyList<PluginRegistration>? _orderedRegistrations;
    private bool _hasBooted;
    private bool _isRunning;
    private int _disposed;

    // 初始化内核引擎及单插件停机硬超时阈值
    public KernelEngine(
        IServiceRegistry? services = null,
        IKernelEventBus? eventBus = null,
        TimeSpan? pluginShutdownTimeout = null)
    {
        var timeout = pluginShutdownTimeout ?? DefaultPluginShutdownTimeout;
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pluginShutdownTimeout),
                "Plugin shutdown timeout must be greater than zero.");
        }

        _pluginShutdownTimeout = timeout;
        Services = services ?? new ServiceRegistry();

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

        _coordinator = new PluginStateCoordinator(Services, EventBus);
    }

    public IServiceRegistry Services { get; }

    public IKernelEventBus EventBus { get; }

    // 通过工厂注册插件，启动后禁止动态追加
    public void RegisterPlugin(Func<IPlugin> pluginFactory)
    {
        ThrowIfDisposed();
        var registration = new PluginRegistration(pluginFactory);

        lock (_registrySync)
        {
            ThrowIfDisposed();

            if (_hasBooted)
            {
                throw new InvalidOperationException("Cannot register plugins after the kernel has started.");
            }

            if (!_registrationMap.TryAdd(registration.Descriptor.Id, registration))
            {
                throw new InvalidOperationException(
                    $"Plugin '{registration.Descriptor.Id}' is already registered.");
            }

            _registrations.Add(registration);
        }
    }

    // 销毁故障态插件实例并通过工厂重建至初始态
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
            var registration = GetRequiredRegistration(pluginId);

            if (registration.State != PluginState.Faulted)
            {
                throw new InvalidOperationException(
                    $"Plugin '{registration.Descriptor.Id}' must be in Faulted state to rebuild, but is '{registration.State}'.");
            }

            var errors = new List<Exception>();
            await PluginLifecycleRunner
                .DisposeSingleAsync(registration, _coordinator, _pluginShutdownTimeout, errors)
                .ConfigureAwait(false);

            registration.RebuildFromFactory();
            _orderedRegistrations = null;
            PluginLifecycleRunner.ThrowIfErrors(errors);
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
        return GetRequiredRegistration(pluginId).State;
    }

    // 获取全部已注册插件的只读元数据列表
    public IReadOnlyList<PluginDescriptor> GetRegisteredPlugins()
    {
        lock (_registrySync)
        {
            return _registrations.Select(item => item.Descriptor).ToArray();
        }
    }

    // 按拓扑顺序执行两阶段初始化与启动
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            ThrowIfDisposed();

            if (_isRunning)
            {
                throw new InvalidOperationException("KernelEngine is already running.");
            }

            var ordered = EnsureOrderedRegistrations();
            EnsureNoFaultedPlugins(ordered);

            await PluginLifecycleRunner
                .InitializeAllAsync(ordered, _coordinator, cancellationToken)
                .ConfigureAwait(false);
            await PluginLifecycleRunner
                .StartAllWithRollbackAsync(ordered, _coordinator, _pluginShutdownTimeout, cancellationToken)
                .ConfigureAwait(false);
            _isRunning = true;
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

            if (_orderedRegistrations is null)
            {
                _isRunning = false;
                return;
            }

            var errors = await PluginLifecycleRunner
                .StopRunningReverseAsync(_orderedRegistrations, _coordinator, _pluginShutdownTimeout, cancellationToken)
                .ConfigureAwait(false);
            _isRunning = false;
            PluginLifecycleRunner.ThrowIfErrors(errors);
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
            var targets = GetDisposalOrderSnapshot();
            var stopErrors = await PluginLifecycleRunner
                .StopRunningReverseAsync(targets, _coordinator, _pluginShutdownTimeout, CancellationToken.None)
                .ConfigureAwait(false);
            _isRunning = false;

            var disposeErrors = await PluginLifecycleRunner
                .DisposeAllReverseAsync(targets, _coordinator, _pluginShutdownTimeout)
                .ConfigureAwait(false);
            List<Exception> combined = [.. stopErrors, .. disposeErrors];
            PluginLifecycleRunner.ThrowIfErrors(combined);
        }
        finally
        {
            _ownedEventBus?.Dispose();
            _lifecycleGate.Release();
            _lifecycleGate.Dispose();
        }
    }

    // 按插件标识查找已注册容器，不存在则抛异常
    private PluginRegistration GetRequiredRegistration(string pluginId)
    {
        lock (_registrySync)
        {
            if (_registrationMap.TryGetValue(pluginId.Trim(), out var registration))
            {
                return registration;
            }
        }

        throw new KeyNotFoundException($"Plugin '{pluginId}' is not registered.");
    }

    // 冻结注册表并解析拓扑正序插件列表
    private IReadOnlyList<PluginRegistration> EnsureOrderedRegistrations()
    {
        if (_orderedRegistrations is not null)
        {
            return _orderedRegistrations;
        }

        List<PluginRegistration> snapshot;
        lock (_registrySync)
        {
            _hasBooted = true;
            snapshot = [.. _registrations];
        }

        var descriptors = snapshot.Select(item => item.Descriptor).ToArray();
        var sorted = PluginDependencyResolver.ResolveStartupOrder(descriptors);
        var ordered = sorted.Select(descriptor => _registrationMap[descriptor.Id]).ToArray();

        _orderedRegistrations = ordered;
        return ordered;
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

    // 获取销毁阶段应遵循的插件顺序快照
    private IReadOnlyList<PluginRegistration> GetDisposalOrderSnapshot()
    {
        if (_orderedRegistrations is not null)
        {
            return _orderedRegistrations;
        }

        lock (_registrySync)
        {
            return [.. _registrations];
        }
    }

    // 校验内核实例是否已销毁
    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    }
}

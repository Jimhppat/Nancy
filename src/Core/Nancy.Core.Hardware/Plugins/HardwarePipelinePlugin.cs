using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Application.Aging.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Hardware.Events;
using Nancy.Core.Hardware.Modules;
using Nancy.Core.Hardware.Pipeline;
using Nancy.Core.Hardware.Registry;
using Nancy.Core.Hardware.Topology;

namespace Nancy.Core.Hardware.Plugins;

// 驱动零分配采集管道与推流绑定的插件
public sealed class HardwarePipelinePlugin : IPlugin
{
    public const string DefaultPluginId = "nancy.hardware.pipeline";

    private readonly TimeSpan? _autoPollInterval;
    private readonly TimeProvider _timeProvider;
    private readonly int _pushRingCapacity;

    private IPluginContext? _context;
    private HardwareAcquisitionPipeline? _pipeline;
    private CancellationTokenSource? _stoppingCts;
    private PeriodicTimer? _pollTimer;
    private Task? _pollTask;

    // 构建采集管道插件，可选开启后台定时循环
    public HardwarePipelinePlugin(
        TimeSpan? autoPollInterval = null,
        TimeProvider? timeProvider = null,
        int pushRingCapacity = HardwareAcquisitionPipeline.DefaultPushRingCapacity)
    {
        if (autoPollInterval.HasValue && autoPollInterval.Value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(autoPollInterval),
                "AutoPollInterval must be greater than zero when enabled.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pushRingCapacity);

        _autoPollInterval = autoPollInterval;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _pushRingCapacity = pushRingCapacity;

        Descriptor = new PluginDescriptor(
            DefaultPluginId,
            "Nancy Zero-Allocation Hardware Acquisition Pipeline",
            new Version(1, 0, 0),
            [
                HardwareRegistryPlugin.DefaultPluginId,
                HardwareInfrastructurePlugin.DefaultPluginId,
                AgingApplicationPlugin.DefaultPluginId
            ]);
    }

    public PluginDescriptor Descriptor { get; }

    // 解析拓扑与采样端口，初始化并注册0GC采集管道
    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var registry = context.Services.ResolveRequired<IHardwareModuleRegistry>();
        var topology = context.Services.ResolveRequired<HardwareTopologyTable>();
        var ingress = context.Services.ResolveRequired<IAgingSampleIngressPort>();

        var pipeline = new HardwareAcquisitionPipeline(
            registry,
            topology,
            ingress,
            context.EventBus,
            _timeProvider,
            _pushRingCapacity);

        context.Services.Register<IHardwareAcquisitionPipeline>(pipeline);
        context.Services.Register<IHardwareSampleSink>(pipeline);

        _context = context;
        _pipeline = pipeline;
        return Task.CompletedTask;
    }

    // 绑定推流接收端并按需启动后台采集节拍
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_pipeline is null)
        {
            throw new InvalidOperationException("HardwarePipelinePlugin is not initialized.");
        }

        _pipeline.BindPushModules();
        if (!_autoPollInterval.HasValue)
        {
            return Task.CompletedTask;
        }

        var cts = new CancellationTokenSource();
        var timer = new PeriodicTimer(_autoPollInterval.Value, _timeProvider);
        _stoppingCts = cts;
        _pollTimer = timer;
        _pollTask = RunPipelineLoopAsync(timer, cts.Token);
        return Task.CompletedTask;
    }

    // 停止后台采集循环并解绑主动推流模块接收端
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        _pipeline?.UnbindPushModules();

        var cts = Interlocked.Exchange(ref _stoppingCts, null);
        if (cts is null)
        {
            return;
        }

        await cts.CancelAsync().ConfigureAwait(false);
        Interlocked.Exchange(ref _pollTimer, null)?.Dispose();

        try
        {
            var running = Interlocked.Exchange(ref _pollTask, null);
            if (running is not null)
            {
                await running.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            cts.Dispose();
        }
    }

    // 确保定时器与采集管道同步资源完整释放
    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        Interlocked.Exchange(ref _pipeline, null)?.Dispose();
    }

    // 循环驱动采集周期并在致命故障时上报微内核
    private async Task RunPipelineLoopAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await ExecuteSingleCycleSafeAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 收到正常停机取消信号后安全退出采集循环
        }
        catch (Exception fatalEx)
        {
            await _context!.ReportFaultAsync(fatalEx, CancellationToken.None).ConfigureAwait(false);
        }
    }

    // 隔离单拍非致命异常以保持采集管道持续在线
    private async ValueTask ExecuteSingleCycleSafeAsync(CancellationToken stoppingToken)
    {
        try
        {
            await _pipeline!.RunCycleAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ObjectDisposedException disposedEx)
        {
            await _context!.ReportFaultAsync(disposedEx, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (Exception cycleEx)
        {
            var evt = new HardwarePipelineCycleFaultEvent(cycleEx, _timeProvider.GetUtcNow());
            await _context!.EventBus.PublishAsync(evt, CancellationToken.None).ConfigureAwait(false);
        }
    }
}

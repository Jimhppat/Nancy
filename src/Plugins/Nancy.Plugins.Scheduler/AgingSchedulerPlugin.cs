using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Application.Aging.Plugins;
using Nancy.Core.Application.Aging.Ports;

namespace Nancy.Plugins.Scheduler;

// 驱动后台看门狗巡检与检查点落盘的调度插件
public sealed class AgingSchedulerPlugin : IPlugin
{
    public const string DefaultPluginId = "nancy.aging.scheduler";

    private readonly AgingSchedulerOptions _options;
    private readonly TimeProvider _timeProvider;
    private IPluginContext? _context;
    private IAgingControlPort? _controlPort;
    private CancellationTokenSource? _stoppingCts;
    private PeriodicTimer? _patrolTimer;
    private PeriodicTimer? _checkpointTimer;
    private Task? _patrolTask;
    private Task? _checkpointTask;

    // 构建调度插件并声明对老化应用层的前置依赖
    public AgingSchedulerPlugin(
        AgingSchedulerOptions? options = null,
        TimeProvider? timeProvider = null,
        IEnumerable<string>? extraDependencies = null)
    {
        _options = options ?? AgingSchedulerOptions.Default;
        _timeProvider = timeProvider ?? TimeProvider.System;

        List<string> deps = [AgingApplicationPlugin.DefaultPluginId];
        if (extraDependencies is not null)
        {
            deps.AddRange(extraDependencies);
        }

        Descriptor = new PluginDescriptor(
            DefaultPluginId,
            "Nancy Aging Watchdog & Checkpoint Scheduler",
            new Version(1, 0, 0),
            deps);
    }

    public PluginDescriptor Descriptor { get; }

    // 解析老化控制输入端口并保存内核上下文
    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        _controlPort = context.Services.ResolveRequired<IAgingControlPort>();
        _context = context;
        return Task.CompletedTask;
    }

    // 启动零分配周期看门狗巡检与检查点落盘任务
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_controlPort is null || _context is null)
        {
            throw new InvalidOperationException("AgingSchedulerPlugin has not been initialized.");
        }

        var cts = new CancellationTokenSource();
        var patrolTimer = new PeriodicTimer(_options.PatrolInterval, _timeProvider);
        var checkpointTimer = new PeriodicTimer(_options.CheckpointFlushInterval, _timeProvider);

        _stoppingCts = cts;
        _patrolTimer = patrolTimer;
        _checkpointTimer = checkpointTimer;

        _patrolTask = RunPeriodicWorkerAsync(
            "PatrolWatchdog",
            patrolTimer,
            token => FetchPatrolWorkAsync(token),
            cts.Token);

        _checkpointTask = RunPeriodicWorkerAsync(
            "CheckpointFlush",
            checkpointTimer,
            token => FetchCheckpointWorkAsync(token),
            cts.Token);

        return Task.CompletedTask;
    }

    // 停止两个后台定时循环并释放周期定时器资源
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        var cts = Interlocked.Exchange(ref _stoppingCts, null);
        if (cts is null)
        {
            return;
        }

        await cts.CancelAsync().ConfigureAwait(false);
        DisposeTimers();

        try
        {
            var tasks = CollectRunningTasks();
            if (tasks.Length > 0)
            {
                await Task.WhenAll(tasks).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            cts.Dispose();
        }
    }

    // 确保全部定时器与取消令牌源均被显式销毁
    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
    }

    // 执行单轮全机台看门狗与满时长结算巡检
    private async ValueTask FetchPatrolWorkAsync(CancellationToken cancellationToken)
    {
        await _controlPort!.PatrolAllSlotsAsync(cancellationToken).ConfigureAwait(false);
    }

    // 执行单轮运行中工位掉电检查点刷盘
    private async ValueTask FetchCheckpointWorkAsync(CancellationToken cancellationToken)
    {
        await _controlPort!.FlushCheckpointsAsync(cancellationToken).ConfigureAwait(false);
    }

    // 循环等待周期时钟节拍并隔离单轮非致命异常
    private async Task RunPeriodicWorkerAsync(
        string workerName,
        PeriodicTimer timer,
        Func<CancellationToken, ValueTask> work,
        CancellationToken stoppingToken)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await ExecuteSingleTickSafeAsync(workerName, work, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 收到正常停机取消信号后安全退出后台循环
        }
        catch (Exception fatalEx)
        {
            await _context!.ReportFaultAsync(fatalEx, CancellationToken.None).ConfigureAwait(false);
        }
    }

    // 执行单拍工作并通过事件上报非致命异常
    private async ValueTask ExecuteSingleTickSafeAsync(
        string workerName,
        Func<CancellationToken, ValueTask> work,
        CancellationToken stoppingToken)
    {
        try
        {
            await work(stoppingToken).ConfigureAwait(false);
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
            var faultEvent = new AgingSchedulerCycleFaultEvent(
                workerName,
                cycleEx,
                _timeProvider.GetUtcNow());
            await _context!.EventBus.PublishAsync(faultEvent, CancellationToken.None).ConfigureAwait(false);
        }
    }

    // 收集并清空当前活跃后台工作任务引用
    private Task[] CollectRunningTasks()
    {
        var patrol = Interlocked.Exchange(ref _patrolTask, null);
        var checkpoint = Interlocked.Exchange(ref _checkpointTask, null);

        if (patrol is not null && checkpoint is not null)
        {
            return [patrol, checkpoint];
        }

        if (patrol is not null)
        {
            return [patrol];
        }

        return checkpoint is not null ? [checkpoint] : [];
    }

    // 显式释放巡检与检查点周期定时器实例
    private void DisposeTimers()
    {
        Interlocked.Exchange(ref _patrolTimer, null)?.Dispose();
        Interlocked.Exchange(ref _checkpointTimer, null)?.Dispose();
    }
}

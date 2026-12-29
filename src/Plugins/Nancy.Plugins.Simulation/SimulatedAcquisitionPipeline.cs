using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Hardware;

namespace Nancy.Plugins.Simulation;

// 虚拟板卡模块的零分配采集与解码管道
public sealed class SimulatedAcquisitionPipeline : IAcquisitionPipeline
{
    private readonly SimulatedIoBoard[] _boards;
    private readonly IFrameDecodeStage<SimulatedRawFrame> _decoder;
    private readonly TimeSpan? _pollInterval;
    private readonly TimeProvider _timeProvider;
    private readonly SimulatedRawReading[] _rawScratch;
    private readonly AgingSamplePoint[] _pointScratch;
    private readonly Lock _stepSync = new();

    private Func<Exception, ValueTask>? _onCycleFault;
    private CancellationTokenSource? _stoppingCts;
    private PeriodicTimer? _timer;
    private Task? _loopTask;

    // 初始化板卡组、解码器并预分配采集缓冲
    public SimulatedAcquisitionPipeline(
        IReadOnlyList<SimulatedIoBoard> boards,
        SimulatedBoardTopology topology,
        TimeSpan? pollInterval = null,
        TimeProvider? timeProvider = null,
        string pipelineId = "nancy.pipeline.simulated")
    {
        ArgumentNullException.ThrowIfNull(boards);
        ArgumentNullException.ThrowIfNull(topology);
        if (pollInterval.HasValue && pollInterval.Value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(pollInterval));
        }

        PipelineId = pipelineId;
        _boards = [.. boards];
        _decoder = new SimulatedFrameDecoder(topology);
        _pollInterval = pollInterval;
        _timeProvider = timeProvider ?? TimeProvider.System;

        var maxBoardInputs = 1;
        foreach (var b in _boards)
        {
            if (b.InputChannelCount > maxBoardInputs)
            {
                maxBoardInputs = b.InputChannelCount;
            }
        }

        _rawScratch = new SimulatedRawReading[maxBoardInputs];
        _pointScratch = new AgingSamplePoint[topology.MappedInputCount];
    }

    public string PipelineId { get; }

    // 注入后台采集周期非致命异常显式上报处理器
    internal void SetCycleFaultHandler(Func<Exception, ValueTask> handler) =>
        _onCycleFault = handler;

    // 绑定采样入口并按需启动后台定时扫描
    public Task StartAsync(
        IAgingSampleIngressPort destination,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        cancellationToken.ThrowIfCancellationRequested();

        if (!_pollInterval.HasValue)
        {
            return Task.CompletedTask;
        }

        var cts = new CancellationTokenSource();
        var timer = new PeriodicTimer(_pollInterval.Value, _timeProvider);
        _stoppingCts = cts;
        _timer = timer;
        _loopTask = RunLoopAsync(destination, timer, cts.Token);
        return Task.CompletedTask;
    }

    // 单步零分配读取板卡、解码并批量入库
    public ValueTask<BatchIngestReport> StepOnceAsync(
        IAgingSampleIngressPort destination,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        cancellationToken.ThrowIfCancellationRequested();

        int totalPoints;
        lock (_stepSync)
        {
            totalPoints = CollectAndDecodeAllBoards();
            return totalPoints == 0
                ? ValueTask.FromResult(default(BatchIngestReport))
                : destination.IngestBatchAsync(_pointScratch.AsMemory(0, totalPoints), cancellationToken);
        }
    }

    // 停止虚拟板卡后台采集定时器与工作任务
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        var cts = Interlocked.Exchange(ref _stoppingCts, null);
        if (cts is null)
        {
            return;
        }

        await cts.CancelAsync().ConfigureAwait(false);
        Interlocked.Exchange(ref _timer, null)?.Dispose();

        try
        {
            var task = Interlocked.Exchange(ref _loopTask, null);
            if (task is not null)
            {
                await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            cts.Dispose();
        }
    }

    // 释放管道持有的后台定时器与取消令牌资源
    public async ValueTask DisposeAsync() =>
        await StopAsync(CancellationToken.None).ConfigureAwait(false);

    // 采集在线板卡并经栈帧解码至复用缓冲
    private int CollectAndDecodeAllBoards()
    {
        var nowTicks = _timeProvider.GetTimestamp();
        var written = 0;

        for (var b = 0; b < _boards.Length && written < _pointScratch.Length; b++)
        {
            var rawCount = _boards[b].ReadInputs(_rawScratch);
            if (rawCount == 0)
            {
                continue;
            }

            var frame = new SimulatedRawFrame(b, nowTicks, _rawScratch.AsSpan(0, rawCount));
            written += _decoder.Decode(in frame, _pointScratch.AsSpan(written));
        }

        return written;
    }

    // 循环执行周期采集并在停机信号到达时退出
    private async Task RunLoopAsync(
        IAgingSampleIngressPort destination,
        PeriodicTimer timer,
        CancellationToken stoppingToken)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await ExecuteTickSafeAsync(destination, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 收到正常停机取消信号后安全退出循环
        }
    }

    // 执行单拍扫描并通过事件显式上报异常
    private async ValueTask ExecuteTickSafeAsync(
        IAgingSampleIngressPort destination,
        CancellationToken stoppingToken)
    {
        try
        {
            await StepOnceAsync(destination, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_onCycleFault is not null)
            {
                await _onCycleFault(ex).ConfigureAwait(false);
            }
        }
    }
}

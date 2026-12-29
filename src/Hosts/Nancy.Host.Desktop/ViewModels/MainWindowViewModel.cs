using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Domain.Aging;
using Nancy.Host.Desktop.Mvvm;
using Nancy.Host.Desktop.Runtime;

namespace Nancy.Host.Desktop.ViewModels;

// 上位机主窗口定长矩阵与快照同步视图模型
public sealed class MainWindowViewModel : ObservableObject, IAsyncDisposable
{
    private readonly AgingCabinetRuntime _runtime;
    private readonly IUiDispatcher _dispatcher;
    private readonly AgingSlotCardViewModel[] _slots;
    private readonly AgingSlotSnapshot[] _snapshotBuffer;
    private readonly AgingItemStatus[] _itemBuffer;
    private readonly CabinetBatchOperations _batchOps;
    private readonly CancellationTokenSource _stoppingCts = new();

    private PeriodicTimer? _refreshTimer;
    private Task? _refreshTask;
    private int _disposed;

    // 装配运行时、预分配工位缓冲并绑定全局命令
    public MainWindowViewModel(
        AgingCabinetRuntime runtime,
        IUiDispatcher? dispatcher = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        _runtime = runtime;
        _dispatcher = dispatcher ?? AvaloniaUiDispatcher.Instance;
        var capacity = runtime.Options.SlotCapacity;

        _snapshotBuffer = new AgingSlotSnapshot[capacity];
        _itemBuffer = new AgingItemStatus[AgingCabinetRuntime.SimulatedChannelCount];
        _slots = new AgingSlotCardViewModel[capacity];
        for (var i = 0; i < capacity; i++)
        {
            _slots[i] = new AgingSlotCardViewModel(i, SelectSlot);
        }

        Summary = new CabinetSummaryViewModel(capacity);
        AlarmFeed = new AlarmFeedViewModel(_dispatcher);
        _batchOps = new CabinetBatchOperations(runtime, _slots, AlarmFeed);
        Inspector = new SlotInspectorViewModel(
            runtime,
            AlarmFeed.AppendHmiLog,
            RefreshSnapshotOnce,
            () => _stoppingCts.Token);

        _slots[0].IsSelected = true;
        Inspector.SelectSlot(0, string.Empty, isConfigured: false);

        StartAllIdleCommand = new AsyncRelayCommand(
            async ct =>
            {
                await _batchOps.StartAllIdleSlotsAsync(ct);
                RefreshSnapshotOnce();
            },
            ex => AlarmFeed.AppendHmiLog("ERR", $"批量上电异常: {ex.Message}"),
            tokenProvider: () => _stoppingCts.Token);
        StopAllRunningCommand = new AsyncRelayCommand(
            async ct =>
            {
                await _batchOps.StopAllRunningSlotsAsync(ct);
                RefreshSnapshotOnce();
            },
            ex => AlarmFeed.AppendHmiLog("ERR", $"整柜停机异常: {ex.Message}"),
            tokenProvider: () => _stoppingCts.Token);
        RecoverCheckpointsCommand = new AsyncRelayCommand(
            RecoverPendingCheckpointsAsync,
            ex => AlarmFeed.AppendHmiLog("ERR", $"断点续跑恢复失败: {ex.Message}"),
            () => Summary.HasPendingCheckpoints,
            () => _stoppingCts.Token);
        ResetEmergencyBreakerCommand = new RelayCommand(() =>
        {
            _batchOps.ResetEmergencyBreaker();
            RefreshSnapshotOnce();
        });
    }

    public CabinetSummaryViewModel Summary { get; }

    public IReadOnlyList<AgingSlotCardViewModel> Slots => _slots;

    public SlotInspectorViewModel Inspector { get; }

    public AlarmFeedViewModel AlarmFeed { get; }

    public AsyncRelayCommand StartAllIdleCommand { get; }

    public AsyncRelayCommand StopAllRunningCommand { get; }

    public AsyncRelayCommand RecoverCheckpointsCommand { get; }

    public RelayCommand ResetEmergencyBreakerCommand { get; }

    // 启动微内核、绑定告警流、检测检查点并开启轮询
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _runtime.StartAsync(cancellationToken);

        AlarmFeed.AttachEventBus(_runtime.EventBus);
        var checkpoints = await _runtime.CheckpointReader.LoadCheckpointsAsync(cancellationToken);
        await _dispatcher.InvokeAsync(() =>
        {
            Summary.PendingCheckpointCount = checkpoints.Count;
            RecoverCheckpointsCommand.NotifyCanExecuteChanged();
            AlarmFeed.AppendHmiLog(
                checkpoints.Count > 0 ? "WARN" : "INFO",
                checkpoints.Count > 0
                    ? $"检测到 {checkpoints.Count} 个未完结掉电检查点，可一键续跑"
                    : "微内核与五插件闭环就绪，定长工位矩阵已预分配");
            RefreshSnapshotOnce();
        });

        if (_runtime.Options.EnableAutoBackgroundLoops)
        {
            _refreshTimer = new PeriodicTimer(_runtime.Options.UiRefreshInterval);
            _refreshTask = RunUiRefreshLoopAsync(_refreshTimer, _stoppingCts.Token);
        }
    }

    // 切换当前选中工位卡片并同步右侧检视面板
    public void SelectSlot(int slotId)
    {
        if ((uint)slotId >= (uint)_slots.Length)
        {
            return;
        }

        var previousId = Inspector.SelectedSlotId;
        if ((uint)previousId < (uint)_slots.Length)
        {
            _slots[previousId].IsSelected = false;
        }

        var card = _slots[slotId];
        card.IsSelected = true;
        Inspector.SelectSlot(slotId, card.ProductId, card.IsConfigured);
        RefreshSnapshotOnce();
    }

    // 复用预分配缓冲在主线程执行单帧快照同步
    public void RefreshSnapshotOnce()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var count = _runtime.SnapshotQuery.CopySlotSnapshots(_snapshotBuffer);
        int running = 0, passed = 0, failed = 0, deviceFault = 0, locked = 0;
        var selectedId = Inspector.SelectedSlotId;
        var hasSelectedSnapshot = false;
        AgingSlotSnapshot selectedSnapshot = default;

        for (var i = 0; i < count; i++)
        {
            ref readonly var snap = ref _snapshotBuffer[i];
            _slots[snap.SlotId].ApplySnapshot(in snap);
            AccumulateSummary(in snap, ref running, ref passed, ref failed, ref deviceFault, ref locked);

            if (snap.SlotId == selectedId)
            {
                hasSelectedSnapshot = true;
                selectedSnapshot = snap;
            }
        }

        Summary.UpdateCounts(
            running,
            passed,
            failed,
            deviceFault,
            locked,
            _runtime.CabinetController.IsEmergencyTripped);

        var itemCount = hasSelectedSnapshot
            ? _runtime.SnapshotQuery.CopyItemStatuses(selectedId, _itemBuffer)
            : 0;
        Inspector.SyncSelectedSnapshot(
            hasSelectedSnapshot,
            in selectedSnapshot,
            _itemBuffer.AsSpan(0, itemCount));
    }

    // 退订事件、停止刷新定时器并安全关闭微内核
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _stoppingCts.CancelAsync();
        Interlocked.Exchange(ref _refreshTimer, null)?.Dispose();
        AlarmFeed.Dispose();

        var loop = Interlocked.Exchange(ref _refreshTask, null);
        if (loop is not null)
        {
            await loop.ConfigureAwait(false);
        }

        _stoppingCts.Dispose();
        await _runtime.DisposeAsync().ConfigureAwait(false);
    }

    // 恢复全部待续跑检查点并刷新界面状态计数
    private async Task RecoverPendingCheckpointsAsync(CancellationToken cancellationToken)
    {
        await _batchOps.RecoverPendingCheckpointsAsync(cancellationToken);
        Summary.PendingCheckpointCount = 0;
        RecoverCheckpointsCommand.NotifyCanExecuteChanged();
        RefreshSnapshotOnce();
    }

    // 节流轮询定时器：按固定帧率将快照同步至UI线程
    private async Task RunUiRefreshLoopAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await _dispatcher.InvokeAsync(RefreshSnapshotOnce).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 收到窗口关闭取消信号后正常退出刷新循环
        }
    }

    // 累加单工位状态至整柜汇总计数器
    private static void AccumulateSummary(
        in AgingSlotSnapshot snap,
        ref int running,
        ref int passed,
        ref int failed,
        ref int deviceFault,
        ref int locked)
    {
        if (snap.IsFaultLocked)
        {
            locked++;
        }

        if (snap.State == AgingState.Running)
        {
            running++;
        }
        else if (snap.State == AgingState.Passed)
        {
            passed++;
        }
        else if (snap.State == AgingState.Failed)
        {
            failed++;
        }
        else if (snap.State == AgingState.DeviceFault)
        {
            deviceFault++;
        }
    }
}

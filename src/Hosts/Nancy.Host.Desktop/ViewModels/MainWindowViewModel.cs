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
    private int _installedModuleCount;
    private int _disposed;

    // 装配运行时、按项目画像预分配缓冲并绑定命令
    public MainWindowViewModel(
        AgingCabinetRuntime runtime,
        IUiDispatcher? dispatcher = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        _runtime = runtime;
        _dispatcher = dispatcher ?? AvaloniaUiDispatcher.Instance;
        var capacity = runtime.Options.SlotCapacity;
        var itemCapacity = runtime.Profile.TestItems.Count;

        ProjectTitle = runtime.Profile.ProjectName;
        _snapshotBuffer = new AgingSlotSnapshot[capacity];
        _itemBuffer = new AgingItemStatus[itemCapacity];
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

    public string ProjectTitle { get; }

    public int InstalledModuleCount
    {
        get => _installedModuleCount;
        private set => SetProperty(ref _installedModuleCount, value);
    }

    public CabinetSummaryViewModel Summary { get; }

    public IReadOnlyList<AgingSlotCardViewModel> Slots => _slots;

    public SlotInspectorViewModel Inspector { get; }

    public AlarmFeedViewModel AlarmFeed { get; }

    public AsyncRelayCommand StartAllIdleCommand { get; }

    public AsyncRelayCommand StopAllRunningCommand { get; }

    public AsyncRelayCommand RecoverCheckpointsCommand { get; }

    public RelayCommand ResetEmergencyBreakerCommand { get; }

    // 启动内核与采集管道、校验拓扑并开启轮询
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _runtime.StartAsync(cancellationToken);

        AlarmFeed.AttachEventBus(_runtime.EventBus);
        var checkpoints = await _runtime.CheckpointReader.LoadCheckpointsAsync(cancellationToken);
        var moduleCount = _runtime.ModuleRegistry.Modules.Count;

        await _dispatcher.InvokeAsync(() =>
        {
            InstalledModuleCount = moduleCount;
            Summary.PendingCheckpointCount = checkpoints.Count;
            RecoverCheckpointsCommand.NotifyCanExecuteChanged();
            AlarmFeed.AppendHmiLog(
                checkpoints.Count > 0 ? "WARN" : "INFO",
                checkpoints.Count > 0
                    ? $"已装载 {moduleCount} 个硬件模块，检测到 {checkpoints.Count} 个掉电检查点"
                    : $"硬件契约与0GC数据管道就绪，已装载 {moduleCount} 个硬件模块");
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

        var isTripped = _runtime.FaultDrills?.IsEmergencyTripped ?? false;
        Summary.UpdateCounts(running, passed, failed, deviceFault, locked, isTripped);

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

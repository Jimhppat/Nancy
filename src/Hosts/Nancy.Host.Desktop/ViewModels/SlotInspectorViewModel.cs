using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Domain.Aging;
using Nancy.Host.Desktop.Mvvm;
using Nancy.Host.Desktop.Runtime;

namespace Nancy.Host.Desktop.ViewModels;

// 按项目画像动态生成通道行的单工位检视模型
public sealed class SlotInspectorViewModel : ObservableObject
{
    private readonly AgingCabinetRuntime _runtime;
    private readonly Action<string, string> _logAction;
    private readonly Action _requestRefresh;
    private readonly AgingChannelRowViewModel[] _channels;

    private int _selectedSlotId;
    private string _selectedSlotTitle = "CH-01 工位检视";
    private string _inputProductId = "DUT-001";
    private int _inputDurationSeconds;
    private string _selectedStateText = "空闲待机";
    private string _faultDetailText = "当前无异常记录";
    private bool _canStartSelected = true;
    private bool _canAbortSelected;
    private bool _canUnlockSelected;

    // 按项目画像测试项清单预分配动态通道行
    public SlotInspectorViewModel(
        AgingCabinetRuntime runtime,
        Action<string, string> logAction,
        Action requestRefresh,
        Func<CancellationToken> stoppingTokenProvider)
    {
        _runtime = runtime;
        _logAction = logAction;
        _requestRefresh = requestRefresh;
        _inputDurationSeconds = Math.Max(5, (int)runtime.Options.DefaultTargetDuration.TotalSeconds);

        var items = runtime.Profile.TestItems;
        _channels = new AgingChannelRowViewModel[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            var itemId = items[i].ItemId;
            _channels[i] = new AgingChannelRowViewModel(i, itemId, runtime.Profile.ResolveUnit(itemId));
        }

        Drills = new SlotFaultDrillViewModel(
            runtime.Options.SlotCapacity,
            runtime.FaultDrills,
            logAction);

        StartSlotCommand = new AsyncRelayCommand(
            StartSelectedSlotAsync,
            ex => _logAction("ERR", $"工位启动失败: {ex.Message}"),
            () => _canStartSelected,
            stoppingTokenProvider);
        AbortSlotCommand = new AsyncRelayCommand(
            AbortSelectedSlotAsync,
            ex => _logAction("ERR", $"工位中止异常: {ex.Message}"),
            () => _canAbortSelected,
            stoppingTokenProvider);
        UnlockSlotCommand = new RelayCommand(UnlockSelectedSlot, () => _canUnlockSelected);
    }

    public int SelectedSlotId => _selectedSlotId;

    public SlotFaultDrillViewModel Drills { get; }

    public string SelectedSlotTitle
    {
        get => _selectedSlotTitle;
        private set => SetProperty(ref _selectedSlotTitle, value);
    }

    public string InputProductId
    {
        get => _inputProductId;
        set => SetProperty(ref _inputProductId, value);
    }

    public int InputDurationSeconds
    {
        get => _inputDurationSeconds;
        set
        {
            var clamped = Math.Clamp(value, 1, 604800);
            if (SetProperty(ref _inputDurationSeconds, clamped))
            {
                OnPropertyChanged(nameof(InputDurationValue));
            }
        }
    }

    public decimal? InputDurationValue
    {
        get => _inputDurationSeconds;
        set => InputDurationSeconds = value.HasValue ? (int)Math.Round(value.Value) : 60;
    }

    public string SelectedStateText
    {
        get => _selectedStateText;
        private set => SetProperty(ref _selectedStateText, value);
    }

    public string FaultDetailText
    {
        get => _faultDetailText;
        private set => SetProperty(ref _faultDetailText, value);
    }

    public IReadOnlyList<AgingChannelRowViewModel> Channels => _channels;

    public AsyncRelayCommand StartSlotCommand { get; }

    public AsyncRelayCommand AbortSlotCommand { get; }

    public RelayCommand UnlockSlotCommand { get; }

    // 切换当前检视的物理工位并填充默认产品条码
    public void SelectSlot(int slotId, string currentProductId, bool isConfigured)
    {
        _selectedSlotId = slotId;
        SelectedSlotTitle = $"CH-{slotId + 1:D2} 工位检视";
        InputProductId = isConfigured && !string.IsNullOrWhiteSpace(currentProductId)
            ? currentProductId
            : $"DUT-{slotId + 1:D3}";
        Drills.SetTargetSlot(slotId);
    }

    // 原地同步选中工位状态、权限与动态通道读数
    public void SyncSelectedSnapshot(
        bool hasSnapshot,
        in AgingSlotSnapshot snapshot,
        ReadOnlySpan<AgingItemStatus> itemStatuses)
    {
        if (!hasSnapshot)
        {
            SelectedStateText = "空闲待机";
            FaultDetailText = "尚未装夹启动老化会话";
            UpdateCommandPermissions(canStart: true, canAbort: false, canUnlock: false);
            ResetChannelRows();
            return;
        }

        SelectedStateText = AgingStatusPalette.FormatStateLabel(snapshot.State, true, snapshot.IsFaultLocked);
        FaultDetailText = FormatFaultDetail(in snapshot);
        var isRunning = snapshot.State == AgingState.Running;
        UpdateCommandPermissions(
            canStart: !isRunning && !snapshot.IsFaultLocked,
            canAbort: isRunning,
            canUnlock: snapshot.IsFaultLocked);

        for (var i = 0; i < _channels.Length; i++)
        {
            if (i < itemStatuses.Length)
            {
                ref readonly var st = ref itemStatuses[i];
                _channels[i].ApplyStatus(in st, _runtime.Profile.ResolveUnit(st.ItemId), snapshot.Elapsed);
            }
        }
    }

    // 按当前项目画像规格与目标秒数启动选中工位
    private async Task StartSelectedSlotAsync(CancellationToken cancellationToken)
    {
        var productId = string.IsNullOrWhiteSpace(InputProductId)
            ? $"DUT-{_selectedSlotId + 1:D3}"
            : InputProductId.Trim();
        var spec = _runtime.Profile.CreateSpecification(
            TimeSpan.FromSeconds(Math.Max(1, InputDurationSeconds)));

        await _runtime.Control.StartSessionAsync(_selectedSlotId, productId, spec, cancellationToken);
        _logAction("INFO", $"工位 CH-{_selectedSlotId + 1:D2} ({productId}) 已路由上电启动");
        _requestRefresh();
    }

    // 中止当前选中工位的老化会话并路由切断电源
    private async Task AbortSelectedSlotAsync(CancellationToken cancellationToken)
    {
        await _runtime.Control.AbortSessionAsync(_selectedSlotId, cancellationToken);
        _requestRefresh();
    }

    // 排障确认后解除工位硬件锁死并清理演练状态
    private void UnlockSelectedSlot()
    {
        Drills.RestoreSelectedNominal();
        _runtime.Control.UnlockFaultedSlot(_selectedSlotId);
        _logAction("WARN", $"工位 CH-{_selectedSlotId + 1:D2} 已人工确认解除故障锁死");
        _requestRefresh();
    }

    // 更新启动、中止与解锁按钮的可执行状态通知
    private void UpdateCommandPermissions(bool canStart, bool canAbort, bool canUnlock)
    {
        if (_canStartSelected == canStart && _canAbortSelected == canAbort && _canUnlockSelected == canUnlock)
        {
            return;
        }

        _canStartSelected = canStart;
        _canAbortSelected = canAbort;
        _canUnlockSelected = canUnlock;
        StartSlotCommand.NotifyCanExecuteChanged();
        AbortSlotCommand.NotifyCanExecuteChanged();
        UnlockSlotCommand.NotifyCanExecuteChanged();
    }

    // 重置当前项目全部动态通道行为初始待机状态
    private void ResetChannelRows()
    {
        for (var i = 0; i < _channels.Length; i++)
        {
            _channels[i].ResetIdle();
        }
    }

    // 格式化选中工位的故障归因或运行正常描述
    private static string FormatFaultDetail(in AgingSlotSnapshot snapshot)
    {
        if (snapshot.IsFaultLocked)
        {
            return "继电器分闸连续失败！工位已锁死并联动总急停";
        }

        if (snapshot.Failure is null)
        {
            return "全部采样项与硬件模块链路运行正常";
        }

        var f = snapshot.Failure;
        return $"{f.ItemId} [{f.FaultKind}] 触发值={f.TriggeringValue:F2} 持续={f.ContinuousFailureDuration.TotalSeconds:F1}s";
    }
}

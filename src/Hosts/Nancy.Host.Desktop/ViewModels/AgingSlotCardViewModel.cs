using System.Windows.Input;
using Avalonia.Media;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Domain.Aging;
using Nancy.Host.Desktop.Mvvm;

namespace Nancy.Host.Desktop.ViewModels;

// 定长预分配的单物理工位卡片视图模型
public sealed class AgingSlotCardViewModel : ObservableObject
{
    private string _productId = "未装夹";
    private AgingState _state = AgingState.Pending;
    private bool _isConfigured;
    private bool _isFaultLocked;
    private bool _isSelected;
    private string _stateLabel = "空闲待机";
    private string _elapsedText = "00:00 / --:--";
    private double _progressPercent;
    private string _faultBadgeText = string.Empty;
    private IBrush _stateBrush = AgingStatusPalette.Idle;
    private IBrush _borderBrush = AgingStatusPalette.NormalBorder;

    // 绑定固定物理通道号与卡片点击选中回调
    public AgingSlotCardViewModel(int slotId, Action<int> onSelectSlot)
    {
        SlotId = slotId;
        SlotCode = $"CH-{slotId + 1:D2}";
        SelectCommand = new RelayCommand(() => onSelectSlot(slotId));
    }

    public int SlotId { get; }

    public string SlotCode { get; }

    public ICommand SelectCommand { get; }

    public string ProductId
    {
        get => _productId;
        private set => SetProperty(ref _productId, value);
    }

    public AgingState State
    {
        get => _state;
        private set => SetProperty(ref _state, value);
    }

    public bool IsConfigured
    {
        get => _isConfigured;
        private set => SetProperty(ref _isConfigured, value);
    }

    public bool IsFaultLocked
    {
        get => _isFaultLocked;
        private set => SetProperty(ref _isFaultLocked, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                BorderBrush = value
                    ? AgingStatusPalette.SelectedBorder
                    : AgingStatusPalette.NormalBorder;
            }
        }
    }

    public string StateLabel
    {
        get => _stateLabel;
        private set => SetProperty(ref _stateLabel, value);
    }

    public string ElapsedText
    {
        get => _elapsedText;
        private set => SetProperty(ref _elapsedText, value);
    }

    public double ProgressPercent
    {
        get => _progressPercent;
        private set => SetProperty(ref _progressPercent, value);
    }

    public string FaultBadgeText
    {
        get => _faultBadgeText;
        private set => SetProperty(ref _faultBadgeText, value);
    }

    public IBrush StateBrush
    {
        get => _stateBrush;
        private set => SetProperty(ref _stateBrush, value);
    }

    public IBrush BorderBrush
    {
        get => _borderBrush;
        private set => SetProperty(ref _borderBrush, value);
    }

    // 原地刷新工位快照字段，避免高频重建对象
    public void ApplySnapshot(in AgingSlotSnapshot snapshot)
    {
        IsConfigured = true;
        ProductId = string.IsNullOrWhiteSpace(snapshot.ProductId) ? "未命名条码" : snapshot.ProductId;
        State = snapshot.State;
        IsFaultLocked = snapshot.IsFaultLocked;
        StateLabel = AgingStatusPalette.FormatStateLabel(snapshot.State, true, snapshot.IsFaultLocked);
        StateBrush = AgingStatusPalette.ForSlotState(snapshot.State, true, snapshot.IsFaultLocked);

        var ratio = snapshot.TargetDuration > TimeSpan.Zero
            ? Math.Clamp(snapshot.Elapsed.TotalMilliseconds / snapshot.TargetDuration.TotalMilliseconds, 0.0, 1.0)
            : 0.0;
        ProgressPercent = Math.Round(ratio * 100.0, 1);
        ElapsedText = $"{FormatDuration(snapshot.Elapsed)} / {FormatDuration(snapshot.TargetDuration)}";

        if (snapshot.IsFaultLocked)
        {
            FaultBadgeText = "触点粘连锁死";
            return;
        }

        FaultBadgeText = snapshot.Failure is not null
            ? $"{snapshot.Failure.ItemId}: {snapshot.Failure.FaultKind}"
            : string.Empty;
    }

    // 将时间跨度格式化为紧凑的时分秒文本
    private static string FormatDuration(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
        {
            duration = TimeSpan.Zero;
        }

        return duration.TotalHours >= 1.0
            ? $"{(int)duration.TotalHours:D2}:{duration.Minutes:D2}:{duration.Seconds:D2}"
            : $"{duration.Minutes:D2}:{duration.Seconds:D2}";
    }
}

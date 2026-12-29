using System.Globalization;
using Avalonia.Media;
using Nancy.Core.Domain.Aging;
using Nancy.Host.Desktop.Mvvm;

namespace Nancy.Host.Desktop.ViewModels;

// 预分配复用的单通道实时采样指标行视图模型
public sealed class AgingChannelRowViewModel : ObservableObject
{
    private readonly string _defaultItemId;
    private readonly string _defaultUnit;
    private string _itemId;
    private string _unit;
    private string _valueText = "--";
    private string _statusText = "未启动";
    private IBrush _statusBrush = AgingStatusPalette.Idle;

    // 按项目画像测试项名称与单位初始化通道行
    public AgingChannelRowViewModel(int channelIndex, string defaultItemId, string defaultUnit)
    {
        ChannelIndex = channelIndex;
        _defaultItemId = defaultItemId;
        _defaultUnit = defaultUnit;
        _itemId = defaultItemId;
        _unit = defaultUnit;
    }

    public int ChannelIndex { get; }

    public string ItemId
    {
        get => _itemId;
        private set => SetProperty(ref _itemId, value);
    }

    public string Unit
    {
        get => _unit;
        private set => SetProperty(ref _unit, value);
    }

    public string ValueText
    {
        get => _valueText;
        private set => SetProperty(ref _valueText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public IBrush StatusBrush
    {
        get => _statusBrush;
        private set => SetProperty(ref _statusBrush, value);
    }

    // 原地刷新单测试项采样快照与物理量单位
    public void ApplyStatus(in AgingItemStatus status, string resolvedUnit, TimeSpan slotElapsed)
    {
        ItemId = status.ItemId;
        Unit = resolvedUnit;

        if (!status.LastValue.HasValue)
        {
            ValueText = "--";
            StatusText = "等待首帧";
            StatusBrush = AgingStatusPalette.Idle;
            return;
        }

        var raw = status.LastValue.Value;
        if (!double.IsFinite(raw))
        {
            ValueText = "断线 (NaN)";
            StatusText = "传感器故障";
            StatusBrush = AgingStatusPalette.DeviceFault;
            return;
        }

        var formatted = raw.ToString("F2", CultureInfo.InvariantCulture);
        ValueText = string.IsNullOrEmpty(Unit) ? formatted : $"{formatted} {Unit}";

        if (status.HasActiveFailure)
        {
            var dur = status.ActiveFailureStartedElapsed.HasValue
                ? Math.Max(0, (slotElapsed - status.ActiveFailureStartedElapsed.Value).TotalSeconds)
                : 0;
            StatusText = $"超限防抖 {dur:F1}s";
            StatusBrush = AgingStatusPalette.Warning;
            return;
        }

        StatusText = status.HasPassedSample ? "正常在线" : "采集中";
        StatusBrush = AgingStatusPalette.Passed;
    }

    // 切换至空闲工位时按默认测试项重置占位
    public void ResetIdle()
    {
        ItemId = _defaultItemId;
        Unit = _defaultUnit;
        ValueText = "--";
        StatusText = "未启动";
        StatusBrush = AgingStatusPalette.Idle;
    }
}

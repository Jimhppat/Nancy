using System.Globalization;
using Avalonia.Media;
using Nancy.Core.Domain.Aging;
using Nancy.Host.Desktop.Mvvm;

namespace Nancy.Host.Desktop.ViewModels;

// 预分配复用的单通道实时采样指标行视图模型
public sealed class AgingChannelRowViewModel : ObservableObject
{
    private string _itemId;
    private string _unit;
    private string _valueText = "--";
    private string _statusText = "未采样";
    private IBrush _statusBrush = AgingStatusPalette.Idle;

    // 初始化定长通道序号、默认测试项名称与单位
    public AgingChannelRowViewModel(int channelIndex, string defaultItemId, string unit)
    {
        ChannelIndex = channelIndex;
        _itemId = defaultItemId;
        _unit = unit;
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

    // 原地应用内核拷贝出的单测试项采样快照
    public void ApplyStatus(in AgingItemStatus status, TimeSpan slotElapsed)
    {
        ItemId = status.ItemId;
        Unit = ResolveUnit(status.ItemId);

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

        ValueText = $"{raw.ToString("F2", CultureInfo.InvariantCulture)} {Unit}";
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

    // 在切换至空闲工位时重置通道显示占位状态
    public void ResetIdle(string defaultItemId, string unit)
    {
        ItemId = defaultItemId;
        Unit = unit;
        ValueText = "--";
        StatusText = "未启动";
        StatusBrush = AgingStatusPalette.Idle;
    }

    // 按标准测试项名称推断物理量单位符号
    private static string ResolveUnit(string itemId) =>
        itemId switch
        {
            "Voltage" => "V",
            "Current" => "A",
            "Temperature" => "°C",
            _ => string.Empty
        };
}

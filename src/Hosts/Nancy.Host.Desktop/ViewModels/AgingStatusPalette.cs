using Avalonia.Media;
using Avalonia.Media.Immutable;
using Nancy.Core.Domain.Aging;

namespace Nancy.Host.Desktop.ViewModels;

// 工控暗色主题状态颜色单例子画刷调色板
public static class AgingStatusPalette
{
    public static IBrush Idle { get; } = new ImmutableSolidColorBrush(Color.Parse("#475569"));

    public static IBrush Running { get; } = new ImmutableSolidColorBrush(Color.Parse("#0284C7"));

    public static IBrush Passed { get; } = new ImmutableSolidColorBrush(Color.Parse("#16A34A"));

    public static IBrush Failed { get; } = new ImmutableSolidColorBrush(Color.Parse("#DC2626"));

    public static IBrush DeviceFault { get; } = new ImmutableSolidColorBrush(Color.Parse("#D97706"));

    public static IBrush Aborted { get; } = new ImmutableSolidColorBrush(Color.Parse("#64748B"));

    public static IBrush FaultLocked { get; } = new ImmutableSolidColorBrush(Color.Parse("#991B1B"));

    public static IBrush SelectedBorder { get; } = new ImmutableSolidColorBrush(Color.Parse("#38BDF8"));

    public static IBrush NormalBorder { get; } = new ImmutableSolidColorBrush(Color.Parse("#334155"));

    public static IBrush Info { get; } = new ImmutableSolidColorBrush(Color.Parse("#38BDF8"));

    public static IBrush Warning { get; } = new ImmutableSolidColorBrush(Color.Parse("#F59E0B"));

    public static IBrush Critical { get; } = new ImmutableSolidColorBrush(Color.Parse("#EF4444"));

    // 根据工位老化状态与锁死标记映射静态画刷
    public static IBrush ForSlotState(AgingState state, bool isConfigured, bool isFaultLocked)
    {
        if (isFaultLocked)
        {
            return FaultLocked;
        }

        if (!isConfigured)
        {
            return Idle;
        }

        return state switch
        {
            AgingState.Running => Running,
            AgingState.Passed => Passed,
            AgingState.Failed => Failed,
            AgingState.DeviceFault => DeviceFault,
            AgingState.Aborted => Aborted,
            _ => Idle
        };
    }

    // 将老化状态枚举映射为简明工控中文标签
    public static string FormatStateLabel(AgingState state, bool isConfigured, bool isFaultLocked)
    {
        if (isFaultLocked)
        {
            return "硬件锁死";
        }

        if (!isConfigured)
        {
            return "空闲待机";
        }

        return state switch
        {
            AgingState.Pending => "待上电",
            AgingState.Running => "老化运行",
            AgingState.Passed => "老化合格",
            AgingState.Failed => "产品不良",
            AgingState.DeviceFault => "设备故障",
            AgingState.Aborted => "人工中止",
            _ => "未知"
        };
    }
}

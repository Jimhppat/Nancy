using Avalonia.Media;
using Nancy.Host.Desktop.Mvvm;

namespace Nancy.Host.Desktop.ViewModels;

// 整柜统计指标与总断路器汇总视图模型
public sealed class CabinetSummaryViewModel : ObservableObject
{
    private int _runningCount;
    private int _passedCount;
    private int _failedCount;
    private int _deviceFaultCount;
    private int _lockedCount;
    private int _pendingCheckpointCount;
    private bool _isEmergencyTripped;
    private string _emergencyStatusText = "总接触器正常闭合";
    private IBrush _emergencyBrush = AgingStatusPalette.Passed;

    // 初始化老化柜固定物理通道总容量
    public CabinetSummaryViewModel(int totalSlots)
    {
        TotalSlots = totalSlots;
    }

    public int TotalSlots { get; }

    public int RunningCount
    {
        get => _runningCount;
        private set => SetProperty(ref _runningCount, value);
    }

    public int PassedCount
    {
        get => _passedCount;
        private set => SetProperty(ref _passedCount, value);
    }

    public int FailedCount
    {
        get => _failedCount;
        private set => SetProperty(ref _failedCount, value);
    }

    public int DeviceFaultCount
    {
        get => _deviceFaultCount;
        private set => SetProperty(ref _deviceFaultCount, value);
    }

    public int LockedCount
    {
        get => _lockedCount;
        private set => SetProperty(ref _lockedCount, value);
    }

    public int PendingCheckpointCount
    {
        get => _pendingCheckpointCount;
        set
        {
            if (SetProperty(ref _pendingCheckpointCount, value))
            {
                OnPropertyChanged(nameof(HasPendingCheckpoints));
            }
        }
    }

    public bool HasPendingCheckpoints => PendingCheckpointCount > 0;

    public bool IsEmergencyTripped
    {
        get => _isEmergencyTripped;
        private set => SetProperty(ref _isEmergencyTripped, value);
    }

    public string EmergencyStatusText
    {
        get => _emergencyStatusText;
        private set => SetProperty(ref _emergencyStatusText, value);
    }

    public IBrush EmergencyBrush
    {
        get => _emergencyBrush;
        private set => SetProperty(ref _emergencyBrush, value);
    }

    // 批量刷新整柜统计计数与总急停脱扣状态
    public void UpdateCounts(
        int running,
        int passed,
        int failed,
        int deviceFault,
        int locked,
        bool emergencyTripped)
    {
        RunningCount = running;
        PassedCount = passed;
        FailedCount = failed;
        DeviceFaultCount = deviceFault;
        LockedCount = locked;
        IsEmergencyTripped = emergencyTripped;

        if (emergencyTripped)
        {
            EmergencyStatusText = "总急停脱扣切断！需排障复位";
            EmergencyBrush = AgingStatusPalette.Critical;
            return;
        }

        EmergencyStatusText = "整柜主回路供电正常";
        EmergencyBrush = AgingStatusPalette.Passed;
    }
}

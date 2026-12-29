using Nancy.Host.Desktop.Mvvm;
using Nancy.Host.Desktop.Runtime;

namespace Nancy.Host.Desktop.ViewModels;

// 面向可选故障注入契约的单工位演练视图模型
public sealed class SlotFaultDrillViewModel : ObservableObject
{
    private readonly IFaultDrillController? _controller;
    private readonly Action<string, string> _logAction;
    private readonly bool[] _silentSlots;
    private int _selectedSlotId;
    private bool _isSlotSilent;

    // 绑定可选故障注入控制器与日志回调
    public SlotFaultDrillViewModel(
        int slotCapacity,
        IFaultDrillController? controller,
        Action<string, string> logAction)
    {
        _controller = controller;
        _logAction = logAction;
        _silentSlots = new bool[slotCapacity];

        RestoreNominalCommand = new RelayCommand(RestoreSelectedNominal, () => IsAvailable);
        InjectSoftOvercurrentCommand = new RelayCommand(InjectSoftOvercurrent, () => IsAvailable);
        InjectHardShortCircuitCommand = new RelayCommand(InjectHardShortCircuit, () => IsAvailable);
        InjectSensorBreakCommand = new RelayCommand(InjectSensorBreak, () => IsAvailable);
        ToggleSilenceCommand = new RelayCommand(ToggleSelectedSilence, () => IsAvailable);
        InjectContactorWeldCommand = new RelayCommand(InjectContactorWeld, () => IsAvailable);
    }

    public bool IsAvailable => _controller is not null;

    public bool IsSlotSilent
    {
        get => _isSlotSilent;
        private set => SetProperty(ref _isSlotSilent, value);
    }

    public RelayCommand RestoreNominalCommand { get; }

    public RelayCommand InjectSoftOvercurrentCommand { get; }

    public RelayCommand InjectHardShortCircuitCommand { get; }

    public RelayCommand InjectSensorBreakCommand { get; }

    public RelayCommand ToggleSilenceCommand { get; }

    public RelayCommand InjectContactorWeldCommand { get; }

    // 同步当前选中工位编号及其通信静默标记
    public void SetTargetSlot(int slotId)
    {
        _selectedSlotId = slotId;
        IsSlotSilent = _silentSlots[slotId];
    }

    // 恢复选中工位映射物理通道的额定原始信号
    public void RestoreSelectedNominal()
    {
        if (_controller is null)
        {
            return;
        }

        _silentSlots[_selectedSlotId] = false;
        IsSlotSilent = false;
        _controller.SetSlotSilent(_selectedSlotId, false);
        _controller.RestoreSlotNominal(_selectedSlotId);
        _logAction("INFO", $"工位 CH-{_selectedSlotId + 1:D2} 已恢复额定物理通道信号");
    }

    // 注入软超限信号以触发防抖产品不良判定
    private void InjectSoftOvercurrent()
    {
        _controller?.InjectSoftFault(_selectedSlotId);
        _logAction("WARN", $"向 CH-{_selectedSlotId + 1:D2} 物理通道注入软超限信号");
    }

    // 注入硬极限异常以触发零延时瞬断跳闸
    private void InjectHardShortCircuit()
    {
        _controller?.InjectHardFault(_selectedSlotId);
        _logAction("CRIT", $"向 CH-{_selectedSlotId + 1:D2} 物理通道注入硬极限瞬断信号");
    }

    // 注入传感器断线质量码以触发设备故障保护
    private void InjectSensorBreak()
    {
        _controller?.InjectSensorBreak(_selectedSlotId);
        _logAction("WARN", $"向 CH-{_selectedSlotId + 1:D2} 物理通道注入传感器断线质量");
    }

    // 切换物理采集通道静默以触发看门狗保护
    private void ToggleSelectedSilence()
    {
        if (_controller is null)
        {
            return;
        }

        var next = !_silentSlots[_selectedSlotId];
        _silentSlots[_selectedSlotId] = next;
        IsSlotSilent = next;
        _controller.SetSlotSilent(_selectedSlotId, next);
        _logAction("WARN", $"工位 CH-{_selectedSlotId + 1:D2} 物理通道静默置为: {next}");
    }

    // 预埋物理开关通道触点粘连以演练总急停联动
    private void InjectContactorWeld()
    {
        _controller?.InjectContactorWeld(_selectedSlotId);
        _logAction("CRIT", $"向 CH-{_selectedSlotId + 1:D2} 物理继电器预埋触点粘连");
    }
}

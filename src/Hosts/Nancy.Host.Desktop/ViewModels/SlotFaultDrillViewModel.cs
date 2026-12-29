using Nancy.Host.Desktop.Mvvm;
using Nancy.Host.Desktop.Runtime;

namespace Nancy.Host.Desktop.ViewModels;

// 虚拟老化柜单工位现场故障演练视图模型
public sealed class SlotFaultDrillViewModel : ObservableObject
{
    private const int ChannelCount = AgingCabinetRuntime.SimulatedChannelCount;

    private readonly AgingCabinetRuntime _runtime;
    private readonly Action<string, string> _logAction;
    private readonly bool[] _silentSlots;
    private int _selectedSlotId;
    private bool _isSlotSilent;

    // 绑定运行时与日志回调并初始化故障注入命令
    public SlotFaultDrillViewModel(
        AgingCabinetRuntime runtime,
        Action<string, string> logAction)
    {
        _runtime = runtime;
        _logAction = logAction;
        _silentSlots = new bool[runtime.Options.SlotCapacity];

        RestoreNominalCommand = new RelayCommand(RestoreSelectedNominal);
        InjectSoftOvercurrentCommand = new RelayCommand(InjectSoftOvercurrent);
        InjectHardShortCircuitCommand = new RelayCommand(InjectHardShortCircuit);
        InjectSensorBreakCommand = new RelayCommand(InjectSensorBreak);
        ToggleSilenceCommand = new RelayCommand(ToggleSelectedSilence);
        InjectContactorWeldCommand = new RelayCommand(InjectContactorWeld);
    }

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

    // 恢复选中工位全部通道额定波形与正常通信
    public void RestoreSelectedNominal()
    {
        for (var ch = 0; ch < ChannelCount; ch++)
        {
            _runtime.CabinetController.ClearFaultReading(_selectedSlotId, ch);
        }

        _silentSlots[_selectedSlotId] = false;
        IsSlotSilent = false;
        _runtime.CabinetController.SetSlotSilent(_selectedSlotId, false);
        _runtime.CabinetController.InjectPowerOffFailures(_selectedSlotId, 0);
        _logAction("INFO", $"工位 CH-{_selectedSlotId + 1:D2} 已恢复额定仿真波形");
    }

    // 注入软过流异常以触发防抖产品不良判定
    private void InjectSoftOvercurrent()
    {
        _runtime.CabinetController.InjectFaultReading(_selectedSlotId, 1, 1.85);
        _logAction("WARN", $"向 CH-{_selectedSlotId + 1:D2} 注入软过流 1.85A (防抖阈值 1.50A)");
    }

    // 注入硬极限短路以触发零延时瞬断跳闸
    private void InjectHardShortCircuit()
    {
        _runtime.CabinetController.InjectFaultReading(_selectedSlotId, 1, 3.20);
        _logAction("CRIT", $"向 CH-{_selectedSlotId + 1:D2} 注入硬短路 3.20A (硬极限 2.50A)");
    }

    // 注入热电偶断线非有限值以触发设备故障
    private void InjectSensorBreak()
    {
        _runtime.CabinetController.InjectFaultReading(_selectedSlotId, 2, double.NaN);
        _logAction("WARN", $"向 CH-{_selectedSlotId + 1:D2} 注入温度传感器断线 (NaN)");
    }

    // 切换RS485通信静默以触发看门狗失联保护
    private void ToggleSelectedSilence()
    {
        var next = !_silentSlots[_selectedSlotId];
        _silentSlots[_selectedSlotId] = next;
        IsSlotSilent = next;
        _runtime.CabinetController.SetSlotSilent(_selectedSlotId, next);
        _logAction("WARN", $"工位 CH-{_selectedSlotId + 1:D2} RS485静默置为: {next}");
    }

    // 注入三次分闸失败模拟触点粘连触发总急停
    private void InjectContactorWeld()
    {
        _runtime.CabinetController.InjectPowerOffFailures(_selectedSlotId, 3);
        _logAction("CRIT", $"向 CH-{_selectedSlotId + 1:D2} 预埋触点粘连 (下次断电将触发总急停)");
    }
}

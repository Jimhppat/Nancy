namespace Nancy.Host.Desktop.Runtime;

// 可选的仿真演练与总断路器状态诊断控制契约
public interface IFaultDrillController
{
    // 当前总断路器是否处于急停脱扣状态
    bool IsEmergencyTripped { get; }

    // 复位整柜或分区总断路器急停脱扣状态
    void ResetEmergencyTrip();

    // 恢复指定工位映射物理通道的额定原始信号
    void RestoreSlotNominal(int slotId);

    // 向指定工位对应物理通道注入软超限原始信号
    void InjectSoftFault(int slotId);

    // 向指定工位对应物理通道注入硬极限瞬断信号
    void InjectHardFault(int slotId);

    // 向工位对应物理通道注入传感器断线质量
    void InjectSensorBreak(int slotId);

    // 设置指定工位对应物理通道是否处于通信静默
    void SetSlotSilent(int slotId, bool isSilent);

    // 向工位对应开关物理通道预埋触点粘连
    void InjectContactorWeld(int slotId);
}

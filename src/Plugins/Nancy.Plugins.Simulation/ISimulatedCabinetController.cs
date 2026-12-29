namespace Nancy.Plugins.Simulation;

// 虚拟老化柜通道波形与运行期故障注入接口
public interface ISimulatedCabinetController
{
    // 虚拟老化柜物理工位总容量
    int SlotCapacity { get; }

    // 单工位支持的最大测试项通道数
    int MaxItemsPerSlot { get; }

    // 整柜总接触器是否处于急停脱扣状态
    bool IsEmergencyTripped { get; }

    // 查询指定工位当前是否带电
    bool IsSlotPowered(int slotId);

    // 配置指定工位测试项额定值与纹波幅值
    void ConfigureChannel(
        int slotId,
        int itemIndex,
        double nominalValue,
        double rippleAmplitude = 0.0);

    // 向指定通道注入过流、短路或断线异常读数
    void InjectFaultReading(int slotId, int itemIndex, double faultValue);

    // 清除指定通道注入的故障读数并恢复额定波形
    void ClearFaultReading(int slotId, int itemIndex);

    // 模拟指定工位RS485通信掉线或拔线静默
    void SetSlotSilent(int slotId, bool isSilent);

    // 注入指定工位分闸失败次数以模拟干扰或粘连
    void InjectPowerOffFailures(int slotId, int failureCount);

    // 人工复位整柜总接触器急停脱扣状态
    void ResetEmergencyTrip();
}

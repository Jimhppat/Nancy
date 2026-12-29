namespace Nancy.Core.Hardware.Topology;

// 原始通道信号到工程物理量的线性标定系数
public readonly record struct LinearSignalScale(double Gain, double Offset = 0.0)
{
    public static LinearSignalScale Identity => new(1.0, 0.0);

    // 使用乘加指令将原始码值换算为工程物理量
    public double Apply(double rawValue) => Math.FusedMultiplyAdd(rawValue, Gain, Offset);
}

namespace Nancy.Plugins.Simulation;

// 单个虚拟通道的基准值、纹波与故障注入参数
public readonly record struct SimulatedChannelConfig(
    double NominalValue,
    double RippleAmplitude = 0.0,
    double? FaultOverrideValue = null);

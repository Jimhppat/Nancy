using Nancy.Core.Hardware.Modules;

namespace Nancy.Plugins.Simulation;

// 单物理输入通道原始波形与故障配置结构
internal struct SimulatedRawChannelConfig
{
    public double NominalRawValue;
    public double RippleRawAmplitude;
    public bool HasRawOverride;
    public double OverrideRawValue;
    public RawChannelQuality Quality;
}

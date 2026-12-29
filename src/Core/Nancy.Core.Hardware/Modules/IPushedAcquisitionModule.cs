namespace Nancy.Core.Hardware.Modules;

// 支持中断、总线或DMA主动上报的采集模块契约
public interface IPushedAcquisitionModule : IHardwareModule
{
    // 绑定或解绑模块整数句柄与推流接收端
    void BindSampleSink(int moduleHandle, IHardwareSampleSink? sink);
}

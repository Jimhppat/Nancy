namespace Nancy.Core.Hardware.Modules;

// 面向主动推流型硬件模块的零分配采样接收端
public interface IHardwareSampleSink
{
    // 按预编译模块句柄推入单点原始通道采样
    bool TryPushRawSample(int moduleHandle, RawChannelSample sample);

    // 按模块句柄批量推入原始采样并返回条数
    int PushRawBatch(int moduleHandle, ReadOnlySpan<RawChannelSample> samples);
}

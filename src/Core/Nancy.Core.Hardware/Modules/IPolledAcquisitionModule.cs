namespace Nancy.Core.Hardware.Modules;

// 支持框架管道主动轮询拉取的采集模块契约
public interface IPolledAcquisitionModule : IHardwareModule
{
    // 向复用缓冲区填充原始采样并返回条数
    ValueTask<int> PollChannelsAsync(
        Memory<RawChannelSample> destination,
        CancellationToken cancellationToken = default);
}

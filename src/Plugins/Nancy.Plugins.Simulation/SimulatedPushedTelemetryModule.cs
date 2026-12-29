using Nancy.Core.Hardware.Modules;

namespace Nancy.Plugins.Simulation;

// 模拟CAN或中断主动上报的零分配推流模块
public sealed class SimulatedPushedTelemetryModule : IPushedAcquisitionModule
{
    private readonly Lock _sync = new();
    private HardwareModuleHealth _health = HardwareModuleHealth.Online;
    private IHardwareSampleSink? _sink;
    private int _moduleHandle = -1;

    // 初始化指定物理输入通道数的推流模块
    public SimulatedPushedTelemetryModule(
        string moduleId,
        int inputChannelCount,
        string modelName = "Virtual CAN-Bus Pushed Telemetry Module")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(inputChannelCount);

        ModuleDescriptor = new HardwareModuleDescriptor(
            moduleId,
            modelName,
            HardwareModuleCapabilities.PushedAcquisition,
            inputChannelCount: inputChannelCount,
            outputChannelCount: 0);
    }

    public HardwareModuleDescriptor ModuleDescriptor { get; }

    public HardwareModuleHealth Health
    {
        get
        {
            lock (_sync)
            {
                return _health;
            }
        }
    }

    // 绑定或解绑框架管道分配的模块句柄与接收端
    public void BindSampleSink(int moduleHandle, IHardwareSampleSink? sink)
    {
        lock (_sync)
        {
            _moduleHandle = sink is null ? -1 : moduleHandle;
            _sink = sink;
        }
    }

    // 切换推流模块在线或离线健康状态
    public void SetHealth(HardwareModuleHealth health)
    {
        lock (_sync)
        {
            _health = health;
        }
    }

    // 主动向框架管道推入单帧物理通道原始采样
    public bool EmitSample(RawChannelSample sample)
    {
        IHardwareSampleSink? sink;
        int handle;
        lock (_sync)
        {
            if (_health is HardwareModuleHealth.Offline or HardwareModuleHealth.Faulted || _sink is null)
            {
                return false;
            }

            sink = _sink;
            handle = _moduleHandle;
        }

        return sink.TryPushRawSample(handle, sample);
    }

    // 主动向框架管道批量推入物理通道原始采样帧
    public int EmitBatch(ReadOnlySpan<RawChannelSample> samples)
    {
        IHardwareSampleSink? sink;
        int handle;
        lock (_sync)
        {
            if (_health is HardwareModuleHealth.Offline or HardwareModuleHealth.Faulted || _sink is null)
            {
                return 0;
            }

            sink = _sink;
            handle = _moduleHandle;
        }

        return sink.PushRawBatch(handle, samples);
    }
}

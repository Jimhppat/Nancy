using Nancy.Core.Hardware.Modules;

namespace Nancy.Plugins.Simulation;

// 按物理通道产出原始码值的零分配轮询模块
public sealed class SimulatedPolledAdcModule : IPolledAcquisitionModule
{
    private readonly Lock _sync = new();
    private readonly SimulatedRawChannelConfig[] _channels;
    private readonly TimeProvider _timeProvider;
    private HardwareModuleHealth _health = HardwareModuleHealth.Online;
    private Exception? _nextPollException;
    private long _waveStep;

    // 初始化指定物理输入通道数的虚拟采集卡
    public SimulatedPolledAdcModule(
        string moduleId,
        int inputChannelCount,
        double defaultNominalRaw = 0.0,
        TimeProvider? timeProvider = null,
        string modelName = "Virtual 16-Bit Polled ADC Module")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(inputChannelCount);

        _timeProvider = timeProvider ?? TimeProvider.System;
        ModuleDescriptor = new HardwareModuleDescriptor(
            moduleId,
            modelName,
            HardwareModuleCapabilities.PolledAcquisition,
            inputChannelCount: inputChannelCount,
            outputChannelCount: 0);

        _channels = new SimulatedRawChannelConfig[inputChannelCount];
        for (var ch = 0; ch < inputChannelCount; ch++)
        {
            _channels[ch].NominalRawValue = defaultNominalRaw;
            _channels[ch].Quality = RawChannelQuality.Good;
        }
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

    // 配置物理输入通道额定原始码值与纹波
    public void ConfigureChannel(
        int physicalChannel,
        double nominalRawValue,
        double rippleRawAmplitude = 0.0)
    {
        ValidateChannel(physicalChannel);
        lock (_sync)
        {
            ref var cfg = ref _channels[physicalChannel];
            cfg.NominalRawValue = nominalRawValue;
            cfg.RippleRawAmplitude = Math.Abs(rippleRawAmplitude);
        }
    }

    // 覆写物理输入通道异常原始码值演练故障
    public void InjectRawOverride(int physicalChannel, double rawOverrideValue)
    {
        ValidateChannel(physicalChannel);
        lock (_sync)
        {
            ref var cfg = ref _channels[physicalChannel];
            cfg.HasRawOverride = true;
            cfg.OverrideRawValue = rawOverrideValue;
        }
    }

    // 设置指定物理输入通道信号质量（如断线或静默）
    public void SetChannelQuality(int physicalChannel, RawChannelQuality quality)
    {
        ValidateChannel(physicalChannel);
        lock (_sync)
        {
            _channels[physicalChannel].Quality = quality;
        }
    }

    // 清除物理通道故障覆写并恢复额定质量
    public void ClearChannelFault(int physicalChannel)
    {
        ValidateChannel(physicalChannel);
        lock (_sync)
        {
            ref var cfg = ref _channels[physicalChannel];
            cfg.HasRawOverride = false;
            cfg.OverrideRawValue = 0.0;
            cfg.Quality = RawChannelQuality.Good;
        }
    }

    // 切换整块采集模块在线或离线健康状态
    public void SetHealth(HardwareModuleHealth health)
    {
        lock (_sync)
        {
            _health = health;
        }
    }

    // 注入下次轮询通信异常以验证单模块隔离
    public void InjectNextPollException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        lock (_sync)
        {
            _nextPollException = exception;
        }
    }

    // 零分配填充全部物理输入通道原始码值
    public ValueTask<int> PollChannelsAsync(
        Memory<RawChannelSample> destination,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var span = destination.Span;
        if (span.IsEmpty)
        {
            return ValueTask.FromResult(0);
        }

        var nowTicks = _timeProvider.GetTimestamp();
        lock (_sync)
        {
            var pendingEx = _nextPollException;
            if (pendingEx is not null)
            {
                _nextPollException = null;
                throw pendingEx;
            }

            _waveStep++;
            var count = Math.Min(_channels.Length, span.Length);
            for (var ch = 0; ch < count; ch++)
            {
                ref readonly var cfg = ref _channels[ch];
                var raw = cfg.HasRawOverride
                    ? cfg.OverrideRawValue
                    : ComputeTriangleWave(cfg.NominalRawValue, cfg.RippleRawAmplitude, _waveStep + ch);
                span[ch] = new RawChannelSample(ch, raw, cfg.Quality, nowTicks);
            }

            return ValueTask.FromResult(count);
        }
    }

    // 计算零分配确定性三角波原始纹波值
    private static double ComputeTriangleWave(double nominal, double amplitude, long step)
    {
        if (amplitude == 0.0)
        {
            return nominal;
        }

        var phase = (int)(step & 3L);
        var factor = phase switch
        {
            0 => -1.0,
            1 => 0.0,
            2 => 1.0,
            _ => 0.0
        };
        return nominal + (amplitude * factor);
    }

    // 校验物理输入通道编号在模块规格范围内
    private void ValidateChannel(int physicalChannel)
    {
        if ((uint)physicalChannel >= (uint)_channels.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(physicalChannel),
                $"Channel '{physicalChannel}' is outside '{ModuleDescriptor.ModuleId}' [0, {_channels.Length - 1}].");
        }
    }
}

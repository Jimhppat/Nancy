using Nancy.Core.Hardware;

namespace Nancy.Plugins.Simulation;

// 实现硬件模块身份契约的虚拟采集开关板
public sealed class SimulatedIoBoard : IHardwareModule
{
    private struct InputConfig
    {
        public double NominalRaw;
        public double RippleRaw;
        public bool HasOverride;
        public double OverrideRaw;
        public SimulatedSignalState SignalState;
    }

    private readonly Lock _sync = new();
    private readonly InputConfig[] _inputs;
    private readonly bool[] _outputsClosed;
    private readonly int[] _switchOffFailures;
    private HardwareModuleHealth _health = HardwareModuleHealth.Online;
    private bool _breakerTripped;
    private long _waveStep;

    // 初始化指定输入输出通道容量的虚拟板卡
    public SimulatedIoBoard(
        string moduleId,
        int inputChannelCount,
        int outputChannelCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentOutOfRangeException.ThrowIfNegative(inputChannelCount);
        ArgumentOutOfRangeException.ThrowIfNegative(outputChannelCount);

        ModuleId = moduleId.Trim();
        InputChannelCount = inputChannelCount;
        OutputChannelCount = outputChannelCount;
        _inputs = inputChannelCount > 0 ? new InputConfig[inputChannelCount] : [];
        _outputsClosed = outputChannelCount > 0 ? new bool[outputChannelCount] : [];
        _switchOffFailures = outputChannelCount > 0 ? new int[outputChannelCount] : [];
    }

    public string ModuleId { get; }

    public string ModuleType => "SimulatedIoBoard";

    public int InputChannelCount { get; }

    public int OutputChannelCount { get; }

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

    public bool IsBreakerTripped
    {
        get
        {
            lock (_sync)
            {
                return _breakerTripped;
            }
        }
    }

    // 查询指定物理继电器输出通道当前是否闭合
    public bool IsOutputClosed(int channelIndex)
    {
        ValidateOutput(channelIndex);
        lock (_sync)
        {
            return _outputsClosed[channelIndex];
        }
    }

    // 设置虚拟板卡在线或离线故障状态
    public void SetHealth(HardwareModuleHealth health)
    {
        lock (_sync)
        {
            _health = health;
        }
    }

    // 配置物理输入通道额定原始值与三角波纹波
    public void ConfigureInput(int channelIndex, double nominalRaw, double rippleRaw = 0.0)
    {
        ValidateInput(channelIndex);
        lock (_sync)
        {
            _inputs[channelIndex].NominalRaw = nominalRaw;
            _inputs[channelIndex].RippleRaw = Math.Abs(rippleRaw);
        }
    }

    // 注入物理输入通道异常原始值或断线/静默状态
    public void InjectInputFault(
        int channelIndex,
        double? rawOverride = null,
        SimulatedSignalState state = SimulatedSignalState.Normal)
    {
        ValidateInput(channelIndex);
        lock (_sync)
        {
            ref var cfg = ref _inputs[channelIndex];
            cfg.HasOverride = rawOverride.HasValue;
            cfg.OverrideRaw = rawOverride.GetValueOrDefault();
            cfg.SignalState = state;
        }
    }

    // 注入物理继电器分闸失败次数以模拟触点粘连
    public void InjectSwitchOffFailures(int channelIndex, int count)
    {
        ValidateOutput(channelIndex);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        lock (_sync)
        {
            _switchOffFailures[channelIndex] = count;
        }
    }

    // 闭合物理继电器通道，脱扣或离线拒合闸
    public void CloseOutput(int channelIndex)
    {
        ValidateOutput(channelIndex);
        lock (_sync)
        {
            if (_health is HardwareModuleHealth.Offline or HardwareModuleHealth.Faulted)
            {
                throw new IOException($"Board '{ModuleId}' is {_health}.");
            }

            if (_breakerTripped)
            {
                throw new InvalidOperationException($"Board '{ModuleId}' breaker is tripped.");
            }

            _outputsClosed[channelIndex] = true;
        }
    }

    // 断开指定物理继电器通道，遇粘连注入时抛异常
    public void OpenOutput(int channelIndex)
    {
        ValidateOutput(channelIndex);
        lock (_sync)
        {
            if (_switchOffFailures[channelIndex] > 0)
            {
                _switchOffFailures[channelIndex]--;
                throw new IOException($"Welded contactor on '{ModuleId}' channel '{channelIndex}'.");
            }

            _outputsClosed[channelIndex] = false;
        }
    }

    // 触发急停脱扣并强制切断全部输出通道
    public void TripBreaker(int channelIndex)
    {
        ValidateOutput(channelIndex);
        lock (_sync)
        {
            _breakerTripped = true;
            Array.Clear(_outputsClosed);
        }
    }

    // 复位本板急停断路器脱扣锁死状态
    public void ResetBreaker()
    {
        lock (_sync)
        {
            _breakerTripped = false;
        }
    }

    // 零分配读取本板全部输入通道原始值
    public int ReadInputs(Span<SimulatedRawReading> destination)
    {
        if (destination.IsEmpty || _inputs.Length == 0)
        {
            return 0;
        }

        lock (_sync)
        {
            if (_health is HardwareModuleHealth.Offline or HardwareModuleHealth.Faulted)
            {
                return 0;
            }

            _waveStep++;
            var count = Math.Min(_inputs.Length, destination.Length);
            for (var ch = 0; ch < count; ch++)
            {
                ref readonly var cfg = ref _inputs[ch];
                var raw = cfg.HasOverride
                    ? cfg.OverrideRaw
                    : ComputeWave(cfg.NominalRaw, cfg.RippleRaw, _waveStep + ch);
                destination[ch] = new SimulatedRawReading(ch, raw, cfg.SignalState);
            }

            return count;
        }
    }

    // 计算零分配确定性三角波纹波值
    private static double ComputeWave(double nominal, double amplitude, long step)
    {
        if (amplitude == 0.0)
        {
            return nominal;
        }

        var factor = (step & 3L) switch
        {
            0L => -1.0,
            2L => 1.0,
            _ => 0.0
        };
        return nominal + (amplitude * factor);
    }

    // 校验物理输入通道编号未越界
    private void ValidateInput(int channelIndex)
    {
        if ((uint)channelIndex >= (uint)_inputs.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(channelIndex));
        }
    }

    // 校验物理输出通道编号未越界
    private void ValidateOutput(int channelIndex)
    {
        if ((uint)channelIndex >= (uint)_outputsClosed.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(channelIndex));
        }
    }
}

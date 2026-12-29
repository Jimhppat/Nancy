using Nancy.Core.Hardware.Modules;

namespace Nancy.Plugins.Simulation;

// 基于物理输出通道的虚拟开关与断路器模块
public sealed class SimulatedRelayPowerModule :
    IPowerSwitchModule,
    IEmergencyBreakerModule
{
    private readonly Lock _sync = new();
    private readonly bool[] _closedChannels;
    private readonly int[] _switchOffFailures;
    private HardwareModuleHealth _health = HardwareModuleHealth.Online;
    private bool _breakerTripped;
    private int _lastFaultedSlotId = -1;

    // 初始化指定物理输出通道数的虚拟开关板
    public SimulatedRelayPowerModule(
        string moduleId,
        int outputChannelCount,
        bool supportsEmergencyBreaker = true,
        string modelName = "Virtual Isolated Relay Switch Module")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputChannelCount);

        var caps = HardwareModuleCapabilities.PowerSwitching;
        if (supportsEmergencyBreaker)
        {
            caps |= HardwareModuleCapabilities.EmergencyBreaker;
        }

        ModuleDescriptor = new HardwareModuleDescriptor(
            moduleId,
            modelName,
            caps,
            inputChannelCount: 0,
            outputChannelCount: outputChannelCount);
        _closedChannels = new bool[outputChannelCount];
        _switchOffFailures = new int[outputChannelCount];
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

    public int LastFaultedSlotId
    {
        get
        {
            lock (_sync)
            {
                return _lastFaultedSlotId;
            }
        }
    }

    // 查询指定物理输出通道当前是否闭合
    public bool IsChannelClosed(int physicalChannel)
    {
        ValidateChannel(physicalChannel);
        lock (_sync)
        {
            return _closedChannels[physicalChannel];
        }
    }

    // 设置模块在线或离线故障状态以演练总线掉线
    public void SetHealth(HardwareModuleHealth health)
    {
        lock (_sync)
        {
            _health = health;
        }
    }

    // 向物理输出通道注入分闸失败演练粘连
    public void InjectSwitchOffFailures(int physicalChannel, int failureCount)
    {
        ValidateChannel(physicalChannel);
        ArgumentOutOfRangeException.ThrowIfNegative(failureCount);

        lock (_sync)
        {
            _switchOffFailures[physicalChannel] = failureCount;
        }
    }

    // 人工复位总断路器脱扣锁死状态
    public void ResetBreaker()
    {
        lock (_sync)
        {
            _breakerTripped = false;
            _lastFaultedSlotId = -1;
        }
    }

    // 闭合指定物理通道，断路器脱扣时拒合闸
    public ValueTask SwitchOnAsync(
        int physicalChannel,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateChannel(physicalChannel);

        lock (_sync)
        {
            if (_breakerTripped)
            {
                throw new InvalidOperationException(
                    $"Relay module '{ModuleDescriptor.ModuleId}' cannot close channel '{physicalChannel}' while tripped.");
            }

            _closedChannels[physicalChannel] = true;
        }

        return ValueTask.CompletedTask;
    }

    // 切断指定物理通道，遇粘连注入时抛异常
    public ValueTask SwitchOffAsync(
        int physicalChannel,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateChannel(physicalChannel);

        lock (_sync)
        {
            if (_switchOffFailures[physicalChannel] > 0)
            {
                _switchOffFailures[physicalChannel]--;
                throw new IOException(
                    $"Simulated welded contactor on '{ModuleDescriptor.ModuleId}' channel '{physicalChannel}'.");
            }

            _closedChannels[physicalChannel] = false;
        }

        return ValueTask.CompletedTask;
    }

    // 触发急停通道脱扣并切断本模块全部输出
    public ValueTask TripBreakerAsync(
        int physicalChannel,
        int faultedSlotId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateChannel(physicalChannel);

        lock (_sync)
        {
            _breakerTripped = true;
            _lastFaultedSlotId = faultedSlotId;
            Array.Clear(_closedChannels);
        }

        return ValueTask.CompletedTask;
    }

    // 校验物理输出通道索引未越界
    private void ValidateChannel(int physicalChannel)
    {
        if ((uint)physicalChannel >= (uint)_closedChannels.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(physicalChannel),
                $"Channel '{physicalChannel}' is outside '{ModuleDescriptor.ModuleId}' [0, {_closedChannels.Length - 1}].");
        }
    }
}

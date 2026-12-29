using Nancy.Core.Hardware.Modules;

namespace Nancy.Core.Hardware.Pipeline;

// 携带模块句柄的零分配推流原始帧结构
internal readonly record struct PushedRawEnvelope(
    int ModuleHandle,
    RawChannelSample Sample);

// 面向推流模块的定长预分配零分配环形缓冲
internal sealed class RawPushRingBuffer
{
    private readonly Lock _sync = new();
    private readonly PushedRawEnvelope[] _ring;
    private int _head;
    private int _tail;
    private int _count;
    private int _droppedSinceLastDrain;

    // 按固定容量一次性预分配底层结构数组
    public RawPushRingBuffer(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _ring = new PushedRawEnvelope[capacity];
    }

    public int Capacity => _ring.Length;

    // 尝试入队单帧推流采样，满载记录丢帧
    public bool TryEnqueue(int moduleHandle, in RawChannelSample sample)
    {
        lock (_sync)
        {
            if (_count == _ring.Length)
            {
                _droppedSinceLastDrain++;
                return false;
            }

            _ring[_tail] = new PushedRawEnvelope(moduleHandle, sample);
            _tail = (_tail + 1) % _ring.Length;
            _count++;
            return true;
        }
    }

    // 批量写入推流原始采样并返回成功入队帧数
    public int EnqueueBatch(int moduleHandle, ReadOnlySpan<RawChannelSample> samples)
    {
        if (samples.IsEmpty)
        {
            return 0;
        }

        lock (_sync)
        {
            var accepted = 0;
            for (var i = 0; i < samples.Length; i++)
            {
                if (_count == _ring.Length)
                {
                    _droppedSinceLastDrain += samples.Length - i;
                    break;
                }

                _ring[_tail] = new PushedRawEnvelope(moduleHandle, samples[i]);
                _tail = (_tail + 1) % _ring.Length;
                _count++;
                accepted++;
            }

            return accepted;
        }
    }

    // 将环形队列内缓存帧批量排空拷贝至目标缓冲
    public int DrainTo(Span<PushedRawEnvelope> destination, out int droppedCount)
    {
        lock (_sync)
        {
            droppedCount = _droppedSinceLastDrain;
            _droppedSinceLastDrain = 0;

            if (_count == 0 || destination.IsEmpty)
            {
                return 0;
            }

            var toDrain = Math.Min(_count, destination.Length);
            for (var i = 0; i < toDrain; i++)
            {
                destination[i] = _ring[_head];
                _head = (_head + 1) % _ring.Length;
            }

            _count -= toDrain;
            return toDrain;
        }
    }
}

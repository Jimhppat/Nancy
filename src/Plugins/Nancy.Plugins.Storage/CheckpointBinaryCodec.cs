using System.Buffers.Binary;
using System.Text;
using Nancy.Core.Application.Aging.Models;

namespace Nancy.Plugins.Storage;

// 带魔数与64位校验和的检查点二进制编解码器
internal static class CheckpointBinaryCodec
{
    private const uint MagicHeader = 0x4B48434E;
    private const ushort FormatVersion = 1;
    private const ulong FnvOffsetBasis = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    // 将检查点集合编码为带尾部校验和的字节数组
    public static byte[] Encode(IReadOnlyCollection<AgingSlotCheckpoint> checkpoints)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);

        writer.Write(MagicHeader);
        writer.Write(FormatVersion);
        writer.Write(checkpoints.Count);

        foreach (var item in checkpoints)
        {
            writer.Write(item.SlotId);
            writer.Write(item.ProductId);
            writer.Write(item.AccumulatedDuration.Ticks);
            writer.Write(item.OriginalStartedAtUtc.UtcTicks);
            writer.Write((short)item.OriginalStartedAtUtc.Offset.TotalMinutes);
            writer.Write(item.CheckpointedAtUtc.UtcTicks);
            writer.Write((short)item.CheckpointedAtUtc.Offset.TotalMinutes);
        }

        writer.Flush();
        var payloadLength = (int)stream.Length;
        stream.SetLength(payloadLength + sizeof(ulong));

        var buffer = stream.GetBuffer();
        var checksum = ComputeFnv1a64(buffer.AsSpan(0, payloadLength));
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(payloadLength, sizeof(ulong)), checksum);

        return buffer.AsSpan(0, payloadLength + sizeof(ulong)).ToArray();
    }

    // 校验完整性并解码字节流中的检查点列表
    public static List<AgingSlotCheckpoint> Decode(ReadOnlySpan<byte> rawBytes)
    {
        const int minLength = sizeof(uint) + sizeof(ushort) + sizeof(int) + sizeof(ulong);
        if (rawBytes.Length < minLength)
        {
            throw new InvalidDataException("Checkpoint file is truncated.");
        }

        var payloadLength = rawBytes.Length - sizeof(ulong);
        var expectedChecksum = BinaryPrimitives.ReadUInt64LittleEndian(rawBytes[payloadLength..]);
        var actualChecksum = ComputeFnv1a64(rawBytes[..payloadLength]);

        if (expectedChecksum != actualChecksum)
        {
            throw new InvalidDataException("Checkpoint file checksum verification failed.");
        }

        using var stream = new MemoryStream(rawBytes[..payloadLength].ToArray(), writable: false);
        using var reader = new BinaryReader(stream, Encoding.UTF8);

        var magic = reader.ReadUInt32();
        var version = reader.ReadUInt16();
        if (magic != MagicHeader || version != FormatVersion)
        {
            throw new InvalidDataException("Unsupported checkpoint header or format version.");
        }

        var count = reader.ReadInt32();
        if (count < 0 || count > 65536)
        {
            throw new InvalidDataException("Checkpoint entry count is invalid.");
        }

        var results = new List<AgingSlotCheckpoint>(count);
        for (var index = 0; index < count; index++)
        {
            results.Add(ReadEntry(reader));
        }

        return results;
    }

    // 从二进制流按固定字段顺序读取单条检查点
    private static AgingSlotCheckpoint ReadEntry(BinaryReader reader)
    {
        var slotId = reader.ReadInt32();
        var productId = reader.ReadString();
        var accumulated = TimeSpan.FromTicks(reader.ReadInt64());
        var startedUtcTicks = reader.ReadInt64();
        var startedOffset = TimeSpan.FromMinutes(reader.ReadInt16());
        var savedUtcTicks = reader.ReadInt64();
        var savedOffset = TimeSpan.FromMinutes(reader.ReadInt16());

        var startedUtc = new DateTimeOffset(startedUtcTicks, TimeSpan.Zero).ToOffset(startedOffset);
        var savedUtc = new DateTimeOffset(savedUtcTicks, TimeSpan.Zero).ToOffset(savedOffset);

        return new AgingSlotCheckpoint(slotId, productId, accumulated, startedUtc, savedUtc);
    }

    // 计算字节序列的64位FNV-1a完整性校验和
    private static ulong ComputeFnv1a64(ReadOnlySpan<byte> data)
    {
        var hash = FnvOffsetBasis;
        for (var index = 0; index < data.Length; index++)
        {
            hash ^= data[index];
            hash *= FnvPrime;
        }

        return hash;
    }
}

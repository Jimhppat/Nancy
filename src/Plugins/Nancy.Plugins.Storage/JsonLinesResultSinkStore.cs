using System.Buffers;
using System.Text.Json;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;

namespace Nancy.Plugins.Storage;

// 基于追加写盘同步的JSON行格式老化结果归档器
public sealed class JsonLinesResultSinkStore : IAgingResultSinkPort, IDisposable
{
    public const string DefaultFileName = "aging-results.jsonl";

    private readonly string _filePath;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly ArrayBufferWriter<byte> _buffer = new(512);
    private int _disposed;

    // 初始化结果归档目录与目标文件路径
    public JsonLinesResultSinkStore(string directoryPath, string fileName = DefaultFileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        Directory.CreateDirectory(directoryPath);

        _filePath = Path.Combine(directoryPath, fileName);
    }

    public string FilePath => _filePath;

    // 将单条终态结果序列化为JSON行并物理同步落盘
    public async ValueTask RecordResultAsync(
        AgingSessionResult result,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            _buffer.Clear();
            WriteJsonLine(result);

            await using var stream = new FileStream(
                _filePath,
                FileMode.Append,
                FileAccess.Write,
                FileShare.Read,
                bufferSize: 4096,
                FileOptions.Asynchronous);

            await stream.WriteAsync(_buffer.WrittenMemory, cancellationToken).ConfigureAwait(false);
            stream.Flush(flushToDisk: true);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    // 释放归档并发写入门控信号量
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _writeGate.Dispose();
        }
    }

    // 使用Utf8JsonWriter向复用缓冲区写入单行记录
    private void WriteJsonLine(in AgingSessionResult result)
    {
        using (var writer = new Utf8JsonWriter(_buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("slotId", result.SlotId);
            writer.WriteString("productId", result.ProductId);
            writer.WriteString("finalState", result.FinalState.ToString());
            writer.WriteNumber("actualDurationMs", result.ActualDuration.TotalMilliseconds);
            writer.WriteNumber("targetDurationMs", result.TargetDuration.TotalMilliseconds);
            writer.WriteString("startedAtUtc", result.StartedAtUtc);
            writer.WriteString("completedAtUtc", result.CompletedAtUtc);

            if (result.Failure is not null)
            {
                writer.WriteStartObject("failure");
                writer.WriteString("itemId", result.Failure.ItemId);
                writer.WriteString("faultKind", result.Failure.FaultKind.ToString());
                writer.WriteNumber("triggeringValue", GetJsonSafeDouble(result.Failure.TriggeringValue));
                writer.WriteNumber("durationMs", result.Failure.ContinuousFailureDuration.TotalMilliseconds);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        var newlineSpan = _buffer.GetSpan(1);
        newlineSpan[0] = (byte)'\n';
        _buffer.Advance(1);
    }

    // 将非有限浮点数转换为空安全哨兵以避免JSON异常
    private static double GetJsonSafeDouble(double value) =>
        double.IsFinite(value) ? value : -999999.0;
}

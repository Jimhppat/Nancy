using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Ports;

namespace Nancy.Plugins.Storage;

// 基于刷盘同步、双代备份与原子替换的检查点库
public sealed class AtomicFileCheckpointStore :
    IAgingCheckpointPort,
    IAgingCheckpointReaderPort,
    IDisposable
{
    public const string PrimaryFileName = "checkpoints.dat";
    public const string BackupFileName = "checkpoints.bak";
    private const string TempFileName = "checkpoints.tmp";

    private readonly string _primaryPath;
    private readonly string _backupPath;
    private readonly string _tempPath;
    private readonly SemaphoreSlim _ioGate = new(1, 1);
    private readonly SortedDictionary<int, AgingSlotCheckpoint> _cache = new();
    private bool _loaded;
    private int _disposed;

    // 初始化检查点存储目录与主备文件路径
    public AtomicFileCheckpointStore(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        Directory.CreateDirectory(directoryPath);

        _primaryPath = Path.Combine(directoryPath, PrimaryFileName);
        _backupPath = Path.Combine(directoryPath, BackupFileName);
        _tempPath = Path.Combine(directoryPath, TempFileName);
    }

    // 加载并返回主文件或备份中校验有效的检查点
    public async ValueTask<IReadOnlyList<AgingSlotCheckpoint>> LoadCheckpointsAsync(
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await EnsureLoadedUnsafeAsync(cancellationToken).ConfigureAwait(false);
            return [.. _cache.Values];
        }
        finally
        {
            _ioGate.Release();
        }
    }

    // 合并更新检查点并通过原子重命名安全落盘
    public async ValueTask SaveCheckpointsAsync(
        ReadOnlyMemory<AgingSlotCheckpoint> checkpoints,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        if (checkpoints.IsEmpty)
        {
            return;
        }

        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await EnsureLoadedUnsafeAsync(cancellationToken).ConfigureAwait(false);
            foreach (var item in checkpoints.Span)
            {
                _cache[item.SlotId] = item;
            }

            await PersistSnapshotUnsafeAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ioGate.Release();
        }
    }

    // 移除已完结工位的检查点并原子更新磁盘快照
    public async ValueTask ClearCheckpointAsync(
        int slotId,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await EnsureLoadedUnsafeAsync(cancellationToken).ConfigureAwait(false);
            if (_cache.Remove(slotId))
            {
                await PersistSnapshotUnsafeAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _ioGate.Release();
        }
    }

    // 释放文件并发门控信号量
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _ioGate.Dispose();
        }
    }

    // 首次访问时读取主文件，主文件损坏则回退备份
    private async ValueTask EnsureLoadedUnsafeAsync(CancellationToken cancellationToken)
    {
        if (_loaded)
        {
            return;
        }

        var entries = await ReadWithFallbackAsync(cancellationToken).ConfigureAwait(false);
        _cache.Clear();
        foreach (var entry in entries)
        {
            _cache[entry.SlotId] = entry;
        }

        _loaded = true;
    }

    // 优先校验主文件，失败时尝试从上一代备份恢复
    private async ValueTask<List<AgingSlotCheckpoint>> ReadWithFallbackAsync(
        CancellationToken cancellationToken)
    {
        var primaryExists = File.Exists(_primaryPath);
        var backupExists = File.Exists(_backupPath);

        if (!primaryExists && !backupExists)
        {
            return [];
        }

        Exception? primaryError = null;
        if (primaryExists)
        {
            try
            {
                var bytes = await File.ReadAllBytesAsync(_primaryPath, cancellationToken).ConfigureAwait(false);
                return CheckpointBinaryCodec.Decode(bytes);
            }
            catch (InvalidDataException ex)
            {
                primaryError = ex;
            }
        }

        if (backupExists)
        {
            var backupBytes = await File.ReadAllBytesAsync(_backupPath, cancellationToken).ConfigureAwait(false);
            return CheckpointBinaryCodec.Decode(backupBytes);
        }

        throw primaryError!;
    }

    // 先物理刷盘临时文件再备份并原子覆盖主文件
    private async ValueTask PersistSnapshotUnsafeAsync(CancellationToken cancellationToken)
    {
        var encoded = CheckpointBinaryCodec.Encode(_cache.Values);

        await using (var tempStream = new FileStream(
                         _tempPath,
                         FileMode.Create,
                         FileAccess.Write,
                         FileShare.None,
                         bufferSize: 4096,
                         FileOptions.Asynchronous))
        {
            await tempStream.WriteAsync(encoded, cancellationToken).ConfigureAwait(false);
            tempStream.Flush(flushToDisk: true);
        }

        if (File.Exists(_primaryPath))
        {
            File.Copy(_primaryPath, _backupPath, overwrite: true);
        }

        File.Move(_tempPath, _primaryPath, overwrite: true);
    }

    // 校验存储实例尚未销毁
    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
}

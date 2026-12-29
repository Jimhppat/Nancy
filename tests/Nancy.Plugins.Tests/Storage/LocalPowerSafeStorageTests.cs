using System.Text.Json;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Domain.Aging;
using Nancy.Plugins.Storage;

namespace Nancy.Plugins.Tests.Storage;

// 本地掉电安全检查点双代备份与结果归档测试
public sealed class LocalPowerSafeStorageTests : IDisposable
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 29, 8, 0, 0, TimeSpan.Zero);
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        $"nancy-storage-test-{Guid.NewGuid():N}");

    // 清理测试创建的临时存储目录
    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    // 验证主文件损坏时自动校验回退至备份文件
    [Fact]
    public async Task CheckpointStore_WhenPrimaryCorrupted_ShouldRecoverFromBackup()
    {
        using (var store1 = new AtomicFileCheckpointStore(_tempDir))
        {
            AgingSlotCheckpoint[] gen1 =
            [
                new(0, "DUT-A", TimeSpan.FromHours(10), BaseTime, BaseTime.AddHours(10)),
                new(3, "DUT-B", TimeSpan.FromHours(12), BaseTime, BaseTime.AddHours(12))
            ];
            await store1.SaveCheckpointsAsync(gen1);

            // 第二次写入会将上一代完整快照轮转为备份
            AgingSlotCheckpoint[] gen2 =
            [
                new(0, "DUT-A", TimeSpan.FromHours(20), BaseTime, BaseTime.AddHours(20))
            ];
            await store1.SaveCheckpointsAsync(gen2);
        }

        // 模拟主文件在掉电瞬间发生尾部字节翻转损坏
        var primaryPath = Path.Combine(_tempDir, AtomicFileCheckpointStore.PrimaryFileName);
        var corrupted = await File.ReadAllBytesAsync(primaryPath);
        corrupted[^1] ^= 0xFF;
        await File.WriteAllBytesAsync(primaryPath, corrupted);

        using var recoveredStore = new AtomicFileCheckpointStore(_tempDir);
        var loaded = await recoveredStore.LoadCheckpointsAsync();

        Assert.Equal(2, loaded.Count);
        Assert.Equal(TimeSpan.FromHours(10), loaded[0].AccumulatedDuration);
        Assert.Equal(TimeSpan.FromHours(12), loaded[1].AccumulatedDuration);

        await recoveredStore.ClearCheckpointAsync(0);
        var afterClear = await recoveredStore.LoadCheckpointsAsync();
        Assert.Single(afterClear);
        Assert.Equal(3, afterClear[0].SlotId);
    }

    // 验证终态结果含非有限故障值时可安全追加JSON行
    [Fact]
    public async Task JsonLinesResultSink_ShouldAppendValidJsonRecordsIncludingSensorNaN()
    {
        using var sink = new JsonLinesResultSinkStore(_tempDir);

        var passResult = new AgingSessionResult(
            0,
            "DUT-PASS",
            AgingState.Passed,
            TimeSpan.FromHours(24),
            TimeSpan.FromHours(24),
            BaseTime,
            BaseTime.AddHours(24));

        var sensorFault = new AgingFailureInfo(
            "Temp",
            AgingFaultKind.SensorInvalidReading,
            double.NaN,
            TimeSpan.FromMinutes(30),
            TimeSpan.FromMinutes(30));

        var faultResult = new AgingSessionResult(
            1,
            "DUT-NAN",
            AgingState.DeviceFault,
            TimeSpan.FromMinutes(30),
            TimeSpan.FromHours(24),
            BaseTime,
            BaseTime.AddMinutes(30),
            sensorFault);

        await sink.RecordResultAsync(passResult);
        await sink.RecordResultAsync(faultResult);

        var lines = await File.ReadAllLinesAsync(sink.FilePath);
        Assert.Equal(2, lines.Length);

        using var doc1 = JsonDocument.Parse(lines[0]);
        Assert.Equal("Passed", doc1.RootElement.GetProperty("finalState").GetString());

        using var doc2 = JsonDocument.Parse(lines[1]);
        Assert.Equal("DeviceFault", doc2.RootElement.GetProperty("finalState").GetString());
        Assert.Equal(
            "SensorInvalidReading",
            doc2.RootElement.GetProperty("failure").GetProperty("faultKind").GetString());
    }
}

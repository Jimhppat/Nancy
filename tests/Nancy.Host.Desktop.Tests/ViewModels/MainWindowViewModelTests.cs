using Nancy.Core.Domain.Aging;
using Nancy.Host.Desktop.Mvvm;
using Nancy.Host.Desktop.Runtime;
using Nancy.Host.Desktop.ViewModels;

namespace Nancy.Host.Desktop.Tests.ViewModels;

// 主窗口视图模型闭环控制、故障与续跑测试
public sealed class MainWindowViewModelTests : IDisposable
{
    private readonly string _tempDir;

    // 为每项测试分配独立临时持久化目录
    public MainWindowViewModelTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "nancy-hmi-tests",
            Guid.NewGuid().ToString("N"));
    }

    // 清理测试生成的本地检查点与结果文件
    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class ImmediateUiDispatcher : IUiDispatcher
    {
        // 单元测试同步调度器始终视为具备主线程权限
        public bool CheckAccess() => true;

        // 在当前测试线程同步立即执行UI状态委托
        public ValueTask InvokeAsync(Action action)
        {
            action();
            return ValueTask.CompletedTask;
        }
    }

    // 验证上电、实时采样、粘连短路急停与解锁
    [Fact]
    public async Task StartScanFaultDrillAndUnlock_ShouldSyncMatrixChannelsAndEmergencyBreaker()
    {
        var options = new AgingCabinetHostOptions(
            storageDirectory: _tempDir,
            slotCapacity: 8,
            enableAutoBackgroundLoops: false);
        var runtime = new AgingCabinetRuntime(options);
        await using var vm = new MainWindowViewModel(runtime, new ImmediateUiDispatcher());

        await vm.InitializeAsync();
        Assert.Equal(8, vm.Slots.Count);

        vm.SelectSlot(2);
        Assert.True(vm.Slots[2].IsSelected);
        Assert.False(vm.Slots[0].IsSelected);

        vm.Inspector.InputProductId = "SN-HMI-003";
        vm.Inspector.InputDurationSeconds = 120;
        await vm.Inspector.StartSlotCommand.ExecuteAsync();

        await runtime.DaqScanner.ScanOnceAsync();
        vm.RefreshSnapshotOnce();

        Assert.Equal(1, vm.Summary.RunningCount);
        Assert.Equal(AgingState.Running, vm.Slots[2].State);
        Assert.Equal("SN-HMI-003", vm.Slots[2].ProductId);
        Assert.Contains("V", vm.Inspector.Channels[0].ValueText);
        Assert.Contains("A", vm.Inspector.Channels[1].ValueText);
        Assert.Contains("°C", vm.Inspector.Channels[2].ValueText);

        // 预埋粘连再注入硬短路，验证锁死与急停
        vm.Inspector.Drills.InjectContactorWeldCommand.Execute(null);
        vm.Inspector.Drills.InjectHardShortCircuitCommand.Execute(null);
        await Assert.ThrowsAsync<IOException>(
            () => runtime.DaqScanner.ScanOnceAsync().AsTask());

        vm.RefreshSnapshotOnce();
        Assert.True(vm.Slots[2].IsFaultLocked);
        Assert.Equal("硬件锁死", vm.Slots[2].StateLabel);
        Assert.True(vm.Summary.IsEmergencyTripped);
        Assert.Equal(1, vm.Summary.LockedCount);
        Assert.Equal(1, vm.Summary.FailedCount);
        Assert.Contains(vm.AlarmFeed.Entries, e => e.Level == "CRIT");

        // 人工复位总接触器并解除工位故障锁死
        vm.ResetEmergencyBreakerCommand.Execute(null);
        vm.Inspector.UnlockSlotCommand.Execute(null);

        Assert.False(vm.Summary.IsEmergencyTripped);
        Assert.False(vm.Slots[2].IsFaultLocked);
    }

    // 验证停机保存检查点且重启支持一键续跑
    [Fact]
    public async Task RebootCheckpointRecovery_ShouldDetectAndOneClickResumeInterruptedSlots()
    {
        var options = new AgingCabinetHostOptions(
            storageDirectory: _tempDir,
            slotCapacity: 4,
            defaultTargetDuration: TimeSpan.FromSeconds(120),
            enableAutoBackgroundLoops: false);

        await using (var vm1 = new MainWindowViewModel(
                         new AgingCabinetRuntime(options),
                         new ImmediateUiDispatcher()))
        {
            await vm1.InitializeAsync();
            vm1.SelectSlot(1);
            vm1.Inspector.InputProductId = "SN-RECOVER-02";
            await vm1.Inspector.StartSlotCommand.ExecuteAsync();
            await Task.Delay(40);
        }

        await using var vm2 = new MainWindowViewModel(
            new AgingCabinetRuntime(options),
            new ImmediateUiDispatcher());
        await vm2.InitializeAsync();

        Assert.Equal(1, vm2.Summary.PendingCheckpointCount);
        Assert.True(vm2.RecoverCheckpointsCommand.CanExecute(null));

        await vm2.RecoverCheckpointsCommand.ExecuteAsync();

        Assert.Equal(0, vm2.Summary.PendingCheckpointCount);
        Assert.Equal(1, vm2.Summary.RunningCount);
        Assert.Equal("SN-RECOVER-02", vm2.Slots[1].ProductId);
        Assert.Equal(AgingState.Running, vm2.Slots[1].State);
    }

    // 验证长周期运行下告警日志严格限制在200条以内
    [Fact]
    public void AlarmFeed_ShouldCapEntriesAtMaxCapacity()
    {
        using var feed = new AlarmFeedViewModel(new ImmediateUiDispatcher());

        for (var i = 0; i < AlarmFeedViewModel.MaxAlarmCapacity + 55; i++)
        {
            feed.AppendHmiLog("INFO", $"Log-{i}");
        }

        Assert.Equal(AlarmFeedViewModel.MaxAlarmCapacity, feed.Entries.Count);
        Assert.Equal("Log-254", feed.Entries[0].Message);
    }
}

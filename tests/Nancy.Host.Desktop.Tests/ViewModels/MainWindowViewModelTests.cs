using Nancy.Core.Domain.Aging;
using Nancy.Core.Hardware;
using Nancy.Host.Desktop.Mvvm;
using Nancy.Host.Desktop.Runtime;
using Nancy.Host.Desktop.ViewModels;
using Nancy.Plugins.Simulation;

namespace Nancy.Host.Desktop.Tests.ViewModels;

// 主窗口视图模型闭环控制、动态画像与续跑测试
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

    // 验证多板卡管道采样、粘连急停与解锁
    [Fact]
    public async Task StartPipelineFaultDrillAndUnlock_ShouldSyncMatrixChannelsAndEmergencyBreaker()
    {
        var options = new AgingCabinetHostOptions(
            storageDirectory: _tempDir,
            slotCapacity: 12,
            enableAutoBackgroundLoops: false);
        var runtime = new AgingCabinetRuntime(options);
        await using var vm = new MainWindowViewModel(runtime, new ImmediateUiDispatcher());

        await vm.InitializeAsync();
        Assert.Equal(12, vm.Slots.Count);
        Assert.Equal(3, vm.InstalledModuleCount);
        Assert.True(vm.Inspector.Drills.IsAvailable);

        vm.SelectSlot(9);
        vm.Inspector.InputProductId = "SN-ZONE2-010";
        vm.Inspector.InputDurationSeconds = 120;
        await vm.Inspector.StartSlotCommand.ExecuteAsync();

        await runtime.StepPipelineOnceAsync();
        vm.RefreshSnapshotOnce();

        Assert.Equal(1, vm.Summary.RunningCount);
        Assert.Equal(AgingState.Running, vm.Slots[9].State);
        Assert.Contains("V", vm.Inspector.Channels[0].ValueText);
        Assert.Contains("A", vm.Inspector.Channels[1].ValueText);
        Assert.Contains("°C", vm.Inspector.Channels[2].ValueText);

        vm.Inspector.Drills.InjectContactorWeldCommand.Execute(null);
        vm.Inspector.Drills.InjectHardShortCircuitCommand.Execute(null);
        await Assert.ThrowsAsync<IOException>(
            () => runtime.StepPipelineOnceAsync().AsTask());

        vm.RefreshSnapshotOnce();
        Assert.True(vm.Slots[9].IsFaultLocked);
        Assert.True(vm.Summary.IsEmergencyTripped);
        Assert.Equal(1, vm.Summary.LockedCount);
        Assert.Contains(vm.AlarmFeed.Entries, e => e.Level == "CRIT");

        vm.ResetEmergencyBreakerCommand.Execute(null);
        vm.Inspector.UnlockSlotCommand.Execute(null);

        Assert.False(vm.Summary.IsEmergencyTripped);
        Assert.False(vm.Slots[9].IsFaultLocked);
    }

    // 验证换为4通道光模块项目画像时界面零改适配
    [Fact]
    public async Task CustomFourChannelProjectProfile_ShouldDynamicallyAdaptChannelsAndHideSimDrills()
    {
        var board = new SimulatedIoBoard("optic.board", inputChannelCount: 4, outputChannelCount: 2);
        board.ConfigureInput(0, nominalRaw: 3310.0);
        board.ConfigureInput(1, nominalRaw: 425.0);
        board.ConfigureInput(2, nominalRaw: 4120.0);
        board.ConfigureInput(3, nominalRaw: 512.0);

        SimulatedIoBoard[] boards = [board];
        var topo = new SimulatedBoardTopology(
            slotCapacity: 2,
            boards,
            emergencyBreakerAddress: new SimulatedChannelAddress(0, 1),
            powerBindings: [new SimulatedPowerBinding(0, new SimulatedChannelAddress(0, 0))],
            inputBindings:
            [
                new SimulatedInputBinding(new SimulatedChannelAddress(0, 0), new LogicalChannelTarget(0, 0), 0.001),
                new SimulatedInputBinding(new SimulatedChannelAddress(0, 1), new LogicalChannelTarget(0, 1), 0.1),
                new SimulatedInputBinding(new SimulatedChannelAddress(0, 2), new LogicalChannelTarget(0, 2), 0.01, -40.0),
                new SimulatedInputBinding(new SimulatedChannelAddress(0, 3), new LogicalChannelTarget(0, 3), 0.1)
            ]);

        var customProfile = new AgingProjectProfile(
            projectName: "800G 光模块老化产线",
            slotCapacity: 2,
            testItems:
            [
                new TestItemRule("Vcc", 3.1, 3.5, TimeSpan.FromSeconds(1)),
                new TestItemRule("LaserBias", 10.0, 80.0, TimeSpan.FromSeconds(1)),
                new TestItemRule("TxPower", -5.0, 3.0, TimeSpan.FromSeconds(1)),
                new TestItemRule("CaseTemp", 10.0, 75.0, TimeSpan.FromSeconds(1))
            ],
            itemUnits: new Dictionary<string, string>
            {
                ["Vcc"] = "V",
                ["LaserBias"] = "mA",
                ["TxPower"] = "dBm",
                ["CaseTemp"] = "°C"
            },
            powerProviderPluginIds: ["optic.pwr"],
            hardwarePluginBuilder: (poll, clock) =>
            [
                () => new SimulatedPowerPlugin(boards, topo, "optic.pwr"),
                () => new SimulatedAcquisitionPlugin(
                    new SimulatedAcquisitionPipeline(boards, topo, poll, clock),
                    "optic.daq")
            ],
            faultDrillController: null);

        var options = new AgingCabinetHostOptions(
            storageDirectory: _tempDir,
            projectProfile: customProfile,
            enableAutoBackgroundLoops: false);
        var runtime = new AgingCabinetRuntime(options);
        await using var vm = new MainWindowViewModel(runtime, new ImmediateUiDispatcher());

        await vm.InitializeAsync();
        Assert.Equal("800G 光模块老化产线", vm.ProjectTitle);
        Assert.False(vm.Inspector.Drills.IsAvailable);
        Assert.Equal(4, vm.Inspector.Channels.Count);

        await vm.Inspector.StartSlotCommand.ExecuteAsync();
        await runtime.StepPipelineOnceAsync();
        vm.RefreshSnapshotOnce();

        Assert.Equal("3.31 V", vm.Inspector.Channels[0].ValueText);
        Assert.Equal("42.50 mA", vm.Inspector.Channels[1].ValueText);
        Assert.Equal("1.20 dBm", vm.Inspector.Channels[2].ValueText);
        Assert.Equal("51.20 °C", vm.Inspector.Channels[3].ValueText);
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
        await vm2.RecoverCheckpointsCommand.ExecuteAsync();

        Assert.Equal(0, vm2.Summary.PendingCheckpointCount);
        Assert.Equal(1, vm2.Summary.RunningCount);
        Assert.Equal("SN-RECOVER-02", vm2.Slots[1].ProductId);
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

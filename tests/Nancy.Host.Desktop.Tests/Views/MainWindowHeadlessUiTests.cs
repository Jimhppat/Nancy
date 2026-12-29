using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nancy.Host.Desktop.Mvvm;
using Nancy.Host.Desktop.Runtime;
using Nancy.Host.Desktop.ViewModels;
using Nancy.Host.Desktop.Views;

namespace Nancy.Host.Desktop.Tests.Views;

// 基于Avalonia无头渲染平台的主窗口编译绑定验证测试
public sealed class MainWindowHeadlessUiTests : IDisposable
{
    private readonly string _tempDir;

    // 准备无头界面集成测试的临时存储路径
    public MainWindowHeadlessUiTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "nancy-headless-ui-tests",
            Guid.NewGuid().ToString("N"));
    }

    // 删除无头界面测试产生的本地存储目录
    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    // 验证主窗口与子视图挂载并响应批量启停控制
    [AvaloniaFact]
    public async Task MainWindow_ShouldRenderCompiledViewsAndBatchStartStopSlots()
    {
        var options = new AgingCabinetHostOptions(
            storageDirectory: _tempDir,
            slotCapacity: 8,
            enableAutoBackgroundLoops: false);
        var runtime = new AgingCabinetRuntime(options);
        await using var vm = new MainWindowViewModel(runtime, AvaloniaUiDispatcher.Instance);

        var window = new MainWindow
        {
            DataContext = vm
        };

        window.Show();
        await vm.InitializeAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(window.FindDescendantOfType<SlotMatrixView>());
        Assert.NotNull(window.FindDescendantOfType<SlotInspectorView>());
        Assert.NotNull(window.FindDescendantOfType<AlarmFeedView>());

        await vm.StartAllIdleCommand.ExecuteAsync();
        await runtime.DaqScanner.ScanOnceAsync();
        vm.RefreshSnapshotOnce();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(8, vm.Summary.RunningCount);

        await vm.StopAllRunningCommand.ExecuteAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, vm.Summary.RunningCount);
        window.Close();
    }
}

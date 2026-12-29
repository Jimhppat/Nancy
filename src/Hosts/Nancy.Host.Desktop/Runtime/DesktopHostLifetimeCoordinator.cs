using Avalonia.Controls.ApplicationLifetimes;
using Nancy.Host.Desktop.Mvvm;
using Nancy.Host.Desktop.ViewModels;
using Nancy.Host.Desktop.Views;

namespace Nancy.Host.Desktop.Runtime;

// 桌面宿主窗口启动与异步停机协调器
public static class DesktopHostLifetimeCoordinator
{
    // 装配主窗口上下文并挂接退出异步清理
    public static void Attach(
        IClassicDesktopStyleApplicationLifetime desktop,
        AgingCabinetHostOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(desktop);

        var runtime = new AgingCabinetRuntime(options);
        var viewModel = new MainWindowViewModel(runtime, AvaloniaUiDispatcher.Instance);
        var window = new MainWindow
        {
            DataContext = viewModel
        };

        var shutdownStarted = 0;
        window.Opened += async (_, _) =>
        {
            try
            {
                await viewModel.InitializeAsync();
            }
            catch (Exception ex)
            {
                viewModel.AlarmFeed.AppendHmiLog("CRIT", $"微内核启动失败: {ex.Message}");
            }
        };

        window.Closing += async (_, e) =>
        {
            if (Interlocked.Exchange(ref shutdownStarted, 1) != 0)
            {
                return;
            }

            e.Cancel = true;
            try
            {
                await viewModel.DisposeAsync();
            }
            finally
            {
                window.Close();
            }
        };

        desktop.MainWindow = window;
    }
}

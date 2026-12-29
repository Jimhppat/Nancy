using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Nancy.Host.Desktop.Runtime;

namespace Nancy.Host.Desktop;

// Avalonia应用程序入口壳，零业务逻辑
public partial class App : Application
{
    // 加载应用程序级AXAML样式资源
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    // 桌面就绪时委托宿主协调器挂载主窗口
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            DesktopHostLifetimeCoordinator.Attach(desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }
}

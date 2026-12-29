using Avalonia;

namespace Nancy.Host.Desktop;

// 桌面宿主进程主入口
internal static class Program
{
    // 启动经典桌面窗口生命周期
    [STAThread]
    public static void Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    // 构建跨平台Avalonia应用启动配置器
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}

using Avalonia;
using Avalonia.Headless;
using Nancy.Host.Desktop;
using Nancy.Host.Desktop.Tests;

[assembly: AvaloniaTestApplication(typeof(HeadlessTestAppBuilder))]

namespace Nancy.Host.Desktop.Tests;

// 配置无头测试平台的Avalonia应用构建入口
public sealed class HeadlessTestAppBuilder
{
    // 构建启用Headless平台的测试应用程序
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

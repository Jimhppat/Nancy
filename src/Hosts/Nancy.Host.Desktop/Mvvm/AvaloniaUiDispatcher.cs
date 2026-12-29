using Avalonia.Threading;

namespace Nancy.Host.Desktop.Mvvm;

// 基于Avalonia主线程调度器的默认实现
public sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public static AvaloniaUiDispatcher Instance { get; } = new();

    // 检查当前线程是否具备直接访问界面权限
    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

    // 通过Dispatcher.UIThread执行跨线程更新
    public async ValueTask InvokeAsync(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(action);
    }
}

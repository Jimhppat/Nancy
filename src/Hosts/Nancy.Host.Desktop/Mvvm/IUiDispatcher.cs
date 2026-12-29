namespace Nancy.Host.Desktop.Mvvm;

// 跨线程切换至界面主线程的调度抽象
public interface IUiDispatcher
{
    // 判断当前调用线程是否为界面主线程
    bool CheckAccess();

    // 将界面状态更新动作调度至主线程执行
    ValueTask InvokeAsync(Action action);
}

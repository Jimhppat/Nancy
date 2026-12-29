using System.Windows.Input;

namespace Nancy.Host.Desktop.Mvvm;

// 防重入且传播取消令牌的异步界面命令
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<CancellationToken, Task> _execute;
    private readonly Func<bool>? _canExecute;
    private readonly Action<Exception> _onError;
    private readonly Func<CancellationToken>? _tokenProvider;
    private int _isExecuting;

    // 绑定异步操作、可执行条件与异常回调
    public AsyncRelayCommand(
        Func<CancellationToken, Task> execute,
        Action<Exception> onError,
        Func<bool>? canExecute = null,
        Func<CancellationToken>? tokenProvider = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        ArgumentNullException.ThrowIfNull(onError);

        _execute = execute;
        _onError = onError;
        _canExecute = canExecute;
        _tokenProvider = tokenProvider;
    }

    public event EventHandler? CanExecuteChanged;

    public bool IsExecuting => Volatile.Read(ref _isExecuting) != 0;

    // 命令空闲且满足业务条件时允许执行
    public bool CanExecute(object? parameter) =>
        !IsExecuting && (_canExecute?.Invoke() ?? true);

    // 触发异步执行并通过回调显式上报异常
    public async void Execute(object? parameter)
    {
        var token = _tokenProvider?.Invoke() ?? CancellationToken.None;
        try
        {
            await ExecuteAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // 宿主停机取消时安全结束异步命令
        }
        catch (Exception ex)
        {
            _onError(ex);
        }
    }

    // 异步执行核心任务并在收尾时解除重入锁
    public async Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        if (! (_canExecute?.Invoke() ?? true))
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _isExecuting, 1, 0) != 0)
        {
            return;
        }

        NotifyCanExecuteChanged();
        try
        {
            await _execute(cancellationToken);
        }
        finally
        {
            Volatile.Write(ref _isExecuting, 0);
            NotifyCanExecuteChanged();
        }
    }

    // 通知界面刷新命令可用状态
    public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

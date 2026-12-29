using System.Windows.Input;

namespace Nancy.Host.Desktop.Mvvm;

// 支持可执行状态刷新的轻量同步命令
public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    // 绑定执行委托与可选的可执行判定委托
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    // 判断当前状态下命令是否允许执行
    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

    // 执行绑定的同步界面动作逻辑
    public void Execute(object? parameter)
    {
        if (!CanExecute(parameter))
        {
            return;
        }

        _execute();
    }

    // 通知界面重新评估命令可执行状态
    public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

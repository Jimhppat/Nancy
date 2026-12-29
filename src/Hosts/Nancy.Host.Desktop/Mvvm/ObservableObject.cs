using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Nancy.Host.Desktop.Mvvm;

// 提供属性变更通知的轻量视图模型基类
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    // 比较并更新字段值，仅在变化时触发通知
    protected bool SetProperty<T>(
        ref T field,
        T value,
        [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    // 触发指定属性名称的变更通知事件
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

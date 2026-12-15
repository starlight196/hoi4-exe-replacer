using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Hoi4ExeReplacer.Infrastructure;

/// <summary>
/// 轻量级 INotifyPropertyChanged 基类。
/// </summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    /// <summary>
    /// 通知所有属性已变化（属性名传空字符串时 WPF 会刷新全部绑定）。
    /// </summary>
    protected void RaiseAllPropertiesChanged()
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

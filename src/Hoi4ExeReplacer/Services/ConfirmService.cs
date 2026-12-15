using System.Windows;
using Hoi4ExeReplacer.Views;

namespace Hoi4ExeReplacer.Services;

/// <summary>
/// 确认弹窗的请求参数。
/// </summary>
public sealed record ConfirmRequest(
    string Title,
    string Message,
    string ConfirmText,
    string CancelText = "取消");

/// <summary>
/// 确认弹窗服务抽象。
/// </summary>
public interface IConfirmService
{
    bool Confirm(ConfirmRequest request);
}

/// <summary>
/// 显示应用内确认弹窗（跟随当前主题）。
/// </summary>
public sealed class ConfirmService : IConfirmService
{
    public bool Confirm(ConfirmRequest request)
    {
        var dialog = new ConfirmDialog(request);
        Window? owner = Application.Current?.MainWindow;
        if (owner is not null && owner.IsLoaded)
        {
            dialog.Owner = owner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        return dialog.ShowDialog() == true;
    }
}

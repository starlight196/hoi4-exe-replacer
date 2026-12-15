using System.Windows;
using System.Windows.Input;
using Hoi4ExeReplacer.Services;

namespace Hoi4ExeReplacer.Views;

/// <summary>
/// 应用内确认弹窗（跟随当前浅色 / 深色主题）。
/// </summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog(ConfirmRequest request)
    {
        InitializeComponent();
        TitleText.Text = request.Title;
        MessageText.Text = request.Message;
        ConfirmButton.Content = request.ConfirmText;
        CancelButton.Content = request.CancelText;

        Loaded += (_, _) => ConfirmButton.Focus();
    }

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            e.Handled = true;
        }
    }
}

using System.Windows;
using System.Windows.Threading;
using Hoi4ExeReplacer.Core;
using Hoi4ExeReplacer.Services;
using Hoi4ExeReplacer.ViewModels;

namespace Hoi4ExeReplacer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        // ============================================================
        // 替换源接入点
        // 接入具体替换源时，实现 IReplacementSource 并在此赋值，例如：
        //     ReplacementSourceProvider.Current = new MyReplacementSource();
        // 未接入时保持默认的占位实现，界面可以正常检测游戏目录，
        // 但「开始替换」按钮会保持禁用状态。
        // ============================================================
        IReplacementSource replacementSource = ReplacementSourceProvider.Current;

        var viewModel = new MainViewModel(
            replacementSource,
            new SettingsStore(),
            new FolderPicker(),
            new ConfirmService());

        var window = new MainWindow { DataContext = viewModel };
        MainWindow = window;
        window.Show();

        _ = viewModel.InitializeAsync();
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            $"程序遇到未处理的错误：\n{e.Exception.Message}",
            "HOI4 Exe Replacer",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}

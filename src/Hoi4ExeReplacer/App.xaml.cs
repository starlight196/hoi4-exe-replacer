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

        var settings = new SettingsStore();
        ThemeManager.Apply(settings.LoadTheme());

        // ============================================================
        // 替换源接入点
        // 替换文件来源：GitHub 仓库 starlight196/HOI4 的最新 Release。
        // 如需更换来源，实现 IReplacementSource 并在此赋值即可。
        // ============================================================
        IReplacementSource replacementSource = new GitHubReleaseReplacementSource();
        ReplacementSourceProvider.Current = replacementSource;

        var viewModel = new MainViewModel(
            replacementSource,
            settings,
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

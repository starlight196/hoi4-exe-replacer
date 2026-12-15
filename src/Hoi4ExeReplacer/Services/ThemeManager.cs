using System.Windows;

namespace Hoi4ExeReplacer.Services;

/// <summary>
/// 应用外观主题。
/// </summary>
public enum AppTheme
{
    Light,
    Dark,
}

/// <summary>
/// 运行时主题切换：替换应用资源中的主题色板字典（Themes/Light.xaml 或 Themes/Dark.xaml），
/// 界面中所有通过 DynamicResource 引用的画刷会自动刷新。
/// </summary>
public static class ThemeManager
{
    public static AppTheme CurrentTheme { get; private set; } = AppTheme.Light;

    /// <summary>主题变化后触发。</summary>
    public static event EventHandler? ThemeChanged;

    public static void Apply(AppTheme theme)
    {
        CurrentTheme = theme;

        Application? app = Application.Current;
        if (app is null)
        {
            return;
        }

        ResourceDictionary resources = app.Resources;
        int insertIndex = 0;
        for (int i = resources.MergedDictionaries.Count - 1; i >= 0; i--)
        {
            ResourceDictionary dictionary = resources.MergedDictionaries[i];
            if (IsThemeDictionary(dictionary))
            {
                insertIndex = i;
                resources.MergedDictionaries.RemoveAt(i);
            }
        }

        resources.MergedDictionaries.Insert(
            Math.Min(insertIndex, resources.MergedDictionaries.Count),
            new ResourceDictionary { Source = ThemeSource(theme) });

        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    private static bool IsThemeDictionary(ResourceDictionary dictionary)
    {
        string source = dictionary.Source?.OriginalString ?? string.Empty;
        return source.EndsWith("Light.xaml", StringComparison.OrdinalIgnoreCase)
            || source.EndsWith("Dark.xaml", StringComparison.OrdinalIgnoreCase);
    }

    private static Uri ThemeSource(AppTheme theme) =>
        new($"Themes/{(theme == AppTheme.Dark ? "Dark" : "Light")}.xaml", UriKind.Relative);
}

using System.IO;
using System.Text.Json;

namespace Hoi4ExeReplacer.Services;

/// <summary>
/// 简单的 JSON 设置存储，记录上次使用的游戏目录与主题偏好。
/// 默认保存在 %AppData%\Hoi4ExeReplacer\settings.json，
/// 可通过环境变量 HOI4REPLACER_DATA_DIR 重定向（便携使用或测试）。
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _settingsPath;

    public SettingsStore(string? dataDirectory = null)
    {
        string? overrideDirectory = Environment.GetEnvironmentVariable("HOI4REPLACER_DATA_DIR");
        string directory = dataDirectory
            ?? (!string.IsNullOrWhiteSpace(overrideDirectory)
                ? overrideDirectory
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Hoi4ExeReplacer"));
        _settingsPath = Path.Combine(directory, "settings.json");
    }

    public string SettingsPath => _settingsPath;

    public string? LoadLastGameDirectory() => Read().LastGameDirectory;

    public void SaveLastGameDirectory(string? gameDirectory)
    {
        AppSettings settings = Read();
        settings.LastGameDirectory = gameDirectory;
        Write(settings);
    }

    public AppTheme LoadTheme()
    {
        string? theme = Read().Theme;
        return string.Equals(theme, nameof(AppTheme.Dark), StringComparison.OrdinalIgnoreCase)
            ? AppTheme.Dark
            : AppTheme.Light;
    }

    public void SaveTheme(AppTheme theme)
    {
        AppSettings settings = Read();
        settings.Theme = theme.ToString();
        Write(settings);
    }

    private AppSettings Read()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                return new AppSettings();
            }

            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsPath), JsonOptions) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    private void Write(AppSettings settings)
    {
        try
        {
            string? directory = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 设置保存失败不影响主流程
        }
    }

    private sealed class AppSettings
    {
        public string? LastGameDirectory { get; set; }
        public string? Theme { get; set; }
    }
}

using System.IO;
using System.Text.Json;

namespace Hoi4ExeReplacer.Services;

/// <summary>
/// 简单的 JSON 设置存储，记录上次使用的游戏目录。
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

    public string? LoadLastGameDirectory()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                return null;
            }

            AppSettings? settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsPath), JsonOptions);
            return settings?.LastGameDirectory;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void SaveLastGameDirectory(string? gameDirectory)
    {
        try
        {
            string? directory = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var settings = new AppSettings { LastGameDirectory = gameDirectory };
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
    }
}

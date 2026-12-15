namespace Hoi4ExeReplacer.Services;

public enum LogLevel
{
    Info,
    Success,
    Warn,
    Error,
}

/// <summary>
/// 一条界面日志。
/// </summary>
public sealed record LogEntry(DateTime Time, LogLevel Level, string Message)
{
    public string TimeText => Time.ToString("HH:mm:ss");
}

namespace Hoi4ExeReplacer.Core;

/// <summary>
/// 与《Hearts of Iron IV》安装目录相关的固定名称与常量。
/// </summary>
public static class GameConstants
{
    /// <summary>游戏主程序文件名。</summary>
    public const string ExeName = "hoi4.exe";

    /// <summary>游戏进程名（不含扩展名），用于判断游戏是否正在运行。</summary>
    public const string ProcessName = "hoi4";

    /// <summary>原始文件的备份文件名，存放在游戏目录中。</summary>
    public const string BackupFileName = "hoi4.exe.bak";

    /// <summary>Steam 中的游戏目录名。</summary>
    public const string GameFolderName = "Hearts of Iron IV";

    /// <summary>《Hearts of Iron IV》的 Steam App ID。</summary>
    public const string SteamAppId = "394360";
}

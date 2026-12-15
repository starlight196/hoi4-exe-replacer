namespace Hoi4ExeReplacer.Core;

/// <summary>
/// hoi4.exe 当前的替换状态。
/// </summary>
public enum GameState
{
    /// <summary>目录中不存在 hoi4.exe。</summary>
    Missing,

    /// <summary>未检测到替换记录（没有备份，或当前文件与备份完全一致）。</summary>
    Original,

    /// <summary>当前 hoi4.exe 与原始备份不一致，处于已替换状态，可还原。</summary>
    Replaced,
}

/// <summary>
/// 对游戏目录的一次只读检测快照。
/// </summary>
public sealed record GameSnapshot
{
    public required string GameDirectory { get; init; }
    public required string ExePath { get; init; }
    public required bool ExeExists { get; init; }
    public long ExeSize { get; init; }
    public DateTime? ExeLastWriteTime { get; init; }
    public string? ExeVersion { get; init; }
    public string? ExeSha256 { get; init; }

    public required bool BackupExists { get; init; }
    public long BackupSize { get; init; }
    public DateTime? BackupLastWriteTime { get; init; }
    public string? BackupSha256 { get; init; }

    public required GameState State { get; init; }
    public required bool IsGameRunning { get; init; }

    public bool CanRestore => BackupExists && !IsGameRunning;
}

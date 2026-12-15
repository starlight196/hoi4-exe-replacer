using System.IO;

namespace Hoi4ExeReplacer.Core;

/// <summary>
/// 描述一个已定位的《Hearts of Iron IV》游戏目录。
/// </summary>
public sealed record GameInstallation
{
    public GameInstallation(string gameDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDirectory);
        GameDirectory = PathUtil.NormalizeDirectory(gameDirectory);
    }

    /// <summary>游戏根目录（绝对路径，不带末尾分隔符）。</summary>
    public string GameDirectory { get; }

    /// <summary>hoi4.exe 的完整路径。</summary>
    public string ExePath => Path.Combine(GameDirectory, GameConstants.ExeName);

    /// <summary>原始 hoi4.exe 备份的完整路径。</summary>
    public string BackupPath => Path.Combine(GameDirectory, GameConstants.BackupFileName);

    public bool HasExe => File.Exists(ExePath);

    public bool HasBackup => File.Exists(BackupPath);
}

using System.Diagnostics;
using System.IO;

namespace Hoi4ExeReplacer.Core;

/// <summary>
/// 对游戏目录做只读检测，生成 <see cref="GameSnapshot"/>。
/// </summary>
public sealed class GameInspector
{
    /// <summary>
    /// 检测游戏目录并返回快照（包含文件大小、版本、SHA-256、备份状态与运行状态）。
    /// </summary>
    public async Task<GameSnapshot> InspectAsync(string gameDirectory, CancellationToken cancellationToken = default)
    {
        var installation = new GameInstallation(gameDirectory);

        bool exeExists = File.Exists(installation.ExePath);
        long exeSize = 0;
        DateTime? exeTime = null;
        string? exeVersion = null;
        string? exeHash = null;
        if (exeExists)
        {
            var exeInfo = new FileInfo(installation.ExePath);
            exeSize = exeInfo.Length;
            exeTime = exeInfo.LastWriteTime;
            exeVersion = TryReadVersion(installation.ExePath);
            exeHash = await HashUtil.ComputeFileSha256Async(installation.ExePath, cancellationToken).ConfigureAwait(false);
        }

        bool backupExists = File.Exists(installation.BackupPath);
        long backupSize = 0;
        DateTime? backupTime = null;
        string? backupHash = null;
        if (backupExists)
        {
            var backupInfo = new FileInfo(installation.BackupPath);
            backupSize = backupInfo.Length;
            backupTime = backupInfo.LastWriteTime;
            backupHash = await HashUtil.ComputeFileSha256Async(installation.BackupPath, cancellationToken).ConfigureAwait(false);
        }

        GameState state;
        if (!exeExists)
        {
            state = GameState.Missing;
        }
        else if (backupExists && !string.Equals(exeHash, backupHash, StringComparison.OrdinalIgnoreCase))
        {
            state = GameState.Replaced;
        }
        else
        {
            state = GameState.Original;
        }

        return new GameSnapshot
        {
            GameDirectory = installation.GameDirectory,
            ExePath = installation.ExePath,
            ExeExists = exeExists,
            ExeSize = exeSize,
            ExeLastWriteTime = exeTime,
            ExeVersion = exeVersion,
            ExeSha256 = exeHash,
            BackupExists = backupExists,
            BackupSize = backupSize,
            BackupLastWriteTime = backupTime,
            BackupSha256 = backupHash,
            State = state,
            IsGameRunning = IsGameRunning(),
        };
    }

    /// <summary>
    /// 判断 hoi4.exe 是否正在运行。
    /// </summary>
    public static bool IsGameRunning()
    {
        try
        {
            Process[] processes = Process.GetProcessesByName(GameConstants.ProcessName);
            if (processes.Length == 0)
            {
                return false;
            }

            foreach (Process process in processes)
            {
                process.Dispose();
            }

            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    private static string? TryReadVersion(string path)
    {
        try
        {
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
            string? version = !string.IsNullOrWhiteSpace(info.FileVersion)
                ? info.FileVersion
                : info.ProductVersion;
            if (string.IsNullOrWhiteSpace(version))
            {
                return null;
            }

            version = version.Trim();
            return version.Length > 48 ? version[..48] + "…" : version;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}

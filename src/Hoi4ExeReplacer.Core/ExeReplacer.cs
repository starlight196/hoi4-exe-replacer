using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace Hoi4ExeReplacer.Core;

/// <summary>
/// 替换/还原过程中可能出现的错误类型。
/// </summary>
public enum ReplacerErrorCode
{
    /// <summary>游戏目录中不存在 hoi4.exe。</summary>
    GameNotFound,

    /// <summary>游戏正在运行。</summary>
    GameRunning,

    /// <summary>没有访问/写入权限。</summary>
    AccessDenied,

    /// <summary>文件被其他程序占用。</summary>
    FileInUse,

    /// <summary>找不到原始备份，无法还原。</summary>
    BackupMissing,

    /// <summary>无法从替换源获取替换文件。</summary>
    SourceUnavailable,

    /// <summary>替换文件或替换结果校验失败。</summary>
    HashMismatch,

    /// <summary>其他读写错误。</summary>
    IoFailure,
}

/// <summary>
/// 带有面向用户的错误信息的替换异常。
/// </summary>
public sealed class ReplacerException : Exception
{
    public ReplacerException(ReplacerErrorCode code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
    }

    public ReplacerErrorCode Code { get; }
}

/// <summary>
/// 替换/还原的执行阶段。
/// </summary>
public enum ReplaceStage
{
    Preparing,
    ReadingSource,
    BackingUp,
    Writing,
    Verifying,
    Completed,
}

/// <summary>
/// 替换/还原进度报告。
/// </summary>
public sealed record ReplaceProgress(ReplaceStage Stage, string Message, double Percent);

/// <summary>
/// 替换成功后的结果。
/// </summary>
public sealed record ReplaceResult(
    string ExePath,
    string BackupPath,
    string Sha256,
    long Size,
    bool BackupCreated,
    TimeSpan Elapsed);

/// <summary>
/// 还原成功后的结果。
/// </summary>
public sealed record RestoreResult(
    string ExePath,
    string Sha256,
    long Size,
    bool BackupRemoved,
    TimeSpan Elapsed);

/// <summary>
/// hoi4.exe 替换引擎：负责备份原文件、写入替换文件、校验结果以及还原原始文件。
/// 所有写入均通过同目录临时文件 + 原子重命名完成，尽量避免出现半写入的 hoi4.exe。
/// </summary>
public sealed class ExeReplacer
{
    private const int BufferSize = 81920;

    /// <summary>
    /// 用替换包覆盖游戏目录中的 hoi4.exe。
    /// 首次替换前会把原始文件备份为 hoi4.exe.bak；已有备份时不会覆盖，始终保留最初的原始版本。
    /// </summary>
    public async Task<ReplaceResult> ReplaceAsync(
        string gameDirectory,
        ReplacementPackage package,
        IProgress<ReplaceProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        var stopwatch = Stopwatch.StartNew();
        var installation = new GameInstallation(gameDirectory);

        Report(progress, ReplaceStage.Preparing, "正在检查游戏目录与文件状态…", 4);
        if (!File.Exists(installation.ExePath))
        {
            throw new ReplacerException(
                ReplacerErrorCode.GameNotFound,
                $"游戏目录中未找到 {GameConstants.ExeName}：{installation.GameDirectory}");
        }

        EnsureGameNotRunning();
        cancellationToken.ThrowIfCancellationRequested();

        // 1. 先打开替换源。若替换源不可用，此时尚未对游戏目录做任何改动。
        Report(progress, ReplaceStage.ReadingSource, "正在获取替换文件…", 10);
        Stream sourceStream;
        try
        {
            sourceStream = await package.OpenReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ReplacerException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ReplacerException(ReplacerErrorCode.SourceUnavailable, $"无法从替换源获取替换文件：{ex.Message}", ex);
        }

        await using (sourceStream)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 2. 备份原始 hoi4.exe（仅当备份不存在时创建）
            bool backupCreated = false;
            if (!File.Exists(installation.BackupPath))
            {
                Report(progress, ReplaceStage.BackingUp, "正在备份原始 hoi4.exe…", 18);
                try
                {
                    File.Copy(installation.ExePath, installation.BackupPath, overwrite: false);
                    backupCreated = true;
                }
                catch (IOException) when (File.Exists(installation.BackupPath))
                {
                    // 并发情况下备份已被创建，直接沿用
                }
                catch (Exception ex)
                {
                    TryDeleteFile(installation.BackupPath);
                    throw MapIoException(ex, "备份原始文件");
                }
            }

            Report(
                progress,
                ReplaceStage.BackingUp,
                backupCreated ? "已备份原始 hoi4.exe 为 hoi4.exe.bak" : "已存在原始备份，跳过备份",
                24);

            // 3. 写入同目录临时文件，同时计算 SHA-256
            Report(progress, ReplaceStage.Writing, "正在写入替换文件…", 30);
            string tempPath = CreateTempPath(installation);
            string writtenHash;
            long writtenSize;
            try
            {
                (writtenHash, writtenSize) = await WriteStreamWithHashAsync(
                    sourceStream,
                    tempPath,
                    package.Size,
                    progress,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryDeleteFile(tempPath);
                throw;
            }
            catch (ReplacerException)
            {
                TryDeleteFile(tempPath);
                throw;
            }
            catch (Exception ex)
            {
                TryDeleteFile(tempPath);
                throw MapIoException(ex, "写入替换文件");
            }

            if (!string.IsNullOrWhiteSpace(package.Sha256)
                && !string.Equals(writtenHash, package.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(tempPath);
                throw new ReplacerException(
                    ReplacerErrorCode.HashMismatch,
                    $"替换文件校验失败：期望 SHA-256 为 {ShortHash(package.Sha256)}，实际为 {ShortHash(writtenHash)}。游戏文件未被修改。");
            }

            if (package.Size > 0 && writtenSize != package.Size)
            {
                TryDeleteFile(tempPath);
                throw new ReplacerException(
                    ReplacerErrorCode.HashMismatch,
                    $"替换文件大小不一致：期望 {package.Size} 字节，实际 {writtenSize} 字节。游戏文件未被修改。");
            }

            // 4. 用临时文件覆盖 hoi4.exe
            Report(progress, ReplaceStage.Writing, "正在替换 hoi4.exe…", 86);
            EnsureGameNotRunning();
            try
            {
                File.Move(tempPath, installation.ExePath, overwrite: true);
            }
            catch (Exception ex)
            {
                TryDeleteFile(tempPath);
                throw MapIoException(ex, "替换 hoi4.exe");
            }

            // 5. 校验最终写入的文件
            Report(progress, ReplaceStage.Verifying, "正在校验替换结果…", 92);
            string finalHash;
            try
            {
                finalHash = await HashUtil.ComputeFileSha256Async(installation.ExePath, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw MapIoException(ex, "校验替换结果");
            }

            if (!string.Equals(finalHash, writtenHash, StringComparison.OrdinalIgnoreCase))
            {
                // 理论上不会发生；尽最大努力回滚到原始备份
                TryRollback(installation);
                throw new ReplacerException(
                    ReplacerErrorCode.HashMismatch,
                    "替换结果校验失败，已尝试恢复原始文件。请检查磁盘状态后重试。");
            }

            Report(progress, ReplaceStage.Completed, "替换完成", 100);
            stopwatch.Stop();
            return new ReplaceResult(
                installation.ExePath,
                installation.BackupPath,
                finalHash,
                writtenSize,
                backupCreated,
                stopwatch.Elapsed);
        }
    }

    /// <summary>
    /// 使用 hoi4.exe.bak 还原原始 hoi4.exe，还原成功后删除备份文件。
    /// </summary>
    public async Task<RestoreResult> RestoreAsync(
        string gameDirectory,
        IProgress<ReplaceProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var installation = new GameInstallation(gameDirectory);

        Report(progress, ReplaceStage.Preparing, "正在检查备份文件…", 6);
        if (!File.Exists(installation.BackupPath))
        {
            throw new ReplacerException(
                ReplacerErrorCode.BackupMissing,
                $"未找到原始备份 {GameConstants.BackupFileName}，无法还原。");
        }

        EnsureGameNotRunning();
        cancellationToken.ThrowIfCancellationRequested();

        string backupHash;
        try
        {
            backupHash = await HashUtil.ComputeFileSha256Async(installation.BackupPath, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw MapIoException(ex, "读取原始备份");
        }

        Report(progress, ReplaceStage.ReadingSource, "正在还原原始 hoi4.exe…", 25);
        string tempPath = CreateTempPath(installation);
        try
        {
            string copiedHash;
            await using (var backupStream = new FileStream(
                             installation.BackupPath,
                             FileMode.Open,
                             FileAccess.Read,
                             FileShare.Read,
                             BufferSize,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                (copiedHash, _) = await WriteStreamWithHashAsync(backupStream, tempPath, 0, null, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!string.Equals(copiedHash, backupHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new ReplacerException(
                    ReplacerErrorCode.HashMismatch,
                    "备份文件在复制过程中发生变化，已取消还原。");
            }

            Report(progress, ReplaceStage.Writing, "正在写回 hoi4.exe…", 70);
            EnsureGameNotRunning();
            File.Move(tempPath, installation.ExePath, overwrite: true);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempPath);
            throw;
        }
        catch (ReplacerException)
        {
            TryDeleteFile(tempPath);
            throw;
        }
        catch (Exception ex)
        {
            TryDeleteFile(tempPath);
            throw MapIoException(ex, "还原原始文件");
        }

        Report(progress, ReplaceStage.Verifying, "正在校验还原结果…", 90);
        string finalHash;
        try
        {
            finalHash = await HashUtil.ComputeFileSha256Async(installation.ExePath, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw MapIoException(ex, "校验还原结果");
        }

        if (!string.Equals(finalHash, backupHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new ReplacerException(
                ReplacerErrorCode.HashMismatch,
                "还原结果校验失败，备份文件仍然保留，请重试。");
        }

        bool backupRemoved = TryDeleteFile(installation.BackupPath);
        Report(progress, ReplaceStage.Completed, "已还原为原始 hoi4.exe", 100);
        stopwatch.Stop();
        return new RestoreResult(
            installation.ExePath,
            finalHash,
            new FileInfo(installation.ExePath).Length,
            backupRemoved,
            stopwatch.Elapsed);
    }

    private static async Task<(string Hash, long Size)> WriteStreamWithHashAsync(
        Stream source,
        string destinationPath,
        long expectedSize,
        IProgress<ReplaceProgress>? progress,
        CancellationToken cancellationToken)
    {
        await using var destination = new FileStream(
            destinationPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            BufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        using IncrementalHash hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[BufferSize];
        long total = 0;
        int lastPercent = -1;

        while (true)
        {
            int read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            hasher.AppendData(buffer, 0, read);
            total += read;

            if (expectedSize > 0)
            {
                double fraction = Math.Clamp((double)total / expectedSize, 0, 1);
                int percent = 30 + (int)(fraction * 55);
                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    Report(progress, ReplaceStage.Writing, "正在写入替换文件…", percent);
                }
            }
        }

        await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        string hash = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
        return (hash, total);
    }

    private static string CreateTempPath(GameInstallation installation)
        => Path.Combine(installation.GameDirectory, $"{GameConstants.ExeName}.{Guid.NewGuid():N}.tmp");

    private static void EnsureGameNotRunning()
    {
        if (GameInspector.IsGameRunning())
        {
            throw new ReplacerException(
                ReplacerErrorCode.GameRunning,
                "检测到 hoi4.exe 正在运行，请先完全退出游戏后再试。");
        }
    }

    private static void Report(IProgress<ReplaceProgress>? progress, ReplaceStage stage, string message, double percent)
    {
        progress?.Report(new ReplaceProgress(stage, message, Math.Clamp(percent, 0, 100)));
    }

    private static string ShortHash(string hash)
    {
        string trimmed = hash.Trim();
        return trimmed.Length <= 16 ? trimmed : trimmed[..16] + "…";
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void TryRollback(GameInstallation installation)
    {
        try
        {
            if (File.Exists(installation.BackupPath))
            {
                File.Copy(installation.BackupPath, installation.ExePath, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 回滚失败时保留原始异常信息，由上层提示用户
        }
    }

    private static ReplacerException MapIoException(Exception exception, string action)
    {
        if (exception is ReplacerException replacerException)
        {
            return replacerException;
        }

        if (exception is UnauthorizedAccessException)
        {
            return new ReplacerException(
                ReplacerErrorCode.AccessDenied,
                $"{action}失败：没有访问权限。请尝试以管理员身份运行本工具，或检查游戏目录的写入权限。",
                exception);
        }

        if (exception is IOException ioException)
        {
            int win32Code = ioException.HResult & 0xFFFF;
            if (win32Code is 32 or 33)
            {
                return new ReplacerException(
                    ReplacerErrorCode.FileInUse,
                    $"{action}失败：文件正被其他程序占用。请先关闭游戏、Steam 或相关安全软件后重试。",
                    exception);
            }

            if (win32Code == 112)
            {
                return new ReplacerException(
                    ReplacerErrorCode.IoFailure,
                    $"{action}失败：磁盘空间不足。",
                    exception);
            }

            return new ReplacerException(
                ReplacerErrorCode.IoFailure,
                $"{action}失败：{ioException.Message}",
                exception);
        }

        return new ReplacerException(
            ReplacerErrorCode.IoFailure,
            $"{action}失败：{exception.Message}",
            exception);
    }
}

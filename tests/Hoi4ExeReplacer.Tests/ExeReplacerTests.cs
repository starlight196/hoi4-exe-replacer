using Hoi4ExeReplacer.Core;

namespace Hoi4ExeReplacer.Tests;

public class ExeReplacerTests : IDisposable
{
    private static readonly byte[] OriginalBytes = Enumerable.Range(0, 6000).Select(i => (byte)(i * 31 + 7)).ToArray();
    private static readonly byte[] ReplacementBytes = Enumerable.Range(0, 4321).Select(i => (byte)(255 - (i * 17 % 256))).ToArray();
    private static readonly byte[] SecondReplacementBytes = Enumerable.Range(0, 1234).Select(i => (byte)(i % 251)).ToArray();

    private readonly TempWorkspace _workspace = new();
    private readonly ExeReplacer _replacer = new();

    public void Dispose() => _workspace.Dispose();

    private string CreateGame() => _workspace.CreateGameDirectory(exeBytes: OriginalBytes);

    private static ReplacementPackage CreatePackage(byte[] content, string? name = "测试替换包", string? version = "1.2.3", bool withHash = true, long? sizeOverride = null)
    {
        return new ReplacementPackage
        {
            DisplayName = name ?? "测试替换包",
            Version = version,
            Size = sizeOverride ?? content.Length,
            Sha256 = withHash ? HashUtil.ComputeSha256(content) : null,
            OpenReadAsync = _ => Task.FromResult<Stream>(new MemoryStream(content, writable: false)),
        };
    }

    private static string[] GetTempFiles(string gameDir)
        => Directory.GetFiles(gameDir, "*.tmp");

    [Fact]
    public async Task ReplaceAsync_FirstTime_BacksUpOriginalAndWritesReplacement()
    {
        string gameDir = CreateGame();
        string exePath = Path.Combine(gameDir, GameConstants.ExeName);
        string backupPath = Path.Combine(gameDir, GameConstants.BackupFileName);
        var reports = new List<ReplaceProgress>();

        ReplaceResult result = await _replacer.ReplaceAsync(gameDir, CreatePackage(ReplacementBytes), new SynchronousProgress<ReplaceProgress>(reports.Add));

        Assert.True(result.BackupCreated);
        Assert.Equal(OriginalBytes, File.ReadAllBytes(backupPath));
        Assert.Equal(ReplacementBytes, File.ReadAllBytes(exePath));
        Assert.Equal(HashUtil.ComputeSha256(ReplacementBytes), result.Sha256);
        Assert.Equal(ReplacementBytes.Length, result.Size);
        Assert.Empty(GetTempFiles(gameDir));

        Assert.NotEmpty(reports);
        Assert.Equal(ReplaceStage.Completed, reports[^1].Stage);
        Assert.Equal(100, reports[^1].Percent);
        Assert.Contains(reports, r => r.Stage == ReplaceStage.BackingUp);
        Assert.Contains(reports, r => r.Stage == ReplaceStage.Writing);
        Assert.Contains(reports, r => r.Stage == ReplaceStage.Verifying);
        Assert.True(reports.Zip(reports.Skip(1), (a, b) => b.Percent >= a.Percent).All(ok => ok));
    }

    [Fact]
    public async Task ReplaceAsync_SecondTime_KeepsOriginalBackup()
    {
        string gameDir = CreateGame();
        string backupPath = Path.Combine(gameDir, GameConstants.BackupFileName);

        await _replacer.ReplaceAsync(gameDir, CreatePackage(ReplacementBytes));
        DateTime firstBackupTime = File.GetLastWriteTimeUtc(backupPath);

        ReplaceResult second = await _replacer.ReplaceAsync(gameDir, CreatePackage(SecondReplacementBytes));

        Assert.False(second.BackupCreated);
        Assert.Equal(OriginalBytes, File.ReadAllBytes(backupPath));
        Assert.Equal(firstBackupTime, File.GetLastWriteTimeUtc(backupPath));
        Assert.Equal(SecondReplacementBytes, File.ReadAllBytes(Path.Combine(gameDir, GameConstants.ExeName)));
    }

    [Fact]
    public async Task ReplaceAsync_WithoutHashAndSize_StillSucceeds()
    {
        string gameDir = CreateGame();
        ReplacementPackage package = CreatePackage(ReplacementBytes, withHash: false) with { Size = 0 };

        ReplaceResult result = await _replacer.ReplaceAsync(gameDir, package);

        Assert.Equal(ReplacementBytes, File.ReadAllBytes(Path.Combine(gameDir, GameConstants.ExeName)));
        Assert.Equal(HashUtil.ComputeSha256(ReplacementBytes), result.Sha256);
    }

    [Fact]
    public async Task ReplaceAsync_HashMismatch_LeavesExeUntouchedAndCleansUp()
    {
        string gameDir = CreateGame();
        string exePath = Path.Combine(gameDir, GameConstants.ExeName);
        ReplacementPackage package = CreatePackage(ReplacementBytes) with { Sha256 = new string('0', 64) };

        ReplacerException ex = await Assert.ThrowsAsync<ReplacerException>(() => _replacer.ReplaceAsync(gameDir, package));

        Assert.Equal(ReplacerErrorCode.HashMismatch, ex.Code);
        Assert.Equal(OriginalBytes, File.ReadAllBytes(exePath));
        Assert.Empty(GetTempFiles(gameDir));
    }

    [Fact]
    public async Task ReplaceAsync_SizeMismatch_LeavesExeUntouched()
    {
        string gameDir = CreateGame();
        string exePath = Path.Combine(gameDir, GameConstants.ExeName);
        ReplacementPackage package = CreatePackage(ReplacementBytes) with { Size = ReplacementBytes.Length + 10 };

        ReplacerException ex = await Assert.ThrowsAsync<ReplacerException>(() => _replacer.ReplaceAsync(gameDir, package));

        Assert.Equal(ReplacerErrorCode.HashMismatch, ex.Code);
        Assert.Equal(OriginalBytes, File.ReadAllBytes(exePath));
        Assert.Empty(GetTempFiles(gameDir));
    }

    [Fact]
    public async Task ReplaceAsync_SourceFailure_DoesNotTouchGameDirectory()
    {
        string gameDir = CreateGame();
        string exePath = Path.Combine(gameDir, GameConstants.ExeName);
        var package = new ReplacementPackage
        {
            DisplayName = "坏掉的替换源",
            Size = 10,
            OpenReadAsync = _ => throw new InvalidOperationException("来源不可用"),
        };

        ReplacerException ex = await Assert.ThrowsAsync<ReplacerException>(() => _replacer.ReplaceAsync(gameDir, package));

        Assert.Equal(ReplacerErrorCode.SourceUnavailable, ex.Code);
        Assert.Equal(OriginalBytes, File.ReadAllBytes(exePath));
        Assert.False(File.Exists(Path.Combine(gameDir, GameConstants.BackupFileName)));
        Assert.Empty(GetTempFiles(gameDir));
    }

    [Fact]
    public async Task ReplaceAsync_MissingExe_ThrowsGameNotFound()
    {
        string gameDir = _workspace.CreateGameDirectory(createExe: false);

        ReplacerException ex = await Assert.ThrowsAsync<ReplacerException>(() => _replacer.ReplaceAsync(gameDir, CreatePackage(ReplacementBytes)));

        Assert.Equal(ReplacerErrorCode.GameNotFound, ex.Code);
        Assert.False(File.Exists(Path.Combine(gameDir, GameConstants.BackupFileName)));
    }

    [Fact]
    public async Task ReplaceAsync_ThenRestore_RestoresOriginalAndRemovesBackup()
    {
        string gameDir = CreateGame();
        string exePath = Path.Combine(gameDir, GameConstants.ExeName);
        string backupPath = Path.Combine(gameDir, GameConstants.BackupFileName);
        await _replacer.ReplaceAsync(gameDir, CreatePackage(ReplacementBytes));

        var reports = new List<ReplaceProgress>();
        RestoreResult result = await _replacer.RestoreAsync(gameDir, new SynchronousProgress<ReplaceProgress>(reports.Add));

        Assert.True(result.BackupRemoved);
        Assert.Equal(OriginalBytes, File.ReadAllBytes(exePath));
        Assert.False(File.Exists(backupPath));
        Assert.Equal(HashUtil.ComputeSha256(OriginalBytes), result.Sha256);
        Assert.Equal(OriginalBytes.Length, result.Size);
        Assert.Empty(GetTempFiles(gameDir));
        Assert.Equal(ReplaceStage.Completed, reports[^1].Stage);
        Assert.Equal(100, reports[^1].Percent);
    }

    [Fact]
    public async Task RestoreAsync_WithoutBackup_ThrowsBackupMissing()
    {
        string gameDir = CreateGame();

        ReplacerException ex = await Assert.ThrowsAsync<ReplacerException>(() => _replacer.RestoreAsync(gameDir));

        Assert.Equal(ReplacerErrorCode.BackupMissing, ex.Code);
        Assert.Equal(OriginalBytes, File.ReadAllBytes(Path.Combine(gameDir, GameConstants.ExeName)));
    }

    [Fact]
    public async Task RestoreAsync_WhenExeIsMissing_RecreatesExeFromBackup()
    {
        string gameDir = CreateGame();
        string exePath = Path.Combine(gameDir, GameConstants.ExeName);
        await _replacer.ReplaceAsync(gameDir, CreatePackage(ReplacementBytes));
        File.Delete(exePath);

        RestoreResult result = await _replacer.RestoreAsync(gameDir);

        Assert.True(result.BackupRemoved);
        Assert.Equal(OriginalBytes, File.ReadAllBytes(exePath));
    }

    /// <summary>
    /// 同步执行回调的 IProgress，便于在测试中按顺序收集进度。
    /// </summary>
    private sealed class SynchronousProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;

        public SynchronousProgress(Action<T> handler) => _handler = handler;

        public void Report(T value) => _handler(value);
    }
}

using Hoi4ExeReplacer.Core;

namespace Hoi4ExeReplacer.Tests;

public class GameInspectorTests : IDisposable
{
    private static readonly byte[] OriginalBytes = Enumerable.Range(0, 2048).Select(i => (byte)i).ToArray();
    private static readonly byte[] ReplacementBytes = Enumerable.Range(0, 1024).Select(i => (byte)(255 - i % 256)).ToArray();

    private readonly TempWorkspace _workspace = new();
    private readonly GameInspector _inspector = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public async Task InspectAsync_MissingExe_ReturnsMissingState()
    {
        string gameDir = _workspace.CreateGameDirectory(createExe: false);

        GameSnapshot snapshot = await _inspector.InspectAsync(gameDir);

        Assert.Equal(GameState.Missing, snapshot.State);
        Assert.False(snapshot.ExeExists);
        Assert.False(snapshot.BackupExists);
        Assert.Null(snapshot.ExeSha256);
        Assert.False(snapshot.CanRestore);
    }

    [Fact]
    public async Task InspectAsync_UntouchedGame_ReturnsOriginalState()
    {
        string gameDir = _workspace.CreateGameDirectory(exeBytes: OriginalBytes);

        GameSnapshot snapshot = await _inspector.InspectAsync(gameDir);

        Assert.Equal(GameState.Original, snapshot.State);
        Assert.True(snapshot.ExeExists);
        Assert.False(snapshot.BackupExists);
        Assert.Equal(OriginalBytes.Length, snapshot.ExeSize);
        Assert.Equal(HashUtil.ComputeSha256(OriginalBytes), snapshot.ExeSha256);
        Assert.Equal(PathUtil.NormalizeDirectory(gameDir), snapshot.GameDirectory);
    }

    [Fact]
    public async Task InspectAsync_ReplacedExe_ReturnsReplacedStateWithBackupInfo()
    {
        string gameDir = _workspace.CreateGameDirectory(exeBytes: ReplacementBytes);
        File.WriteAllBytes(Path.Combine(gameDir, GameConstants.BackupFileName), OriginalBytes);

        GameSnapshot snapshot = await _inspector.InspectAsync(gameDir);

        Assert.Equal(GameState.Replaced, snapshot.State);
        Assert.True(snapshot.BackupExists);
        Assert.Equal(OriginalBytes.Length, snapshot.BackupSize);
        Assert.Equal(HashUtil.ComputeSha256(OriginalBytes), snapshot.BackupSha256);
        Assert.Equal(HashUtil.ComputeSha256(ReplacementBytes), snapshot.ExeSha256);
        Assert.True(snapshot.CanRestore);
    }

    [Fact]
    public async Task InspectAsync_BackupMatchesExe_ReturnsOriginalState()
    {
        string gameDir = _workspace.CreateGameDirectory(exeBytes: OriginalBytes);
        File.WriteAllBytes(Path.Combine(gameDir, GameConstants.BackupFileName), OriginalBytes);

        GameSnapshot snapshot = await _inspector.InspectAsync(gameDir);

        Assert.Equal(GameState.Original, snapshot.State);
        Assert.True(snapshot.BackupExists);
    }

    [Fact]
    public async Task InspectAsync_AfterReplaceAndRestore_CyclesStatesCorrectly()
    {
        string gameDir = _workspace.CreateGameDirectory(exeBytes: OriginalBytes);
        var replacer = new ExeReplacer();
        var package = new ReplacementPackage
        {
            DisplayName = "测试",
            Size = ReplacementBytes.Length,
            Sha256 = HashUtil.ComputeSha256(ReplacementBytes),
            OpenReadAsync = _ => Task.FromResult<Stream>(new MemoryStream(ReplacementBytes)),
        };

        await replacer.ReplaceAsync(gameDir, package);
        GameSnapshot replaced = await _inspector.InspectAsync(gameDir);
        Assert.Equal(GameState.Replaced, replaced.State);

        await replacer.RestoreAsync(gameDir);
        GameSnapshot restored = await _inspector.InspectAsync(gameDir);
        Assert.Equal(GameState.Original, restored.State);
        Assert.False(restored.BackupExists);
        Assert.Equal(HashUtil.ComputeSha256(OriginalBytes), restored.ExeSha256);
    }
}

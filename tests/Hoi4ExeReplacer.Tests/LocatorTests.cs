using Hoi4ExeReplacer.Core;

namespace Hoi4ExeReplacer.Tests;

public sealed class TempWorkspace : IDisposable
{
    public string Root { get; }

    public TempWorkspace()
    {
        Root = Path.Combine(Path.GetTempPath(), "hoi4-exe-replacer-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string CreateGameDirectory(string relativePath = "Hearts of Iron IV", byte[]? exeBytes = null, bool createExe = true)
    {
        string gameDir = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(gameDir);
        if (createExe)
        {
            File.WriteAllBytes(Path.Combine(gameDir, GameConstants.ExeName), exeBytes ?? new byte[] { 1, 2, 3, 4 });
        }

        return gameDir;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

public class SteamLibraryLocatorTests : IDisposable
{
    private readonly TempWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void GetLibraryFolders_ReturnsRootAndExistingLibraries()
    {
        string steamRoot = Path.Combine(_workspace.Root, "Steam");
        string library2 = Path.Combine(_workspace.Root, "SteamLibrary2");
        string missingLibrary = Path.Combine(_workspace.Root, "MissingLibrary");
        Directory.CreateDirectory(Path.Combine(steamRoot, "steamapps"));
        Directory.CreateDirectory(library2);

        string vdf = $$"""
            "libraryfolders"
            {
                "0"
                {
                    "path" "{{steamRoot.Replace("\\", "\\\\")}}"
                }
                "1"
                {
                    "path" "{{library2.Replace("\\", "\\\\")}}"
                }
                "2"
                {
                    "path" "{{missingLibrary.Replace("\\", "\\\\")}}"
                }
            }
            """;
        File.WriteAllText(Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf"), vdf);

        IReadOnlyList<string> folders = SteamLibraryLocator.GetLibraryFolders(steamRoot);

        Assert.Equal(2, folders.Count);
        Assert.Equal(PathUtil.NormalizeDirectory(steamRoot), folders[0]);
        Assert.Equal(PathUtil.NormalizeDirectory(library2), folders[1]);
        Assert.DoesNotContain(folders, folder => folder.EndsWith("MissingLibrary", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GetLibraryFolders_ReadsLegacyConfigVdf()
    {
        string steamRoot = Path.Combine(_workspace.Root, "SteamLegacy");
        string library2 = Path.Combine(_workspace.Root, "LegacyLibrary");
        Directory.CreateDirectory(Path.Combine(steamRoot, "config"));
        Directory.CreateDirectory(library2);

        string config = $$"""
            "InstallConfigStore"
            {
                "Software"
                {
                    "Valve"
                    {
                        "Steam"
                        {
                            "libraryfolders"
                            {
                                "1" "{{library2.Replace("\\", "\\\\")}}"
                            }
                        }
                    }
                }
            }
            """;
        File.WriteAllText(Path.Combine(steamRoot, "config", "config.vdf"), config);

        IReadOnlyList<string> folders = SteamLibraryLocator.GetLibraryFolders(steamRoot);

        Assert.Contains(PathUtil.NormalizeDirectory(library2), folders);
    }

    [Fact]
    public void GetLibraryFolders_NonExistingRoot_ReturnsEmpty()
    {
        Assert.Empty(SteamLibraryLocator.GetLibraryFolders(Path.Combine(_workspace.Root, "nope")));
    }

    [Fact]
    public void ReadLibraryFoldersFile_MissingFile_ReturnsEmpty()
    {
        Assert.Empty(SteamLibraryLocator.ReadLibraryFoldersFile(Path.Combine(_workspace.Root, "missing.vdf")));
    }
}

public class GameDirectoryValidatorTests : IDisposable
{
    private readonly TempWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void Validate_GameDirectory_ReturnsNormalizedDirectory()
    {
        string gameDir = _workspace.CreateGameDirectory();

        GameDirectoryValidation result = GameDirectoryValidator.Validate(gameDir + Path.DirectorySeparatorChar);

        Assert.True(result.IsValid);
        Assert.Equal(PathUtil.NormalizeDirectory(gameDir), result.GameDirectory);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void Validate_LowercaseDriveLetter_IsUppercased()
    {
        string gameDir = _workspace.CreateGameDirectory();
        string lower = char.ToLowerInvariant(gameDir[0]) + gameDir[1..];

        GameDirectoryValidation result = GameDirectoryValidator.Validate(lower);

        Assert.True(result.IsValid);
        Assert.Equal(gameDir[0], result.GameDirectory![0]);
    }

    [Fact]
    public void Validate_ParentCommonFolder_ResolvesNestedGameFolder()
    {
        _workspace.CreateGameDirectory(Path.Combine("steamapps", "common", "Hearts of Iron IV"));
        string common = Path.Combine(_workspace.Root, "steamapps", "common");

        GameDirectoryValidation result = GameDirectoryValidator.Validate(common);

        Assert.True(result.IsValid);
        Assert.EndsWith(Path.Combine("common", "Hearts of Iron IV"), result.GameDirectory);
    }

    [Fact]
    public void Validate_SelectedExeFile_ResolvesItsDirectory()
    {
        string gameDir = _workspace.CreateGameDirectory();

        GameDirectoryValidation result = GameDirectoryValidator.Validate(Path.Combine(gameDir, "hoi4.exe"));

        Assert.True(result.IsValid);
        Assert.Equal(PathUtil.NormalizeDirectory(gameDir), result.GameDirectory);
    }

    [Fact]
    public void Validate_DirectoryWithoutExe_Fails()
    {
        string emptyDir = _workspace.CreateGameDirectory("empty", createExe: false);

        GameDirectoryValidation result = GameDirectoryValidator.Validate(emptyDir);

        Assert.False(result.IsValid);
        Assert.Null(result.GameDirectory);
        Assert.Contains("hoi4.exe", result.ErrorMessage);
    }

    [Fact]
    public void Validate_NonExistingPath_Fails()
    {
        GameDirectoryValidation result = GameDirectoryValidator.Validate(Path.Combine(_workspace.Root, "not-there"));

        Assert.False(result.IsValid);
        Assert.NotNull(result.ErrorMessage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EmptyInput_Fails(string? input)
    {
        Assert.False(GameDirectoryValidator.Validate(input).IsValid);
    }
}

public class GameLocatorTests : IDisposable
{
    private readonly TempWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void FindInstallationsInLibrary_FindsGameUnderSteamAppsCommon()
    {
        string library = Path.Combine(_workspace.Root, "SteamLibrary");
        string gameDir = _workspace.CreateGameDirectory(Path.Combine("SteamLibrary", "steamapps", "common", "Hearts of Iron IV"));

        IReadOnlyList<string> found = GameLocator.FindInstallationsInLibrary(library);

        Assert.Single(found);
        Assert.Equal(PathUtil.NormalizeDirectory(gameDir), found[0]);
    }

    [Fact]
    public void FindInstallationsInLibrary_EmptyLibrary_ReturnsEmpty()
    {
        string library = Path.Combine(_workspace.Root, "EmptyLibrary");
        Directory.CreateDirectory(library);

        Assert.Empty(GameLocator.FindInstallationsInLibrary(library));
    }

    [Fact]
    public void FindInstallationsInLibrary_AcceptsGameDirectoryItself()
    {
        string gameDir = _workspace.CreateGameDirectory();

        IReadOnlyList<string> found = GameLocator.FindInstallationsInLibrary(gameDir);

        Assert.Equal(new[] { PathUtil.NormalizeDirectory(gameDir) }, found);
    }
}

public class PathUtilTests
{
    [Fact]
    public void NormalizeDirectory_UppercasesDriveLetterAndTrimsTrailingSeparator()
    {
        string normalized = PathUtil.NormalizeDirectory("  \"d:/steam/steamapps/common/Hearts of Iron IV/\"  ");

        Assert.Equal(@"D:\steam\steamapps\common\Hearts of Iron IV", normalized);
    }
}

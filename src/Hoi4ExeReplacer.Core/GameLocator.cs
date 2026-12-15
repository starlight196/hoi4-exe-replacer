using System.IO;
using Microsoft.Win32;

namespace Hoi4ExeReplacer.Core;

/// <summary>
/// 自动查找《Hearts of Iron IV》的游戏安装目录。
/// </summary>
public static class GameLocator
{
    /// <summary>
    /// 自动检测所有可用的游戏安装目录（Steam 注册表、Steam 库配置、卸载信息、常见路径）。
    /// </summary>
    public static IReadOnlyList<string> DetectInstallations()
    {
        var results = new List<string>();

        // 1. Steam 卸载注册表项中直接记录的安装位置
        foreach (string location in ReadUninstallLocations())
        {
            GameDirectoryValidation validation = GameDirectoryValidator.Validate(location);
            if (validation.IsValid && validation.GameDirectory is not null)
            {
                AddDistinct(results, validation.GameDirectory);
            }
        }

        // 2. 通过 Steam 根目录与所有游戏库目录查找
        foreach (string steamRoot in SteamLibraryLocator.FindSteamRoots())
        {
            IReadOnlyList<string> libraries = SteamLibraryLocator.GetLibraryFolders(steamRoot);
            foreach (string library in libraries)
            {
                foreach (string installation in FindInstallationsInLibrary(library))
                {
                    AddDistinct(results, installation);
                }
            }
        }

        return results;
    }

    /// <summary>
    /// 在给定的 Steam 库目录中查找游戏（仅返回确实存在 hoi4.exe 的目录）。
    /// </summary>
    public static IReadOnlyList<string> FindInstallationsInLibrary(string libraryFolder)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(libraryFolder))
        {
            return results;
        }

        try
        {
            string normalized = SteamLibraryLocator.NormalizeDirectory(libraryFolder);

            // 直接把游戏目录当作库传入的情况
            if (GameDirectoryValidator.IsGameDirectory(normalized))
            {
                results.Add(normalized);
                return results;
            }

            string gameDirectory = Path.Combine(normalized, "steamapps", "common", GameConstants.GameFolderName);
            if (GameDirectoryValidator.IsGameDirectory(gameDirectory))
            {
                results.Add(SteamLibraryLocator.NormalizeDirectory(gameDirectory));
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
        }

        return results;
    }

    private static IEnumerable<string> ReadUninstallLocations()
    {
        string keyPath = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App {GameConstants.SteamAppId}";
        var locations = new List<string?>();

        locations.Add(ReadRegistryString(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + GameConstants.SteamAppId, "InstallLocation"));
        locations.Add(ReadRegistryString(Registry.LocalMachine, keyPath, "InstallLocation"));
        locations.Add(ReadRegistryString(Registry.CurrentUser, keyPath, "InstallLocation"));

        return locations.Where(location => !string.IsNullOrWhiteSpace(location))!;
    }

    private static string? ReadRegistryString(RegistryKey hive, string subKey, string valueName)
    {
        try
        {
            using RegistryKey? key = hive.OpenSubKey(subKey);
            return key?.GetValue(valueName) as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static void AddDistinct(List<string> list, string directory)
    {
        foreach (string existing in list)
        {
            if (string.Equals(existing, directory, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        list.Add(directory);
    }
}

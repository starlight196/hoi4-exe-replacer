using System.IO;
using Microsoft.Win32;

namespace Hoi4ExeReplacer.Core;

/// <summary>
/// 查找本机的 Steam 安装位置以及各个 Steam 游戏库目录。
/// </summary>
public static class SteamLibraryLocator
{
    private static readonly string[] DefaultSteamSubFolders = { "Steam", "SteamLibrary" };

    /// <summary>
    /// 查找所有可能存在的 Steam 根目录（注册表 + 常见默认路径 + 各固定磁盘根目录）。
    /// 仅返回实际存在的目录，并去重。
    /// </summary>
    public static IReadOnlyList<string> FindSteamRoots()
    {
        var candidates = new List<string>();

        // 注册表：当前用户与本地机器（32/64 位视图均尝试）
        AddIfExists(candidates, ReadRegistryString(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"));
        AddIfExists(candidates, ReadRegistryString(Registry.CurrentUser, @"Software\Valve\Steam", "SteamExe") is { } steamExe
            ? Path.GetDirectoryName(steamExe)
            : null);
        AddIfExists(candidates, ReadRegistryString(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"));
        AddIfExists(candidates, ReadRegistryString(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"));

        // 常见默认安装路径
        string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrEmpty(programFilesX86))
        {
            AddIfExists(candidates, Path.Combine(programFilesX86, "Steam"));
        }

        if (!string.IsNullOrEmpty(programFiles))
        {
            AddIfExists(candidates, Path.Combine(programFiles, "Steam"));
        }

        // 各固定磁盘根目录下的常见文件夹（覆盖未写入注册表的便携/迁移安装）
        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                {
                    continue;
                }

                foreach (string sub in DefaultSteamSubFolders)
                {
                    AddIfExists(candidates, Path.Combine(drive.RootDirectory.FullName, sub));
                }
            }
        }
        catch (IOException)
        {
            // 枚举磁盘失败不影响后续检测
        }
        catch (UnauthorizedAccessException)
        {
        }

        return candidates;
    }

    /// <summary>
    /// 返回指定 Steam 根目录及其所有游戏库目录（包含根目录自身）。
    /// 依次读取 steamapps/libraryfolders.vdf 与 config/config.vdf。
    /// </summary>
    public static IReadOnlyList<string> GetLibraryFolders(string steamRoot)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(steamRoot))
        {
            return result;
        }

        string root;
        try
        {
            root = NormalizeDirectory(steamRoot);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return result;
        }

        if (!Directory.Exists(root))
        {
            return result;
        }

        AddDistinct(result, root);

        foreach (string path in ReadLibraryFoldersFile(Path.Combine(root, "steamapps", "libraryfolders.vdf")))
        {
            AddIfDirectoryExists(result, path);
        }

        // 旧版 Steam 会把库目录记录在 config/config.vdf 中
        string configPath = Path.Combine(root, "config", "config.vdf");
        if (File.Exists(configPath))
        {
            foreach (string path in ReadLibraryFoldersFile(configPath))
            {
                AddIfDirectoryExists(result, path);
            }
        }

        return result;
    }

    /// <summary>
    /// 读取一个 VDF 文件并返回其中的库路径（纯读取，不校验目录是否存在）。
    /// </summary>
    public static IReadOnlyList<string> ReadLibraryFoldersFile(string vdfPath)
    {
        try
        {
            if (!File.Exists(vdfPath))
            {
                return Array.Empty<string>();
            }

            string text = File.ReadAllText(vdfPath);
            VdfNode? root = ValveVdf.Parse(text);
            VdfNode? node = ValveVdf.FindLibraryFoldersNode(root);
            return ValveVdf.ExtractLibraryPaths(node);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    internal static string NormalizeDirectory(string path) => PathUtil.NormalizeDirectory(path);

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

    private static void AddIfExists(List<string> list, string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        try
        {
            string full = NormalizeDirectory(directory);
            if (Directory.Exists(full))
            {
                AddDistinct(list, full);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
        }
    }

    private static void AddIfDirectoryExists(List<string> list, string directory)
    {
        AddIfExists(list, directory);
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

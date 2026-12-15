using System.IO;

namespace Hoi4ExeReplacer.Core;

/// <summary>
/// 手动选择目录时的校验结果。
/// </summary>
public sealed record GameDirectoryValidation(bool IsValid, string? GameDirectory, string? ErrorMessage)
{
    public static GameDirectoryValidation Ok(string gameDirectory) => new(true, gameDirectory, null);

    public static GameDirectoryValidation Fail(string errorMessage) => new(false, null, errorMessage);
}

/// <summary>
/// 校验并规范化用户提供的游戏目录。
/// </summary>
public static class GameDirectoryValidator
{
    /// <summary>
    /// 判断目录本身是否就是游戏根目录（直接包含 hoi4.exe）。
    /// </summary>
    public static bool IsGameDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        try
        {
            return File.Exists(Path.Combine(directory, GameConstants.ExeName));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    /// 校验用户选择的路径。支持：游戏根目录、其上级 common 目录、或直接选中 hoi4.exe 文件。
    /// </summary>
    public static GameDirectoryValidation Validate(string? selectedPath)
    {
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return GameDirectoryValidation.Fail("未选择任何目录。");
        }

        string fullPath;
        try
        {
            fullPath = PathUtil.NormalizeDirectory(selectedPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return GameDirectoryValidation.Fail("路径格式无效，请重新选择。");
        }

        if (File.Exists(fullPath))
        {
            if (string.Equals(Path.GetFileName(fullPath), GameConstants.ExeName, StringComparison.OrdinalIgnoreCase))
            {
                return GameDirectoryValidation.Ok(Path.GetDirectoryName(fullPath)!);
            }

            return GameDirectoryValidation.Fail("请选择游戏目录，而不是其他文件。");
        }

        if (!Directory.Exists(fullPath))
        {
            return GameDirectoryValidation.Fail("目录不存在，请检查路径后重试。");
        }

        if (IsGameDirectory(fullPath))
        {
            return GameDirectoryValidation.Ok(fullPath);
        }

        // 容忍用户选到了上一级（steamapps/common）
        string nested = Path.Combine(fullPath, GameConstants.GameFolderName);
        if (IsGameDirectory(nested))
        {
            return GameDirectoryValidation.Ok(nested);
        }

        return GameDirectoryValidation.Fail("所选目录中没有找到 hoi4.exe，请选择《Hearts of Iron IV》的游戏根目录。");
    }
}

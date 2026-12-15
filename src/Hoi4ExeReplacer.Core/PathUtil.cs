using System.IO;

namespace Hoi4ExeReplacer.Core;

/// <summary>
/// 路径规范化辅助方法。
/// </summary>
public static class PathUtil
{
    /// <summary>
    /// 规范化目录/文件路径：去除首尾空白与引号、统一分隔符、转为绝对路径、去掉末尾分隔符，
    /// 并把盘符统一为大写（d:\steam → D:\steam）。
    /// </summary>
    public static string NormalizeDirectory(string path)
    {
        string normalized = path.Trim().Trim('"').Replace('/', Path.DirectorySeparatorChar);
        normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(normalized));
        if (normalized.Length >= 2 && normalized[1] == ':' && char.IsLower(normalized[0]))
        {
            normalized = char.ToUpperInvariant(normalized[0]) + normalized[1..];
        }

        return normalized;
    }
}

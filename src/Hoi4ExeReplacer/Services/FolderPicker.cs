using System.IO;
using Microsoft.Win32;

namespace Hoi4ExeReplacer.Services;

/// <summary>
/// 选择文件夹的抽象，便于后续替换实现或在测试中模拟。
/// </summary>
public interface IFolderPicker
{
    string? PickFolder(string? initialDirectory, string title);
}

/// <summary>
/// 使用 .NET 8 自带的 OpenFolderDialog 实现文件夹选择。
/// </summary>
public sealed class FolderPicker : IFolderPicker
{
    public string? PickFolder(string? initialDirectory, string title)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            Multiselect = false,
        };

        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}

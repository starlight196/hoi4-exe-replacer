namespace Hoi4ExeReplacer.Core;

/// <summary>
/// 替换源提供的一个可用的替换包（描述要写入 hoi4.exe 的内容）。
/// </summary>
public sealed record ReplacementPackage
{
    /// <summary>展示给用户的名称，例如 “HOI4 成就解锁启动器”。</summary>
    public required string DisplayName { get; init; }

    /// <summary>替换包版本号（可选）。</summary>
    public string? Version { get; init; }

    /// <summary>补充说明（可选）。</summary>
    public string? Notes { get; init; }

    /// <summary>替换文件字节数；未知时填 0（仅影响写入进度显示）。</summary>
    public long Size { get; init; }

    /// <summary>替换文件的 SHA-256（十六进制，可选）；提供后会在写入前严格校验。</summary>
    public string? Sha256 { get; init; }

    /// <summary>替换文件对应的发布页面地址（可选），用于在界面中跳转查看。</summary>
    public string? ReleaseUrl { get; init; }

    /// <summary>
    /// 打开替换文件的内容流。由替换源实现负责获取文件（内嵌资源、本地文件、网络下载等）。
    /// 返回的流由替换引擎负责释放。
    /// </summary>
    public required Func<CancellationToken, Task<Stream>> OpenReadAsync { get; init; }
}

using System.IO;
using System.Security.Cryptography;

namespace Hoi4ExeReplacer.Core;

/// <summary>
/// 哈希计算辅助方法。
/// </summary>
public static class HashUtil
{
    /// <summary>
    /// 以异步流式方式计算文件的 SHA-256，返回小写十六进制字符串。
    /// </summary>
    public static async Task<string> ComputeFileSha256Async(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        using SHA256 sha = SHA256.Create();
        byte[] hash = await sha.ComputeHashAsync(stream, cancellationToken).ConfigureAwait(false);
        return ToHex(hash);
    }

    /// <summary>
    /// 计算字节数组的 SHA-256，返回小写十六进制字符串。
    /// </summary>
    public static string ComputeSha256(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(data, hash);
        return ToHex(hash);
    }

    private static string ToHex(ReadOnlySpan<byte> hash) => Convert.ToHexString(hash).ToLowerInvariant();
}

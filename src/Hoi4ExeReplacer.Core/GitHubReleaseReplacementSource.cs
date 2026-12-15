using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Hoi4ExeReplacer.Core;

/// <summary>
/// 从 GitHub Releases 获取替换文件的替换源：
/// 查询仓库的最新正式 Release，选择其中名为 hoi4.exe 的资产（或第一个 .exe 资产），
/// 使用 Release 中记录的 SHA-256 摘要做完整性校验，并在替换时流式下载。
/// </summary>
public sealed class GitHubReleaseReplacementSource : IReplacementSource
{
    public const string DefaultOwner = "starlight196";
    public const string DefaultRepository = "HOI4";

    private readonly HttpClient _httpClient;
    private readonly string _owner;
    private readonly string _repository;

    public GitHubReleaseReplacementSource(
        string owner = DefaultOwner,
        string repository = DefaultRepository,
        HttpClient? httpClient = null)
    {
        _owner = string.IsNullOrWhiteSpace(owner) ? DefaultOwner : owner.Trim();
        _repository = string.IsNullOrWhiteSpace(repository) ? DefaultRepository : repository.Trim();
        _httpClient = httpClient ?? CreateDefaultClient();
    }

    public string Id => "github-releases";

    public string DisplayName => "GitHub Releases";

    public string Description => $"{_owner}/{_repository} 的最新发布";

    public bool IsConfigured => true;

    public string RepositoryUrl => $"https://github.com/{_owner}/{_repository}";

    public string ReleasesUrl => $"{RepositoryUrl}/releases";

    public async Task<ReplacementPackage?> ResolveAsync(CancellationToken cancellationToken = default)
    {
        string apiUrl = $"https://api.github.com/repos/{_owner}/{_repository}/releases/latest";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(DescribeHttpFailure(response.StatusCode));
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ParseLatestRelease(json, _owner, _repository, _httpClient);
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException($"无法访问 GitHub：{ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("请求 GitHub 超时，请检查网络连接后重试。", ex);
        }
    }

    /// <summary>
    /// 解析 GitHub「获取最新 Release」接口返回的 JSON，生成替换包。
    /// </summary>
    public static ReplacementPackage ParseLatestRelease(
        string json,
        string owner,
        string repository,
        HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(httpClient);

        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        string? tag = TryGetString(root, "tag_name");
        if (string.IsNullOrWhiteSpace(tag))
        {
            throw new InvalidOperationException("最新的 Release 缺少版本标签，无法解析。");
        }

        string? releaseUrl = TryGetString(root, "html_url") ?? $"https://github.com/{owner}/{repository}/releases";

        JsonElement asset = default;
        bool found = false;
        if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
        {
            // 优先选择与游戏同名的 hoi4.exe
            foreach (JsonElement item in assets.EnumerateArray())
            {
                if (string.Equals(TryGetString(item, "name"), GameConstants.ExeName, StringComparison.OrdinalIgnoreCase))
                {
                    asset = item;
                    found = true;
                    break;
                }
            }

            // 其次选择第一个 .exe 资产
            if (!found)
            {
                foreach (JsonElement item in assets.EnumerateArray())
                {
                    string? name = TryGetString(item, "name");
                    if (!string.IsNullOrEmpty(name) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        asset = item;
                        found = true;
                        break;
                    }
                }
            }

            // 最后退而求其次使用第一个资产
            if (!found && assets.GetArrayLength() > 0)
            {
                asset = assets[0];
                found = true;
            }
        }

        if (!found)
        {
            throw new InvalidOperationException($"Release {tag} 中没有可用的替换文件。");
        }

        string? downloadUrl = TryGetString(asset, "browser_download_url");
        if (string.IsNullOrWhiteSpace(downloadUrl))
        {
            throw new InvalidOperationException($"Release {tag} 的资产缺少下载地址。");
        }

        long size = asset.TryGetProperty("size", out JsonElement sizeElement) && sizeElement.TryGetInt64(out long parsedSize)
            ? parsedSize
            : 0;

        string? sha256 = null;
        string? digest = TryGetString(asset, "digest");
        if (!string.IsNullOrEmpty(digest) && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            string value = digest["sha256:".Length..].Trim();
            if (value.Length == 64)
            {
                sha256 = value.ToLowerInvariant();
            }
        }

        string assetName = TryGetString(asset, "name") ?? GameConstants.ExeName;
        string displayName = $"HOI4 {tag}";
        string? notes = null;
        if (root.TryGetProperty("published_at", out JsonElement published) &&
            DateTimeOffset.TryParse(published.GetString(), out DateTimeOffset publishedAt))
        {
            notes = $"发布于 {publishedAt.ToLocalTime():yyyy-MM-dd}";
        }

        return new ReplacementPackage
        {
            DisplayName = displayName,
            Version = tag,
            Notes = notes,
            Size = size,
            Sha256 = sha256,
            ReleaseUrl = releaseUrl,
            OpenReadAsync = ct => OpenAssetStreamAsync(httpClient, downloadUrl, assetName, ct),
        };
    }

    private static async Task<Stream> OpenAssetStreamAsync(HttpClient httpClient, string url, string assetName, CancellationToken cancellationToken)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            HttpResponseMessage response = await httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                response.Dispose();
                throw new InvalidOperationException(DescribeHttpFailure(response.StatusCode, assetName));
            }

            Stream inner = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return new HttpResponseStream(response, inner);
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException($"下载 {assetName} 失败：{ex.Message}", ex);
        }
    }

    private static string DescribeHttpFailure(HttpStatusCode statusCode, string? assetName = null)
    {
        int code = (int)statusCode;
        if (statusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            return $"GitHub API 请求被限制（HTTP {code}），可能触发了匿名访问频率限制，请稍后重试。";
        }

        if (statusCode == HttpStatusCode.NotFound)
        {
            return assetName is null
                ? "未找到该仓库的正式 Release（HTTP 404），请确认仓库地址或稍后重试。"
                : $"下载 {assetName} 失败：文件不存在（HTTP 404）。";
        }

        return assetName is null
            ? $"GitHub Releases 请求失败（HTTP {code}），请稍后重试。"
            : $"下载 {assetName} 失败（HTTP {code}），请稍后重试。";
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(propertyName, out JsonElement value) &&
            value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        return null;
    }

    private static HttpClient CreateDefaultClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Hoi4ExeReplacer/0.1.0");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    /// <summary>
    /// 包装下载响应流：流释放时一并释放 <see cref="HttpResponseMessage"/>。
    /// </summary>
    private sealed class HttpResponseStream : Stream
    {
        private readonly HttpResponseMessage _response;
        private readonly Stream _inner;

        public HttpResponseStream(HttpResponseMessage response, Stream inner)
        {
            _response = response;
            _inner = inner;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _inner.ReadAsync(buffer, offset, count, cancellationToken);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => _inner.ReadAsync(buffer, cancellationToken);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                _response.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

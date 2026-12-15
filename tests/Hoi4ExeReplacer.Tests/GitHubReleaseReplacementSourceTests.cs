using System.Net;
using System.Text;
using Hoi4ExeReplacer.Core;

namespace Hoi4ExeReplacer.Tests;

public class GitHubReleaseReplacementSourceTests
{
    private const string LatestReleaseJson = """
        {
          "tag_name": "1.20.1",
          "name": "1.20.1",
          "html_url": "https://github.com/starlight196/HOI4/releases/tag/1.20.1",
          "published_at": "2026-11-29T12:16:05Z",
          "assets": [
            {
              "name": "hoi4.exe",
              "size": 56556664,
              "browser_download_url": "https://github.com/starlight196/HOI4/releases/download/1.20.1/hoi4.exe",
              "digest": "sha256:A3E946DB9EC8E53B70CBD8EDFE80AC1A23DB60A08F3FB9414D21C3F0969BCC90"
            }
          ]
        }
        """;

    private static readonly byte[] Payload = Encoding.ASCII.GetBytes("MZ fake replacement executable payload");

    private static HttpClient CreateClient(Func<HttpRequestMessage, HttpResponseMessage> responder)
        => new(new StubHandler(responder));

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task ResolveAsync_ParsesLatestRelease_AndStreamsAsset()
    {
        var requestedUrls = new List<string>();
        HttpClient client = CreateClient(request =>
        {
            string url = request.RequestUri!.ToString();
            requestedUrls.Add(url);
            if (url.Contains("/releases/latest", StringComparison.Ordinal))
            {
                return JsonResponse(LatestReleaseJson);
            }

            if (url.EndsWith("/hoi4.exe", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Payload) };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var source = new GitHubReleaseReplacementSource(httpClient: client);

        Assert.True(source.IsConfigured);
        Assert.Equal("github-releases", source.Id);
        Assert.Contains("starlight196/HOI4", source.Description);

        ReplacementPackage? package = await source.ResolveAsync();

        Assert.NotNull(package);
        Assert.Equal("HOI4 1.20.1", package!.DisplayName);
        Assert.Equal("1.20.1", package.Version);
        Assert.Equal(56556664, package.Size);
        Assert.Equal("a3e946db9ec8e53b70cbd8edfe80ac1a23db60a08f3fb9414d21c3f0969bcc90", package.Sha256);
        Assert.Equal("https://github.com/starlight196/HOI4/releases/tag/1.20.1", package.ReleaseUrl);
        Assert.Contains("2026-11-29", package.Notes);

        Assert.Single(requestedUrls);
        Assert.Equal("https://api.github.com/repos/starlight196/HOI4/releases/latest", requestedUrls[0]);

        await using Stream stream = await package.OpenReadAsync(CancellationToken.None);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        Assert.Equal(Payload, buffer.ToArray());
        Assert.Equal(2, requestedUrls.Count);
        Assert.EndsWith("/hoi4.exe", requestedUrls[1]);
    }

    [Fact]
    public async Task ResolveAsync_FallsBackToFirstExeAsset_WhenHoi4ExeMissing()
    {
        const string json = """
            {
              "tag_name": "2.0.0",
              "html_url": "https://github.com/starlight196/HOI4/releases/tag/2.0.0",
              "assets": [
                { "name": "notes.txt", "size": 10, "browser_download_url": "https://example.com/notes.txt" },
                { "name": "Launcher.EXE", "size": 1234, "browser_download_url": "https://example.com/Launcher.EXE" }
              ]
            }
            """;
        HttpClient client = CreateClient(_ => JsonResponse(json));
        var source = new GitHubReleaseReplacementSource(httpClient: client);

        ReplacementPackage? package = await source.ResolveAsync();

        Assert.NotNull(package);
        Assert.Equal("HOI4 2.0.0", package!.DisplayName);
        Assert.Equal(1234, package.Size);
        Assert.Null(package.Sha256);
    }

    [Fact]
    public async Task ResolveAsync_NoAssets_ThrowsFriendlyError()
    {
        const string json = """{ "tag_name": "2.0.0", "assets": [] }""";
        HttpClient client = CreateClient(_ => JsonResponse(json));
        var source = new GitHubReleaseReplacementSource(httpClient: client);

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => source.ResolveAsync());
        Assert.Contains("没有可用的替换文件", ex.Message);
    }

    [Fact]
    public async Task ResolveAsync_RateLimited_ThrowsFriendlyError()
    {
        HttpClient client = CreateClient(_ => new HttpResponseMessage((HttpStatusCode)403));
        var source = new GitHubReleaseReplacementSource(httpClient: client);

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => source.ResolveAsync());
        Assert.Contains("限制", ex.Message);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_responder(request));
    }
}

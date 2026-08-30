// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.CompilerServices;

namespace HFDownloader.CSharp;

/// <summary>
/// HTTP client factory with proxy and retry support.
/// </summary>
public static class HttpClientFactory
{
    public static HttpClient Create(ProxyConfig? proxyConfig = null)
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            KeepAlivePingDelay = TimeSpan.FromSeconds(30),
            KeepAlivePingTimeout = TimeSpan.FromSeconds(30),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };

        if (proxyConfig != null)
        {
            if (!string.IsNullOrEmpty(proxyConfig.Url))
            {
                var proxy = new WebProxy(proxyConfig.Url);

                if (!string.IsNullOrEmpty(proxyConfig.Username))
                {
                    proxy.Credentials = new NetworkCredential(
                        proxyConfig.Username,
                        proxyConfig.Password ?? ""
                    );
                }

                if (proxyConfig.NoEnvProxy)
                {
                    handler.Proxy = proxy;
                    handler.UseProxy = true;
                }
                else
                {
                    // Use proxy but bypass for local addresses
                    handler.Proxy = proxy;
                    handler.UseProxy = true;
                }
            }
            else if (proxyConfig?.NoEnvProxy == true)
            {
                handler.UseProxy = false;
            }
        }
        else
        {
            // Default: use system proxy
            handler.UseProxy = true;
        }

        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromMinutes(30),
            DefaultRequestHeaders =
            {
                UserAgent = { new ProductInfoHeaderValue("hfdownloader-csharp", "1.0") },
                Accept = { new MediaTypeWithQualityHeaderValue("application/json") }
            }
        };

        return client;
    }
}

/// <summary>
/// HuggingFace Hub API client.
/// </summary>
public class HuggingFaceApi
{
    private readonly HttpClient _http;
    private readonly string _endpoint;

    public HuggingFaceApi(HttpClient http, string? endpoint = null)
    {
        _http = http;
        _endpoint = string.IsNullOrWhiteSpace(endpoint)
            ? "https://huggingface.co"
            : endpoint.TrimEnd('/');
    }

    private string GetEndpoint() => _endpoint;

    internal string TreeUrl(Job job, string prefix = "")
    {
        var rev = Uri.EscapeDataString(job.Revision);
        var repoType = job.IsDataset ? "datasets" : "models";

        if (string.IsNullOrEmpty(prefix))
            return $"{GetEndpoint()}/api/{repoType}/{job.Repo}/tree/{rev}";

        var escaped = EscapePathSegments(prefix);
        return $"{GetEndpoint()}/api/{repoType}/{job.Repo}/tree/{rev}/{escaped}";
    }

    internal string RevisionUrl(Job job)
    {
        var rev = Uri.EscapeDataString(job.Revision);
        var repoType = job.IsDataset ? "datasets" : "models";
        return $"{GetEndpoint()}/api/{repoType}/{job.Repo}/revision/{rev}";
    }

    internal string RawUrl(Job job, string path)
    {
        var rev = Uri.EscapeDataString(job.Revision);
        var escaped = EscapePathSegments(path);
        var repoType = job.IsDataset ? "datasets" : "";
        var slash = job.IsDataset ? "/" : "";
        return $"{GetEndpoint()}/{repoType}{slash}{job.Repo}/raw/{rev}/{escaped}";
    }

    internal string LfsUrl(Job job, string path)
    {
        var rev = Uri.EscapeDataString(job.Revision);
        var escaped = EscapePathSegments(path);
        var repoType = job.IsDataset ? "datasets" : "";
        var slash = job.IsDataset ? "/" : "";
        return $"{GetEndpoint()}/{repoType}{slash}{job.Repo}/resolve/{rev}/{escaped}";
    }

    private static string EscapePathSegments(string path)
    {
        var parts = path.Split('/');
        for (var i = 0; i < parts.Length; i++)
            parts[i] = Uri.EscapeDataString(parts[i]);
        return string.Join("/", parts);
    }

    private static void AddAuth(HttpRequestMessage request, string? token)
    {
        if (!string.IsNullOrEmpty(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    /// <summary>
    /// Fetch repository metadata including commit SHA for a revision.
    /// </summary>
    public async Task<RepoInfo> FetchRepoInfo(Job job, string? token = null, CancellationToken ct = default)
    {
        var url = RevisionUrl(job);
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        AddAuth(req, token);

        var response = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(ct);
        var doc = System.Text.Json.JsonDocument.Parse(json);
        var root = doc.RootElement;

        return new RepoInfo(
            Sha: root.GetProperty("sha").GetString() ?? "",
            LastModified: root.GetProperty("lastModified").GetString() ?? "",
            CommitUrl: root.TryGetProperty("commitUrl", out var cu) ? cu.GetString() ?? "" : "",
            Commits: root.TryGetProperty("commits", out var cl) ? cl.GetArrayLength() : 0
        );
    }

    /// <summary>
    /// Walk the repository tree recursively and yield all file nodes.
    /// </summary>
    public async IAsyncEnumerable<HfNode> WalkTree(Job job, string? token = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var node in WalkTreeRecursive(job, "", token, ct))
            yield return node;
    }

    private async IAsyncEnumerable<HfNode> WalkTreeRecursive(Job job, string prefix, string? token, [EnumeratorCancellation] CancellationToken ct)
    {
        var url = TreeUrl(job, prefix);
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        AddAuth(req, token);

        var response = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new ApiException(401, "Repository requires token or you do not have access", url);

        if (response.StatusCode == (HttpStatusCode)403)
            throw new ApiException(403, "Please accept the repository terms", url);

        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(ct);
        var nodes = System.Text.Json.JsonSerializer.Deserialize<List<HfNode>>(json);

        if (nodes == null) yield break;

        foreach (var node in nodes)
        {
            if (node.Type is "directory" or "tree")
            {
                await foreach (var child in WalkTreeRecursive(job, node.Path, token, ct))
                    yield return child;
            }
            else if (node.Type is "file" or "blob")
            {
                yield return node;
            }
        }
    }

    /// <summary>
    /// Check if a URL supports range requests.
    /// </summary>
    public async Task<(bool success, bool acceptRanges)> CheckAcceptRanges(string url, string? token = null, CancellationToken ct = default)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var combinedCt = CancellationTokenSource.CreateLinkedTokenSource(ct, cts.Token);

        var req = new HttpRequestMessage(HttpMethod.Head, url);
        AddAuth(req, token);

        try
        {
            var response = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, combinedCt.Token);
            return (true, response.Headers.Contains("Accept-Ranges") &&
                       response.Headers.GetValues("Accept-Ranges").Any(v => v.Contains("bytes", StringComparison.OrdinalIgnoreCase)));
        }
        catch
        {
            return (false, false);
        }
    }

    /// <summary>
    /// Fetch ETag and SHA256 headers via HEAD request.
    /// </summary>
    public async Task<(string etag, string sha256)> HeadForHash(string url, string? token = null, CancellationToken ct = default)
    {
        var req = new HttpRequestMessage(HttpMethod.Head, url);
        AddAuth(req, token);

        var response = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        var etag = response.Headers.Contains("ETag")
            ? response.Headers.GetValues("ETag").FirstOrDefault() ?? ""
            : "";

        var sha256 = response.Headers.Contains("x-amz-meta-sha256")
            ? response.Headers.GetValues("x-amz-meta-sha256").FirstOrDefault() ?? ""
            : "";

        return (etag, sha256);
    }
}

/// <summary>
/// Represents a file or directory node in the HuggingFace repo tree.
/// </summary>
public record HfNode(
    [property: System.Text.Json.Serialization.JsonPropertyName("type")] string Type,    // "file", "directory", "blob", "tree"
    [property: System.Text.Json.Serialization.JsonPropertyName("path")] string Path,
    [property: System.Text.Json.Serialization.JsonPropertyName("size")] long Size = 0,
    [property: System.Text.Json.Serialization.JsonPropertyName("lfs")] HfLfsInfo? Lfs = null,
    [property: System.Text.Json.Serialization.JsonPropertyName("sha256")] string? Sha256 = null
);

/// <summary>
/// LFS metadata for large files.
/// </summary>
public record HfLfsInfo(
    [property: System.Text.Json.Serialization.JsonPropertyName("oid")] string Oid = "",
    [property: System.Text.Json.Serialization.JsonPropertyName("size")] long Size = 0,
    [property: System.Text.Json.Serialization.JsonPropertyName("sha256")] string? Sha256 = null
);

/// <summary>
/// Repository metadata.
/// </summary>
public record RepoInfo(
    string Sha,
    string LastModified,
    string CommitUrl = "",
    int Commits = 0
);

/// <summary>
/// API error from HuggingFace Hub.
/// </summary>
public class ApiException : Exception
{
    public int StatusCode { get; }
    public string? Url { get; }

    public ApiException(int statusCode, string message, string? url = null)
        : base(message)
    {
        StatusCode = statusCode;
        Url = url;
    }

    public bool IsUnauthorized() => StatusCode == 401;
    public bool IsNotFound() => StatusCode == 404;
    public bool IsRateLimited() => StatusCode == 429;
}

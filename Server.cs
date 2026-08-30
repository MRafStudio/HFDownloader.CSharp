// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HFDownloader.CSharp;

/// <summary>
/// HTTP server with REST API and WebSocket support.
/// Returns JSON responses directly matching the Go original format.
/// </summary>
public class Server : IDisposable
{
    private readonly ServerConfig _config;
    private readonly JobManager _jobManager;
    private readonly WSHub _wsHub;
    private readonly ServerCache _cache;
    private readonly ServerMirror _mirror;
    private readonly ILogger _logger;
    private CancellationTokenSource? _cts;
    private Task? _serverTask;
    private bool _isRunning;

    public Server(ServerConfig? config = null, ILogger? logger = null)
    {
        _config = config ?? ServerConfigDefaults.Create();
        _wsHub = new WSHub(_config);
        _jobManager = new JobManager(_config, this);
        _cache = new ServerCache(_config, this);
        _mirror = new ServerMirror(_config);
        _logger = logger ?? new ConsoleLogger("Server", LogLevel.Info);
    }

    public JobManager Jobs => _jobManager;
    public WSHub WsHub => _wsHub;

    public async Task StartAsync(CancellationToken ct = default)
    {
        if (_isRunning) return;
        _isRunning = true;
        _cts = new CancellationTokenSource();
        _wsHub.Start();
        _jobManager.Start();
        _serverTask = Task.Run(() => RunHttpServer(_cts.Token), ct);
        var displayAddr = _config.Addr == "0.0.0.0" ? "127.0.0.1" : _config.Addr;
        _logger.Info("Server", $"Server starting on http://{_config.Addr}:{_config.Port}");
        _logger.Info("Server", $"Open in browser: http://{displayAddr}:{_config.Port}/");
    }

    public async Task StopAsync()
    {
        if (!_isRunning) return;
        _isRunning = false;
        _cts?.Cancel();
        _wsHub.Stop();
        _jobManager.Stop();
        if (_serverTask != null) await _serverTask;
        _cts?.Dispose();
        _cts = null;
    }

    private async Task RunHttpServer(CancellationToken ct)
    {
        using var listener = new TcpListener(IPAddress.Parse(_config.Addr), _config.Port);
        listener.Start();
        _logger.Info("Server", $"Listening on http://{_config.Addr}:{_config.Port}");
        while (ct.IsCancellationRequested == false && _isRunning)
        {
            try
            {
                var tcpClient = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleRequestAsync(tcpClient, ct), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex) { _logger.Error("Server", ex, $"Server error: {ex.Message}"); }
        }
        listener.Stop();
    }

    private async Task HandleRequestAsync(TcpClient client, CancellationToken ct)
    {
        try
        {
            using var stream = client.GetStream();
            var buffer = new byte[8192];
            var bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length, ct);
            if (bytesRead == 0) return;
            var request = Encoding.UTF8.GetString(buffer, 0, bytesRead);
            var parsed = ParseHttpRequest(request);
            if (parsed == null) { await SendJsonRaw(client, 400, "Bad Request"); return; }
            var method = parsed["method"];
            var path = parsed["path"];
            var body = parsed["body"];
            if (method == "OPTIONS") { await SendJsonRaw(client, 204, ""); return; }
            if (path == "/api/ws")
            {
                var headers = ExtractHeaders(request);
                await HandleWebSocket(client, headers); return;
            }
            if (path.StartsWith("/api/")) { await HandleApi(method, path, body, client); return; }
            await HandleStaticFile(path, client);
        }
        catch (Exception ex) { _logger.Error("Server", ex, $"Request error: {ex.Message}"); }
        finally { client.Close(); }
    }

    private async Task HandleApi(string method, string path, string? body, TcpClient client)
    {
        try
        {
            _logger.Debug("Server", $"{method} {path}");
            // GET /api/health
            if (method == "GET" && path == "/api/health")
            {
                var health = new Dictionary<string, object>
                {
                    ["status"] = "ok",
                    ["time"] = DateTime.UtcNow.ToString("o"),
                    ["version"] = _config.Version,
                };
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(health));
                return;
            }

            // POST /api/download
            if (method == "POST" && path == "/api/download")
            {
                var json = await HandleStartDownloadJson(body);
                await SendJsonRaw(client, 200, json);
                return;
            }

            // GET /api/jobs
            if (method == "GET" && path == "/api/jobs")
            {
                var jobs = _jobManager.ListJobs().Select(j => j.ToDictionary()).ToList();
                var resp = new Dictionary<string, object> { ["count"] = jobs.Count, ["jobs"] = jobs };
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(resp));
                return;
            }

            // GET /api/jobs/{id}
            if (method == "GET" && path.StartsWith("/api/jobs/"))
            {
                var id = path.Substring(10).Split('/')[0];
                var job = _jobManager.GetJob(id);
                if (job == null) { await SendJsonRaw(client, 404, "{\"error\":\"not found\"}"); return; }
                var jobDict = job.ToDictionary();
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(jobDict));
                return;
            }

            // DELETE /api/jobs/{id}
            if (method == "DELETE" && path.StartsWith("/api/jobs/"))
            {
                var id = path.Substring(10).Split('/')[0];
                var cancelled = _jobManager.CancelJob(id);
                if (cancelled)
                    await SendJsonRaw(client, 200, JsonSerializer.Serialize(new { success = true, message = "Job cancelled" }));
                else
                {
                    var job = _jobManager.GetJob(id);
                    if (job == null)
                        await SendJsonRaw(client, 200, JsonSerializer.Serialize(new { error = "Job not found or already completed" }));
                    else
                        await SendJsonRaw(client, 200, JsonSerializer.Serialize(new { error = "Job cannot be cancelled in current state" }));
                }
                return;
            }

            // POST /api/jobs/{id}/pause
            if (method == "POST" && path.EndsWith("/pause") && path.StartsWith("/api/jobs/"))
            {
                var id = path.Substring(10).Replace("/pause", "");
                var paused = _jobManager.PauseJob(id);
                if (paused)
                    await SendJsonRaw(client, 200, JsonSerializer.Serialize(new { success = true, message = "Job paused" }));
                else
                    await SendJsonRaw(client, 200, JsonSerializer.Serialize(new { error = "Job not found or cannot be paused" }));
                return;
            }

            // POST /api/jobs/{id}/resume
            if (method == "POST" && path.EndsWith("/resume") && path.StartsWith("/api/jobs/"))
            {
                var id = path.Substring(10).Replace("/resume", "");
                var resumed = _jobManager.ResumeJob(id);
                if (resumed)
                    await SendJsonRaw(client, 200, JsonSerializer.Serialize(new { success = true, message = "Job resumed" }));
                else
                    await SendJsonRaw(client, 200, JsonSerializer.Serialize(new { error = "Job not found or cannot be resumed" }));
                return;
            }

            // POST /api/jobs/{id}/dismiss
            if (method == "POST" && path.EndsWith("/dismiss") && path.StartsWith("/api/jobs/"))
            {
                var id = path.Substring(10).Replace("/dismiss", "");
                var job = _jobManager.GetJob(id);
                if (job == null)
                    await SendJsonRaw(client, 200, JsonSerializer.Serialize(new { error = "Job not found" }));
                else if (job.Status == JobStatus.Downloading || job.Status == JobStatus.Pending)
                    await SendJsonRaw(client, 200, JsonSerializer.Serialize(new { error = "Cannot dismiss an active job; cancel it first" }));
                else
                {
                    _jobManager.DismissJob(id);
                    await SendJsonRaw(client, 200, JsonSerializer.Serialize(new { success = true, message = "Job dismissed" }));
                }
                return;
            }

            // GET /api/settings
            if (method == "GET" && path == "/api/settings")
            {
                var settings = new Dictionary<string, object>
                {
                    ["connections"] = _config.Concurrency,
                    ["maxActive"] = _config.MaxActive,
                    ["multipartThreshold"] = "32MiB",
                    ["verify"] = _config.Verify,
                    ["retries"] = _config.Retries,
                    ["storageMode"] = "cache",
                };
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(settings));
                return;
            }

            // POST /api/settings
            if (method == "POST" && path == "/api/settings")
            {
                var data = JsonSerializer.Deserialize<Dictionary<string, object>>(body!);
                if (data != null)
                {
                    if (data.ContainsKey("connections")) _config.Concurrency = (int)data["connections"]!;
                    if (data.ContainsKey("maxActive")) _config.MaxActive = (int)data["maxActive"]!;
                    if (data.ContainsKey("verify")) _config.Verify = (string)data["verify"]!;
                    if (data.ContainsKey("retries")) _config.Retries = (int)data["retries"]!;
                }
                var resp = new { connections = _config.Concurrency, maxActive = _config.MaxActive, verify = _config.Verify, retries = _config.Retries };
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(resp));
                return;
            }

            // POST /api/plan
            if (method == "POST" && path == "/api/plan")
            {
                var json = await HandlePlanJson(body);
                await SendJsonRaw(client, 200, json);
                return;
            }

            // GET /api/analyze/{repo...}
            if (method == "GET" && path.StartsWith("/api/analyze/"))
            {
                var repo = path.Substring(13);
                var json = await HandleAnalyzeJson(repo);
                await SendJsonRaw(client, 200, json);
                return;
            }

            // --- Cache API ---

            // GET /api/cache
            if (method == "GET" && path == "/api/cache")
            {
                var cacheDir = _config.CacheDir ?? GetDefaultCacheDir();
                var repoType = ParseQueryParam(path, "type");
                var search = ParseQueryParam(path, "search");
                var result = _cache.ListRepos(cacheDir, repoType, search);
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(result));
                return;
            }

            // GET /api/cache/{repo}
            if (method == "GET" && path.StartsWith("/api/cache/"))
            {
                var repo = path.Substring(11);
                try
                {
                    var cacheDir = _config.CacheDir ?? GetDefaultCacheDir();
                    var result = _cache.GetRepoInfo(cacheDir, repo);
                    await SendJsonRaw(client, 200, JsonSerializer.Serialize(result));
                }
                catch (Exception ex)
                {
                    await SendJsonRaw(client, 404, JsonSerializer.Serialize(new { error = ex.Message }));
                }
                return;
            }

            // POST /api/cache/rebuild
            if (method == "POST" && path == "/api/cache/rebuild")
            {
                var cacheDir = _config.CacheDir ?? GetDefaultCacheDir();
                var clean = false;
                if (!string.IsNullOrEmpty(body))
                {
                    var data = JsonSerializer.Deserialize<Dictionary<string, object>>(body!);
                    if (data?.ContainsKey("clean") == true)
                        clean = (bool)data["clean"]!;
                }
                var result = _cache.RebuildCache(cacheDir, clean);
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(result));
                return;
            }

            // DELETE /api/cache/{repo}
            if (method == "DELETE" && path.StartsWith("/api/cache/"))
            {
                var repo = path.Substring(11);
                var repoType = ParseQueryParam(path, "type") ?? "model";
                var cacheDir = _config.CacheDir ?? GetDefaultCacheDir();
                var result = _cache.DeleteRepo(cacheDir, repo, repoType);
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(result));
                return;
            }

            // --- Mirror API ---

            // GET /api/mirror/targets
            if (method == "GET" && path == "/api/mirror/targets")
            {
                var result = _mirror.ListTargets();
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(result));
                return;
            }

            // POST /api/mirror/targets
            if (method == "POST" && path == "/api/mirror/targets")
            {
                if (string.IsNullOrEmpty(body))
                {
                    await SendJsonRaw(client, 400, JsonSerializer.Serialize(new { error = "body required" }));
                    return;
                }
                var data = JsonSerializer.Deserialize<Dictionary<string, object>>(body!);
                var name = data?.GetValueOrDefault("name")?.ToString();
                var path2 = data?.GetValueOrDefault("path")?.ToString();
                var desc = data?.GetValueOrDefault("description")?.ToString();
                var result = _mirror.AddTarget(name ?? "", path ?? "", desc);
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(result));
                return;
            }

            // DELETE /api/mirror/targets/{name}
            if (method == "DELETE" && path.StartsWith("/api/mirror/targets/"))
            {
                var name = path.Substring(20);
                var result = _mirror.RemoveTarget(name);
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(result));
                return;
            }

            // POST /api/mirror/diff
            if (method == "POST" && path == "/api/mirror/diff")
            {
                if (string.IsNullOrEmpty(body))
                {
                    await SendJsonRaw(client, 400, JsonSerializer.Serialize(new { error = "body required" }));
                    return;
                }
                var data = JsonSerializer.Deserialize<Dictionary<string, object>>(body!);
                var target = data?.GetValueOrDefault("target")?.ToString() ?? "";
                var repoFilter = data?.GetValueOrDefault("repoFilter")?.ToString();
                var result = _mirror.MirrorDiff(target, repoFilter);
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(result));
                return;
            }

            // POST /api/mirror/push
            if (method == "POST" && path == "/api/mirror/push")
            {
                if (string.IsNullOrEmpty(body))
                {
                    await SendJsonRaw(client, 400, JsonSerializer.Serialize(new { error = "body required" }));
                    return;
                }
                var data = JsonSerializer.Deserialize<Dictionary<string, object>>(body!);
                var target = data?.GetValueOrDefault("target")?.ToString() ?? "";
                var repoFilter = data?.GetValueOrDefault("repoFilter")?.ToString();
                var dryRun = data?.GetValueOrDefault("dryRun")?.ToString() == "true";
                var verify = data?.GetValueOrDefault("verify")?.ToString() == "true";
                var deleteExtra = data?.GetValueOrDefault("deleteExtra")?.ToString() == "true";
                var force = data?.GetValueOrDefault("force")?.ToString() == "true";
                var result = _mirror.MirrorPush(target, repoFilter, dryRun, verify, deleteExtra, force);
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(result));
                return;
            }

            // POST /api/mirror/pull
            if (method == "POST" && path == "/api/mirror/pull")
            {
                if (string.IsNullOrEmpty(body))
                {
                    await SendJsonRaw(client, 400, JsonSerializer.Serialize(new { error = "body required" }));
                    return;
                }
                var data = JsonSerializer.Deserialize<Dictionary<string, object>>(body!);
                var target = data?.GetValueOrDefault("target")?.ToString() ?? "";
                var repoFilter = data?.GetValueOrDefault("repoFilter")?.ToString();
                var dryRun = data?.GetValueOrDefault("dryRun")?.ToString() == "true";
                var verify = data?.GetValueOrDefault("verify")?.ToString() == "true";
                var deleteExtra = data?.GetValueOrDefault("deleteExtra")?.ToString() == "true";
                var force = data?.GetValueOrDefault("force")?.ToString() == "true";
                var result = _mirror.MirrorPull(target, repoFilter, dryRun, verify, deleteExtra, force);
                await SendJsonRaw(client, 200, JsonSerializer.Serialize(result));
                return;
            }

            // Not found
            await SendJsonRaw(client, 404, "{\"error\":\"not found\"}");
        }
        catch (Exception ex)
        {
            await SendJsonRaw(client, 500, JsonSerializer.Serialize(new { error = ex.Message }));
        }
    }

    private async Task<string> HandleStartDownloadJson(string? body)
    {
        if (string.IsNullOrEmpty(body)) return JsonSerializer.Serialize(new { error = "body required" });
        var data = JsonSerializer.Deserialize<Dictionary<string, object>>(body!);
        if (data == null) return JsonSerializer.Serialize(new { error = "invalid json" });
        var repo = data.GetValueOrDefault("repo")?.ToString();
        if (string.IsNullOrEmpty(repo)) return JsonSerializer.Serialize(new { error = "repo required" });
        var revision = data.GetValueOrDefault("revision")?.ToString() ?? "main";
        var isDataset = data.GetValueOrDefault("is_dataset")?.ToString() == "true";
        var filtersObj = data.GetValueOrDefault("filters") as List<object>;
        var filters = filtersObj?.Select(x => x?.ToString()).Where(x => x is not null).Select(x => x!).ToArray();
        var excludesObj = data.GetValueOrDefault("excludes") as List<object>;
        var excludes = excludesObj?.Select(x => x?.ToString()).Where(x => x is not null).Select(x => x!).ToArray();
        var exactMatch = data.GetValueOrDefault("exact_match")?.ToString() == "true";
        var job = _jobManager.CreateJob(repo, revision, isDataset, filters, excludes, exactMatch);
        _wsHub.Broadcast(WsMessage.JobCreated(job));
        // Return SAME format as Go: camelCase, nested progress object, status string
        var statusStr = job.Status switch
        {
            JobStatus.Pending => "queued",
            JobStatus.Downloading => "running",
            JobStatus.Paused => "paused",
            JobStatus.Complete => "complete",
            JobStatus.Failed => "failed",
            JobStatus.Cancelled => "cancelled",
            JobStatus.Dismissed => "dismissed",
            _ => "unknown"
        };
        var progressDict = new Dictionary<string, object>
        {
            ["totalFiles"] = 0,
            ["completedFiles"] = 0,
            ["totalBytes"] = job.TotalBytes,
            ["downloadedBytes"] = job.BytesDownloaded,
            ["bytesPerSecond"] = 0,
        };
        var result = new Dictionary<string, object>
        {
            ["id"] = job.Id,
            ["status"] = statusStr,
            ["repo"] = job.Repo,
            ["revision"] = job.Revision,
            ["outputDir"] = job.CacheDir ?? "./Models",
            ["progress"] = progressDict,
            ["createdAt"] = job.CreatedAt.ToString("o"),
        };
        if (job.StartedAt.HasValue)
            result["startedAt"] = job.StartedAt.Value.ToString("o");
        return JsonSerializer.Serialize(result);
    }

    private async Task<string> HandlePlanJson(string? body)
    {
        var job = ParsePlanJob(body, out var error);
        if (job == null)
            return JsonSerializer.Serialize(new { error = error ?? "invalid request" });
        try
        {
            var settings = new Settings { Concurrency = _config.Concurrency, Token = _config.Token, Endpoint = _config.Endpoint };
            var api = new HuggingFaceApi(new HttpClient(), _config.Endpoint);
            var plan = await PlanBuilder.PlanRepo(job, settings, api, CancellationToken.None);
            return JsonSerializer.Serialize(new
            {
                repo = job.Repo,
                revision = job.Revision,
                commit = plan.Commit,
                totalFiles = plan.Items.Count,
                totalSize = plan.Items.Sum(i => i.Size),
                files = plan.Items.Select(i => new
                {
                    path = i.RelativePath,
                    size = i.Size,
                    lfs = i.LFS,
                    sha256 = i.SHA256,
                    subdir = i.Subdir,
                }),
            });
        }
        catch (Exception ex) { return JsonSerializer.Serialize(new { error = ex.Message }); }
    }

    /// <summary>
    /// Parses a plan request body into a Job, honoring filters/excludes/exactMatch
    /// (the original Go API does; the previous handler dropped them all).
    /// Returns null with an error message on invalid input.
    /// </summary>
    public static Job? ParsePlanJob(string? body, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(body)) { error = "body required"; return null; }
        JsonDocument doc;
        try { doc = JsonDocument.Parse(body); }
        catch (JsonException) { error = "invalid json"; return null; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "invalid json"; return null; }

            var repo = root.TryGetProperty("repo", out var repoEl) ? repoEl.GetString() : null;
            if (string.IsNullOrEmpty(repo)) { error = "repo required"; return null; }

            var revision = root.TryGetProperty("revision", out var revEl) ? revEl.GetString() : "main";
            if (string.IsNullOrEmpty(revision)) revision = "main";

            var isDataset = root.TryGetProperty("type", out var typeEl) && typeEl.GetString() == "dataset";

            var filters = ReadStringArray(root, "filters") ?? ReadStringArray(root, "filter");
            var excludes = ReadStringArray(root, "exclude") ?? ReadStringArray(root, "excludes");
            var exactMatch = root.TryGetProperty("exactMatch", out var emEl)
                && (emEl.ValueKind == JsonValueKind.True || (emEl.ValueKind == JsonValueKind.String && emEl.GetString() == "true"));

            return new Job(repo, isDataset, revision, filters, excludes, exactMatch, false);
        }
    }

    private static string[]? ReadStringArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Array)
            return null;
        var list = new List<string>();
        foreach (var item in el.EnumerateArray())
        {
            var s = item.GetString();
            if (!string.IsNullOrEmpty(s))
                list.Add(s);
        }
        return list.Count > 0 ? list.ToArray() : null;
    }

    private static string FormatHumanSize(long bytes)
    {
        string[] sizes = { "B", "KB", "MB", "GB", "TB" };
        double val = bytes;
        int i = 0;
        while (val >= 1024 && i < sizes.Length - 1)
        {
            val /= 1024;
            i++;
        }
        return $"{val:F1} {sizes[i]}";
    }

    private async Task<string> HandleAnalyzeJson(string repo)
    {
        try
        {
            var parts = repo.Split('/');
            if (parts.Length != 2) return JsonSerializer.Serialize(new { error = "invalid repo" });
            var job = new Job(repo, false, "main", null, null, false, false);
            var api = new HuggingFaceApi(new HttpClient(), _config.Endpoint);
            var repoInfo = await api.FetchRepoInfo(job, _config.Token, CancellationToken.None);
            var files = new List<object>();
            await foreach (var node in api.WalkTree(job, _config.Token, CancellationToken.None))
            {
                if (node.Type is "file" or "blob")
                    files.Add(new { path = node.Path, type = node.Type, size = node.Size, lfs = node.Lfs != null });
            }

            var paths = files.Cast<dynamic>().Select(f => (string)f.path).ToList();
            var type = GgufAnalyzer.DetectType(paths);
            var totalSize = files.Cast<dynamic>().Sum(f => (long)f.size);

            object? gguf = null;
            if (type == GgufAnalyzer.RepoType.Gguf)
            {
                var ggufFile = paths.FirstOrDefault(f => f.ToLower().EndsWith(".gguf") || f.ToLower().EndsWith(".ggml"));
                if (ggufFile != null)
                {
                    var isLfs = files.Cast<dynamic>().Any(f => (string)f.path == ggufFile && (bool)f.lfs);
                    var info = await FetchGgufHeader(api, job, ggufFile, isLfs);
                    if (info != null)
                    {
                        gguf = new
                        {
                            file = ggufFile,
                            version = info.Version,
                            tensors = info.TensorCount,
                            architecture = info.Architecture,
                            name = info.Name,
                            parameters = info.ParameterCount,
                            fileType = info.FileType >= 0 ? GgufAnalyzer.FileTypeName(info.FileType) : (string?)null,
                            contextLength = info.ContextLength,
                            ramBytes = (long)GgufAnalyzer.EstimateRam(info),
                        };
                    }
                }
            }

            var branch = job.Revision;
            var isDataset = job.IsDataset;
            var analyzedAt = DateTime.UtcNow;

            var refs = new List<string>();
            try
            {
                using var refHttp = new HttpClient();
                using var refResp = await refHttp.GetAsync($"{_config.Endpoint}/api/models/{repo}/branches");
                if (refResp.IsSuccessStatusCode)
                {
                    var arr = JsonSerializer.Deserialize<List<Dictionary<string, object?>>>(await refResp.Content.ReadAsStringAsync());
                    if (arr != null)
                        refs = arr
                            .Where(b => b.TryGetValue("name", out var nm) && nm != null)
                            .Select(b => b["name"]!.ToString()!)
                            .ToList();
                }
            }
            catch { }
            if (refs.Count == 0) refs.Add("main");

            var cliCommand = $"hfdownloader download {repo}";
            var cliCommandFull = cliCommand;

            return JsonSerializer.Serialize(new
            {
                repo,
                type = GgufAnalyzer.TypeName(type),
                typeDescription = GgufAnalyzer.TypeDescription(type),
                commit = repoInfo.Sha,
                fileCount = files.Count,
                totalSize = totalSize,
                totalSizeHuman = FormatHumanSize(totalSize),
                branch,
                isDataset,
                analyzedAt,
                refs,
                cliCommand,
                cliCommandFull,
                files = files.Take(200),
                gguf,
                selectableItems = type == GgufAnalyzer.RepoType.Gguf
                    ? GgufAnalyzer.BuildQuantizationTable(files.Cast<dynamic>().Select(f => ((string)f.path, (long)f.size)).Where(t => t.Item1.ToLower().EndsWith(".gguf")))
                        .Select(q => new { category = q.Category, sizeBytes = q.SizeBytes, ramBytes = q.RamBytes, quality = q.Quality, filter = q.Filter })
                        .ToList()
                    : null,
            });
        }
        catch (Exception ex) { return JsonSerializer.Serialize(new { error = ex.Message }); }
    }

    private static async Task<GgufAnalyzer.GgufInfo?> FetchGgufHeader(HuggingFaceApi api, Job job, string relPath, bool isLfs)
    {
        try
        {
            var url = isLfs ? api.LfsUrl(job, relPath) : api.RawUrl(job, relPath);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 16 * 1024 * 1024 - 1);
            using var http = new HttpClient();
            using var resp = await http.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
                return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            return GgufAnalyzer.ParseHeader(bytes);
        }
        catch
        {
            return null;
        }
    }

    private async Task HandleWebSocket(TcpClient client, Dictionary<string, string> headers)
    {
        try
        {
            var key = headers.GetValueOrDefault("sec-websocket-key", "");
            if (string.IsNullOrEmpty(key)) { await SendJsonRaw(client, 400, "{\"error\":\"missing key\"}"); return; }
            var acceptKey = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-5AB61729F09B")));
            var response = $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {acceptKey}\r\n\r\n";
            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(response));
            var clientId = _wsHub.RegisterClient(client);
            _logger.Info("WebSocket", $"Client connected: {clientId}");
            while (true)
            {
                var message = await ReadWebSocketFrame(client);
                if (message == null) break;
                try
                {
                    var data = JsonSerializer.Deserialize<Dictionary<string, object>>(message);
                    if (data?.ContainsKey("command") == true)
                    {
                        var cmd = data["command"]?.ToString();
                        if (cmd == "ping") _wsHub.SendToClient(clientId, new WsMessage { Type = WsMessageType.Pong });
                        if (cmd == "download" && data.ContainsKey("repo"))
                        {
                            var r = data["repo"]?.ToString();
                            if (r != null)
                            {
                                var job = _jobManager.CreateJob(r);
                                _wsHub.SubscribeToJob(clientId, job.Id);
                                _wsHub.SendToClient(clientId, WsMessage.JobCreated(job));
                                _logger.Debug("WebSocket", $"Download started for {r} via WS");
                            }
                        }
                    }
                }
                catch (Exception ex) { _logger.Error("WebSocket", ex, $"WS error: {ex.Message}"); }
            }
            _wsHub.UnregisterClient(clientId);
            _logger.Info("WebSocket", $"Client disconnected: {clientId}");
        }
        catch (Exception ex) { _logger.Error("WebSocket", ex, $"WS error: {ex.Message}"); }
    }

    private async Task HandleStaticFile(string path, TcpClient client)
    {
        var wwwRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "www");

        // Serve index.html for SPA routes (matching Go original)
        if (path == "/" || string.IsNullOrEmpty(path))
            path = "/index.html";

        var filePath = Path.Combine(wwwRoot, path.TrimStart('/'));

        // Check if file exists
        if (File.Exists(filePath))
        {
            var content = await File.ReadAllBytesAsync(filePath);
            var contentType = GetContentType(path);
            var resp = $"HTTP/1.1 200 OK\r\nContent-Type: {contentType}\r\nContent-Length: {content.Length}\r\nConnection: close\r\n\r\n";
            await client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(resp));
            await client.GetStream().WriteAsync(content);
        }
        else
        {
            // Fallback to index.html for SPA routing (matching Go original)
            var indexPath = Path.Combine(wwwRoot, "index.html");
            if (File.Exists(indexPath))
            {
                var content = await File.ReadAllBytesAsync(indexPath);
                var contentType = "text/html; charset=utf-8";
                var resp = $"HTTP/1.1 200 OK\r\nContent-Type: {contentType}\r\nContent-Length: {content.Length}\r\nConnection: close\r\n\r\n";
                await client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(resp));
                await client.GetStream().WriteAsync(content);
            }
            else
            {
                await SendJsonRaw(client, 404, "{\"error\":\"not found\"}");
            }
        }
    }

    private static string GetContentType(string path)
    {
        var ext = Path.GetExtension(path).ToLower();
        return ext switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "application/javascript; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".svg" => "image/svg+xml",
            _ => "application/octet-stream"
        };
    }

    private static Dictionary<string, string> ExtractHeaders(string request)
    {
        var lines = request.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrEmpty(lines[i])) break;
            var idx = lines[i].IndexOf(':');
            if (idx > 0) headers[lines[i].Substring(0, idx).Trim().ToLower()] = lines[i].Substring(idx + 1).Trim();
        }
        return headers;
    }

    private static Dictionary<string, string> ParseHttpRequest(string request)
    {
        var lines = request.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return new();
        var parts = lines[0].Split(new[] { ' ' }, 3);
        if (parts.Length < 2) return new();
        var contentLength = 0;
        for (var i = 1; i < lines.Length; i++)
        {
            var idx = lines[i].IndexOf(':');
            if (idx > 0)
            {
                var headerName = lines[i].Substring(0, idx).Trim().ToLower();
                var headerValue = lines[i].Substring(idx + 1).Trim();
                if (headerName == "content-length" && int.TryParse(headerValue, out var cl))
                    contentLength = cl;
            }
        }
        var headerEnd = request.IndexOf("\r\n\r\n");
        var body = contentLength > 0 && headerEnd >= 0
            ? request.Substring(headerEnd + 4, Math.Min(contentLength, request.Length - (headerEnd + 4)))
            : "";
        return new Dictionary<string, string> { ["method"] = parts[0], ["path"] = parts[1].Split('?')[0], ["body"] = body };
    }

    private static async Task SendJsonRaw(TcpClient client, int status, string json)
    {
        var statusText = status switch
        {
            0 => "OK",
            200 => "OK",
            201 => "Created",
            202 => "Accepted",
            204 => "No Content",
            301 => "Moved Permanently",
            400 => "Bad Request",
            401 => "Unauthorized",
            403 => "Forbidden",
            404 => "Not Found",
            409 => "Conflict",
            422 => "Unprocessable Entity",
            500 => "Internal Server Error",
            _ => "Internal Server Error",
        };
        var resp = $"HTTP/1.1 {status} {statusText}\r\nContent-Type: application/json\r\nContent-Length: {json.Length}\r\nConnection: close\r\n\r\n{json}";
        await client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(resp));
    }

    private static async Task<string?> ReadWebSocketFrame(TcpClient client)
    {
        var stream = client.GetStream();

        // Blocking read of 2-byte header. Returns null on client disconnect.
        var header = new byte[2];
        var headerRead = await ReadExactlyAsync(stream, header, 2);
        if (headerRead < 2) return null;

        var fin = (header[0] & 0x80) != 0;
        var opcode = header[0] & 0x0F;

        // Close frame - client wants to disconnect
        if (opcode == 0x8)
            return null;

        // Control frames (ping=0x9, pong=0xA) have no body beyond 125 bytes
        var masked = (header[1] & 0x80) != 0;
        long length = header[1] & 0x7F;

        if (length == 126)
        {
            var ext = new byte[2];
            if (await ReadExactlyAsync(stream, ext, 2) < 2) return null;
            length = (ext[0] << 8) | ext[1];
        }
        else if (length == 127)
        {
            var ext = new byte[8];
            if (await ReadExactlyAsync(stream, ext, 8) < 8) return null;
            length = 0;
            for (var i = 0; i < 8; i++)
                length = (length << 8) | ext[i];
        }

        // Read mask key if present (clients MUST mask)
        byte[]? maskKey = null;
        if (masked)
        {
            maskKey = new byte[4];
            if (await ReadExactlyAsync(stream, maskKey, 4) < 4) return null;
        }

        // Read payload
        var data = new byte[length];
        if (length > 0)
        {
            var payloadRead = await ReadExactlyAsync(stream, data, (int)length);
            if (payloadRead < length) return null;
        }

        // Unmask payload
        if (masked && maskKey != null)
        {
            for (var i = 0; i < data.Length; i++)
                data[i] ^= maskKey[i % 4];
        }

        // Ping frame - respond with pong (control frames have no payload)
        if (opcode == 0x9)
        {
            await SendWebSocketFrame(client, 0xA, data); // Pong
            return null; // Don't treat ping as a message
        }

        // Only return text frames (opcode 0x1); ignore others
        if (opcode != 0x1)
            return null;

        return Encoding.UTF8.GetString(data);
    }

    private static async Task<int> ReadExactlyAsync(NetworkStream stream, byte[] buffer, int count)
    {
        var total = 0;
        while (total < count)
        {
            var read = await stream.ReadAsync(buffer, total, count - total);
            if (read == 0) break;
            total += read;
        }
        return total;
    }

    private static async Task SendWebSocketFrame(TcpClient client, byte opcode, byte[] payload)
    {
        var header = new List<byte> { (byte)(0x80 | opcode) };

        if (payload.Length < 126)
        {
            header.Add((byte)payload.Length);
        }
        else if (payload.Length <= 0xFFFF)
        {
            header.Add(126);
            header.Add((byte)(payload.Length >> 8));
            header.Add((byte)(payload.Length & 0xFF));
        }
        else
        {
            header.Add(127);
            var len = (ulong)payload.Length;
            for (var i = 7; i >= 0; i--)
                header.Add((byte)((len >> (i * 8)) & 0xFF));
        }

        var stream = client.GetStream();
        await stream.WriteAsync(header.ToArray());
        if (payload.Length > 0)
            await stream.WriteAsync(payload);
        await stream.FlushAsync();
    }

    public void NotifyJobProgress(ServerJob job) { _wsHub.NotifyJobProgress(job); }
    public void Dispose() { StopAsync().Wait(); }

    private static string? ParseQueryParam(string path, string name)
    {
        var idx = path.IndexOf('?');
        if (idx < 0) return null;
        var query = path.Substring(idx + 1);
        foreach (var param in query.Split('&'))
        {
            var parts = param.Split('=', 2);
            if (parts.Length == 2 && parts[0] == name)
                return System.Web.HttpUtility.UrlDecode(parts[1]);
        }
        return null;
    }

    private static string GetDefaultCacheDir()
    {
        return HFCache.GetDefaultCacheDir();
    }
}

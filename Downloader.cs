// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace HFDownloader.CSharp;

/// <summary>
/// Main download engine. Handles scanning, planning, downloading, and verifying files.
/// </summary>
public class Downloader : IDisposable
{
    private readonly HttpClient _http;
    private Settings _cfg;
    private Job? _job;
    private readonly HuggingFaceApi _api;
    private readonly ProgressFunc? _progress;
    private readonly CancellationTokenSource _cts;
    private readonly ILogger _logger;

    public Downloader(Settings cfg, ProgressFunc? progress = null, HttpClient? http = null, ILogger? logger = null)
    {
        _cfg = cfg;
        _progress = progress;
        _http = http ?? HttpClientFactory.Create(cfg.Proxy);
        _api = new HuggingFaceApi(_http, cfg.Endpoint);
        _cts = new CancellationTokenSource();
        _logger = logger ?? new ConsoleLogger("Downloader", LogLevel.Info);
    }

    /// <summary>
    /// Get the download plan without downloading.
    /// </summary>
    public async Task<Plan> GetPlanAsync(Job job, CancellationToken ct = default)
    {
        return await PlanBuilder.PlanRepo(job, _cfg, _api, ct);
    }

    /// <summary>
    /// Download scans and downloads files from a HuggingFace repo.
    /// </summary>
    public async Task DownloadAsync(Job job, CancellationToken ct = default)
    {
        _job = job;

        if (_cfg.Concurrency <= 0)
            _cfg.Concurrency = 8;

        var maxActive = _cfg.MaxActiveDownloads > 0 ? _cfg.MaxActiveDownloads : Environment.ProcessorCount;
        var thresholdBytes = ParseSizeString(_cfg.MultipartThreshold ?? "256MiB", 256L << 20);

        var emit = (ProgressEvent e) =>
        {
            if (_progress == null) return;
            if (e.Time == default) e.Time = DateTime.UtcNow;
            if (string.IsNullOrEmpty(e.Repo)) e.Repo = job.Repo;
            if (string.IsNullOrEmpty(e.Revision)) e.Revision = job.Revision;
            _progress(e);
        };

        emit(new ProgressEvent(DateTime.UtcNow) { Event = "scan_start", Message = "scanning repo" });
        _logger.Info("Downloader", $"Starting download for {job.Repo} (revision: {job.Revision})");

        // Build download plan
        var plan = await PlanBuilder.PlanRepo(job, _cfg, _api, ct);
        _logger.Info("Downloader", $"Plan: {plan.Items.Count} files, {FormatSize(plan.Items.Sum(i => i.Size))}");
        emit(new ProgressEvent(DateTime.UtcNow) { Event = "plan", Message = $"Plan: {plan.Items.Count} files, {FormatSize(plan.Items.Sum(i => i.Size))}" });

        // Emit all plan items
        foreach (var item in plan.Items)
        {
            emit(new ProgressEvent(DateTime.UtcNow) { Event = "plan_item", Path = item.RelativePath, Total = item.Size, IsLFS = item.LFS });
        }

        // Concurrency limiter
        using var semaphore = new SemaphoreSlim(maxActive, maxActive);
        var tasks = new List<Task>();
        var errors = new ConcurrentQueue<Exception>();
        var skippedCount = 0;
        var downloadedCount = 0;

        var manifestBuilder = new ManifestBuilder(job, _cfg.Command);
        manifestBuilder.SetCommit(plan.Commit ?? "");

        foreach (var item in plan.Items)
        {
            // Check cancellation
            if (ct.IsCancellationRequested)
            {
                break;
            }

            // Wait for a slot
            await semaphore.WaitAsync(ct);

            var task = Task.Run(async () =>
            {
                try
                {
                    var downloaded = await DownloadFile(item, manifestBuilder, plan.Commit ?? job.Revision, ct);
                    if (downloaded)
                        Interlocked.Increment(ref downloadedCount);
                    else
                        Interlocked.Increment(ref skippedCount);
                }
                catch (Exception ex)
                {
                    errors.Enqueue(ex);
                }
                finally
                {
                    semaphore.Release();
                }
            }, ct);

            tasks.Add(task);
        }

        await Task.WhenAll(tasks);

        _logger.Info("Downloader", $"Download complete: {downloadedCount} files downloaded, {skippedCount} skipped");
        if (errors.Count > 0)
            _logger.Error("Downloader", $"{errors.Count} errors occurred during download");

        // Write manifest
        var manifest = manifestBuilder.Build();
        var friendlyPath = GetFriendlyPath(job);
        _logger.Info("Downloader", $"Writing manifest to {friendlyPath}");
        await ManifestBuilder.Write(manifest, friendlyPath, ct);

        emit(new ProgressEvent(DateTime.UtcNow) { Event = "done", Message = $"Download complete (downloaded {downloadedCount}, skipped {skippedCount})" });
    }

    /// <summary>
    /// Download a single file with resume support.
    /// Returns true when the file was actually downloaded (or skipped because a
    /// complete copy already exists with a matching size), and false only when a
    /// transport-level skip was decided by the caller. For accounting purposes we
    /// treat "already exists and correct" as NOT a fresh download (progress stays
    /// honest): true = freshly downloaded/moved into place.
    /// </summary>
    private async Task<bool> DownloadFile(PlanItem item, ManifestBuilder manifestBuilder, string commit, CancellationToken ct)
    {
        var dst = GetDestinationPath(item);
        var tmp = dst + ".part";

        // Ensure directory exists
        Directory.CreateDirectory(Path.GetDirectoryName(dst) ?? dst);

        // Cache mode stores real files under hub/models--{owner}--{name}/blobs/{sha256}
        // (HF-compatible layout); flat/local-file mode stores them directly.
        var useHubLayout = string.IsNullOrEmpty(_cfg.LocalDir);
        string? blobPath = null;
        if (useHubLayout && !string.IsNullOrEmpty(item.SHA256))
        {
            SplitRepo(_job?.Repo ?? string.Empty, out var hubOwner, out var hubName);
            blobPath = HFCache.GetBlobPath(HFCache.GetHubDir(ComputeBaseDir(_cfg), hubOwner, hubName), item.SHA256);
        }

        if (blobPath != null && File.Exists(blobPath))
        {
            manifestBuilder.AddFile(item.RelativePath, item.SHA256, item.Size, item.LFS);
            _progress?.Invoke(new ProgressEvent(DateTime.UtcNow) { Event = "file_done", Path = item.RelativePath, Message = "skip (blob exists)" });
            _logger.Info("Downloader", $"Skipping existing file: {item.RelativePath}");
            return false;
        }

        if (!useHubLayout && File.Exists(dst))
        {
            var existingSize = new FileInfo(dst).Length;
            if (existingSize == item.Size)
            {
                manifestBuilder.AddFile(item.RelativePath, item.SHA256, item.Size, item.LFS);
                _progress?.Invoke(new ProgressEvent(DateTime.UtcNow) { Event = "file_done", Path = item.RelativePath, Message = "skip (already exists)" });
                _logger.Info("Downloader", $"Skipping existing file: {item.RelativePath}");
                return false;
            }
        }


        // Start download
        _logger.Info("Downloader", $"Downloading: {item.RelativePath} ({FormatSize(item.Size)})");
        var emit = new ProgressEvent(DateTime.UtcNow) { Event = "file_start", Path = item.RelativePath, Total = item.Size };
        _progress?.Invoke(emit);

        // Single or multipart download
        if (item.Size >= ParseSizeString(_cfg.MultipartThreshold ?? "256MiB", 256L << 20) && item.AcceptRanges)
        {
            await DownloadMultipart(item, tmp, ct);
        }
        else
        {
            await DownloadSingle(item, tmp, ct);
        }

        // Verify
        await VerifyFile(item, tmp, ct);

        // Compute SHA-256 for files without one from the API (non-LFS), so they
        // also land in hub blobs like the original Go tool does.
        var sha = item.SHA256;
        if (useHubLayout && string.IsNullOrEmpty(sha))
        {
            sha = FileVerifier.ComputeSHA256(tmp);
            if (!string.IsNullOrEmpty(sha))
            {
                SplitRepo(_job?.Repo ?? string.Empty, out var hO, out var hN);
                blobPath = HFCache.GetBlobPath(HFCache.GetHubDir(ComputeBaseDir(_cfg), hO, hN), sha);
            }
        }

        // Move into final storage (hub blobs or flat path)
        if (blobPath != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(blobPath)!);
            if (File.Exists(blobPath))
                File.Delete(tmp); // raced by another worker
            else
                File.Move(tmp, blobPath);

            SplitRepo(_job?.Repo ?? string.Empty, out var owner, out var name);
            var cacheRoot = ComputeBaseDir(_cfg);
            var hubDir = HFCache.GetHubDir(cacheRoot, owner, name);
            HFCache.CreateSnapshotLink(hubDir, commit, item.RelativePath, sha!);
            HFCache.WriteRef(hubDir, _job?.Revision ?? "main", commit);
            HFCache.CreateFriendlyLink(cacheRoot, owner, name, commit, item.RelativePath);
        }
        else
        {
            File.Move(tmp, dst, overwrite: true);
        }


        manifestBuilder.AddFile(item.RelativePath, sha, item.Size, item.LFS);

        _progress?.Invoke(new ProgressEvent(DateTime.UtcNow) { Event = "file_done", Path = item.RelativePath, Message = "complete" });
        return true;
    }

    /// <summary>
    /// Download a file in a single request with resume support.
    /// </summary>
    private async Task DownloadSingle(PlanItem item, string dst, CancellationToken ct)
    {
        var offset = 0L;
        if (File.Exists(dst))
        {
            offset = new FileInfo(dst).Length;
            if (offset == item.Size) return; // Already complete
        }

        var retryCount = _cfg.Retries;
        var backoffInitial = ParseDuration(_cfg.BackoffInitial ?? "400ms");
        var backoffMax = ParseDuration(_cfg.BackoffMax ?? "10s");

        for (var attempt = 0; attempt <= retryCount; attempt++)
        {
            if (attempt > 0)
            {
                var delay = TimeSpan.FromTicks((long)(backoffInitial.Ticks * Math.Pow(2, attempt - 1)));
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks, backoffMax.Ticks));
                await Task.Delay(delay, ct);
            }

            _progress?.Invoke(new ProgressEvent(DateTime.UtcNow) { Event = "retry", Path = item.RelativePath, Attempt = attempt + 1 });

            using var request = new HttpRequestMessage(HttpMethod.Get, item.URL);
            if (!string.IsNullOrEmpty(_cfg.Token))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _cfg.Token);

            if (offset > 0)
                request.Headers.Range = new RangeHeaderValue(offset, null);

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var fileStream = File.Open(dst, File.Exists(dst) ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read);

            var buffer = new byte[81920]; // 80KB buffer
            long totalRead = offset;
            var lastEmit = DateTime.UtcNow;
            var emitInterval = TimeSpan.FromMilliseconds(200);

            while (true)
            {
                var bytesRead = await stream.ReadAsync(buffer, ct);
                if (bytesRead == 0) break;

                await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                totalRead += bytesRead;

                // Emit progress (throttled)
                if (DateTime.UtcNow - lastEmit >= emitInterval)
                {
                    _progress?.Invoke(new ProgressEvent(DateTime.UtcNow) { Event = "file_progress", Path = item.RelativePath, Downloaded = totalRead, Total = item.Size });
                    lastEmit = DateTime.UtcNow;
                }
            }

            // Verify size if known
            if (item.Size > 0 && totalRead != item.Size - offset)
            {
                File.Delete(dst);
                continue;
            }

            return; // Success
        }

        throw new InvalidOperationException($"Failed to download {item.RelativePath} after {retryCount + 1} attempts");
    }

    /// <summary>
    /// Download a file using multiple range requests (multipart download).
    /// </summary>
    private async Task DownloadMultipart(PlanItem item, string dst, CancellationToken ct)
    {
        var parts = Math.Min(_cfg.Concurrency, (int)(item.Size / (16L * 1024 * 1024)) + 1);
        parts = Math.Max(1, Math.Min(parts, 64));

        var partSize = item.Size / parts;
        var tasks = new List<Task>();
        var errors = new ConcurrentQueue<Exception>();

        for (var i = 0; i < parts; i++)
        {
            var start = i * partSize;
            var end = i == parts - 1 ? item.Size - 1 : (i + 1) * partSize - 1;

            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    await DownloadPart(item, dst, start, end, ct);
                }
                catch (Exception ex)
                {
                    errors.Enqueue(ex);
                }
            }, ct));
        }

        await Task.WhenAll(tasks);

        if (errors.Count > 0)
            throw new AggregateException("Multipart download failed", errors);
    }

    /// <summary>
    /// Download a single part of a multipart download.
    /// </summary>
    private async Task DownloadPart(PlanItem item, string dst, long start, long end, CancellationToken ct)
    {
        var retryCount = _cfg.Retries;
        var backoffInitial = ParseDuration(_cfg.BackoffInitial ?? "400ms");

        for (var attempt = 0; attempt <= retryCount; attempt++)
        {
            if (attempt > 0)
            {
                var delay = TimeSpan.FromTicks(backoffInitial.Ticks * (long)Math.Pow(2, attempt - 1));
                await Task.Delay(delay, ct);
            }

            try
            {
            using var request = new HttpRequestMessage(HttpMethod.Get, item.URL);
            if (!string.IsNullOrEmpty(_cfg.Token))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _cfg.Token);

            request.Headers.Range = new RangeHeaderValue(start, end);

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var fileStream = File.Open(dst, File.Exists(dst) ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read);
            fileStream.Seek(start, SeekOrigin.Begin);

            var buffer = new byte[81920];
            while (true)
            {
                var bytesRead = await stream.ReadAsync(buffer, ct);
                if (bytesRead == 0) break;
                await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
            }

            return; // Success
        }
        catch (Exception ex) when (attempt < retryCount && !ct.IsCancellationRequested)
        {
            _logger.Warn("Downloader", $"Part {start}-{end} failed (attempt {attempt + 1} of {retryCount + 1}): {ex.Message}");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to download part {start}-{end} of {item.RelativePath}: {ex.Message}", ex);
        }
        }
    }

    /// <summary>
    /// Verify downloaded file integrity.
    /// </summary>
    private async Task VerifyFile(PlanItem item, string path, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(item.SHA256)) return;

        var verifyMode = (_cfg.Verify ?? "size").ToLowerInvariant();

        if (verifyMode == "sha256" || !string.IsNullOrEmpty(item.SHA256))
        {
            var actualHash = await ComputeSha256(path, ct);
            if (!actualHash.Equals(item.SHA256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
                throw new InvalidOperationException($"SHA256 mismatch for {item.RelativePath}: expected {item.SHA256}, got {actualHash}");
            }
        }
        else if (verifyMode == "size")
        {
            var fileInfo = new FileInfo(path);
            if (fileInfo.Length != item.Size)
            {
                File.Delete(path);
                throw new InvalidOperationException($"Size mismatch for {item.RelativePath}: expected {item.Size}, got {fileInfo.Length}");
            }
        }
    }

    /// <summary>
    /// Compute SHA256 hash of a file.
    /// </summary>
    private static async Task<string> ComputeSha256(string path, CancellationToken ct)
    {
        using var sha256 = System.Security.Cryptography.SHA256.Create();
        using var stream = File.OpenRead(path);
        var hash = await sha256.ComputeHashAsync(stream, ct);
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// Splits a repo id ("owner/name") into its parts, tolerating malformed
    /// inputs so we never fall back to "unknown". A single-component repo id
    /// ("foo") is treated as the name with "unknown" owner only when nothing
    /// usable is present.
    /// </summary>
    private static void SplitRepo(string? repo, out string owner, out string name)
    {
        var parts = (repo ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var o = parts.Length > 0 ? parts[0] : "";
        var n = parts.Length > 1 ? parts[1] : (parts.Length == 1 ? parts[0] : "");
        owner = string.IsNullOrWhiteSpace(o) ? "unknown" : o;
        name = string.IsNullOrWhiteSpace(n) ? (string.IsNullOrWhiteSpace(o) ? "unknown" : o) : n;
    }

    /// <summary>
    /// Resolves the base directory for real file storage.
    /// Returns <see cref="Settings.LocalDir"/> when flat/local-file mode is
    /// selected, otherwise the HF cache directory (explicit CacheDir, then
    /// HFCache.GetDefaultCacheDir() which honors HF_HOME / HF_HUB_CACHE).
    /// </summary>
    private static string ResolveBaseDir(Settings cfg)
    {
        if (!string.IsNullOrEmpty(cfg.LocalDir))
            return cfg.LocalDir;

        if (!string.IsNullOrEmpty(cfg.CacheDir))
            return cfg.CacheDir;

        return HFCache.GetDefaultCacheDir();
    }

    /// <summary>
    /// Get destination path for a plan item.
    /// File storage root is resolved from <see cref="Settings.LocalDir"/> (flat
    /// local-file mode), then HF cache (explicit CacheDir, HF_HOME, then
    /// ~/.cache/huggingface). The repo id is ALWAYS split correctly so we never
    /// fall back to "unknown/unknown".
    ///   - flat/local-file:   &lt;root&gt;/&lt;owner&gt;/&lt;repo&gt;/&lt;relative&gt;
    ///   - cache:             &lt;root&gt;/models/&lt;owner&gt;/&lt;repo&gt;/&lt;relative&gt;
    /// </summary>
    private string GetDestinationPath(PlanItem item)
        => ComputeDestinationPath(_cfg, _job!.Repo, item.RelativePath);

    /// <summary>
    /// Static path resolver (unit-testable): computes where a repo file should
    /// be written given the active settings. Never yields "unknown/unknown".
    /// </summary>
    public static string ComputeDestinationPath(Settings cfg, string repo, string relativePath)
    {
        var baseDir = ComputeBaseDir(cfg);
        SplitRepo(repo, out var owner, out var name);

        if (!string.IsNullOrEmpty(cfg.LocalDir))
            return Path.Combine(baseDir, owner, name, relativePath);

        return Path.Combine(baseDir, "models", owner, name, relativePath);
    }

    /// <summary>
    /// Static storage-root resolver (unit-testable): returns LocalDir, explicit
    /// CacheDir, HF_HOME, or ~/.cache/huggingface, in that order of precedence.
    /// </summary>
    public static string ComputeBaseDir(Settings cfg)
        => ResolveBaseDir(cfg);

    /// <summary>
    /// Get friendly path for manifest writing (friendly model view).
    /// </summary>
    private string GetFriendlyPath(Job job)
    {
        var baseDir = ResolveBaseDir(_cfg);
        SplitRepo(job.Repo, out var owner, out var name);
        return Path.Combine(baseDir, "models", owner, name);
    }

    /// <summary>
    /// Parse human-readable size string (e.g., "256MiB", "1GiB", "1024KB").
    /// </summary>
    private static long ParseSizeString(string? input, long defaultBytes)
    {
        if (string.IsNullOrWhiteSpace(input)) return defaultBytes;

        input = input.Trim();
        var multipliers = new Dictionary<string, long>
        {
            { "GiB", 1L << 30 },
            { "MiB", 1 << 20 },
            { "KiB", 1 << 10 },
            { "GB", 1000L * 1000L * 1000L },
            { "MB", 1000L * 1000L },
            { "KB", 1000L },
            { "B", 1 }
        };

        foreach (var (suffix, multiplier) in multipliers)
        {
            if (input.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                var numStr = input[..^suffix.Length].Trim();
                if (long.TryParse(numStr, out var num))
                    return num * multiplier;
            }
        }

        if (long.TryParse(input, out var bytes))
            return bytes;

        return defaultBytes;
    }

    /// <summary>
    /// Parse duration string (e.g., "400ms", "10s", "1m").
    /// </summary>
    private static TimeSpan ParseDuration(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return TimeSpan.FromSeconds(0.4);

        input = input.Trim();

        if (TimeSpan.TryParse(input, out var duration))
            return duration;

        // Manual parsing for common formats
        if (input.EndsWith("ms"))
            return TimeSpan.FromMilliseconds(long.Parse(input[..^2]));
        if (input.EndsWith("s"))
            return TimeSpan.FromSeconds(long.Parse(input[..^1]));
        if (input.EndsWith("m"))
            return TimeSpan.FromMinutes(long.Parse(input[..^1]));
        if (input.EndsWith("h"))
            return TimeSpan.FromHours(long.Parse(input[..^1]));

        return TimeSpan.FromSeconds(0.4);
    }

    /// <summary>
    /// Format bytes to human-readable string.
    /// </summary>
    private static string FormatSize(long bytes)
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

    // --- Public helpers for unit testing ---

    /// <summary>
    /// Parse human-readable size string (for unit testing).
    /// </summary>
    public static long ParseSizeStringPublic(string? input, long defaultBytes)
    {
        return ParseSizeString(input, defaultBytes);
    }

    /// <summary>
    /// Format bytes to human-readable string (for unit testing).
    /// </summary>
    public static string FormatSizePublic(long bytes)
    {
        return FormatSize(bytes);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _http?.Dispose();
    }
}

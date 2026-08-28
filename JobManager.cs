// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace HFDownloader.CSharp;

/// <summary>
/// Job status enumeration matching the Go implementation.
/// </summary>
public enum JobStatus
{
    Pending,
    Downloading,
    Paused,
    Complete,
    Failed,
    Cancelled,
    Dismissed
}

/// <summary>
/// Represents a download job managed by the server.
/// Mirrors Go's job struct with proper serialization.
/// </summary>
public class ServerJob
{
    /// <summary>Unique job identifier.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    /// <summary>Current job status.</summary>
    public JobStatus Status { get; set; } = JobStatus.Pending;

    /// <summary>Repository to download (e.g., "TheBloke/Mistral-7B-Instruct-v0.2-GGUF").</summary>
    public string Repo { get; set; } = string.Empty;

    /// <summary>Revision/branch/tag.</summary>
    public string Revision { get; set; } = "main";

    /// <summary>Whether this is a dataset.</summary>
    public bool IsDataset { get; set; }

    /// <summary>File filters.</summary>
    public string[]? Filters { get; set; }

    /// <summary>File excludes.</summary>
    public string[]? Excludes { get; set; }

    /// <summary>Use exact matching.</summary>
    public bool ExactMatch { get; set; }

    /// <summary>Download progress (0-100).</summary>
    public double Progress { get; set; }

    /// <summary>Bytes downloaded so far.</summary>
    public long BytesDownloaded { get; set; }

    /// <summary>Total bytes to download.</summary>
    public long TotalBytes { get; set; }

    /// <summary>Current file being downloaded.</summary>
    public string? CurrentFile { get; set; }

    /// <summary>Error message if failed.</summary>
    public string? Error { get; set; }

    /// <summary>When the job was created.</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>When the job started downloading.</summary>
    public DateTime? StartedAt { get; set; }

    /// <summary>When the job completed or failed.</summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>Last progress update timestamp.</summary>
    public DateTime LastProgressUpdate { get; set; } = DateTime.UtcNow;

    /// <summary>Client IDs subscribed to this job's progress.</summary>
    public HashSet<string> Subscribers { get; set; } = new();

    /// <summary>Server reference for progress notifications.</summary>
    private Server? _server;

    /// <summary>Cache directory for output path.</summary>
    public string? CacheDir { get; set; }

    /// <summary>Sets the server reference for progress notifications.</summary>
    public void SetServer(Server server) { _server = server; }

    /// <summary>Downloads the job using the Downloader engine.</summary>
    public async Task RunAsync(ServerConfig config, Server server, CancellationToken ct)
    {
        _server = server;
        Status = JobStatus.Downloading;
        StartedAt = DateTime.UtcNow;
        LastProgressUpdate = DateTime.UtcNow;

        // Create the actual download job
        var job = new Job(Repo, IsDataset, Revision, Filters, Excludes, ExactMatch, false);

        // Create settings from server config
        var settings = new Settings
        {
            CacheDir = config.LocalDir ?? config.CacheDir,
            Concurrency = config.Concurrency,
            MaxActiveDownloads = config.MaxActive,
            MultipartThreshold = config.MultipartThreshold,
            Verify = config.Verify,
            Retries = config.Retries,
            Token = config.Token,
            Endpoint = config.Endpoint,
            Proxy = config.Proxy,
        };

        var downloader = new Downloader(settings, OnProgress);

        try
        {
            await downloader.DownloadAsync(job, ct);
            Status = JobStatus.Complete;
            Progress = 100;
            CompletedAt = DateTime.UtcNow;
        }
        catch (OperationCanceledException)
        {
            Status = JobStatus.Cancelled;
            CompletedAt = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            Status = JobStatus.Failed;
            Error = ex.Message;
            CompletedAt = DateTime.UtcNow;
        }
        finally
        {
            downloader.Dispose();
        }
    }

    private void OnProgress(ProgressEvent e)
    {
        LastProgressUpdate = DateTime.UtcNow;

        switch (e.Event)
        {
            case "plan":
                // Parse total size from plan message
                if (e.Message != null)
                {
                    var parts = e.Message.Split(',');
                    foreach (var part in parts)
                    {
                        if (part.Contains("Plan:"))
                        {
                            // Plan message format: "Plan: X files, Y.Y GB"
                            var sizePart = part.Split(':')[1].Trim();
                            var sizeMatch = System.Text.RegularExpressions.Regex.Match(sizePart, @"([\d.]+)\s*(\w+)");
                            if (sizeMatch.Success)
                            {
                                var bytes = ParseHumanSize(sizeMatch.Groups[1].Value, sizeMatch.Groups[2].Value);
                                TotalBytes = bytes;
                            }
                        }
                    }
                }
                break;

            case "file_start":
                CurrentFile = e.Path;
                break;

            case "file_progress":
                if (TotalBytes > 0)
                {
                    BytesDownloaded = e.Downloaded;
                    Progress = TotalBytes > 0 ? (double)e.Downloaded / TotalBytes * 100 : 0;
                }
                else
                {
                    BytesDownloaded += e.Bytes;
                    Progress = 0; // Unknown total
                }
                break;

            case "file_done":
                // File completed, progress will be updated by next file or done event
                break;

            case "done":
                Progress = 100;
                break;

            case "error":
                Error = e.Message;
                break;
        }

        // Notify WebSocket subscribers
        _server?.NotifyJobProgress(this);
    }

    private static long ParseHumanSize(string value, string unit)
    {
        if (double.TryParse(value, out var num))
        {
            return unit.ToLower() switch
            {
                "b" => (long)num,
                "kb" => (long)(num * 1024),
                "mb" => (long)(num * 1024 * 1024),
                "gb" => (long)(num * 1024 * 1024 * 1024),
                "tb" => (long)(num * 1024 * 1024 * 1024 * 1024),
                _ => 0
            };
        }
        return 0;
    }

    /// <summary>
    /// Converts the job to a JSON-serializable dictionary matching Go format.
    /// </summary>
    public Dictionary<string, object?> ToDictionary()
    {
        var progressDict = new Dictionary<string, object?>
        {
            ["totalFiles"] = 0, // Will be updated when plan is received
            ["completedFiles"] = 0,
            ["totalBytes"] = TotalBytes,
            ["downloadedBytes"] = BytesDownloaded,
            ["bytesPerSecond"] = 0,
        };

        var statusStr = Status switch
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

        var dict = new Dictionary<string, object?>
        {
            ["id"] = Id,
            ["status"] = statusStr,
            ["repo"] = Repo,
            ["revision"] = Revision,
            ["outputDir"] = CacheDir ?? "./Models",
            ["progress"] = progressDict,
            ["createdAt"] = CreatedAt.ToString("o"),
        };

        if (StartedAt.HasValue)
            dict["startedAt"] = StartedAt.Value.ToString("o");
        if (CompletedAt.HasValue)
            dict["completedAt"] = CompletedAt.Value.ToString("o");
        if (!string.IsNullOrEmpty(Error))
            dict["error"] = Error;

        return dict;
    }
}

/// <summary>
/// Manages all download jobs with thread-safe operations.
/// Mirrors Go's JobManager.
/// </summary>
public class JobManager
{
    private readonly Dictionary<string, ServerJob> _jobs = new();
    private readonly object _lock = new();
    private readonly ServerConfig _config;
    private readonly Server _server;
    private CancellationTokenSource? _cts;
    private readonly List<Task> _runningTasks = new();

    public JobManager(ServerConfig config, Server server)
    {
        _config = config;
        _server = server;
    }

    /// <summary>
    /// Starts the job manager and all background processing.
    /// </summary>
    public void Start()
    {
        _cts = new CancellationTokenSource();
    }

    /// <summary>
    /// Stops the job manager and cancels all jobs.
    /// </summary>
    public void Stop()
    {
        _cts?.Cancel();
        foreach (var job in _jobs.Values)
        {
            if (job.Status == JobStatus.Downloading)
            {
                job.Status = JobStatus.Cancelled;
            }
        }
        _cts?.Dispose();
        _cts = null;
    }

    /// <summary>
    /// Creates a new download job and starts it asynchronously.
    /// </summary>
    public ServerJob CreateJob(string repo, string? revision = null, bool isDataset = false,
        string[]? filters = null, string[]? excludes = null, bool exactMatch = false)
    {
        var job = new ServerJob
        {
            Repo = repo,
            Revision = revision ?? "main",
            IsDataset = isDataset,
            Filters = filters,
            Excludes = excludes,
            ExactMatch = exactMatch,
            Status = JobStatus.Pending,
            CacheDir = _config.CacheDir ?? "./Models",
        };

        lock (_lock)
        {
            _jobs[job.Id] = job;
        }

        // Start the download in background
        var task = Task.Run(() => job.RunAsync(_config, _server, _cts?.Token ?? CancellationToken.None));
        lock (_runningTasks)
        {
            _runningTasks.Add(task);
            task.ContinueWith(t =>
            {
                lock (_runningTasks)
                {
                    _runningTasks.Remove(t);
                }
            });
        }

        return job;
    }

    /// <summary>
    /// Gets a job by ID.
    /// </summary>
    public ServerJob? GetJob(string id)
    {
        lock (_lock)
        {
            _jobs.TryGetValue(id, out var job);
            return job;
        }
    }

    /// <summary>
    /// Lists all jobs.
    /// </summary>
    public List<ServerJob> ListJobs()
    {
        lock (_lock)
        {
            return _jobs.Values.ToList();
        }
    }

    /// <summary>
    /// Cancels a job by ID.
    /// </summary>
    public bool CancelJob(string id)
    {
        var job = GetJob(id);
        if (job == null)
            return false;

        lock (_lock)
        {
            if (job.Status == JobStatus.Downloading)
            {
                job.Status = JobStatus.Cancelled;
                job.CompletedAt = DateTime.UtcNow;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Pauses a job by ID.
    /// </summary>
    public bool PauseJob(string id)
    {
        var job = GetJob(id);
        if (job == null)
            return false;

        lock (_lock)
        {
            if (job.Status == JobStatus.Downloading)
            {
                job.Status = JobStatus.Paused;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Resumes a paused job by ID.
    /// </summary>
    public bool ResumeJob(string id)
    {
        var job = GetJob(id);
        if (job == null)
            return false;

        lock (_lock)
        {
            if (job.Status == JobStatus.Paused)
            {
                job.Status = JobStatus.Downloading;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Dismisses a completed/failed job (marks as dismissed).
    /// </summary>
    public bool DismissJob(string id)
    {
        var job = GetJob(id);
        if (job == null)
            return false;

        lock (_lock)
        {
            if (job.Status is JobStatus.Complete or JobStatus.Failed or JobStatus.Cancelled)
            {
                job.Status = JobStatus.Dismissed;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Gets the number of active (downloading) jobs.
    /// </summary>
    public int ActiveJobCount
    {
        get
        {
            lock (_lock)
            {
                return _jobs.Values.Count(j => j.Status == JobStatus.Downloading);
            }
        }
    }

    /// <summary>
    /// Gets the total number of jobs.
    /// </summary>
    public int TotalJobs
    {
        get
        {
            lock (_lock)
            {
                return _jobs.Count;
            }
        }
    }
}

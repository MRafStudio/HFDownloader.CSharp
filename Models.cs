// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

namespace HFDownloader.CSharp;

/// <summary>
/// Job defines what to download from the HuggingFace Hub.
/// A Job specifies the repository, revision, and optional filters for selecting
/// which files to download. The Repo field is required and must be in
/// "owner/name" format (e.g., "TheBloke/Mistral-7B-Instruct-v0.2-GGUF").
/// </summary>
public record Job(
    string Repo,                    // Required: "owner/name" format
    bool IsDataset = false,         // True if downloading a dataset instead of a model
    string Revision = "main",       // Branch, tag, or commit SHA
    string[]? Filters = null,       // Case-insensitive substrings to match file names
    string[]? Excludes = null,      // Patterns to exclude from download
    bool ExactMatch = false,        // If true, match whole segments instead of substrings
    bool AppendFilterSubdir = false // Put matched files in subdirectory named after filter
)
{
    public Job() : this(string.Empty) { }

    public Job(string repo) : this(repo, false, "main", null, null, false, false)
    {
        if (string.IsNullOrWhiteSpace(repo))
            throw new ArgumentException("Repo cannot be null or empty.", nameof(repo));
    }
}

/// <summary>
/// ProxyConfig configures HTTP/HTTPS/SOCKS5 proxy settings for downloads.
/// </summary>
public record ProxyConfig(
    string? Url = null,
    string? Username = null,
    string? Password = null,
    bool NoEnvProxy = false
);

/// <summary>
/// Settings configures download behavior. All fields have sensible defaults.
/// </summary>
public class Settings
{
    public string? CacheDir { get; set; }              // HF cache root (default: ~/.cache/huggingface)
    public string? LocalDir { get; set; }              // Flat/local-file mode: write real files here (<LocalDir>/<owner>/<repo>/...)
    public string? StaleTimeout { get; set; } = "5m";  // Duration for stale download detection
    public string? OutputDir { get; set; }              // DEPRECATED: use CacheDir instead
    public int Concurrency { get; set; } = 8;           // Parallel HTTP connections per file
    public int MaxActiveDownloads { get; set; } = 0;    // Max simultaneous file downloads (0 = GOMAXPROCS)
    public string? MultipartThreshold { get; set; } = "256MiB"; // Min file size for multipart downloads
    public string? Verify { get; set; } = "size";       // "none", "size", "etag", "sha256"
    public int Retries { get; set; } = 4;               // Max retry attempts per HTTP request
    public string? BackoffInitial { get; set; } = "400ms"; // Initial retry delay
    public string? BackoffMax { get; set; } = "10s";    // Max retry delay
    public string? Token { get; set; }                  // HF access token for private repos
    public string? Endpoint { get; set; }               // Custom HF endpoint (default: https://huggingface.co)
    public bool NoManifest { get; set; }                // Skip writing hfd.yaml manifest
    public bool NoFriendlyView { get; set; }            // Skip creating friendly view symlinks
    public string? Command { get; set; }                // CLI command string (for manifest)
    public ProxyConfig? Proxy { get; set; }             // Proxy configuration

    public static Settings Default() => new();
    public static Settings BuildHFCache() => new();
}

/// <summary>
/// ProgressEvent represents a progress update during download.
/// Events are emitted throughout the download process.
/// </summary>
public class ProgressEvent
{
    public DateTime Time { get; set; }
    public string Level { get; set; } = "info";
    public string Event { get; set; } = "";
    public string? Repo { get; set; }
    public string? Revision { get; set; }
    public string? Path { get; set; }
    public long Bytes { get; set; }
    public long Total { get; set; }
    public long Downloaded { get; set; }
    public int Attempt { get; set; }
    public string? Message { get; set; }
    public bool IsLFS { get; set; }

    public ProgressEvent(DateTime time, string? repo = null, string? revision = null, string? path = null, long bytes = 0, long total = 0, long downloaded = 0, int attempt = 0, string? message = null, bool isLFS = false, string? @event = null)
    {
        Time = time;
        Event = @event ?? "";
        Repo = repo;
        Revision = revision;
        Path = path;
        Bytes = bytes;
        Total = total;
        Downloaded = downloaded;
        Attempt = attempt;
        Message = message;
        IsLFS = isLFS;
    }

    public override string ToString()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"[{Time:O}] [{Level,-5}] {Event}");
        if (!string.IsNullOrEmpty(Path))
            sb.Append($" | {Path}");
        if (Total > 0)
        {
            var pct = Total > 0 ? (Downloaded * 100.0 / Total).ToString("F1") : "0.0";
            sb.Append($" | {Downloaded}/{Total} ({pct}%)");
        }
        if (!string.IsNullOrEmpty(Message))
            sb.Append($" | {Message}");
        return sb.ToString();
    }
}

/// <summary>
/// ProgressFunc is a callback for receiving progress events.
/// </summary>
public delegate void ProgressFunc(ProgressEvent e);

/// <summary>
/// PlanItem represents a single file in the download plan.
/// </summary>
public record PlanItem(
    string RelativePath,
    string URL,
    bool LFS,
    string? SHA256 = null,
    long Size = 0,
    bool AcceptRanges = false,
    string? Subdir = null
);

/// <summary>
/// Plan contains the list of files to download.
/// </summary>
public record Plan(
    IReadOnlyList<PlanItem> Items,
    string? Commit = null
);

/// <summary>
/// DownloadManifest captures the complete record of a download job.
/// </summary>
public class DownloadManifest
{
    public string Version { get; set; } = "1.0";
    public string Type { get; set; } = "model";
    public string Repo { get; set; } = "";
    public string Branch { get; set; } = "main";
    public string? Commit { get; set; }
    public string? RepoPath { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? Command { get; set; }
    public long TotalSize { get; set; }
    public int TotalFiles { get; set; }
    public List<ManifestFile>? Files { get; set; }

    public DownloadManifest()
    {
        Files = new List<ManifestFile>();
    }
}

/// <summary>
/// ManifestFile represents a single file in the manifest.
/// </summary>
public record ManifestFile(
    string Name,
    string Blob,
    long Size,
    bool LFS
);

/// <summary>
/// ManifestBuilder helps construct a manifest during download.
/// </summary>
public class ManifestBuilder
{
    private DownloadManifest? _manifest;
    private readonly DateTime _startTime;

    public ManifestBuilder(Job job, string? command = null)
    {
        _startTime = DateTime.UtcNow;
        var repoType = job.IsDataset ? "dataset" : "model";
        var branch = string.IsNullOrWhiteSpace(job.Revision) ? "main" : job.Revision;
        var repoPath = $"hub/{(job.IsDataset ? "datasets" : "models")}--{job.Repo.Replace("/", "--")}";

        _manifest = new DownloadManifest
        {
            Version = "1.0",
            Type = repoType,
            Repo = job.Repo,
            Branch = branch,
            RepoPath = repoPath,
            StartedAt = _startTime,
            Command = command,
            Files = new List<ManifestFile>()
        };
    }

    public void SetCommit(string commit)
    {
        _manifest!.Commit = commit;
    }

    public void AddFile(string name, string? blobHash, long size, bool isLFS)
    {
        if (_manifest!.Files == null)
            _manifest.Files = new List<ManifestFile>();
        
        _manifest.Files.Add(new ManifestFile(name, $"blobs/{blobHash}", size, isLFS));
        _manifest.TotalSize += size;
        _manifest.TotalFiles++;
    }

    public DownloadManifest Build()
    {
        _manifest!.CompletedAt = DateTime.UtcNow;
        return _manifest;
    }

    public static async Task<string> Write(DownloadManifest manifest, string friendlyPath, CancellationToken ct = default)
    {
        var manifestPath = Path.Combine(friendlyPath, "hfd.yaml");
        Directory.CreateDirectory(friendlyPath);

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# HuggingFace {manifest.Type}: {manifest.Repo}");
        sb.AppendLine($"# Downloaded: {manifest.CompletedAt:O}");
        sb.AppendLine("# Generated by hfdownloader");
        sb.AppendLine("# Run 'hfdownloader list' to see all downloaded repos");
        sb.AppendLine();

        var yaml = new YamlDotNet.Serialization.SerializerBuilder()
            .WithNamingConvention(YamlDotNet.Serialization.NamingConventions.CamelCaseNamingConvention.Instance)
            .Build();

        sb.AppendLine(yaml.Serialize(manifest));

        await File.WriteAllTextAsync(manifestPath, sb.ToString(), ct);
        return manifestPath;
    }
}

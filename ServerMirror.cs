// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HFDownloader.CSharp;

/// <summary>
/// Represents a mirror destination target.
/// Mirrors Go's Target struct.
/// </summary>
public class MirrorTarget
{
    public string Path { get; set; } = "";
    public string Description { get; set; } = "";
}

/// <summary>
/// Manages mirror targets configuration (YAML file).
/// Mirrors Go's TargetsConfig.
/// </summary>
public class MirrorTargetsConfig
{
    private readonly string _filePath;
    private readonly Dictionary<string, MirrorTarget> _targets = new();

    public MirrorTargetsConfig(string? filePath = null)
    {
        _filePath = filePath ?? GetDefaultPath();
    }

    private static string GetDefaultPath()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".config", "hfdownloader", "targets.yaml");
    }

    public void Load()
    {
        if (!File.Exists(_filePath))
            return;

        var content = File.ReadAllText(_filePath);
        // Parse YAML-like format (skip comments and header)
        foreach (var line in content.Split('\n'))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("#"))
                continue;

            if (trimmed == "targets:")
                continue;

            if (trimmed.StartsWith("- name:") || trimmed.StartsWith("name:"))
            {
                var namePart = trimmed.Replace("name:", "").Trim();
                // Next line should be path:
                // Simplified: parse inline format
            }
        }

        // Simple YAML parser for our format
        var lines = content.Split('\n');
        var currentName = "";
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("#"))
                continue;

            if (line.StartsWith("name:"))
            {
                currentName = line.Substring(5).Trim().Trim('"').Trim('\'');
            }
            else if (line.StartsWith("path:") && currentName != "")
            {
                var path = line.Substring(5).Trim().Trim('"').Trim('\'');
                var description = "";
                // Check for optional description on next lines
                if (i + 1 < lines.Length && lines[i + 1].Trim().StartsWith("description:"))
                {
                    description = lines[i + 1].Trim().Substring(12).Trim().Trim('"').Trim('\'');
                    i++;
                }
                _targets[currentName] = new MirrorTarget { Path = path, Description = description };
                currentName = "";
            }
        }
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (dir != null && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.AppendLine("# HFDownloader Mirror Targets");
        sb.AppendLine("# Configure with: hfdownloader mirror target add <name> <path>");
        sb.AppendLine();
        sb.AppendLine("targets:");

        foreach (var (name, target) in _targets.OrderBy(kvp => kvp.Key))
        {
            sb.AppendLine($"  {name}:");
            sb.AppendLine($"    path: \"{target.Path}\"");
            if (!string.IsNullOrEmpty(target.Description))
                sb.AppendLine($"    description: \"{target.Description}\"");
        }

        File.WriteAllText(_filePath, sb.ToString());
    }

    public void Add(string name, string path, string description)
    {
        _targets[name] = new MirrorTarget { Path = path, Description = description };
    }

    public bool Remove(string name)
    {
        return _targets.Remove(name);
    }

    public MirrorTarget? Get(string name)
    {
        return _targets.GetValueOrDefault(name);
    }

    public Dictionary<string, MirrorTarget> All => new(_targets);

    public string ResolvePath(string nameOrPath)
    {
        if (_targets.TryGetValue(nameOrPath, out var target))
            return target.Path;
        return nameOrPath;
    }

    public IReadOnlyDictionary<string, MirrorTarget> Targets => _targets;
}

/// <summary>
/// Handles mirror-related API endpoints: targets (list/add/remove), diff, push, pull.
/// Mirrors Go's mirror.go handlers.
/// </summary>
public class ServerMirror
{
    private readonly ServerConfig _config;
    private readonly MirrorTargetsConfig _targetsConfig;

    public ServerMirror(ServerConfig config)
    {
        _config = config;
        _targetsConfig = new MirrorTargetsConfig();
        _targetsConfig.Load();
    }

    /// <summary>
    /// Lists all configured mirror targets.
    /// GET /api/mirror/targets
    /// </summary>
    public Dictionary<string, object> ListTargets()
    {
        var targets = new List<Dictionary<string, object?>>();
        foreach (var (name, target) in _targetsConfig.Targets.OrderBy(kvp => kvp.Key))
        {
            var exists = Directory.Exists(target.Path);
            targets.Add(new Dictionary<string, object?>
            {
                ["name"] = name,
                ["path"] = target.Path,
                ["description"] = target.Description,
                ["exists"] = exists,
            });
        }

        return new Dictionary<string, object>
        {
            ["targets"] = targets,
            ["count"] = targets.Count,
        };
    }

    /// <summary>
    /// Adds a new mirror target.
    /// POST /api/mirror/targets
    /// </summary>
    public Dictionary<string, object> AddTarget(string name, string path, string? description = null)
    {
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path))
            return ErrorResult("Missing required fields: name, path");

        // Validate name (alphanumeric, dash, underscore only)
        if (!IsValidTargetName(name))
            return ErrorResult("Invalid target name. Use only letters, numbers, dashes, and underscores");

        // Resolve to absolute path
        var absPath = Path.GetFullPath(path);

        _targetsConfig.Add(name, absPath, description ?? "");
        _targetsConfig.Save();

        return new Dictionary<string, object>
        {
            ["success"] = true,
            ["message"] = $"Added target \"{name}\"",
            ["target"] = new Dictionary<string, string>
            {
                ["name"] = name,
                ["path"] = absPath,
                ["description"] = description ?? "",
            },
        };
    }

    /// <summary>
    /// Removes a mirror target.
    /// DELETE /api/mirror/targets/{name}
    /// </summary>
    public Dictionary<string, object> RemoveTarget(string name)
    {
        if (string.IsNullOrEmpty(name))
            return ErrorResult("Missing target name");

        if (!_targetsConfig.Targets.ContainsKey(name))
            return ErrorResult($"Target not found: {name}");

        _targetsConfig.Remove(name);
        _targetsConfig.Save();

        return new Dictionary<string, object>
        {
            ["success"] = true,
            ["message"] = $"Removed target \"{name}\"",
        };
    }

    /// <summary>
    /// Compares local cache with a target mirror.
    /// POST /api/mirror/diff
    /// </summary>
    public Dictionary<string, object> MirrorDiff(string target, string? repoFilter = null)
    {
        var cacheDir = _config.CacheDir ?? GetDefaultCacheDir();

        // Resolve target path
        var targetPath = _targetsConfig.ResolvePath(target);

        // Scan both caches
        var localEntries = ScanCacheForMirror(cacheDir);
        var targetEntries = ScanCacheForMirror(targetPath);

        // Build maps
        var localMap = new Dictionary<string, MirrorEntry>();
        var targetMap = new Dictionary<string, MirrorEntry>();

        foreach (var e in localEntries)
        {
            if (repoFilter == null || e.Repo.Contains(repoFilter, StringComparison.OrdinalIgnoreCase))
                localMap[e.Repo] = e;
        }

        foreach (var e in targetEntries)
        {
            if (repoFilter == null || e.Repo.Contains(repoFilter, StringComparison.OrdinalIgnoreCase))
                targetMap[e.Repo] = e;
        }

        // Calculate diff
        var diffs = new List<Dictionary<string, object?>>();

        // Missing in target (exists locally but not in target)
        foreach (var (repo, local) in localMap)
        {
            if (!targetMap.ContainsKey(repo))
            {
                diffs.Add(new Dictionary<string, object?>
                {
                    ["repo"] = repo,
                    ["type"] = local.Type,
                    ["status"] = "missing",
                    ["localSize"] = local.Size,
                    ["sizeHuman"] = HumanSizeBytes(local.Size),
                });
            }
        }

        // Extra in target (not in local)
        foreach (var (repo, remote) in targetMap)
        {
            if (!localMap.ContainsKey(repo))
            {
                diffs.Add(new Dictionary<string, object?>
                {
                    ["repo"] = repo,
                    ["type"] = remote.Type,
                    ["status"] = "extra",
                    ["remoteSize"] = remote.Size,
                    ["sizeHuman"] = HumanSizeBytes(remote.Size),
                });
            }
        }

        // Outdated (different commits)
        foreach (var (repo, local) in localMap)
        {
            if (targetMap.TryGetValue(repo, out var remote))
            {
                if (local.Commit != remote.Commit && local.Commit != "" && remote.Commit != "")
                {
                    diffs.Add(new Dictionary<string, object?>
                    {
                        ["repo"] = repo,
                        ["type"] = local.Type,
                        ["status"] = "outdated",
                        ["localSize"] = local.Size,
                        ["remoteSize"] = remote.Size,
                        ["sizeHuman"] = HumanSizeBytes(local.Size),
                    });
                }
            }
        }

        // Sort by status, then repo
        diffs.Sort((a, b) =>
        {
            var statusA = (string?)a["status"] ?? "";
            var statusB = (string?)b["status"] ?? "";
            if (statusA != statusB) return string.Compare(statusA, statusB, StringComparison.Ordinal);
            return string.Compare((string?)a["repo"] ?? "", (string?)b["repo"] ?? "", StringComparison.Ordinal);
        });

        // Summary
        var missingCount = 0;
        var extraCount = 0;
        var outdatedCount = 0;
        var missingSize = 0L;
        var extraSize = 0L;

        foreach (var d in diffs)
        {
            switch (d["status"])
            {
                case "missing":
                    missingCount++;
                    missingSize += (long)(d["localSize"] ?? 0);
                    break;
                case "extra":
                    extraCount++;
                    extraSize += (long)(d["remoteSize"] ?? 0);
                    break;
                case "outdated":
                    outdatedCount++;
                    break;
            }
        }

        return new Dictionary<string, object>
        {
            ["diffs"] = diffs,
            ["localPath"] = cacheDir,
            ["targetPath"] = targetPath,
            ["summary"] = new Dictionary<string, object>
            {
                ["missing"] = missingCount,
                ["missingSizeHuman"] = HumanSizeBytes(missingSize),
                ["extra"] = extraCount,
                ["extraSizeHuman"] = HumanSizeBytes(extraSize),
                ["outdated"] = outdatedCount,
                ["inSync"] = diffs.Count == 0,
            },
        };
    }

    /// <summary>
    /// Pushes local repos to target mirror.
    /// POST /api/mirror/push
    /// </summary>
    public Dictionary<string, object> MirrorPush(string target, string? repoFilter = null,
        bool dryRun = false, bool verify = false, bool deleteExtra = false, bool force = false)
    {
        return MirrorSync(_config.CacheDir ?? GetDefaultCacheDir(), target, repoFilter, dryRun, verify, deleteExtra, force, toTarget: true);
    }

    /// <summary>
    /// Pulls repos from target mirror to local cache.
    /// POST /api/mirror/pull
    /// </summary>
    public Dictionary<string, object> MirrorPull(string target, string? repoFilter = null,
        bool dryRun = false, bool verify = false, bool deleteExtra = false, bool force = false)
    {
        return MirrorSync(_config.CacheDir ?? GetDefaultCacheDir(), target, repoFilter, dryRun, verify, deleteExtra, force, toTarget: false);
    }

    // --- Helpers ---

    private Dictionary<string, object> MirrorSync(string? srcCache, string target, string? repoFilter,
        bool dryRun, bool verify, bool deleteExtra, bool force, bool toTarget)
    {
        var cacheDir = _config.CacheDir ?? GetDefaultCacheDir();
        var targetPath = _targetsConfig.ResolvePath(target);

        if (srcCache == null)
            srcCache = cacheDir;

        var (copied, copiedSize, deleted, deletedSize, repos, errors) = MirrorSyncInternal(
            srcCache, targetPath, repoFilter, dryRun, verify, deleteExtra, force, toTarget);

        return new Dictionary<string, object>
        {
            ["success"] = errors.Count == 0,
            ["dryRun"] = dryRun,
            ["copied"] = copied,
            ["copiedSize"] = copiedSize,
            ["copiedSizeHuman"] = HumanSizeBytes(copiedSize),
            ["deleted"] = deleted,
            ["deletedSize"] = deletedSize,
            ["deletedSizeHuman"] = HumanSizeBytes(deletedSize),
            ["repos"] = repos,
            ["errors"] = errors,
            ["message"] = errors.Count == 0
                ? (dryRun ? $"Dry run complete: would copy {copied} repos ({HumanSizeBytes(copiedSize)})"
                          : $"Copied {copied} repos ({HumanSizeBytes(copiedSize)}), deleted {deleted}")
                : $"Completed with {errors.Count} errors",
        };
    }

    private (int copied, long copiedSize, int deleted, long deletedSize, List<string> repos, List<string> errors) MirrorSyncInternal(
        string srcCache, string dstCache, string? repoFilter, bool dryRun, bool verify, bool deleteExtra, bool force, bool toTarget)
    {
        var copied = 0;
        var copiedSize = 0L;
        var deleted = 0;
        var deletedSize = 0L;
        var repos = new List<string>();
        var errors = new List<string>();

        // Scan source
        var srcEntries = ScanCacheForMirror(srcCache);
        // Scan destination
        List<MirrorEntry> dstEntries;
        try
        {
            dstEntries = ScanCacheForMirror(dstCache);
        }
        catch
        {
            dstEntries = new List<MirrorEntry>();
        }

        var srcMap = new Dictionary<string, MirrorEntry>();
        foreach (var e in srcEntries)
            srcMap[e.Repo] = e;

        var dstMap = new Dictionary<string, MirrorEntry>();
        foreach (var e in dstEntries)
            dstMap[e.Repo] = e;

        foreach (var (repo, entry) in srcMap)
        {
            if (repoFilter != null && !repo.Contains(repoFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            var srcRepoPath = entry.Path;
            var dstRepoPath = Path.Combine(dstCache, Path.GetFileName(entry.Path));

            if (toTarget)
            {
                // Push: src -> dst
                if (dstMap.ContainsKey(repo))
                {
                    if (force || srcMap[repo].Commit != dstMap[repo].Commit)
                    {
                        if (!dryRun)
                        {
                            try
                            {
                                if (Directory.Exists(dstRepoPath))
                                    Directory.Delete(dstRepoPath, true);
                                CopyDirectory(srcRepoPath, dstRepoPath);
                                if (verify)
                                    VerifyRepo(srcRepoPath, dstRepoPath);
                            }
                            catch (Exception ex)
                            {
                                errors.Add($"Failed to copy {repo}: {ex.Message}");
                                continue;
                            }
                        }
                        copied++;
                        copiedSize += entry.Size;
                        repos.Add(repo);
                    }
                }
                else
                {
                    if (!dryRun)
                    {
                        try
                        {
                            CopyDirectory(srcRepoPath, dstRepoPath);
                            if (verify)
                                VerifyRepo(srcRepoPath, dstRepoPath);
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"Failed to copy {repo}: {ex.Message}");
                            continue;
                        }
                    }
                    copied++;
                    copiedSize += entry.Size;
                    repos.Add(repo);
                }
            }
            else
            {
                // Pull: dst -> src (reverse)
                if (!srcMap.ContainsKey(repo))
                {
                    if (!dryRun)
                    {
                        try
                        {
                            CopyDirectory(entry.Path, Path.Combine(srcCache, Path.GetFileName(entry.Path)));
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"Failed to pull {repo}: {ex.Message}");
                            continue;
                        }
                    }
                    copied++;
                    copiedSize += entry.Size;
                    repos.Add(repo);
                }
            }
        }

        // Delete extra if requested
        if (deleteExtra)
        {
            var deleteFrom = toTarget ? dstMap : srcMap;
            var removeFrom = toTarget ? dstMap : srcMap;
            var baseCache = toTarget ? dstCache : srcCache;

            foreach (var (repo, entry) in removeFrom)
            {
                if (repoFilter != null && !repo.Contains(repoFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!srcMap.ContainsKey(repo) && !dstMap.ContainsKey(repo))
                    continue;

                if (toTarget && srcMap.ContainsKey(repo))
                    continue; // Keep repos that exist in source

                if (!toTarget && dstMap.ContainsKey(repo))
                    continue; // Keep repos that exist in target

                var deletePath = entry.Path;
                if (Directory.Exists(deletePath))
                {
                    if (!dryRun)
                    {
                        try
                        {
                            Directory.Delete(deletePath, true);
                            deleted++;
                            deletedSize += entry.Size;
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"Failed to delete {repo}: {ex.Message}");
                        }
                    }
                    else
                    {
                        deleted++;
                        deletedSize += entry.Size;
                    }
                }
            }
        }

        return (copied, copiedSize, deleted, deletedSize, repos, errors);
    }

    private void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);

        foreach (var file in Directory.GetFiles(src))
        {
            var destFile = Path.Combine(dst, Path.GetFileName(file));
            File.Copy(file, destFile, true);
        }

        foreach (var dir in Directory.GetDirectories(src))
        {
            var destDir = Path.Combine(dst, Path.GetFileName(dir));
            CopyDirectory(dir, destDir);
        }
    }

    private void VerifyRepo(string src, string dst)
    {
        var blobsSrc = Path.Combine(src, "blobs");
        var blobsDst = Path.Combine(dst, "blobs");

        foreach (var file in Directory.GetFiles(blobsSrc, "*", SearchOption.AllDirectories))
        {
            var relPath = Path.GetRelativePath(blobsSrc, file);
            var dstFile = Path.Combine(blobsDst, relPath);

            if (!File.Exists(dstFile))
                throw new Exception($"Missing blob: {relPath}");

            var srcInfo = new FileInfo(file);
            var dstInfo = new FileInfo(dstFile);

            if (srcInfo.Length != dstInfo.Length)
                throw new Exception($"Size mismatch: {relPath}");

            // Quick hash check
            using var srcStream = File.OpenRead(file);
            using var dstStream = File.OpenRead(dstFile);
            var srcHash = SHA256.HashData(srcStream);
            dstStream.Position = 0;
            var dstHash = SHA256.HashData(dstStream);

            if (!srcHash.SequenceEqual(dstHash))
                throw new Exception($"Hash mismatch: {relPath}");
        }
    }

    private string GetDefaultCacheDir()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".cache", "huggingface");
    }

    private static List<MirrorEntry> ScanCacheForMirror(string cacheDir)
    {
        var entries = new List<MirrorEntry>();
        var hubDir = Path.Combine(cacheDir, "hub");

        if (!Directory.Exists(hubDir))
            return entries;

        foreach (var item in Directory.GetDirectories(hubDir))
        {
            var name = Path.GetFileName(item);
            if (name == null) continue;

            string repoType;
            string repoName;

            if (name.StartsWith("models--"))
            {
                repoType = "model";
                var rest = name.Substring(8);
                var idx = rest.IndexOf("--");
                repoName = idx >= 0 ? rest.Substring(0, idx) + "/" + rest.Substring(idx + 2) : rest;
            }
            else if (name.StartsWith("datasets--"))
            {
                repoType = "dataset";
                var rest = name.Substring(10);
                var idx = rest.IndexOf("--");
                repoName = idx >= 0 ? rest.Substring(0, idx) + "/" + rest.Substring(idx + 2) : rest;
            }
            else
            {
                continue;
            }

            // Get size
            var blobsDir = Path.Combine(item, "blobs");
            var totalSize = 0L;
            if (Directory.Exists(blobsDir))
            {
                foreach (var file in Directory.GetFiles(blobsDir, "*", SearchOption.AllDirectories))
                {
                    try { totalSize += new FileInfo(file).Length; } catch { }
                }
            }

            // Get commit
            string commit = "";
            var refPath = Path.Combine(item, "refs", "main");
            if (File.Exists(refPath))
                commit = File.ReadAllText(refPath).Trim();

            entries.Add(new MirrorEntry
            {
                Type = repoType,
                Repo = repoName,
                Commit = commit,
                Size = totalSize,
                Path = item,
            });
        }

        return entries;
    }

    private static bool IsValidTargetName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        foreach (var c in name)
        {
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                  (c >= '0' && c <= '9') || c == '-' || c == '_'))
                return false;
        }
        return true;
    }

    private static string HumanSizeBytes(long bytes)
    {
        const long unit = 1024;
        if (bytes < unit) return $"{bytes} B";
        var exp = 0;
        var div = 1L;
        for (var n = bytes / unit; n >= unit; n /= unit)
        {
            div *= unit;
            exp++;
        }
        var units = new[] { "B", "KB", "MB", "GB", "TB", "PB" };
        return $"{bytes / div:F1} {units[exp]}";
    }

    private static Dictionary<string, object> ErrorResult(string message)
    {
        return new Dictionary<string, object> { ["success"] = false, ["message"] = message, ["error"] = message };
    }

    private readonly record struct MirrorEntry(string Type, string Repo, string Commit, long Size, string Path);
}

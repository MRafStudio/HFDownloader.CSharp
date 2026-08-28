// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HFDownloader.CSharp;

/// <summary>
/// Handles cache-related API endpoints: list, info, rebuild, delete.
/// Mirrors Go's handleCacheList, handleCacheInfo, handleCacheRebuild, handleCacheDelete.
/// </summary>
public class ServerCache
{
    private readonly ServerConfig _config;
    private readonly Server _server;

    public ServerCache(ServerConfig config, Server server)
    {
        _config = config;
        _server = server;
    }

    /// <summary>
    /// Gets cache statistics (total models, datasets, size, files).
    /// </summary>
    public Dictionary<string, object> GetCacheStats(string cacheDir)
    {
        var stats = new Dictionary<string, object>
        {
            ["totalModels"] = 0,
            ["totalDatasets"] = 0,
            ["totalSize"] = 0L,
            ["totalSizeHuman"] = "0 B",
            ["totalFiles"] = 0,
        };

        var hubDir = Path.Combine(cacheDir, "hub");
        if (!Directory.Exists(hubDir))
            return stats;

        var totalSize = 0L;
        var totalFiles = 0;
        var totalModels = 0;
        var totalDatasets = 0;

        foreach (var repoDir in Directory.GetDirectories(hubDir))
        {
            var dirName = Path.GetFileName(repoDir);
            if (dirName?.StartsWith("models--") == true)
            {
                totalModels++;
            }
            else if (dirName?.StartsWith("datasets--") == true)
            {
                totalDatasets++;
            }
            else
            {
                continue;
            }

            var blobsDir = Path.Combine(repoDir, "blobs");
            if (!Directory.Exists(blobsDir))
                continue;

            foreach (var file in Directory.GetFiles(blobsDir, "*", SearchOption.AllDirectories))
            {
                if (file.EndsWith(".incomplete") || file.EndsWith(".meta"))
                    continue;

                try
                {
                    var fileInfo = new FileInfo(file);
                    totalSize += fileInfo.Length;
                    totalFiles++;
                }
                catch { /* skip unreadable files */ }
            }
        }

        stats["totalModels"] = totalModels;
        stats["totalDatasets"] = totalDatasets;
        stats["totalSize"] = totalSize;
        stats["totalSizeHuman"] = HumanSizeBytes(totalSize);
        stats["totalFiles"] = totalFiles;

        return stats;
    }

    /// <summary>
    /// Lists all cached repositories with rich metadata.
    /// </summary>
    public Dictionary<string, object> ListRepos(string cacheDir, string? repoType = null, string? search = null)
    {
        var repos = new List<Dictionary<string, object?>>();
        var hubDir = Path.Combine(cacheDir, "hub");
        if (!Directory.Exists(hubDir))
        {
            return new Dictionary<string, object>
            {
                ["repos"] = repos,
                ["stats"] = new Dictionary<string, object> { ["totalModels"] = 0, ["totalDatasets"] = 0, ["totalSize"] = 0L, ["totalSizeHuman"] = "0 B", ["totalFiles"] = 0 },
                ["cacheDir"] = cacheDir,
            };
        }

        foreach (var repoDir in Directory.GetDirectories(hubDir))
        {
            var dirName = Path.GetFileName(repoDir);
            if (dirName == null) continue;

            var (repoTypeStr, repoName) = ParseRepoDirName(dirName);
            if (repoTypeStr == null || repoName == null) continue;

            // Filter by type
            if (repoType != null && repoTypeStr != repoType)
                continue;

            // Filter by search
            if (search != null && !repoName.Contains(search, StringComparison.OrdinalIgnoreCase))
                continue;

            // Get size and file count
            var (size, fileCount) = GetDirSize(Path.Combine(repoDir, "blobs"));

            // Get commit and branch
            var (branch, commit) = GetBranchAndCommit(repoDir);

            // Get friendly path
            var friendlyPath = GetFriendlyPath(cacheDir, repoTypeStr, repoName);

            // Try to read manifest
            var manifestPath = Path.Combine(friendlyPath, "hfdownloader_manifest.json");
            var manifest = ReadManifest(manifestPath);

            var shortCommit = commit?.Length > 7 ? commit.Substring(0, 7) : commit;

            var parts = repoName!.Split('/', 2);
            var repoInfo = new Dictionary<string, object?>
            {
                ["repo"] = repoName,
                ["owner"] = parts.Length > 0 ? parts[0] : "",
                ["name"] = parts.Length > 1 ? parts[1] : repoName,
                ["type"] = repoTypeStr,
                ["path"] = repoDir,
                ["friendlyPath"] = friendlyPath,
                ["size"] = size,
                ["sizeHuman"] = HumanSizeBytes(size),
                ["fileCount"] = fileCount,
                ["branch"] = branch,
                ["commit"] = shortCommit,
                ["downloadStatus"] = manifest != null ? (manifest["isFiltered"] as bool? == true ? "filtered" : "complete") : "unknown",
            };

            if (manifest != null)
            {
                repoInfo["manifest"] = manifest;
                repoInfo["downloaded"] = manifest.ContainsKey("completedAt") ? (manifest["completedAt"] as string ?? "") : "";
            }

            repos.Add(repoInfo);
        }

        var stats = GetCacheStats(cacheDir);

        return new Dictionary<string, object>
        {
            ["repos"] = repos,
            ["stats"] = stats,
            ["cacheDir"] = cacheDir,
        };
    }

    /// <summary>
    /// Returns details about a specific cached repository.
    /// </summary>
    public Dictionary<string, object?> GetRepoInfo(string cacheDir, string repo)
    {
        var parts = repo.Split('/', 2);
        if (parts.Length != 2)
            throw new ArgumentException("Invalid repository format. Expected: owner/name");

        var owner = parts[0];
        var name = parts[1];

        // Try as model first, then dataset
        Dictionary<string, object?>? info = null;

        foreach (var typeStr in new[] { "model", "dataset" })
        {
            var dirName = typeStr == "model" ? $"models--{owner}--{name}" : $"datasets--{owner}--{name}";
            var repoDir = Path.Combine(cacheDir, "hub", dirName);

            if (!Directory.Exists(repoDir))
                continue;

            var blobsDir = Path.Combine(repoDir, "blobs");
            var (size, fileCount) = GetDirSize(blobsDir);

            // Get files list from snapshots
            var snapshotsDir = Path.Combine(repoDir, "snapshots");
            var files = new List<Dictionary<string, object?>>();
            var snapshots = new List<string>();

            if (Directory.Exists(snapshotsDir))
            {
                foreach (var snapDir in Directory.GetDirectories(snapshotsDir))
                {
                    var snapName = Path.GetFileName(snapDir);
                    snapshots.Add(snapName ?? "");

                    foreach (var file in Directory.GetFiles(snapDir, "*", SearchOption.TopDirectoryOnly))
                    {
                        try
                        {
                            var fileInfo = new FileInfo(file);
                            var relPath = Path.GetRelativePath(snapshotsDir, file);
                            files.Add(new Dictionary<string, object?>
                            {
                                ["name"] = relPath,
                                ["size"] = fileInfo.Length,
                                ["sizeHuman"] = HumanSizeBytes(fileInfo.Length),
                                ["isLfs"] = fileInfo.Length > 10 * 1024 * 1024,
                            });
                        }
                        catch { continue; }
                    }
                }
            }

            var (branch, commit) = GetBranchAndCommit(repoDir);
            var friendlyPath = GetFriendlyPath(cacheDir, typeStr, repo);
            var manifestPath = Path.Combine(friendlyPath, "hfdownloader_manifest.json");
            var manifest = ReadManifest(manifestPath);

            var shortCommit = commit?.Length > 7 ? commit.Substring(0, 7) : commit;
            var parts2 = repo.Split('/', 2);

            info = new Dictionary<string, object?>
            {
                ["repo"] = repo,
                ["owner"] = parts2.Length > 0 ? parts2[0] : "",
                ["name"] = parts2.Length > 1 ? parts2[1] : repo,
                ["type"] = typeStr,
                ["path"] = repoDir,
                ["friendlyPath"] = friendlyPath,
                ["size"] = size,
                ["sizeHuman"] = HumanSizeBytes(size),
                ["fileCount"] = files.Count,
                ["branch"] = branch,
                ["commit"] = shortCommit,
                ["downloadStatus"] = manifest != null ? (manifest["isFiltered"] as bool? == true ? "filtered" : "complete") : "unknown",
                ["snapshots"] = snapshots,
                ["files"] = files,
            };

            if (manifest != null)
                info["manifest"] = manifest;

            break;
        }

        return info ?? throw new InvalidOperationException($"Repository '{repo}' not found in cache");
    }

    /// <summary>
    /// Rebuilds the friendly view (symlinks) from the hub cache.
    /// </summary>
    public Dictionary<string, object> RebuildCache(string cacheDir, bool clean = false)
    {
        var symlinksCreated = 0;
        var symlinksUpdated = 0;
        var orphansRemoved = 0;
        var reposScanned = 0;
        var errors = new List<string>();

        var hubDir = Path.Combine(cacheDir, "hub");
        if (!Directory.Exists(hubDir))
        {
            return new Dictionary<string, object>
            {
                ["success"] = true,
                ["reposScanned"] = 0,
                ["symlinksCreated"] = 0,
                ["symlinksUpdated"] = 0,
                ["orphansRemoved"] = 0,
                ["errors"] = new List<string>(),
                ["message"] = "Cache directory does not exist",
            };
        }

        foreach (var repoDir in Directory.GetDirectories(hubDir))
        {
            var dirName = Path.GetFileName(repoDir);
            if (dirName == null || (!dirName.StartsWith("models--") && !dirName.StartsWith("datasets--")))
                continue;

            reposScanned++;

            var (typeStr, repoName) = ParseRepoDirName(dirName);
            if (typeStr == null || repoName == null)
                continue;

            var friendlyPath = GetFriendlyPath(cacheDir, typeStr, repoName);

            try
            {
                // Create friendly view directory
                if (!Directory.Exists(friendlyPath))
                {
                    Directory.CreateDirectory(friendlyPath);
                    symlinksCreated++;
                }
                else
                {
                    symlinksUpdated++;
                }

                // Create snapshots symlink
                var snapshotsDir = Path.Combine(repoDir, "snapshots");
                if (Directory.Exists(snapshotsDir))
                {
                    var friendlySnapshots = Path.Combine(friendlyPath, "snapshots");
                    if (Directory.Exists(friendlySnapshots))
                        Directory.Delete(friendlySnapshots, true);

                    // Create symlink (requires admin/Developer Mode on Windows)
                    try
                    {
                        RunCommand("mklink", $"/J \"{friendlySnapshots}\" \"{snapshotsDir}\"");
                    }
                    catch { /* skip symlinks on Windows without admin */ }
                }

                // Create refs symlink
                var refsDir = Path.Combine(repoDir, "refs");
                if (Directory.Exists(refsDir))
                {
                    var friendlyRefs = Path.Combine(friendlyPath, "refs");
                    if (Directory.Exists(friendlyRefs))
                        Directory.Delete(friendlyRefs, true);

                    try
                    {
                        RunCommand("mklink", $"/J \"{friendlyRefs}\" \"{refsDir}\"");
                    }
                    catch { /* skip */ }
                }

                // Create blobs symlink
                var blobsDir = Path.Combine(repoDir, "blobs");
                if (Directory.Exists(blobsDir))
                {
                    var friendlyBlobs = Path.Combine(friendlyPath, "blobs");
                    if (Directory.Exists(friendlyBlobs))
                        Directory.Delete(friendlyBlobs, true);

                    try
                    {
                        RunCommand("mklink", $"/J \"{friendlyBlobs}\" \"{blobsDir}\"");
                    }
                    catch { /* skip */ }
                }
            }
            catch (Exception ex)
            {
                errors.Add($"{repoName}: {ex.Message}");
            }
        }

        // Clean orphans if requested
        if (clean)
        {
            var friendlyDir = Path.Combine(cacheDir, "friendly");
            if (Directory.Exists(friendlyDir))
            {
                foreach (var friendlyRepo in Directory.GetDirectories(friendlyDir))
                {
                    var friendlyRepoName = Path.GetFileName(friendlyRepo);
                    if (friendlyRepoName == null) continue;

                    var (typeStr, repoName) = ParseFriendlyName(friendlyRepoName);
                    if (typeStr == null || repoName == null) continue;

                    var hubDirName = typeStr == "model" ? $"models--{repoName}--{repoName}" : $"datasets--{repoName}--{repoName}";
                    var hubPath = Path.Combine(cacheDir, "hub", hubDirName);
                    if (!Directory.Exists(hubPath))
                    {
                        Directory.Delete(friendlyRepo, true);
                        orphansRemoved++;
                    }
                }
            }
        }

        var message = symlinksCreated == 0 && symlinksUpdated == 0
            ? "Friendly view is up to date"
            : $"Created {symlinksCreated} symlinks, updated {symlinksUpdated}";

        return new Dictionary<string, object>
        {
            ["success"] = true,
            ["reposScanned"] = reposScanned,
            ["symlinksCreated"] = symlinksCreated,
            ["symlinksUpdated"] = symlinksUpdated,
            ["orphansRemoved"] = orphansRemoved,
            ["errors"] = errors,
            ["message"] = message,
        };
    }

    /// <summary>
    /// Deletes a repository from the cache with security checks.
    /// </summary>
    public Dictionary<string, object> DeleteRepo(string cacheDir, string repo, string repoType = "model")
    {
        var parts = repo.Split('/', 2);
        if (parts.Length != 2)
            return ErrorResult("Invalid repository format. Expected: owner/name");

        var owner = parts[0];
        var name = parts[1];

        // Security: validate characters
        if (!IsValidRepoComponent(owner) || !IsValidRepoComponent(name))
            return ErrorResult("Invalid characters in repository name");

        // Security: check for path traversal
        if (repo.Contains("..") || repo.Contains("//") || repo.Contains("\\"))
            return ErrorResult("Path traversal not allowed");

        var dirName = repoType == "dataset" ? $"datasets--{owner}--{name}" : $"models--{owner}--{name}";
        var hubPath = Path.Combine(cacheDir, "hub", dirName);

        // Security: resolve absolute path and verify within cache
        var absCacheDir = Path.GetFullPath(cacheDir);
        var absHubPath = Path.GetFullPath(hubPath);

        if (!absHubPath.StartsWith(absCacheDir + Path.DirectorySeparatorChar))
            return ErrorResult("Path outside cache directory");

        // Delete hub directory
        if (Directory.Exists(hubPath))
        {
            try
            {
                Directory.Delete(hubPath, true);
            }
            catch (Exception ex)
            {
                return ErrorResult($"Failed to delete hub: {ex.Message}");
            }
        }

        // Delete friendly view
        var friendlyPath = GetFriendlyPath(cacheDir, repoType, repo);
        if (Directory.Exists(friendlyPath))
        {
            try
            {
                Directory.Delete(friendlyPath, true);
            }
            catch { /* skip friendly path deletion errors */ }
        }

        return new Dictionary<string, object>
        {
            ["success"] = true,
            ["message"] = $"Deleted {repo} from cache",
        };
    }

    // --- Helpers ---

    private static (string? type, string? name) ParseRepoDirName(string dirName)
    {
        if (dirName.StartsWith("models--"))
        {
            var rest = dirName.Substring(8);
            var idx = rest.IndexOf("--");
            return ("model", idx >= 0 ? rest.Substring(0, idx) + "/" + rest.Substring(idx + 2) : rest);
        }
        if (dirName.StartsWith("datasets--"))
        {
            var rest = dirName.Substring(10);
            var idx = rest.IndexOf("--");
            return ("dataset", idx >= 0 ? rest.Substring(0, idx) + "/" + rest.Substring(idx + 2) : rest);
        }
        return (null, null);
    }

    private static (string? type, string? name) ParseFriendlyName(string dirName)
    {
        // Friendly path format: owner__name (double underscore)
        var idx = dirName.IndexOf("__");
        if (idx < 0) return (null, null);
        var owner = dirName.Substring(0, idx);
        var name = dirName.Substring(idx + 2);
        return ("model", $"{owner}/{name}");
    }

    private static string GetFriendlyPath(string cacheDir, string typeStr, string repo)
    {
        var friendlyDir = Path.Combine(cacheDir, "friendly");
        var parts = repo.Split('/', 2);
        var owner = parts.Length > 0 ? parts[0] : "";
        var name = parts.Length > 1 ? parts[1] : repo;

        // Friendly path uses double underscore: owner__name
        var friendlyName = owner.Replace('/', '_') + "__" + name.Replace('/', '_');
        return Path.Combine(friendlyDir, friendlyName);
    }

    private static (string branch, string? commit) GetBranchAndCommit(string repoDir)
    {
        var refsDir = Path.Combine(repoDir, "refs");
        var branch = "main";
        string? commit = null;

        if (Directory.Exists(refsDir))
        {
            var mainRef = Path.Combine(refsDir, "main");
            if (File.Exists(mainRef))
            {
                commit = File.ReadAllText(mainRef).Trim();
            }
            else
            {
                var masterRef = Path.Combine(refsDir, "master");
                if (File.Exists(masterRef))
                {
                    branch = "master";
                    commit = File.ReadAllText(masterRef).Trim();
                }
            }
        }

        return (branch, commit);
    }

    private static (long size, int fileCount) GetDirSize(string dir)
    {
        var size = 0L;
        var count = 0;
        if (!Directory.Exists(dir))
            return (0, 0);

        foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".incomplete") || file.EndsWith(".meta"))
                continue;

            try
            {
                var fileInfo = new FileInfo(file);
                size += fileInfo.Length;
                count++;
            }
            catch { /* skip */ }
        }
        return (size, count);
    }

    private static Dictionary<string, object>? ReadManifest(string path)
    {
        if (!File.Exists(path))
            return null;

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<Dictionary<string, object>>(json);
        }
        catch { return null; }
    }

    private static bool IsValidRepoComponent(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        foreach (var c in s)
        {
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                  (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.'))
                return false;
        }
        return s != "." && s != "..";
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

    private static void RunCommand(string command, string args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = command,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        System.Diagnostics.Process.Start(psi)?.WaitForExit(5000);
    }
}

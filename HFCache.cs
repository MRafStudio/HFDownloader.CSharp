// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.InteropServices;

namespace HFDownloader.CSharp;

/// <summary>
/// HFCache manages the HuggingFace cache structure with blob storage and symlinks.
/// Implements the same caching mechanism as the original Go implementation.
/// </summary>
public static class HFCache
{
    /// <summary>
    /// Resolves the HF cache root directory. Priority: LocalDir/flat handled by
    /// the caller; here we honor HF_HOME, then HF_HUB_CACHE, then
    /// ~/.cache/huggingface, matching the official huggingface_hub behaviour.
    /// </summary>
    public static string GetDefaultCacheDir()
    {
        var hfHome = Environment.GetEnvironmentVariable("HF_HOME");
        if (!string.IsNullOrWhiteSpace(hfHome))
            return hfHome;

        var hfHubCache = Environment.GetEnvironmentVariable("HF_HUB_CACHE");
        if (!string.IsNullOrWhiteSpace(hfHubCache))
            return hfHubCache;

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "huggingface");
    }

    /// <summary>
    /// Gets the blob path for a given hash in the HF cache structure.
    /// HF layout is flat: blobs/{sha256} (no two-letter prefix) — this is the
    /// layout both huggingface_hub and the original Go tool use.
    /// </summary>
    public static string GetBlobPath(string cacheDir, string hash)
    {
        return Path.Combine(cacheDir, "blobs", hash);
    }

    /// <summary>
    /// Gets the hub directory for a repo: hub/models--{owner}--{name}.
    /// </summary>
    public static string GetHubDir(string cacheDir, string owner, string name)
    {
        return Path.Combine(cacheDir, "hub", $"models--{owner}--{name}");
    }

    /// <summary>
    /// Writes refs/{revision} containing the resolved commit SHA, mirroring the
    /// HF hub cache layout (huggingface_hub reads this to resolve revisions).
    /// </summary>
    public static void WriteRef(string hubDir, string revision, string commitSha)
    {
        var rev = string.IsNullOrEmpty(revision) ? "main" : revision;
        if (string.IsNullOrEmpty(commitSha))
            return;

        var refDir = Path.Combine(hubDir, "refs");
        Directory.CreateDirectory(refDir);
        File.WriteAllText(Path.Combine(refDir, rev), commitSha.Trim());
    }

    /// <summary>
    /// Creates the snapshot symlink: snapshots/{commit}/{relativePath} ->
    /// ../../blobs/{sha256}. Falls back to hardlink/copy/skip (see
    /// <see cref="CreateLink"/>). Uses relative targets for portability.
    /// </summary>
    public static void CreateSnapshotLink(string hubDir, string commit, string relativePath, string sha256)
    {
        var snapPath = Path.Combine(hubDir, "snapshots", commit, relativePath);
        var depth = relativePath.Count(c => c == '\\' || c == '/') + 1; // +1 for the commit dir
        // Relative link: from snapshots/{commit}/{dirs...}/{file} up to repo root,
        // then into blobs/{sha256}
        var up = string.Concat(Enumerable.Repeat(".." + Path.DirectorySeparatorChar, depth + 1));
        var target = up + "blobs" + Path.DirectorySeparatorChar + sha256;
        CreateLink(target, snapPath, useSymlink: true);
    }

    /// <summary>
    /// Creates the friendly view symlink: models/{owner}/{name}/{relativePath} ->
    /// ../../hub/models--{owner}--{name}/snapshots/{commit}/{relativePath}.
    /// </summary>
    public static void CreateFriendlyLink(string cacheDir, string owner, string name, string commit, string relativePath)
    {
        var linkPath = Path.Combine(cacheDir, "models", owner, name, relativePath);
        // Link lives at models/{owner}/{name}/{dirs...}/{file}: climb owner, name,
        // models and each sub-directory to reach the cache root.
        var upCount = 3 + relativePath.Count(c => c == '\\' || c == '/');
        var up = string.Concat(Enumerable.Repeat(".." + Path.DirectorySeparatorChar, upCount));
        var target = up + "hub" + Path.DirectorySeparatorChar + $"models--{owner}--{name}"
            + Path.DirectorySeparatorChar + "snapshots" + Path.DirectorySeparatorChar + commit
            + Path.DirectorySeparatorChar + relativePath;
        CreateLink(target, linkPath, useSymlink: true);
    }

    /// <summary>
    /// Creates a symbolic link or hardlink from the blob to the friendly view.
    /// </summary>
    public static void CreateLink(string blobPath, string linkPath, bool useSymlink = true)
    {
        var dir = Path.GetDirectoryName(linkPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir!);

        if (File.Exists(linkPath))
            File.Delete(linkPath);

        // Resolve relative targets against the link's directory, so existence
        // checks and hardlink/copy fallbacks work regardless of the process CWD.
        var fullBlob = Path.IsPathRooted(blobPath)
            ? blobPath
            : Path.GetFullPath(blobPath, dir ?? Environment.CurrentDirectory);

        if (!File.Exists(fullBlob))
            return;

        try
        {
            if (useSymlink && IsSymlinkSupported())
            {
                // Create symbolic link (keep the relative target for portability)
                File.CreateSymbolicLink(linkPath, blobPath);
            }
            else
            {
                // Fall back to hard link or copy
                try
                {
                    // Try hard link first (works on NTFS, no admin needed)
                    if (!TryCreateHardLink(linkPath, fullBlob))
                        throw new InvalidOperationException("hardlink failed");
                }
                catch
                {
                    // Fall back to copy
                    File.Copy(fullBlob, linkPath, overwrite: true);
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Warning: Failed to create link: {ex.Message}");
        }
    }

    /// <summary>
    /// Gets the friendly view path for a downloaded repo.
    /// </summary>
    public static string GetFriendlyViewPath(string cacheDir, string repoId, string? revision = null)
    {
        var parts = repoId.Split('/');
        var owner = parts.Length > 0 ? parts[0] : "unknown";
        var name = parts.Length > 1 ? parts[1] : "unknown";
        var rev = string.IsNullOrEmpty(revision) ? "main" : revision;

        return Path.Combine(cacheDir, "models", owner, name, "snapshots", rev);
    }

    /// <summary>
    /// Scans the cache and returns information about downloaded repos.
    /// </summary>
    public static List<CacheInfo> ScanCache(string cacheDir)
    {
        var repos = new List<CacheInfo>();

        if (!Directory.Exists(cacheDir))
            return repos;

        var modelsDir = Path.Combine(cacheDir, "models");
        if (!Directory.Exists(modelsDir))
            return repos;

        foreach (var ownerDir in Directory.GetDirectories(modelsDir))
        {
            var owner = Path.GetFileName(ownerDir);

            foreach (var repoDir in Directory.GetDirectories(ownerDir))
            {
                var repo = Path.GetFileName(repoDir);
                var repoPath = Path.Combine(ownerDir, repo);

                var manifestPath = Path.Combine(repoPath, "hfd.yaml");
                var snapshotsDir = Path.Combine(repoPath, "snapshots");

                var snapshotVersions = new List<string>();
                if (Directory.Exists(snapshotsDir))
                {
                    snapshotVersions = Directory.GetDirectories(snapshotsDir).Select(p => Path.GetFileName(p) ?? "").ToList();
                }

                repos.Add(new CacheInfo(
                    owner,
                    repo,
                    repoPath,
                    File.Exists(manifestPath) ? manifestPath : null,
                    snapshotVersions,
                    CalculateDirectorySize(repoPath)
                ));
            }
        }

        return repos;
    }

    /// <summary>
    /// Calculates the total size of a directory.
    /// </summary>
    private static long CalculateDirectorySize(string dirPath)
    {
        try
        {
            var totalSize = 0L;
            foreach (var file in Directory.GetFiles(dirPath, "*", SearchOption.AllDirectories))
            {
                var info = new FileInfo(file);
                totalSize += info.Length;
            }
            return totalSize;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Checks if symlink creation is supported on this system.
    /// </summary>
    private static bool IsSymlinkSupported()
    {
        try
        {
            // On Windows, check if we're running as admin or have symlink privilege
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                // Try creating a test symlink
                var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
                Directory.CreateDirectory(tempDir);

                var testFile = Path.Combine(tempDir, "test.txt");
                var testLink = Path.Combine(tempDir, "test.link");

                File.WriteAllText(testFile, "test");
                File.CreateSymbolicLink(testLink, testFile);

                var success = File.Exists(testLink);
                File.Delete(testLink);
                File.Delete(testFile);
                Directory.Delete(tempDir);

                return success;
            }

            // On Unix-like systems, symlinks are generally supported
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Windows P/Invoke for symlink creation.
    /// </summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreateSymbolicLink(string lpSymlinkFileName, string lpTargetFileName, int dwFlags);

    /// <summary>
    /// Windows P/Invoke for hard link creation (works on NTFS without admin).
    /// </summary>
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    private static bool TryCreateHardLink(string linkPath, string targetPath)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var fullTarget = Path.IsPathRooted(targetPath)
                ? targetPath
                : Path.GetFullPath(targetPath, Path.GetDirectoryName(linkPath)!);
            return CreateHardLink(linkPath, fullTarget, IntPtr.Zero);
        }

        try
        {
            File.CreateSymbolicLink(linkPath, targetPath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Information about a cached repository.
    /// </summary>
    public record CacheInfo(
        string Owner,
        string Repo,
        string RepoPath,
        string? ManifestPath,
        List<string> Snapshots,
        long TotalSize
    )
    {
        public string FullName => $"{Owner}/{Repo}";

        public string FormatSize()
        {
            string[] sizes = { "B", "KB", "MB", "GB", "TB" };
            double val = TotalSize;
            int i = 0;
            while (val >= 1024 && i < sizes.Length - 1)
            {
                val /= 1024;
                i++;
            }
            return $"{val:F1} {sizes[i]}";
        }
    };
}

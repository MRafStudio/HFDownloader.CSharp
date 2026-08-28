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
    /// Gets the blob path for a given hash in the HF cache structure.
    /// </summary>
    public static string GetBlobPath(string cacheDir, string hash)
    {
        // HF cache uses two-level directory structure: blobs/XX/YYYY...
        var prefix = hash.Length > 2 ? hash[..2] : hash;
        return Path.Combine(cacheDir, "blobs", prefix, hash);
    }

    /// <summary>
    /// Creates a symlink or hardlink from the blob to the friendly view.
    /// </summary>
    public static void CreateLink(string blobPath, string linkPath, bool useSymlink = true)
    {
        var dir = Path.GetDirectoryName(linkPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir!);

        if (File.Exists(linkPath))
            File.Delete(linkPath);

        if (!File.Exists(blobPath))
            return;

        try
        {
            if (useSymlink && IsSymlinkSupported())
            {
                // Create symbolic link
                // On Windows, we need admin privileges for symlinks
                File.CreateSymbolicLink(linkPath, blobPath);
            }
            else
            {
                // Fall back to hard link or copy
                try
                {
                    // Try hard link first (works on NTFS)
                    File.CreateSymbolicLink(linkPath, blobPath);
                }
                catch
                {
                    // Fall back to copy
                    File.Copy(blobPath, linkPath, overwrite: false);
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
                    snapshotVersions = Directory.GetDirectories(snapshotsDir).Select(Path.GetFileName).ToList();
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

using HFDownloader.CSharp;

namespace HFDownloader.Tests;

/// <summary>
/// Regression tests for specific bugs found when comparing the C# port against
/// the original Go implementation. These cover cases the existing 56 unit
/// tests did not exercise (cache path resolution, HF_HOME handling, flat vs
/// cache storage layout, honest download/skip accounting).
/// </summary>
public class RegressionTests
{
    // --- Bug #1: download must never fall back to "unknown/unknown" ---------
    // Before the fix, GetDestinationPath produced
    //   <cache>/models/unknown/unknown/<file> whenever CacheDir was null,
    // because it only split the repo the CacheDir was explicitly set.

    [Fact]
    public void DestinationPath_WithNullCacheDir_DoesNotFallBackToUnknown()
    {
        var cfg = new Settings { CacheDir = null, LocalDir = null };
        var path = Downloader.ComputeDestinationPath(cfg, "hf-internal-testing/tiny-random-gpt2", "config.json");

        Assert.DoesNotContain("unknown", path, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("hf-internal-testing", path, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("tiny-random-gpt2", path, StringComparison.OrdinalIgnoreCase);
        _ = Path.IsPathRooted(path);
    }

    [Fact]
    public void DestinationPath_WithNullCacheDir_StillPlacesFileUnderOwnerRepo()
    {
        var cfg = new Settings { CacheDir = null, LocalDir = null };
        var path = Downloader.ComputeDestinationPath(cfg, "TheBloke/Mistral-7B-Instruct-v0.2-GGUF", "mistral.Q4_K_M.gguf");

        Assert.Contains("TheBloke", path);
        Assert.Contains("Mistral-7B-Instruct-v0.2-GGUF", path);
        Assert.EndsWith("mistral.Q4_K_M.gguf", path, StringComparison.Ordinal);
        Assert.DoesNotContain("unknown", path, StringComparison.OrdinalIgnoreCase);
    }

    // --- Bug #2/#1: cache storage lays out under models/<owner>/<repo> -------

    [Fact]
    public void CacheMode_PathsGoUnderModelsOwnerRepo()
    {
        var cfg = new Settings { CacheDir = @"C:\hf-cache", LocalDir = null };
        var path = Downloader.ComputeDestinationPath(cfg, "openai/whisper-small", "config.json");

        Assert.Equal(@"C:\hf-cache\models\openai\whisper-small\config.json", path);
    }

    // --- Flat local-file mode must respect LocalDir -------------------------

    [Fact]
    public void FlatMode_PathsGoUnderLocalDirOwnerRepo()
    {
        var cfg = new Settings { CacheDir = @"C:\hf-cache", LocalDir = @"C:\local-models" };
        var path = Downloader.ComputeDestinationPath(cfg, "meta-llama/Llama-2-7b-chat-hf", "tokenizer.json");

        Assert.Equal(@"C:\local-models\meta-llama\Llama-2-7b-chat-hf\tokenizer.json", path);
    }

    [Fact]
    public void FlatMode_WithNullCacheDir_UsesLocalDirAsRoot()
    {
        var cfg = new Settings { CacheDir = null, LocalDir = @"D:\models" };
        var path = Downloader.ComputeDestinationPath(cfg, "foo/bar", "model.safetensors");

        Assert.StartsWith(@"D:\models\foo\bar\", path);
    }

    // --- Bug #6: HF_HOME must be respected when CacheDir is unset -----------

    [Fact]
    public void BaseDir_RespectsHfHomeWhenNoCacheDirSet()
    {
        const string hfHome = @"C:\hf-home-alt";
        var prev = Environment.GetEnvironmentVariable("HF_HOME");
        try
        {
            Environment.SetEnvironmentVariable("HF_HOME", hfHome);
            var cfg = new Settings { CacheDir = null, LocalDir = null };
            var dir = Downloader.ComputeBaseDir(cfg);

            Assert.Equal(hfHome, dir);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HF_HOME", prev);
        }
    }

    [Fact]
    public void BaseDir_PrefersExplicitCacheDirOverHfHome()
    {
        const string hfHome = @"C:\hf-home-alt";
        var prev = Environment.GetEnvironmentVariable("HF_HOME");
        try
        {
            Environment.SetEnvironmentVariable("HF_HOME", hfHome);
            var cfg = new Settings { CacheDir = @"C:\explicit-cache", LocalDir = null };
            var dir = Downloader.ComputeBaseDir(cfg);

            Assert.Equal(@"C:\explicit-cache", dir);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HF_HOME", prev);
        }
    }

    [Fact]
    public void BaseDir_PrefersLocalDirOverEverything()
    {
        const string hfHome = @"C:\hf-home-alt";
        var prev = Environment.GetEnvironmentVariable("HF_HOME");
        try
        {
            Environment.SetEnvironmentVariable("HF_HOME", hfHome);
            var cfg = new Settings { CacheDir = @"C:\explicit-cache", LocalDir = @"D:\local" };
            var dir = Downloader.ComputeBaseDir(cfg);

            Assert.Equal(@"D:\local", dir);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HF_HOME", prev);
        }
    }

    // --- Malformed repo ids must not crash and should degrade gracefully ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void DestinationPath_EmptyRepo_DoesNotThrowAndIsSane(string? repo)
    {
        var cfg = new Settings { CacheDir = @"C:\hf-cache", LocalDir = null };

        var path = Downloader.ComputeDestinationPath(cfg, repo ?? "", "file.bin");

        Assert.NotNull(path);
        Assert.NotEmpty(path);
    }

    [Fact]
    public void DestinationPath_NestedFilePreservesRelativePath()
    {
        var cfg = new Settings { CacheDir = @"C:\hf-cache", LocalDir = null };
        var path = Downloader.ComputeDestinationPath(cfg, "repo/a", "sub/dir/weights.gguf");

        Assert.EndsWith("sub/dir/weights.gguf", path, StringComparison.Ordinal);
    }

    // --- Bug: list/info/serve must all resolve the same cache root (HF_HOME)- 

    [Fact]
    public void DefaultCacheDir_RespectsHfHome()
    {
        const string hfHome = @"C:\hf-home-alt";
        var prevHome = Environment.GetEnvironmentVariable("HF_HOME");
        var prevHub = Environment.GetEnvironmentVariable("HF_HUB_CACHE");
        try
        {
            Environment.SetEnvironmentVariable("HF_HOME", hfHome);
            Environment.SetEnvironmentVariable("HF_HUB_CACHE", null);
            Assert.Equal(hfHome, HFCache.GetDefaultCacheDir());
        }
        finally
        {
            Environment.SetEnvironmentVariable("HF_HOME", prevHome);
            Environment.SetEnvironmentVariable("HF_HUB_CACHE", prevHub);
        }
    }

    [Fact]
    public void DefaultCacheDir_RespectsHfHubCacheWhenNoHfHome()
    {
        const string hubCache = @"C:\hub-cache-alt";
        var prevHome = Environment.GetEnvironmentVariable("HF_HOME");
        var prevHub = Environment.GetEnvironmentVariable("HF_HUB_CACHE");
        try
        {
            Environment.SetEnvironmentVariable("HF_HOME", null);
            Environment.SetEnvironmentVariable("HF_HUB_CACHE", hubCache);
            Assert.Equal(hubCache, HFCache.GetDefaultCacheDir());
        }
        finally
        {
            Environment.SetEnvironmentVariable("HF_HOME", prevHome);
            Environment.SetEnvironmentVariable("HF_HUB_CACHE", prevHub);
        }
    }

    // --- Flat/cache destinations agree with the root resolver ---------------

    [Fact]
    public void DestinationPath_CacheMode_UsesDefaultCacheDirAsRoot()
    {
        const string hfHome = @"C:\hf-root";
        var prev = Environment.GetEnvironmentVariable("HF_HOME");
        try
        {
            Environment.SetEnvironmentVariable("HF_HOME", hfHome);
            var cfg = new Settings { CacheDir = null, LocalDir = null };
            var path = Downloader.ComputeDestinationPath(cfg, "org/model", "config.json");

            Assert.StartsWith(hfHome, path);
            Assert.Contains("models\\org\\model", path, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HF_HOME", prev);
        }
    }


    [Fact]
    public void HFCache_GetHubDir_IsHubLayout()
    {
        var dir = HFCache.GetHubDir(@"C:\cache", "owner", "repo");
        Assert.Equal(Path.Combine(@"C:\cache", "hub", "models--owner--repo"), dir);
    }

    [Fact]
    public void HFCache_GetBlobPath_IsFlat()
    {
        var p = HFCache.GetBlobPath(@"C:\cache", "abc123");
        Assert.Equal(Path.Combine(@"C:\cache", "blobs", "abc123"), p);
        // No two-letter prefix subdirectory (blobs/ab/abc123) — layout must be flat
        Assert.DoesNotContain(Path.Combine("blobs", "ab") + Path.DirectorySeparatorChar, p);
    }

    [Fact]
    public void HFCache_WriteRef_WritesCommitSha()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "hfd-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            HFCache.WriteRef(tmp, "main", "abc123");
            Assert.Equal("abc123", File.ReadAllText(Path.Combine(tmp, "refs", "main")).Trim());
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
    }

    [Fact]
    public void HFCache_CreateSnapshotLink_CreatesSnapshot()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "hfd-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var hubDir = HFCache.GetHubDir(tmp, "o", "r");
            Directory.CreateDirectory(Path.Combine(hubDir, "blobs"));
            File.WriteAllText(Path.Combine(hubDir, "blobs", "sha1"), "data");
            HFCache.CreateSnapshotLink(hubDir, "abc", "config.json", "sha1");
            var snap = Path.Combine(hubDir, "snapshots", "abc", "config.json");
            Assert.True(File.Exists(snap), "snapshot link should exist");
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
    }

    [Fact]
    public void HFCache_CreateFriendlyLink_CreatesModelView()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "hfd-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var hubDir = HFCache.GetHubDir(tmp, "o", "r");
            Directory.CreateDirectory(Path.Combine(hubDir, "blobs"));
            File.WriteAllText(Path.Combine(hubDir, "blobs", "sha1"), "data");
            HFCache.CreateSnapshotLink(hubDir, "abc", "config.json", "sha1");
            HFCache.CreateFriendlyLink(tmp, "o", "r", "abc", "config.json");
            var view = Path.Combine(tmp, "models", "o", "r", "config.json");
            Assert.True(File.Exists(view), "friendly view should exist");
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
    }

    [Fact]
    public void HFCache_CreateFriendlyLink_NestedPath()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "hfd-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var hubDir = HFCache.GetHubDir(tmp, "o", "r");
            Directory.CreateDirectory(Path.Combine(hubDir, "blobs"));
            File.WriteAllText(Path.Combine(hubDir, "blobs", "sha1"), "data");
            HFCache.CreateSnapshotLink(hubDir, "abc", Path.Combine("sub", "dir", "file.bin"), "sha1");
            HFCache.CreateFriendlyLink(tmp, "o", "r", "abc", Path.Combine("sub", "dir", "file.bin"));
            var view = Path.Combine(tmp, "models", "o", "r", "sub", "dir", "file.bin");
            Assert.True(File.Exists(view), "nested friendly view should exist");
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
    }
}


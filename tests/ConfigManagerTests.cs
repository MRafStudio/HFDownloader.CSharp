using HFDownloader.CSharp;

namespace HFDownloader.Tests;

/// <summary>
/// Tests for the config file parser (config init/show/set).
/// </summary>
public class ConfigManagerTests
{
    [Fact]
    public void Load_ParsesKeyValuePairs()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hf-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.yaml");
            File.WriteAllText(path, "# comment\nendpoint: https://huggingface.co\ncacheDir:\nproxy: \"http://127.0.0.1:10809\"\nconcurrency: 8\n");

            var cfg = ConfigManager.Load(path);
            Assert.Equal("https://huggingface.co", cfg["endpoint"]);
            Assert.Equal("http://127.0.0.1:10809", cfg["proxy"]); // quotes stripped
            Assert.Equal("8", cfg["concurrency"]);
            Assert.False(cfg.ContainsKey("cacheDir") && !string.IsNullOrEmpty(cfg["cacheDir"])); // empty value present
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_MissingFile_ReturnsEmpty()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hf-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var cfg = ConfigManager.Load(Path.Combine(dir, "nope.yaml"));
            Assert.Empty(cfg);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Save_ThenLoad_RoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hf-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.yaml");
            ConfigManager.Save(new Dictionary<string, string> { ["endpoint"] = "https://hf-mirror.com", ["proxy"] = "http://p:8080" }, path);
            var cfg = ConfigManager.Load(path);
            Assert.Equal("https://hf-mirror.com", cfg["endpoint"]);
            Assert.Equal("http://p:8080", cfg["proxy"]);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

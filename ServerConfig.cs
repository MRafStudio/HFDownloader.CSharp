// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

namespace HFDownloader.CSharp;

/// <summary>
/// Server configuration for the REST API + WebSocket server.
/// Mirrors the Go server.Config struct.
/// </summary>
public class ServerConfig
{
    /// <summary>Server listen address (default: 0.0.0.0).</summary>
    public string Addr { get; set; } = "0.0.0.0";

    /// <summary>Server listen port (default: 8080).</summary>
    public int Port { get; set; } = 8080;

    /// <summary>HuggingFace access token.</summary>
    public string? Token { get; set; }

    /// <summary>Output directory for models (default: ./Models).</summary>
    public string ModelsDir { get; set; } = "./Models";

    /// <summary>Output directory for datasets (default: ./Datasets).</summary>
    public string DatasetsDir { get; set; } = "./Datasets";

    /// <summary>HuggingFace cache directory for v3 mode.</summary>
    public string? CacheDir { get; set; }

    /// <summary>
    /// LocalDir enables flat/local-file mode: every download writes real files
    /// into &lt;LocalDir&gt;/&lt;owner&gt;/&lt;repo&gt; instead of the HF cache layout.
    /// </summary>
    public string? LocalDir { get; set; }

    /// <summary>Parallel HTTP connections per file (default: 8).</summary>
    public int Concurrency { get; set; } = 8;

    /// <summary>Max simultaneous file downloads (default: 3).</summary>
    public int MaxActive { get; set; } = 3;

    /// <summary>Minimum file size for multipart download (default: 32MiB).</summary>
    public string MultipartThreshold { get; set; } = "32MiB";

    /// <summary>Verification mode: none, size, sha256 (default: size).</summary>
    public string Verify { get; set; } = "size";

    /// <summary>Number of retry attempts (default: 4).</summary>
    public int Retries { get; set; } = 4;

    /// <summary>CORS allowed origins (empty = allow all).</summary>
    public string[] AllowedOrigins { get; set; } = Array.Empty<string>();

    /// <summary>Custom HuggingFace endpoint.</summary>
    public string? Endpoint { get; set; }

    /// <summary>Basic auth username (empty = no auth).</summary>
    public string? AuthUser { get; set; }

    /// <summary>Basic auth password.</summary>
    public string? AuthPass { get; set; }

    /// <summary>Proxy configuration.</summary>
    public ProxyConfig? Proxy { get; set; }

    /// <summary>Build version string (injected via CLI).</summary>
    public string Version { get; set; } = "dev";

    /// <summary>
    /// Returns a snapshot of settings that are mutable via POST /api/settings.
    /// </summary>
    public ServerConfig CloneMutable()
    {
        return new ServerConfig
        {
            Token = Token,
            ModelsDir = ModelsDir,
            DatasetsDir = DatasetsDir,
            CacheDir = CacheDir,
            LocalDir = LocalDir,
            Concurrency = Concurrency,
            MaxActive = MaxActive,
            MultipartThreshold = MultipartThreshold,
            Verify = Verify,
            Retries = Retries,
            Endpoint = Endpoint,
            Proxy = Proxy,
        };
    }
}

/// <summary>
/// Default configuration with sensible defaults.
/// </summary>
public static class ServerConfigDefaults
{
    public static ServerConfig Create() => new()
    {
        Addr = "0.0.0.0",
        Port = 8080,
        ModelsDir = "./Models",
        DatasetsDir = "./Datasets",
        Concurrency = 8,
        MaxActive = 3,
        MultipartThreshold = "32MiB",
        Verify = "size",
        Retries = 4,
    };
}

// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace HFDownloader.CSharp;

/// <summary>
/// Manages the hfdownloader configuration file (~/.config/hfdownloader/config.yaml).
/// Mirrors the original Go config commands (init/path/show).
/// </summary>
public static class ConfigManager
{
    public static string GetPath()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".config", "hfdownloader", "config.yaml");
    }

    /// <summary>
    /// Creates a default configuration file if it does not exist yet.
    /// </summary>
    public static void Init()
    {
        var path = GetPath();
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        if (File.Exists(path))
            return;
        File.WriteAllText(path, DefaultConfig);
    }

    /// <summary>
    /// Loads configuration as key/value pairs (case-insensitive keys).
    /// </summary>
    public static Dictionary<string, string> Load()
        => Load(GetPath());

    public static Dictionary<string, string> Load(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path))
            return result;
        foreach (var line in File.ReadAllLines(path))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("#"))
                continue;
            var idx = trimmed.IndexOf(':');
            if (idx <= 0)
                continue;
            var key = trimmed[..idx].Trim();
            var val = trimmed[(idx + 1)..].Trim();
            result[key] = Unquote(val);
        }
        return result;
    }

    public static void Set(string key, string value)
    {
        var dict = Load();
        dict[key] = value;
        Save(dict);
    }

    public static void Save(Dictionary<string, string> dict)
        => Save(dict, GetPath());

    public static void Save(Dictionary<string, string> dict, string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var sb = new StringBuilder();
        sb.AppendLine("# HFDownloader configuration");
        foreach (var (k, v) in dict)
            sb.AppendLine($"{k}: {(string.IsNullOrEmpty(v) ? "" : $"\"{v}\"")}");
        File.WriteAllText(path, sb.ToString());
    }

    private static string Unquote(string s)
    {
        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"')
            return s[1..^1];
        return s;
    }

    private const string DefaultConfig = "# HFDownloader configuration\nendpoint: https://huggingface.co\ncacheDir:\nconcurrency: 4\nretries: 4\nproxy:\nverify: true\n";
}

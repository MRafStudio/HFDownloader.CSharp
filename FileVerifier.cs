// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace HFDownloader.CSharp;

/// <summary>
/// Represents a verification error when file verification fails.
/// Mirrors Go's VerificationError from errors.go.
/// </summary>
public class VerificationError : Exception
{
    public string Path { get; }
    public string Expected { get; }
    public string Actual { get; }
    public string Method { get; } // "sha256", "size", "etag"

    public VerificationError(string path, string expected, string actual, string method)
        : base($"verification failed for {path}: {method} mismatch (expected {expected}, got {actual})")
    {
        Path = path;
        Expected = expected;
        Actual = actual;
        Method = method;
    }
}

/// <summary>
/// Represents an error from the HuggingFace API.
/// Mirrors Go's APIError from errors.go.
/// </summary>
public class APIError : Exception
{
    public int StatusCode { get; }
    public string Status { get; }
    public new string Message { get; }
    public string URL { get; }

    public APIError(int statusCode, string status, string message, string url)
        : base($"API error {statusCode} ({status}): {message}")
    {
        StatusCode = statusCode;
        Status = status;
        Message = message;
        URL = url;
    }

    /// <summary>
    /// Returns true if the error might succeed on retry.
    /// </summary>
    public bool IsRetryable()
    {
        return StatusCode == 429 || StatusCode == 500 || StatusCode == 502 || StatusCode == 503 || StatusCode == 504;
    }
}

/// <summary>
/// Verification utilities for downloaded files.
/// Mirrors Go's verify.go.
/// </summary>
public static class FileVerifier
{
    private const int BufferSize = 81920; // 80KB buffer for streaming hash

    /// <summary>
    /// Checks a freshly downloaded file against the strongest reference available.
    /// - If the plan carries an expected content SHA256, verify it regardless of cfg.Verify.
    /// - Otherwise fall back to cfg.Verify mode.
    /// </summary>
    public static async Task<VerificationError?> VerifyDownloaded(
        HttpClient http,
        string cacheDir,
        Settings config,
        PlanItem item,
        string dstPath,
        string relPath,
        CancellationToken ct = default)
    {
        // If we have a known SHA256 (always true for LFS), verify it
        if (!string.IsNullOrEmpty(item.SHA256))
        {
            return CheckSHA256(dstPath, item.SHA256, relPath, "sha256");
        }

        switch (config.Verify)
        {
            case "none":
                return null;

            case "sha256":
            case "etag":
                // Try to get remote hash via HEAD request
                var remoteSha = await HeadForETag(http, config.Token ?? "", item, cacheDir);
                if (!string.IsNullOrEmpty(remoteSha))
                    return CheckSHA256(dstPath, remoteSha, relPath, config.Verify);

                // Fall back to size check
                if (item.Size > 0)
                    return CheckSize(dstPath, item.Size, relPath);
                return null;

            case "size":
            default:
                if (item.Size > 0)
                    return CheckSize(dstPath, item.Size, relPath);
                return null;
        }
    }

    /// <summary>
    /// Verifies a downloaded file against an expected SHA256.
    /// Returns VerificationError on mismatch, null on success.
    /// </summary>
    public static VerificationError? CheckSHA256(string path, string expected, string relPath, string method)
    {
        var sum = ComputeSHA256(path);
        if (!string.Equals(sum, expected, StringComparison.OrdinalIgnoreCase))
            return new VerificationError(relPath, expected, sum, method);
        return null;
    }

    /// <summary>
    /// Verifies a downloaded file's size against the expected size.
    /// </summary>
    public static VerificationError? CheckSize(string path, long expected, string relPath)
    {
        if (!File.Exists(path))
            return new VerificationError(relPath, expected.ToString(), "missing", "size");

        var fileInfo = new FileInfo(path);
        if (fileInfo.Length != expected)
            return new VerificationError(relPath, expected.ToString(), fileInfo.Length.ToString(), "size");
        return null;
    }

    /// <summary>
    /// Checks if a file already exists and matches expected hash/size.
    /// Returns (skip, reason) tuple.
    /// </summary>
    public static (bool Skip, string Reason) ShouldSkipLocal(PlanItem item, string dstPath)
    {
        if (!File.Exists(dstPath))
            return (false, "");

        // Quick size check first: if known and different, don't skip
        if (item.Size > 0 && new FileInfo(dstPath).Length != item.Size)
            return (false, "");

        // LFS with known sha: compute and compare
        if (item.LFS && !string.IsNullOrEmpty(item.SHA256))
        {
            var sum = ComputeSHA256(dstPath);
            if (string.Equals(sum, item.SHA256, StringComparison.OrdinalIgnoreCase))
                return (true, "sha256 match");
            // size matched but sha mismatched -> re-download
            return (false, "");
        }

        // Non-LFS (or unknown sha): size match is sufficient
        if (item.Size > 0 && new FileInfo(dstPath).Length == item.Size)
            return (true, "size match");

        return (false, "");
    }

    /// <summary>
    /// Computes the SHA256 hash of a file, streaming through buffer.
    /// </summary>
    public static string ComputeSHA256(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(stream);
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// Fetches content hash via HEAD request for etag/sha256 verification.
    /// Returns the remote SHA256 or empty string if not available.
    /// </summary>
    private static async Task<string?> HeadForETag(HttpClient http, string token, PlanItem item, string cacheDir)
    {
        try
        {
            var endpoint = "https://huggingface.co";
            var url = item.Size > 0
                ? $"{endpoint}/{cacheDir}/resolve/main/{item.RelativePath}"
                : $"{endpoint}/{cacheDir}/resolve/main/{item.RelativePath}";

            using var request = new HttpRequestMessage(HttpMethod.Head, url);
            if (!string.IsNullOrEmpty(token))
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, CancellationToken.None);

            // Try to get ETag
            var etag = response.Headers.TryGetValues("etag", out var values)
                ? values.FirstOrDefault()?.Trim('"')
                : "";

            if (!string.IsNullOrEmpty(etag) && etag.Length >= 66)
            {
                // HuggingFace ETag for LFS files contains the SHA256
                var sha = etag.Substring(0, 64);
                return sha;
            }

            return null;
        }
        catch
        {
            return null;
        }
    }
}

// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace HFDownloader.CSharp;

/// <summary>
/// Utility functions ported from Go utils.go.
/// Mirrors Go's IsValidModelName, parseSizeString, defaultString, backoff.
/// </summary>
public static class Utils
{
    /// <summary>
    /// Checks if the model name is in "owner/name" format.
    /// </summary>
    public static bool IsValidModelName(string modelName)
    {
        if (string.IsNullOrEmpty(modelName) || !modelName.Contains("/"))
            return false;

        var parts = modelName.Split('/');
        return parts.Length == 2 && !string.IsNullOrEmpty(parts[0]) && !string.IsNullOrEmpty(parts[1]);
    }

    /// <summary>
    /// Returns s if non-empty, otherwise def.
    /// </summary>
    public static string DefaultString(string s, string def)
    {
        return string.IsNullOrEmpty(s) ? def : s;
    }

    /// <summary>
    /// Parses a human-readable size string (e.g., "32MiB", "256MB") to bytes.
    /// Supports binary (KiB, MiB, GiB) and decimal (KB, MB, GB) units.
    /// </summary>
    public static long ParseSizeString(string s, long def = 0)
    {
        if (string.IsNullOrEmpty(s))
            return def;

        s = s.Trim();

        // Try parsing as plain number first
        if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var plainNum))
            return plainNum;

        // Parse number + unit
        var upper = s.ToUpper(CultureInfo.InvariantCulture);
        var unitStart = 0;
        var numStr = "";

        for (var i = 0; i < upper.Length; i++)
        {
            if (char.IsDigit(upper[i]) || upper[i] == '.' || upper[i] == ',')
                numStr += upper[i].ToString(CultureInfo.InvariantCulture);
            else
            {
                unitStart = i;
                break;
            }
        }

        if (string.IsNullOrEmpty(numStr))
            return def;

        if (!double.TryParse(numStr.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
            return def;

        var unit = upper.Substring(unitStart).Trim();

        return unit switch
        {
            "B" or "" => (long)n,
            "KB" => (long)(n * 1000),
            "MB" => (long)(n * 1000 * 1000),
            "GB" => (long)(n * 1000 * 1000 * 1000),
            "TB" => (long)(n * 1000 * 1000 * 1000 * 1000),
            "KIB" => (long)(n * 1024),
            "MIB" => (long)(n * 1024 * 1024),
            "GIB" => (long)(n * 1024 * 1024 * 1024),
            "TIB" => (long)(n * 1024 * 1024 * 1024 * 1024),
            _ => throw new ArgumentException($"Unknown size unit: {unit}")
        };
    }

    /// <summary>
    /// Exponential backoff with jitter for retries.
    /// Mirrors Go's backoff struct.
    /// </summary>
    public class RetryBackoff
    {
        private readonly TimeSpan _max;
        private readonly double _mult;
        private readonly TimeSpan _jitter;
        private TimeSpan _next;

        public RetryBackoff(TimeSpan? initial = null, TimeSpan? max = null, double mult = 1.6, TimeSpan? jitter = null)
        {
            _next = initial ?? TimeSpan.FromMilliseconds(400);
            _max = max ?? TimeSpan.FromSeconds(10);
            _mult = mult;
            _jitter = jitter ?? TimeSpan.FromMilliseconds(120);
        }

        /// <summary>
        /// Returns the next backoff duration.
        /// </summary>
        public TimeSpan Next()
        {
            // Add jitter based on nano-time-like randomness
            var jitterMs = (int)(_jitter.TotalMilliseconds * (DateTime.Now.Ticks % 3));
            var totalMs = _next.TotalMilliseconds + jitterMs;
            var result = TimeSpan.FromMilliseconds(totalMs);

            // Exponential increase
            _next = TimeSpan.FromMilliseconds(_next.TotalMilliseconds * _mult);
            if (_next > _max)
                _next = _max;

            return result;
        }

        /// <summary>
        /// Resets the backoff to initial value.
        /// </summary>
        public void Reset()
        {
            _next = TimeSpan.FromMilliseconds(400);
        }
    }

    /// <summary>
    /// Sleeps for the given duration or returns false if cancelled.
    /// </summary>
    public static async Task<bool> SleepCancellableAsync(TimeSpan duration, CancellationToken ct)
    {
        try
        {
            await Task.Delay(duration, ct);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}

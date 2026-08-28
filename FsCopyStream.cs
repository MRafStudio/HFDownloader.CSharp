// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.IO;

namespace HFDownloader.CSharp;

/// <summary>
/// Copies src to dst by streaming through a fixed buffer, so a
/// multi-gigabyte blob is never loaded fully into memory.
/// The destination's parent directory is created and the
/// source file mode is preserved. The write is atomic-ish: data is written to a
/// temp file in the destination directory and renamed into place, so an
/// interrupted copy never leaves a half-written blob at the final path.
/// Mirrors Go's CopyFileStream from fscopy.go.
/// </summary>
public static class FsCopyStream
{
    private const int BufferSize = 81920; // 80KB buffer

    /// <summary>
    /// Streams copy of src to dst with atomic rename.
    /// </summary>
    public static void CopyFileStream(string src, string dst)
    {
        using var inStream = File.OpenRead(src);
        var info = new FileInfo(src);

        var dstDir = Path.GetDirectoryName(dst);
        if (!string.IsNullOrEmpty(dstDir) && !Directory.Exists(dstDir))
            Directory.CreateDirectory(dstDir);

        var tmpFile = Path.Combine(Path.GetDirectoryName(dst) ?? ".", $".hfd-tmp-{Guid.NewGuid()}");

        try
        {
            using var outStream = File.Create(tmpFile, BufferSize);
            inStream.CopyToAsync(outStream, BufferSize).Wait();
            outStream.Flush(true);
            outStream.Dispose();

            // Preserve file attributes
            var destInfo = new FileInfo(tmpFile);
            destInfo.Attributes = info.Attributes;

            File.Move(tmpFile, dst, true);
        }
        catch
        {
            // Best-effort cleanup
            try { File.Delete(tmpFile); } catch { }
            throw;
        }
    }

    /// <summary>
    /// Reports whether two files have byte-identical content by
    /// comparing their SHA256 digests.
    /// </summary>
    public static bool SameFileSHA256(string a, string b)
    {
        var hashA = ComputeSHA256(a);
        var hashB = ComputeSHA256(b);
        return hashA == hashB;
    }

    /// <summary>
    /// Computes the SHA256 hash of a file.
    /// </summary>
    public static string ComputeSHA256(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = sha.ComputeHash(stream);
        return Convert.ToHexStringLower(hash);
    }
}

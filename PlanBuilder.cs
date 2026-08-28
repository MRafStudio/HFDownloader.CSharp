// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

namespace HFDownloader.CSharp;

/// <summary>
/// PlanBuilder builds the download plan by scanning the repository tree.
/// </summary>
public static class PlanBuilder
{
    /// <summary>
    /// Build the file list without downloading.
    /// </summary>
    public static async Task<Plan> PlanRepo(Job job, Settings cfg, HuggingFaceApi api, CancellationToken ct = default)
    {
        return await ScanRepo(job, cfg, api, ct);
    }

    /// <summary>
    /// Walk the repo tree and build a download plan.
    /// </summary>
    public static async Task<Plan> ScanRepo(Job job, Settings cfg, HuggingFaceApi api, CancellationToken ct = default)
    {
        var items = new List<PlanItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // Fetch actual commit SHA for the revision
        RepoInfo? repoInfo = null;
        try
        {
            repoInfo = await api.FetchRepoInfo(job, cfg.Token, ct);
        }
        catch
        {
            // Fall back to revision name if API call fails (e.g., some mirrors)
            repoInfo = new RepoInfo(job.Revision, "", "", 0);
        }

        var commitSha = string.IsNullOrEmpty(repoInfo?.Sha) ? job.Revision : repoInfo.Sha;

        // Walk the tree and collect files
        await foreach (var node in api.WalkTree(job, cfg.Token, ct))
        {
            if (node.Type is not ("file" or "blob"))
                continue;

            var rel = node.Path;

            // Reject path-traversal entries
            if (UnsafeRepoPath(rel))
                throw new InvalidOperationException($"Refusing unsafe path from repo tree: {rel}");

            // Deduplicate by relative path
            if (!seen.Add(rel))
                continue;

            var name = Path.GetFileName(rel);
            var nameLower = name.ToLowerInvariant();
            var relLower = rel.ToLowerInvariant();
            var isLFS = node.Lfs != null;

            // Check excludes first
            if (job.Excludes != null)
            {
                foreach (var ex in job.Excludes)
                {
                    var exLower = ex.ToLowerInvariant();
                    if (nameLower.Contains(exLower) || relLower.Contains(exLower))
                        continue; // skip this file
                }
            }

            // Determine which filter (if any) matches this file name
            var matchedFilter = "";
            if (isLFS && job.Filters != null && job.Filters.Length > 0)
            {
                foreach (var f in job.Filters)
                {
                    var fLower = f.ToLowerInvariant();
                    if (FilterMatches(nameLower, fLower, job.ExactMatch))
                    {
                        if (f.Length > matchedFilter.Length)
                            matchedFilter = f;
                    }
                }

                // If filters provided and none matched, skip typical large LFS blobs
                if (string.IsNullOrEmpty(matchedFilter))
                {
                    var ext = Path.GetExtension(name).ToLowerInvariant();
                    if (ext is ".bin" or ".safetensors" or ".zip" ||
                        nameLower.EndsWith(".gguf") || nameLower.EndsWith(".ggml"))
                        continue;
                }
            }

            // Build URL and file size
            var urlStr = isLFS ? api.LfsUrl(job, rel) : api.RawUrl(job, rel);

            // For LFS files, ALWAYS use Lfs.Size (node.Size is the pointer file size, not actual)
            var size = (isLFS && node.Lfs?.Size > 0) ? node.Lfs!.Size : node.Size;

            // Assume LFS files support range requests
            var acceptRanges = isLFS;

            var sha = node.Sha256;
            if (string.IsNullOrEmpty(sha) && node.Lfs != null)
            {
                sha = node.Lfs.Sha256 ?? node.Lfs.Oid;
            }

            items.Add(new PlanItem(
                RelativePath: rel,
                URL: urlStr,
                LFS: isLFS,
                SHA256: sha,
                Size: size,
                AcceptRanges: acceptRanges,
                Subdir: string.IsNullOrEmpty(matchedFilter) ? null : matchedFilter
            ));
        }

        return new Plan(items, commitSha);
    }

    /// <summary>
    /// Reports whether a relative path would escape the repository root.
    /// </summary>
    private static bool UnsafeRepoPath(string rel)
    {
        if (string.IsNullOrEmpty(rel))
            return true;
        if (rel.Contains('\\') || rel.StartsWith("/") || Path.IsPathRooted(rel))
            return true;
        var cleaned = Path.GetFullPath(rel);
        return cleaned == "." || cleaned == ".." || cleaned.StartsWith("../");
    }

    /// <summary>
    /// Reports whether filter fLower matches the file name nameLower.
    /// In substring mode (default) it uses a plain substring check.
    /// In exact mode it matches when fLower equals either the whole file name
    /// or a single delimiter-bounded segment of the name.
    /// </summary>
    public static bool FilterMatches(string nameLower, string fLower, bool exact)
    {
        if (!exact)
            return nameLower.Contains(fLower);

        // Whole-name match
        if (fLower == nameLower || fLower == Path.GetFileNameWithoutExtension(nameLower))
            return true;

        // Segment match (delimiters: '-', '.', ' ')
        foreach (var seg in nameLower.Split(['-', '.', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == fLower)
                return true;
        }

        return false;
    }
}

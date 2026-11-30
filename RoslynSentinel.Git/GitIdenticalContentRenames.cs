using System.Text;

namespace RoslynSentinel.Git;

/// <summary>
/// Tier-2 rename facts for a <c>status</c> result: a deleted path whose HEAD blob equals the text of an untracked file (exact ordinal compare
/// after the same BOM drop the readers apply), bounded to <see cref="MaxCandidates"/> deleted and <see cref="MaxCandidates"/> untracked paths and
/// files of at most <see cref="MaxFileBytes"/> bytes. Empty files are never paired (every empty file equals every other). Fail-open: any
/// IO or argument failure yields no pairs. The caller renders the pairs; this class only reads blobs and working files.
/// DTO-EXEMPT: no new data type; a pair is a value tuple (repo-relative deleted path, repo-relative untracked path).
/// </summary>
internal static class GitIdenticalContentRenames
{
    /// <summary>Most deleted paths, and most untracked paths, considered.</summary>
    internal const int MaxCandidates = 20;

    /// <summary>Largest file read (on disk, and the HEAD blob as characters).</summary>
    internal const long MaxFileBytes = 1024 * 1024;

    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Pairs each unclaimed deleted path with the first (path order) unclaimed untracked file holding exactly its HEAD content, ordered by
    /// deleted then untracked path. A deleted content pairs at most once. Paths are repo-root-relative with '/'. Never throws for IO or argument failures.
    /// </summary>
    internal static IReadOnlyList<(string Deleted, string Untracked)> Find(
        IGitReader reader,
        string gitRoot,
        IReadOnlyList<string> deleted,
        IReadOnlyList<string> untracked,
        ISet<string> claimedDeleted,
        ISet<string> claimedUntracked)
    {
        try
        {
            var deletedContent = new List<(string Path, string Content)>();
            foreach (var path in deleted.Where(p => !claimedDeleted.Contains(p)).Take(MaxCandidates))
            {
                var head = reader.ReadBlobAtHead(gitRoot, path, GitTimeout);
                if (!string.IsNullOrEmpty(head) && head.Length <= MaxFileBytes)
                {
                    deletedContent.Add((path, head));
                }
            }

            var pairs = new List<(string Deleted, string Untracked)>();
            if (deletedContent.Count > 0)
            {
                foreach (var path in untracked.Where(p => !claimedUntracked.Contains(p)).Take(MaxCandidates))
                {
                    var text = ReadWorkingText(gitRoot, path);
                    if (string.IsNullOrEmpty(text))
                    {
                        continue;
                    }

                    var index = deletedContent.FindIndex(d => string.Equals(d.Content, text, StringComparison.Ordinal));
                    if (index < 0)
                    {
                        continue;
                    }

                    pairs.Add((deletedContent[index].Path, path));
                    deletedContent.RemoveAt(index);
                    if (deletedContent.Count == 0)
                    {
                        break;
                    }
                }
            }

            return [.. pairs
                .OrderBy(p => p.Deleted, StringComparer.Ordinal)
                .ThenBy(p => p.Untracked, StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            return [];
        }
    }

    // The file's text as the readers present a blob: UTF-8 with a leading byte-order mark dropped. Null when the file is missing, over the size
    // cap or not valid UTF-8 (the replacement characters of a lenient decode could make two different files look equal).
    private static string? ReadWorkingText(string gitRoot, string relativePath)
    {
        var fullPath = Path.Combine(gitRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        var info = new FileInfo(fullPath);
        if (!info.Exists || info.Length > MaxFileBytes)
        {
            return null;
        }

        var bytes = File.ReadAllBytes(fullPath);
        var preamble = Encoding.UTF8.Preamble;
        var skip = bytes.AsSpan().StartsWith(preamble) ? preamble.Length : 0;
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes, skip, bytes.Length - skip);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }
}

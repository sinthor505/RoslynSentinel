using System.Text.Json;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Git;
using RoslynSentinel.Services.Basic.FileEdits;

namespace RoslynSentinel.Services.Basic.GitOps;

/// <summary>
/// Info findings that say which deleted path and which untracked path of a <c>Git(operation: status)</c> result are one file moved:
/// git shows an unstaged move as a deletion plus an untracked file until both are staged. Two tiers, both findings only (the status
/// payload is not touched).
/// Tier 1 is definitive: the operation blobs of <c>MoveFile</c> (tool name <c>move_file</c>, not marked <c>.undone</c>), each listing the
/// written destination and the deleted source. The blob is the durable source rather than <see cref="FileMoveMemory"/>, which is in
/// memory only, is cleared on a solution load, carries no change id and does not know about an undo.
/// Tier 2: a deleted path whose HEAD blob equals the text of an untracked file. The Git engine finds those pairs
/// (<see cref="IGitOperations.FindIdenticalContentRenames"/>: bounds, size cap and empty-file rule live there); this class only renders them.
/// Everything is fail-open: a hint is a convenience and never fails the status call.
/// DTO-EXEMPT: no new data type; a move pair is a value tuple (repo-relative source, repo-relative destination, change id).
/// </summary>
internal static class GitStatusRenameHints
{
    /// <summary>Most <c>move_file</c> blobs opened per status call, newest first.</summary>
    internal const int MaxMoveBlobsOpened = 100;

    private const long MaxBlobBytes = 32L * 1024 * 1024;
    private const string FindingSource = "Git";

    /// <summary>
    /// Tier 1 then tier 2 findings for <paramref name="status"/>, ordered by source path within each tier. <paramref name="movePairs"/> is null to
    /// skip tier 1 (a status of another repository). Paths in the status are repo-root-relative with '/'; <paramref name="gitRoot"/> is that root.
    /// <paramref name="offerStage"/> is true when a stage call on the same repository would be accepted.
    /// </summary>
    internal static IReadOnlyList<OtherDataItem> Findings(string gitRoot, GitStatusResult status, IReadOnlyList<MovePair>? movePairs, IGitOperations git, bool offerStage = false)
    {
        try
        {
            var deleted = DeletedPaths(status);
            var untracked = UntrackedPaths(status);
            if (deleted.Count == 0 || untracked.Count == 0)
            {
                return [];
            }

            var findings = new List<OtherDataItem>();
            var claimedDeleted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var claimedUntracked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (movePairs is not null)
            {
                findings.AddRange(MoveRecordFindings(deleted, untracked, movePairs, claimedDeleted, claimedUntracked));
            }

            findings.AddRange(IdenticalContentFindings(git, gitRoot, deleted, untracked, claimedDeleted, claimedUntracked, offerStage));
            return findings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            return [];
        }
    }

    /// <summary>
    /// Tier 1: each pair whose source is a deleted path and whose destination is an untracked path of the status, newest blob first
    /// as given. Claims both paths so tier 2 does not repeat them. Path comparison ignores case, as the file system does.
    /// </summary>
    internal static IReadOnlyList<OtherDataItem> MoveRecordFindings(
        IReadOnlyList<string> deleted,
        IReadOnlyList<string> untracked,
        IReadOnlyList<MovePair> movePairs,
        ISet<string> claimedDeleted,
        ISet<string> claimedUntracked)
    {
        var deletedLookup = deleted.ToDictionary(p => p, p => p, StringComparer.OrdinalIgnoreCase);
        var untrackedLookup = untracked.ToDictionary(p => p, p => p, StringComparer.OrdinalIgnoreCase);
        var matched = new List<MovePair>();
        foreach (var (source, destination, changeId) in movePairs)
        {
            if (!deletedLookup.TryGetValue(source, out var deletedPath)
                || !untrackedLookup.TryGetValue(destination, out var untrackedPath)
                || claimedDeleted.Contains(deletedPath)
                || claimedUntracked.Contains(untrackedPath))
            {
                continue;
            }

            claimedDeleted.Add(deletedPath);
            claimedUntracked.Add(untrackedPath);
            matched.Add(new MovePair(deletedPath, untrackedPath, changeId));
        }

        return [.. matched
            .OrderBy(m => m.Source, StringComparer.Ordinal)
            .ThenBy(m => m.Destination, StringComparer.Ordinal)
            .Select(m => new OtherDataItem(
                FindingSource,
                $"{m.Source} -> {m.Destination}: moved by MoveFile (changeId {m.ChangeId}); git shows it as D plus untracked until both are staged",
                FindingSeverity.Info))];
    }

    /// <summary>
    /// Tier 2: renders the pairs the Git engine found (<see cref="IGitOperations.FindIdenticalContentRenames"/>: a deleted path whose HEAD content an
    /// unclaimed untracked file holds exactly), already ordered by deleted then untracked path. With <paramref name="offerStage"/> each finding
    /// carries the retry that stages its pair; without it (another repository, where staging is refused) the message says to stage both.
    /// </summary>
    internal static IReadOnlyList<OtherDataItem> IdenticalContentFindings(
        IGitOperations git,
        string gitRoot,
        IReadOnlyList<string> deleted,
        IReadOnlyList<string> untracked,
        ISet<string> claimedDeleted,
        ISet<string> claimedUntracked,
        bool offerStage) =>
        [.. git.FindIdenticalContentRenames(gitRoot, deleted, untracked, claimedDeleted, claimedUntracked).Pairs
            .Select(p => offerStage
                ? new OtherDataItem(FindingSource, $"{p.Deleted} -> {p.Untracked}: renamed (identical content)", FindingSeverity.Info)
                {
                    Fact = StageBothRetry(p.Deleted, p.Untracked),
                }
                : new OtherDataItem(FindingSource, $"{p.Deleted} -> {p.Untracked}: renamed (identical content); stage both to record the rename", FindingSeverity.Info))];

    // The status call repeated as a stage of exactly the two paths. maxEntries and scope are status inputs that stage must not carry
    // (a scope other than listed is refused beside paths). A path that the comma list would split goes as a JSON array.
    private static RetryInputsHint StageBothRetry(string deleted, string untracked)
    {
        var needsJson = deleted.Contains(',') || untracked.Contains(',') || deleted.StartsWith('[');
        var paths = needsJson ? JsonSerializer.Serialize(new[] { deleted, untracked }) : $"{deleted},{untracked}";
        return new RetryInputsHint(new Dictionary<string, string> { ["operation"] = "stage", ["paths"] = paths }, ["maxEntries", "scope"]);
    }

    /// <summary>
    /// The (source, destination, change id) of every <c>move_file</c> blob under <paramref name="solutionRoot"/> that is not undone, newest first,
    /// as repo-relative paths with '/' (relative to <paramref name="gitRoot"/>). A path outside the repository is dropped. A chain of moves (A to B, then B to C) also yields the joined pair A to C, appended after the pairs it joins. Never throws.
    /// </summary>
    internal static IReadOnlyList<MovePair> ReadMovePairs(string? solutionRoot, string gitRoot)
    {
        var pairs = new List<MovePair>();
        try
        {
            if (string.IsNullOrWhiteSpace(solutionRoot))
            {
                return pairs;
            }

            var dir = Path.Combine(solutionRoot, ".roslynsentinel", "operations");
            if (!Directory.Exists(dir))
            {
                return pairs;
            }

            var blobs = Directory.EnumerateFiles(dir, MoveFileOperation.BlobSearchPattern)
                .Select(path => (BlobPath: path, Written: NotFoundEvidence.TimestampOf(path)))
                .Where(blob => blob.Written is not null)
                .OrderByDescending(blob => blob.Written)
                .ThenByDescending(blob => blob.BlobPath, StringComparer.Ordinal)
                .Take(MaxMoveBlobsOpened);
            foreach (var blob in blobs)
            {
                if (OperationBlobWriter.IsUndone(blob.BlobPath))
                {
                    continue;
                }

                pairs.AddRange(ReadMovePairsFromBlob(blob.BlobPath, solutionRoot, gitRoot));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A hint only: an unreadable operations folder costs the definitive tier, never the status call.
        }

        return JoinChains(pairs);
    }

    // Adds the joined pair of every chain head: a pair whose source is not the destination of another pair, followed through
    // Destination -> Source links (visited-set cycle guard) to the last destination. Only chains of 2+ links add a pair; a joined
    // pair that is a self-move or duplicates an existing pair is skipped. The original pairs are kept in order, joined pairs after them.
    private static List<MovePair> JoinChains(IReadOnlyList<MovePair> pairs)
    {
        var result = new List<MovePair>(pairs);
        for (var head = 0; head < pairs.Count; head++)
        {
            var source = pairs[head].Source;
            var isChainHead = true;
            for (var other = 0; other < pairs.Count; other++)
            {
                if (other != head && string.Equals(pairs[other].Destination, source, StringComparison.OrdinalIgnoreCase))
                {
                    isChainHead = false;
                    break;
                }
            }

            if (!isChainHead)
            {
                continue;
            }

            var visited = new HashSet<int> { head };
            var last = head;
            var links = 1;
            while (true)
            {
                var next = -1;
                for (var candidate = 0; candidate < pairs.Count; candidate++)
                {
                    if (!visited.Contains(candidate)
                        && string.Equals(pairs[candidate].Source, pairs[last].Destination, StringComparison.OrdinalIgnoreCase))
                    {
                        next = candidate;
                        break;
                    }
                }

                if (next < 0)
                {
                    break;
                }

                visited.Add(next);
                last = next;
                links++;
            }

            if (links < 2)
            {
                continue;
            }

            var destination = pairs[last].Destination;
            if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase)
                || result.Any(existing => string.Equals(existing.Source, source, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(existing.Destination, destination, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            result.Add(new MovePair(source, destination, pairs[last].ChangeId));
        }

        return result;
    }

    // One blob of MoveFileOperation.Name. Each created item (a destination) pairs to the deleted item (not created, no after-text) that its afterSourceFromFilePath names.
    // Deleted items that share one BeforeSource are ambiguous (OperationBlobWriter pairs by identical text with FirstOrDefault): their pairs are not returned,
    // and the tier-2 identical-content hint covers them. Unique pairs of the same blob are all returned.
    private static List<MovePair> ReadMovePairsFromBlob(string blobPath, string solutionRoot, string gitRoot)
    {
        var pairs = new List<MovePair>();
        try
        {
            if (new FileInfo(blobPath).Length > MaxBlobBytes)
            {
                return pairs;
            }

            using var document = JsonDocument.Parse(File.ReadAllBytes(blobPath));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryGet(root, "toolName", out var toolName) || toolName.ValueKind != JsonValueKind.String
                || !string.Equals(toolName.GetString(), MoveFileOperation.Name, StringComparison.Ordinal)
                || !TryGet(root, "changeId", out var changeId) || changeId.ValueKind != JsonValueKind.String
                || !TryGet(root, "items", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return pairs;
            }

            var id = changeId.GetString();
            if (string.IsNullOrEmpty(id))
            {
                return pairs;
            }

            var created = new List<(string FilePath, string? AfterSourceFromFilePath)>();
            var deleted = new List<(string FilePath, string? BeforeSource)>();
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !TryGet(item, "filePath", out var filePath) || filePath.ValueKind != JsonValueKind.String
                    || filePath.GetString() is not { } path)
                {
                    return pairs;
                }

                var isCreated = TryGet(item, "created", out var createdValue) && createdValue.ValueKind == JsonValueKind.True;
                var hasAfter = TryGet(item, "afterSource", out var after) && after.ValueKind == JsonValueKind.String;
                if (isCreated)
                {
                    var fromPath = TryGet(item, "afterSourceFromFilePath", out var fromValue) && fromValue.ValueKind == JsonValueKind.String ? fromValue.GetString() : null;
                    created.Add((path, fromPath));
                }
                else if (!hasAfter)
                {
                    var before = TryGet(item, "beforeSource", out var beforeValue) && beforeValue.ValueKind == JsonValueKind.String ? beforeValue.GetString() : null;
                    deleted.Add((path, before));
                }
            }

            var identicalBefore = deleted
                .Where(d => d.BeforeSource is not null)
                .GroupBy(d => d.BeforeSource, StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var destination in created)
            {
                // legacy single-move shape: no afterSourceFromFilePath
                var isLegacySingleMove = destination.AfterSourceFromFilePath is null && created.Count == 1 && deleted.Count == 1;
                if (destination.AfterSourceFromFilePath is null && !isLegacySingleMove)
                {
                    continue;
                }

                var matches = isLegacySingleMove
                    ? deleted
                    : deleted
                        .Where(d => string.Equals(d.FilePath, destination.AfterSourceFromFilePath, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                if (matches is not [var source])
                {
                    continue;
                }

                if (source.BeforeSource is { } sourceText && identicalBefore.Contains(sourceText))
                {
                    continue;
                }

                var relativeSource = RepoRelative(gitRoot, solutionRoot, source.FilePath);
                var relativeDestination = RepoRelative(gitRoot, solutionRoot, destination.FilePath);
                if (relativeSource is not null && relativeDestination is not null)
                {
                    pairs.Add(new MovePair(relativeSource, relativeDestination, id));
                }
            }

            return pairs;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            // A blob mid-write by another window, or malformed: skipped alone.
            return new List<MovePair>();
        }
    }

    private static string? RepoRelative(string gitRoot, string solutionRoot, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var relative = Path.GetRelativePath(gitRoot, Path.GetFullPath(path, solutionRoot)).Replace('\\', '/');
        return relative.StartsWith("../", StringComparison.Ordinal) || relative == ".." || Path.IsPathRooted(relative) ? null : relative;
    }

    private static bool TryGet(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    // Deleted paths of the status (staged or unstaged), path order, distinct.
    private static IReadOnlyList<string> DeletedPaths(GitStatusResult status) =>
        [.. status.Staged.Concat(status.Unstaged)
            .Where(e => e.Status == "deleted")
            .Select(e => e.Path)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(p => p, StringComparer.Ordinal)];

    // Untracked file paths of the status, path order; a collapsed directory entry (trailing '/') is not a file.
    private static IReadOnlyList<string> UntrackedPaths(GitStatusResult status) =>
        [.. status.Untracked
            .Where(p => !p.EndsWith('/'))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(p => p, StringComparer.Ordinal)];
}
/// <summary>One rename a <c>move_file</c> operation blob records: the repo-relative source and destination, and the blob's change id.</summary>
internal sealed record MovePair(string Source, string Destination, string ChangeId);

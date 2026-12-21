using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Common.EditApplication;

/// <summary>
/// Shared implementation of the validate-then-write-through pattern used by both
/// RefactoringStructuralTools (Basic) and AdvancedRefactoringTools (Advanced) -> previously
/// duplicated verbatim in each. Validates proposed changes against the current in-memory
/// solution and, unless <paramref name="dryRun"/> is set, writes them straight to disk via
/// <see cref="IWorkspaceManager.ApplyProposedChangesAsync"/> (write-through -> no
/// intermediate staging step). Rolls back any already-written files if a multi-file change
/// partially fails, so a change never lands half-applied.
/// </summary>
public static class ValidateAndApplyHelper
{
    /// <summary>
    /// Names the files a failed compile gate reports new errors in that the edit did not change, so the caller can
    /// say which other files still use what the edit removed or renamed. Returns null when every such file was edited.
    /// </summary>
    /// <param name="atomicRouteHint">Optional wording for the one-call route; defaults to a batch or a call-site-updating refactoring tool.</param>
    public static string? DescribeUntouchedFileErrors(IEnumerable<string> editedFilePaths, IEnumerable<string?> diagnosticFilePaths, string? atomicRouteHint = null)
    {
        var edited = editedFilePaths.ToList();
        var untouched = diagnosticFilePaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!.Trim().Replace('/', '\\'))
            .Where(p => !edited.Any(e => IsSameFilePath(e, p)))
            .Select(p => Path.GetFileName(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (untouched.Count == 0)
        {
            return null;
        }

        var shown = string.Join(", ", untouched.Take(5));
        var more = untouched.Count > 5 ? $" and {untouched.Count - 5} more" : string.Empty;
        var route = atomicRouteHint ?? "a batch with one item per file (each item has its own filePath), or a refactoring tool that updates call sites";
        return $"The new errors are in file(s) this edit did not change: {shown}{more}. They still use what this edit removed or renamed. " +
            // Facts and options only: the imperative "Make the change and every affected use in ONE call" steered models to
            // edit callers in tasks that require them unchanged (WideningRejectedByGate, 2026-11-23 overnight runs).
            $"Options: an edit that leaves those uses compiling, or one call that carries this edit and every affected use: {route}.";
    }

    /// <summary>
    /// True when two path strings name the same file: either separator, case-insensitive, and a workspace-relative path
    /// matches an absolute one that ends with it.
    /// </summary>
    public static bool IsSameFilePath(string first, string second)
    {
        var a = first.Trim().Replace('/', '\\');
        var b = second.Trim().Replace('/', '\\');
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        bool aRooted = Path.IsPathRooted(a);
        bool bRooted = Path.IsPathRooted(b);
        if (aRooted != bRooted)
        {
            var (absolute, relative) = aRooted ? (a, b) : (b, a);
            return absolute.EndsWith("\\" + relative, StringComparison.OrdinalIgnoreCase);
        }

        if (!aRooted)
        {
            return false;
        }

        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>The name the written files are detached under: the payload lands at <c>successData.changedFiles</c> in the result store.</summary>
    public const string ChangedFilesPayloadName = "changedFiles";

    /// <summary>
    /// Declares the updated text of every written file as the stored (not inline) <c>successData.changedFiles</c> payload of
    /// the current call, one <see cref="ChangedFile"/> per entry. A no-op when no <see cref="OperationContext"/> is set.
    /// A name can be detached once per call, but a tool may apply several batches in one call (per-project loops such as
    /// QualifyCrefs and the test-category apply), so later batches append to the list the first one detached.
    /// </summary>
    public static void DetachChangedFiles(IReadOnlyDictionary<FilePathWrapper, string> changes)
    {
        var context = OperationContext.Current;
        if (context is null || changes.Count == 0)
        {
            return;
        }

        var rows = changes.Select(entry => new ChangedFile((string)entry.Key, entry.Value)).ToList();
        // The batches of one call are applied one after another, so the list needs no lock.
        if (context.Detached.ExactlyOneOrDefault(detached => detached.Name == ChangedFilesPayloadName).Payload is List<ChangedFile> existing)
        {
            existing.AddRange(rows);
            return;
        }

        context.Detach(ChangedFilesPayloadName, rows);
    }

    /// <summary>
    /// Reads each path's current text: the committed workspace document when there is one (what the
    /// tool computed its edit against), otherwise the file on disk, otherwise null (a brand-new file).
    /// </summary>
    internal static async Task<Dictionary<string, string?>> ReadBeforeTextsAsync(
        IWorkspaceManager workspaceManager,
        IEnumerable<string> paths,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Solution? solution = null;
        foreach (var path in paths)
        {
            if (result.ContainsKey(path))
            {
                continue;
            }

            // The workspace document first: it is the text the tool actually computed its edit
            // against, and it also covers in-memory solutions whose paths are not real disk files.
            // Disk is the fallback for files that are not workspace documents.
            solution ??= await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var docId = solution.GetDocumentIdsWithFilePath(path).FirstOrDefault();
            if (docId != null)
            {
                result[path] = (await solution.GetDocument(docId)!.GetTextAsync(cancellationToken)).ToString();
            }
            else if (File.Exists(path))
            {
                result[path] = await File.ReadAllTextAsync(path, cancellationToken);
            }
            else
            {
                result[path] = null;
            }
        }

        return result;
    }

    /// <summary>
    /// Per-file added/removed line counts for every written file, then every deleted file (whose
    /// every line counts as removed).
    /// </summary>
    internal static List<FileLineChange> ComputeLineChanges(
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IReadOnlyCollection<FilePathWrapper>? deletePaths,
        Func<string, string?> beforeLookup)
    {
        var stats = new List<FileLineChange>();
        foreach (var (path, after) in changes)
        {
            stats.Add(FileLineChange.Compute(path, beforeLookup(path), after));
        }

        foreach (var path in deletePaths ?? [])
        {
            var before = beforeLookup(path);
            if (before != null)
            {
                stats.Add(FileLineChange.Compute(path, before, string.Empty));
            }
        }

        return stats;
    }

    /// <summary>
    /// Per-file added/removed line counts of <paramref name="changes"/> against each file's current text, for the preview-only
    /// (autoStage=false) path that has the proposed new text but no <see cref="ApplyOutcome"/>. The pre-image is read like
    /// <see cref="BuildDiffAsync"/> does (committed workspace document, else disk); a path that is neither is a new file (null before).
    /// </summary>
    public static async Task<List<FileLineChange>> ComputeLineChangesAsync(
        IWorkspaceManager workspaceManager,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        CancellationToken cancellationToken)
    {
        var beforeTexts = await ReadBeforeTextsAsync(workspaceManager, changes.Keys.Select(k => (string)k), cancellationToken);
        return ComputeLineChanges(changes, null, p => beforeTexts.GetValueOrDefault(p));
    }

    public static async Task<string> BuildDiffAsync(
        IWorkspaceManager workspaceManager,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        CancellationToken cancellationToken)
    {
        var solution = await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var parts = new List<string>();
        foreach (var (path, newText) in changes)
        {
            var docId = solution.GetDocumentIdsWithFilePath(path).FirstOrDefault();
            string before = "";
            if (docId != null)
            {
                var doc = solution.GetDocument(docId);
                before = (await doc!.GetTextAsync(cancellationToken)).ToString();
            }
            else if (File.Exists(path))
            {
                before = await File.ReadAllTextAsync(path, cancellationToken);
            }
            parts.Add($"--- {path}\n{DiffEngine.CreateDiff(before, newText)}");
        }
        return string.Join("\n", parts);
    }

    public static string BuildDiffFromPreImages(
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IReadOnlyDictionary<string, string?>? preImages)
    {
        var parts = new List<string>();
        foreach (var (path, newText) in changes)
        {
            string before = preImages != null && preImages.TryGetValue(path, out var pre) && pre != null ? pre : "";
            parts.Add($"--- {path}\n{DiffEngine.CreateDiff(before, newText)}");
        }
        return string.Join("\n", parts);
    }
}

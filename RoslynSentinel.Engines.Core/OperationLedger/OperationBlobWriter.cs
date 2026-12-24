using System.Globalization;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.OperationLedger;

/// <summary>
/// Outcome of an operation-blob write. Three-way rather than a bool: "not needed" (nothing was
/// written, so no undo record is owed) must not be confused with "failed" (something was written
/// and is now unreversible), which is a server-integrity fault.
/// </summary>
/// <param name="Written">True only when a blob exists on disk for this changeId.</param>
/// <param name="FileName">The blob's filename when <paramref name="Written"/>; otherwise null.</param>
/// <param name="Diagnostic">Why no blob was written. Null when one was.</param>
/// <param name="Required">
/// True when a blob was owed -> i.e. files were written. False for the no-op case, which lets
/// callers treat only <c>Required &amp;&amp; !Written</c> as a fault.
/// </param>
public sealed record BlobWriteResult(bool Written, string? FileName, string? Diagnostic, bool Required)
{
    public static BlobWriteResult Success(string fileName) => new(true, fileName, null, true);

    public static BlobWriteResult Failed(string diagnostic) => new(false, null, diagnostic, true);

    public static BlobWriteResult NotNeeded(string diagnostic) => new(false, null, diagnostic, false);

    /// <summary>True when a blob was owed but is absent -> the change applied but cannot be undone.</summary>
    public bool IsIntegrityFailure => Required && !Written;
}

/// <summary>
/// Writes forensic operation blobs to .roslynsentinel/operations/ under the solution root.
/// Bypasses DocPathGuard and the agent-facing write rate limit -> the filename is
/// server-controlled (trusted code, not agent-supplied input), so those guards do not apply.
/// </summary>
public static class OperationBlobWriter
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    /// <summary>
    /// Characters that must not reach a blob filename. <see cref="Path.GetInvalidFileNameChars"/>
    /// omits the directory separators on some platforms, so both are added explicitly -> a slashed
    /// operation name was the root cause of the A3 defect (see <see cref="SanitizeToolName"/>).
    /// </summary>
    private static readonly char[] InvalidFileNameChars =
        [.. Path.GetInvalidFileNameChars(), '/', '\\'];

    /// <summary>
    /// Replaces anything unusable in a filename with '_'.
    /// </summary>
    /// <remarks>
    /// Sanitizing here rather than trusting callers is the durable fix. Seventeen call sites in
    /// AdvancedRefactoringTools passed slashed operation names ("WrapRange/region",
    /// "Inline/method", …); <see cref="Path.Combine"/> then resolved the blob into a
    /// non-existent operations/WrapRange/ subdirectory, the write threw
    /// DirectoryNotFoundException, and the catch below swallowed it into a return string nobody
    /// inspected. Five tools returned changeIds that UndoChange could never resolve. The call
    /// sites were renamed too, but this holds for any future name regardless of caller discipline.
    /// </remarks>
    private static string SanitizeToolName(string toolName)
    {
        var sanitized = toolName;
        foreach (var invalid in InvalidFileNameChars)
        {
            sanitized = sanitized.Replace(invalid, '_');
        }

        return string.IsNullOrWhiteSpace(sanitized) ? "unknown" : sanitized;
    }

    /// <summary>
    /// Writes a forensic blob for a batch operation.
    /// </summary>
    /// <remarks>
    /// Returns a typed <see cref="BlobWriteResult"/> rather than the old "filename, or a string
    /// starting with '(' on failure" convention: that convention made failure easy to ignore (see
    /// ValidateAndApplyHelper, which discarded the value entirely) and was itself a latent bug,
    /// since any future filename beginning with '(' would have read as a failure.
    /// </remarks>
    public static async Task<BlobWriteResult> WriteAsync(
        string toolName,
        string changeId,
        List<OperationItemRecord> items,
        string? solutionRoot,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(solutionRoot))
        {
            // NotNeeded, not Failed: with no solution root there is nowhere a blob could live and
            // no undo semantics to speak of -> this is the in-memory/test-solution case, not a
            // server fault. Classifying it as a failure tripped the unrecoverable breaker on the
            // first apply of every SetTestSolution-based fixture and refused all subsequent ones.
            return BlobWriteResult.NotNeeded("no solution root - blob not applicable");
        }

        try
        {
            // Stamped here so every blob writer gets it; the apply blob is written inside the applying tool call, so the ambient context is the applier.
            if (OperationContext.Current is { } applier)
            {
                foreach (var item in items)
                {
                    item.AppliedByAgentId ??= applier.AgentId;
                    item.AppliedBySessionId ??= applier.SessionId;
                    item.AppliedByAgentType ??= applier.AgentType;
                    item.AppliedByReason ??= applier.Reason;
                }
            }

            var dir = Path.Combine(solutionRoot, ".roslynsentinel", "operations");
            Directory.CreateDirectory(dir);

            // The fraction is its own segment rather than part of the timestamp, so a server still running the older whole-second parser keeps reading these names.
            var stamp = OperationContext.Current?.LastWriteUtc ?? DateTime.UtcNow;
            var timestamp = stamp.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            var fraction = (stamp.Ticks % TimeSpan.TicksPerSecond).ToString("D7", CultureInfo.InvariantCulture);
            var fileName = $"{SanitizeToolName(toolName)}_{timestamp}_{fraction}_{changeId}.json";
            var filePath = Path.Combine(dir, fileName);

            // The effects the chokepoint committed for this call since its last blob get this change id here (the id is minted by the
            // caller after the chokepoint returns). On disk only; readers that predate these fields ignore them, and blobs without them still read.
            var effects = OperationContext.Current?.StampCommittedEffects(changeId) ?? [];

            var payload = new
            {
                toolName,
                changeId,
                toolCallId = OperationContext.Current?.OperationId,
                generatedUtc = DateTime.UtcNow.ToString("O"),
                itemCount = items.Count,
                // Serialized to an element first so the effects keep their own camelCase options inside this blob's PascalCase-default writer.
                effects = JsonSerializer.SerializeToElement(effects, EditEffect.JsonOptions),
                items,
            };

            await File.WriteAllTextAsync(
                filePath,
                JsonSerializer.Serialize(payload, PrettyJson),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                cancellationToken);

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("Blob write failed: file not found after write operation.", filePath);
            }

            return BlobWriteResult.Success(fileName);
        }
        // TODO: cancellation: propagating OCE would report cancelled for a change already applied with no undo blob; see docs/current/proposals/proposal_throw_typed_exceptions_not_failure_results.md S1a
        catch (Exception ex)
        {
            // Logged at ErrorData with the exception attached: the previous catch discarded it
            // entirely, which is why the DirectoryNotFoundException behind the A3 defect never
            // appeared anywhere at all.
            // hint-ok: log message template for operators; the text is never returned to an agent
            logger?.LogError(ex,
                "Operation blob write failed for {ToolName}/{ChangeId} - the change is not reversible via UndoChange.",
                toolName, changeId);
            return BlobWriteResult.Failed($"blob write failed: {WorkspaceReloadCause.Sanitize(ex)}");
        }
    }

    /// <summary>
    /// Writes a compact validation-failure blob under .roslynsentinel/validation/.
    /// Called automatically by ValidationEngine when newly-introduced compiler errors are found.
    /// Returns the blob filename on success, or a diagnostic string on failure (never throws).
    /// </summary>
    public static async Task<string> WriteValidationFailureAsync(
        IEnumerable<string> changedFilePaths,
        List<DiagnosticInfo> diagnostics,
        string? solutionRoot)
    {
        if (string.IsNullOrEmpty(solutionRoot))
        {
            return "(no solution root - validation blob not written)";
        }

        try
        {
            var dir = Path.Combine(solutionRoot, ".roslynsentinel", "validation");
            Directory.CreateDirectory(dir);

            var timestamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'");
            var changeId = Guid.NewGuid().ToString("N")[..8];
            var fileName = $"validation_{timestamp}_{changeId}.json";
            var filePath = Path.Combine(dir, fileName);

            var payload = new
            {
                generatedUtc = DateTime.UtcNow.ToString("O"),
                changedFiles = changedFilePaths.ToList(),
                errorCount = diagnostics.Count,
                diagnostics,
            };

            await File.WriteAllTextAsync(
                filePath,
                JsonSerializer.Serialize(payload, PrettyJson),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            return fileName;
        }
        catch (Exception ex)
        {
            return $"(validation blob write failed: {WorkspaceReloadCause.Sanitize(ex.Message)})";
        }
    }

    /// <summary>
    /// Builds the per-file items for a completed apply. Shared by WriteApplyBlobAsync and
    /// OperationBlobHelper.WriteBlobForApplyAsync so both write the same blob shape.
    /// </summary>
    public static List<OperationItemRecord> BuildApplyItems(ApplyChangesResult result)
    {
        var items = result.SucceededFiles.Select(f =>
        {
            string? before = null;
            result.PreImages?.TryGetValue(f, out before);
            // No PostImages entry (no-op write, delete, or a result built without the map) leaves AfterSource null.
            string? after = null;
            result.PostImages?.TryGetValue(f, out after);
            return new OperationItemRecord
            {
                FilePath = f,
                Outcome = ItemRecordOutcome.Succeeded,
                BeforeSource = before,
                AfterSource = after,
                // Created comes from the chokepoint's did-not-exist signal; a null BeforeSource alone also means the pre-image read failed.
                Created = result.CreatedFiles?.Contains(f, StringComparer.OrdinalIgnoreCase) == true,
            };
        }).ToList();

        // A created item has no pre-image of its own, so this fires for a move (destination text == deleted source's text)
        // and stores the text once; non-created items keep their AfterSource.
        foreach (var item in items)
        {
            if (item.Created != true || string.IsNullOrEmpty(item.AfterSource))
            {
                continue;
            }

            var source = items.AnyOneOrDefault(other =>
                !string.Equals(other.FilePath, item.FilePath, StringComparison.OrdinalIgnoreCase)
                && other.BeforeSource is not null
                && string.Equals(other.BeforeSource, item.AfterSource, StringComparison.Ordinal));
            if (source is not null)
            {
                item.AfterSourceFromFilePath = source.FilePath;
                item.AfterSource = null;
            }
        }

        return items;
    }

    /// <summary>
    /// Writes a forensic blob for a completed write-through apply (direct-apply refactoring
    /// tools that no longer go through the staging dictionaries). Mirrors the per-changeId blob
    /// shape used by staged-change applies so UndoChange/GetOperationDetail resolve it
    /// identically. No-ops (returns a diagnostic string, never throws) when nothing was written.
    /// </summary>
    public static async Task<BlobWriteResult> WriteApplyBlobAsync(
        string toolName,
        string changeId,
        ApplyChangesResult result,
        string? solutionRoot,
        ILogger? logger = null)
    {
        if (result.SucceededFiles.Count == 0)
        {
            // Not a failure: nothing was written, so there is nothing to reverse and no blob is
            // owed. Distinguished from a real write failure by NotNeeded, so callers don't warn.
            return BlobWriteResult.NotNeeded("no files written - blob not needed");
        }

        var items = BuildApplyItems(result);

        return await WriteAsync(toolName, changeId, items, solutionRoot, logger);
    }

    /// <summary>
    /// Writes a batch-operation blob and enforces the blob-integrity invariant: an operation that
    /// wrote files and returns a changeId must have a resolvable blob. Returns the value for
    /// <c>BatchResultSummary.BlobName</c>.
    /// </summary>
    /// <remarks>
    /// For the batch tools (Asyncify, BulkComment, …), whose result shape carries a
    /// <c>BlobName</c> string rather than an <c>ApplyOutcome</c>. Those ten call sites
    /// previously assigned <see cref="WriteAsync"/>'s return value straight into that field and
    /// never checked it, so a failed write surfaced to the agent as a plausible-looking blob name
    /// beginning with '(' alongside a changeId <c>UndoChange</c> could not resolve. Centralized
    /// so the trip cannot be forgotten at a call site -> the omission mode this whole change fixes.
    /// The <c>ValidateAndApplyHelper</c> path does the equivalent for the write-through
    /// refactoring tools.
    /// </remarks>
    public static async Task<string> WriteBatchBlobOrTripAsync(
        IUnrecoverableBreaker breaker,
        string toolName,
        string changeId,
        List<OperationItemRecord> items,
        string? solutionRoot,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        var blob = await WriteAsync(toolName, changeId, items, solutionRoot, logger, cancellationToken);

        if (blob.IsIntegrityFailure)
        {
            breaker.Trip(toolName, changeId, blob.Diagnostic ?? "the operation blob could not be written");
        }

        // Reported to the agent verbatim either way: on failure the diagnostic is more useful in
        // the result than a bare empty string, and the halt is what actually stops the session.
        return blob.FileName ?? $"({blob.Diagnostic})";
    }

    /// <summary>
    /// Locates the on-disk blob path for the given changeId, or null if not found.
    /// Blob filename pattern: {toolName}_{timestamp}_{fraction}_{changeId}.json; blobs written before the fraction was added have no fraction segment
    /// </summary>
    public static string? FindBlobPath(string changeId, string? solutionRoot)
    {
        if (string.IsNullOrEmpty(solutionRoot))
        {
            return null;
        }

        var dir = Path.Combine(solutionRoot, ".roslynsentinel", "operations");
        if (!Directory.Exists(dir))
        {
            return null;
        }

        return Directory.EnumerateFiles(dir, $"*_{changeId}.json").FirstInOrderOrDefault();
    }

    /// <summary>Extension of the marker file <see cref="MarkUndone"/> writes beside a blob. Not <c>.json</c>, so every reader that enumerates <c>*.json</c> blobs ignores it.</summary>
    public const string UndoneMarkerExtension = RoslynSentinel.Common.Lifecycle.RuntimeStateRetention.UndoneMarkerExtension;

    /// <summary>True when <see cref="MarkUndone"/> recorded an undo for the blob at <paramref name="blobPath"/>.</summary>
    public static bool IsUndone(string blobPath) => File.Exists(UndoneMarkerPath(blobPath));

    /// <summary>
    /// Records that the change behind <paramref name="blobPath"/> was undone: an empty <c>{blob file name without extension}.undone</c> file beside the
    /// blob. The blob itself is left as written (it is the undo record, and other readers see it unchanged); <see cref="IsUndone"/> reads the marker, so
    /// edit effect seeding at solution load can skip the effects of a change that no longer holds. Never throws: a missing marker only means a seeded effect
    /// of an undone change reads as active until the 60-minute window passes.
    /// </summary>
    public static void MarkUndone(string blobPath, ILogger? logger = null)
    {
        try
        {
            File.WriteAllBytes(UndoneMarkerPath(blobPath), []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // hint-ok: log message template for operators; the text is never returned to an agent
            logger?.LogWarning(ex, "Could not write the undo marker for {BlobPath}; effects seeded from it will read as active.", blobPath);
        }
    }

    private static string UndoneMarkerPath(string blobPath) => Path.ChangeExtension(blobPath, UndoneMarkerExtension);
}

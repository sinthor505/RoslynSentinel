using System.Text.Json.Serialization;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Common.EditApplication;

/// <summary>
/// Maps a failed write (a write-chokepoint refusal, <see cref="ApplyChangesResult.RefusalCode"/>, or a failed disk write) to the structured
/// <see cref="ResultError"/> a tool returns, so every write tool words the same refusal the same way. A refusal keeps its own code; a failed write with no refusal code is FailureCode.WriteFailed.
/// </summary>
public static class WriteRefusal
{
    /// <summary>
    /// Maps a refused write to its <see cref="ResultError"/>. Returns false, with <paramref name="error"/> null, only for a result that is not an error or is a compile-gate rejection (<see cref="ApplyChangesResult.IsCompileRejection"/>). Every other failed write maps: a refusal keeps its own code, and a write with no refusal code maps to FailureCode.WriteFailed.
    /// The error carries the result's <see cref="ApplyChangesResult.Facts"/>, from which a layer above renders the next step.
    /// When <paramref name="ledger"/> is given (see <see cref="LedgerOf(IEditAttributionLedgerProvider)"/>), a StaleRead message names the last writer of each failed file; without it the message is unchanged.
    /// </summary>
    public static bool TryMap(string toolName, ApplyChangesResult result, out ResultError error, EditAttributionLedger? ledger = null)
    {
        error = null!;
        if (!result.IsError || result.IsCompileRejection)
        {
            return false;
        }

        error = Map(toolName, WriteFailure.From(result), ledger);
        return true;
    }

    /// <summary>
    /// The error of a failed write that is not a compile rejection, with the failure's facts. Shared by <see cref="TryMap"/>,
    /// <see cref="WriteFailureExceptions.Create"/> and the validate-and-apply service so all word a failure the same way.
    /// </summary>
    public static ResultError Map(string toolName, WriteFailure failure, EditAttributionLedger? ledger)
    {
        var mapped = failure.RefusalCode switch
        {
            null => WriteFailedError(toolName, failure),
            FailureCode.StaleRead => StaleReadError(toolName, failure, ledger),
            FailureCode.FoldPending => FoldPendingError(toolName, failure),
            FailureCode.WriteLockBusy => WriteLockBusyError(toolName, failure),
            _ => new ResultError(failure.RefusalCode, $"{toolName}: {failure.Summary}"),
        };

        return mapped with { Facts = failure.Facts };
    }

    /// <summary>
    /// The exception form of a finished error, for a method that throws: same code, message, Detail, StructuredDetail, OtherData and facts.
    /// </summary>
    /// <param name="error">The error to rethrow, for example one <see cref="TryMap"/> returned.</param>
    public static EditRefusedException ToException(ResultError error) =>
        new(error.ErrorCode, error.Message) { Detail = error.Detail, StructuredDetail = error.StructuredDetail, OtherData = error.OtherData, Facts = error.Facts };

    /// <summary>Lists at most this many failed files in the message; the rest go to StructuredDetail.</summary>
    private const int MaxListedFiles = 10;

    private static ResultError StaleReadError(string toolName, WriteFailure failure, EditAttributionLedger? ledger = null)
    {
        var files = failure.FailedFiles;
        var count = files.Count;
        var writers = LastWritersFor(files, ledger);
        var now = DateTime.UtcNow;
        var callerSession = OperationContext.Current?.SessionId;
        string Entry(KeyValuePair<FilePathWrapper, string> f) =>
            writers.TryGetValue(f.Key.ToString(), out var writer)
                ? $"{f.Key} ({f.Value}; last changed by {EditAttributionWording.Describe(writer, now, callerSession)})"
                : $"{f.Key} ({f.Value})";
        var list = count == 0
            ? "(no file names reported)"
            : string.Join("; ", files.Take(MaxListedFiles).Select(Entry))
              + (count > MaxListedFiles ? $"; and {count - MaxListedFiles} more" : string.Empty);
        IReadOnlyList<object>? structuredDetail = count > MaxListedFiles
            ? files.Select(f => (object)Entry(f)).ToList()
            : null;
        var message = $"{toolName}: {count} target file(s) changed after you last read them; nothing was written: {list}. {WriteRefusalText.StaleReadNext}";
        return new ResultError(FailureCode.StaleRead, message, StructuredDetail: structuredDetail);
    }

    /// <summary>
    /// The edit attribution ledger a provider exposes, or null when the provider is null; pass it to
    /// <see cref="TryMap"/> so a StaleRead refusal names the last writer.
    /// </summary>
    public static EditAttributionLedger? LedgerOf(IEditAttributionLedgerProvider? provider) => provider?.EditAttributions;

    // Empty when there is nothing to look up in: no ledger and no solution root on the call.
    private static IReadOnlyDictionary<string, EditAttribution> LastWritersFor(IReadOnlyDictionary<FilePathWrapper, string> files, EditAttributionLedger? ledger)
    {
        var solutionRoot = OperationContext.Current?.SolutionRoot;
        if (files.Count == 0 || (ledger is null && string.IsNullOrWhiteSpace(solutionRoot)))
        {
            return new Dictionary<string, EditAttribution>();
        }

        return EditAttributionWording.LastWriters(ledger, solutionRoot, files.Keys.Select(k => k.ToString()).ToList(), DateTime.UtcNow);
    }

    private static ResultError FoldPendingError(string toolName, WriteFailure failure)
    {
        var files = failure.FailedFiles;
        var count = files.Count;
        var list = count == 0
            ? "(no file names reported)"
            : string.Join("; ", files.Take(MaxListedFiles).Select(f => f.Key))
              + (count > MaxListedFiles ? $"; and {count - MaxListedFiles} more" : string.Empty);
        IReadOnlyList<object>? structuredDetail = count > MaxListedFiles
            ? files.Select(f => (object)f.Key).ToList()
            : null;
        var message = $"{toolName}: {list} is {WriteRefusalText.FoldPendingReason}. Nothing was written.";
        return new ResultError(FailureCode.FoldPending, message, StructuredDetail: structuredDetail);
    }

    private static ResultError WriteLockBusyError(string toolName, WriteFailure failure)
    {
        return new ResultError(FailureCode.WriteLockBusy, $"{toolName}: {failure.Summary}");
    }

    /// <summary>
    /// The state each file of a failed write is left in: not written (with its reason), changed and not restored, or written.
    /// No-op files are not listed.
    /// </summary>
    internal static List<WriteFailureFile> FilesOf(WriteFailure failure)
    {
        var entries = new List<WriteFailureFile>();
        foreach (var failed in failure.FailedFiles)
        {
            entries.Add(new WriteFailureFile(failed.Key.ToString(), WriteFailureFileState.NotWritten, failed.Value));
        }

        foreach (var path in failure.RollbackFailedFiles ?? [])
        {
            entries.Add(new WriteFailureFile(path, WriteFailureFileState.NotRestored, null));
        }

        var noOp = failure.NoOpFiles ?? [];
        foreach (var path in (failure.SucceededFiles ?? []).Where(p => !noOp.Contains(p)))
        {
            entries.Add(new WriteFailureFile(path, WriteFailureFileState.Written, null));
        }

        return entries;
    }

    /// <summary>
    /// Builds the WriteFailed error for a failed write with no refusal code. StructuredDetail lists each file's state:
    /// not written (with its reason), changed and not restored, or written. No-op files are not listed.
    /// </summary>
    private static ResultError WriteFailedError(string toolName, WriteFailure failure)
    {
        var entries = FilesOf(failure);
        var notWritten = entries.Where(e => e.State == WriteFailureFileState.NotWritten).ToList();
        var count = notWritten.Count;
        var list = count == 0
            ? "(no file names reported)"
            : string.Join("; ", notWritten.Take(MaxListedFiles).Select(e => $"{e.FilePath} ({e.Detail})"))
              + (count > MaxListedFiles ? $"; and {count - MaxListedFiles} more" : string.Empty);
        var notRestored = entries.Where(e => e.State == WriteFailureFileState.NotRestored).Select(e => e.FilePath).ToList();
        var written = entries.Where(e => e.State == WriteFailureFileState.Written).Select(e => e.FilePath).ToList();
        var tail = notRestored.Count > 0
            ? $" These files were changed and could not be restored: {string.Join(", ", notRestored)}."
            : written.Count > 0
                ? $" These files were written: {string.Join(", ", written)}."
                : " Nothing was written.";
        IReadOnlyList<object> structuredDetail = entries.Cast<object>().ToList();
        var message = $"{toolName}: {count} file(s) could not be changed on disk: {list}.{tail}";
        return new ResultError(FailureCode.WriteFailed, message, StructuredDetail: structuredDetail);
    }
}

/// <summary>The state of one file a failed write left behind on disk.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WriteFailureFileState
{
    /// <summary>The write did not reach the file; it still holds its previous content.</summary>
    NotWritten,

    /// <summary>The file was written and the call failed, so it stays changed.</summary>
    Written,

    /// <summary>The file was changed and the rollback that should have restored it failed.</summary>
    NotRestored
}

/// <summary>One file a failed write left in a state the caller must know about.</summary>
/// <param name="FilePath">The file, as the write reported it.</param>
/// <param name="State">Whether the file was not written, was written, or could not be restored.</param>
/// <param name="Detail">The reason the write failed for this file, or null when there is none.</param>
public sealed record WriteFailureFile(string FilePath, WriteFailureFileState State, string? Detail);

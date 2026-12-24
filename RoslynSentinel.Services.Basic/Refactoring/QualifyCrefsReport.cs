using RoslynSentinel.Common;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>One project's QualifyCrefsTool outcome.</summary>
/// <param name="Project">The project.</param>
/// <param name="Status">"dry_run_ok" (edits would be written), "applied", "no_changes" or "failed" (a failed project wrote nothing, unless PartialWrite is set).</param>
/// <param name="Qualified">Bare member crefs qualified in this project.</param>
/// <param name="SkippedAlreadyQualified">Crefs already qualified, left alone.</param>
/// <param name="SkippedTypeOrPredefined">Crefs naming a type, type parameter, namespace or alias, left alone.</param>
/// <param name="SkippedUnresolved">Crefs that do not bind, left alone.</param>
/// <param name="DroppedByRebind">Edits discarded because the cref no longer binds to the same symbol after the edits.</param>
/// <param name="ChangeId">Undo id for this project's batch, when something was written.</param>
/// <param name="AffectedFiles">Files written (or that a dry run would write); empty for a failed project.</param>
/// <param name="Diff">Diff of the batch, when returnDiff is set.</param>
/// <param name="LineChanges">Per-file lines added and removed.</param>
/// <param name="ErrorCode">Error code when the project's batch was rejected.</param>
/// <param name="Error">Why the project's batch was rejected.</param>
/// <param name="ErrorDetail">Compiler-error detail (truncated) when the batch was rejected.</param>
public sealed record QualifyCrefsProjectOutcome(
    string Project,
    string Status,
    int Qualified,
    int SkippedAlreadyQualified,
    int SkippedTypeOrPredefined,
    int SkippedUnresolved,
    int DroppedByRebind,
    string? ChangeId,
    List<string> AffectedFiles,
    string? Diff,
    List<FileLineChange>? LineChanges,
    string? ErrorCode,
    string? Error,
    string? ErrorDetail) : IOperationResult
{
    /// <summary>Set when a failed batch left files changed: which were written or could not be restored. Null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? PartialWrite { get; init; }

    /// <summary>True when the project's batch was rejected (Status is "failed").</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Status == "failed";

    /// <summary>FailureCode from ErrorCode, or Exception when missing; null when not an error.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? (ErrorCode ?? FailureCode.Exception) : null;

    /// <summary>Error text when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => IsError ? Error : null;

    /// <summary>
    /// Explicit: the public Status is the string verdict, so the IOperationResult view is exposed here. "failed" maps
    /// through ErrorCode; "no_changes" is AlreadyInState; anything else is Success.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    ResultStatus IOperationResult.Status => Status switch
    {
        "failed" => ResultStatusExtensions.FromFlag(true, ErrorCode),
        "no_changes" => ResultStatus.AlreadyInState,
        _ => ResultStatus.Success,
    };
}

/// <summary>
/// Result of QualifyCrefsTool: the applied-change summary fields (changeId, affectedFiles, description, dryRun, validated,
/// workspaceVersion, status, note) plus totals and per-project outcomes. One write batch (and so one undo changeId)
/// exists per project, so <see cref="ChangeIds"/> lists them all; <see cref="ChangeId"/> is set only when exactly one
/// batch was written.
/// </summary>
public sealed record QualifyCrefsSummary(
    string? ChangeId,
    List<string> ChangeIds,
    List<FilePathWrapper> AffectedFiles,
    string Description,
    bool DryRun,
    bool Validated,
    [property: System.Text.Json.Serialization.JsonIgnore] int? WorkspaceVersion,
    int Qualified,
    int SkippedAlreadyQualified,
    int SkippedTypeOrPredefined,
    int SkippedUnresolved,
    int DroppedByRebind,
    int FailedProjects,
    List<QualifyCrefsProjectOutcome> Projects,
    List<OtherDataItem>? OtherData = null) : IOperationResult, IOtherDataResult
{
    /// <summary>Findings such as the resolved file path. Null, and so omitted, when there are none.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; } = OtherData is { Count: > 0 } ? OtherData : null;

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    /// <summary>
    /// "dry_run_ok", "applied", "partially_applied" (some project failed and not every project failed, also when no file was
    /// written) or "no_changes".
    /// </summary>
    public string Status => (FailedProjects > 0 && AffectedFiles.Count > 0) || (Projects.Any(p => p.IsError) && Projects.Any(p => !p.IsError))
        ? "partially_applied"
        : AffectedFiles.Count == 0 ? "no_changes" : DryRun ? "dry_run_ok" : "applied";

    /// <summary>True when every project failed; a "no_changes" project counts as not failed.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => ((IOperationResult)this).Status.IsErrorStatus();

    /// <summary>
    /// Explicit: the public Status is the string verdict, so the IOperationResult view is exposed here. With a failed project
    /// it is Failed or PartialSuccess by count; otherwise "no_changes" is AlreadyInState and anything else is Success.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    ResultStatus IOperationResult.Status => Projects.Any(p => p.IsError)
        ? ResultStatusExtensions.FromFailureCount(Projects.Count(p => p.IsError), Projects.Count(p => !p.IsError))
        : Status == "no_changes" ? ResultStatus.AlreadyInState : ResultStatus.Success;

    /// <summary>FailureCode.AllItemsFailed when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.AllItemsFailed : null;

    /// <summary>"N of M failed" over the per-project outcomes when any failed; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => ResultStatusExtensions.FailureCountMessage(Projects.Count(p => !p.IsError), FailedProjects);

    public string Note => DryRun
        ? "Dry run: nothing was written. An apply validates and writes each project as one batch."
        : ChangeIds.Count == 0 && Projects.Any(p => p.PartialWrite is not null)
            ? string.Join(" ", Projects.Where(p => p.PartialWrite is not null).Select(p => p.PartialWrite))
        : ChangeIds.Count == 0
            ? "Nothing was written: no bare member crefs needed qualifying, or every project was rejected."
            : $"Written to disk; one change per project batch: {string.Join(", ", ChangeIds)}.";
}

/// <summary>One project's raw run: the per-document counters summed, the files that carry edits, and the batch outcome.</summary>
internal sealed record QualifyCrefsProjectRun(
    string Project,
    IReadOnlyList<string> Files,
    int Qualified,
    int SkippedAlreadyQualified,
    int SkippedTypeOrPredefined,
    int SkippedUnresolved,
    int DroppedByRebind,
    ApplyOutcome? Apply,
    ResultError? Error = null,
    string? PartialWrite = null);

internal static class QualifyCrefsReport
{
    private const int MaxErrorDetailChars = 1500;

    public static QualifyCrefsProjectOutcome ToOutcome(QualifyCrefsProjectRun run, bool dryRun)
    {
        var apply = run.Apply;
        var error = run.Error;
        var failed = error is not null;
        var status = failed ? "failed" : run.Files.Count == 0 ? "no_changes" : dryRun ? "dry_run_ok" : "applied";

        return new QualifyCrefsProjectOutcome(
            run.Project,
            status,
            run.Qualified,
            run.SkippedAlreadyQualified,
            run.SkippedTypeOrPredefined,
            run.SkippedUnresolved,
            run.DroppedByRebind,
            apply?.ChangeId,
            failed ? new List<string>() : run.Files.ToList(),
            apply?.Diff,
            apply?.LineChanges,
            error?.ErrorCode,
            error?.Message,
            Truncate(error?.Detail))
        {
            PartialWrite = run.PartialWrite,
        };
    }

    public static QualifyCrefsSummary Build(IReadOnlyList<QualifyCrefsProjectOutcome> projects, bool dryRun, int? workspaceVersion)
    {
        var landed = projects.Where(p => !p.IsError).ToList();
        var changeIds = projects.Where(p => p.ChangeId is not null).Select(p => p.ChangeId!).ToList();
        var affected = landed
            .SelectMany(p => p.AffectedFiles)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(f => new FilePathWrapper(f))
            .ToList();
        var qualified = landed.Sum(p => p.Qualified);
        var touched = landed.Count(p => p.AffectedFiles.Count > 0);

        var description = dryRun
            ? $"Dry run: {qualified} bare member cref(s) would be qualified in {affected.Count} file(s) across {touched} project(s). Nothing was written."
            : $"Qualified {qualified} bare member cref(s) in {affected.Count} file(s) across {touched} project(s).";

        return new QualifyCrefsSummary(
            changeIds.Count == 1 ? changeIds[0] : null,
            changeIds,
            affected,
            description,
            dryRun,
            Validated: true,
            workspaceVersion,
            qualified,
            landed.Sum(p => p.SkippedAlreadyQualified),
            landed.Sum(p => p.SkippedTypeOrPredefined),
            landed.Sum(p => p.SkippedUnresolved),
            landed.Sum(p => p.DroppedByRebind),
            projects.Count(p => p.IsError),
            projects.ToList());
    }

    private static string? Truncate(string? value) =>
        value is null || value.Length <= MaxErrorDetailChars ? value : value[..MaxErrorDetailChars] + "... (truncated)";
}

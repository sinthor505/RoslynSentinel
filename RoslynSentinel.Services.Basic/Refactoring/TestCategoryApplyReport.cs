using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>One test project's apply outcome as reported by <c>TagTestCategoriesTool(dryRun: false)</c>.</summary>
/// <param name="Project">The test project.</param>
/// <param name="Status">"applied", "no_changes" or "failed" (a failed project wrote nothing).</param>
/// <param name="ClassLevelAdded">Class-level attributes written.</param>
/// <param name="MethodLevelAdded">Method-level attributes written.</param>
/// <param name="RemovedStale">Marked stale attributes removed.</param>
/// <param name="SkippedExisting">Edits the planner skipped because the category was already present or covered.</param>
/// <param name="Failed">Planned edits that did not land (the whole project's edits when its batch was rejected).</param>
/// <param name="ChangeId">Undo id for this project's batch, when something was written.</param>
/// <param name="AffectedFiles">Files written.</param>
/// <param name="ErrorCode">Error code when the project's batch was rejected.</param>
/// <param name="Error">Why the project's batch was rejected (for example new compiler errors).</param>
/// <param name="ErrorDetail">Compiler-error detail (truncated) when the batch was rejected.</param>
/// <param name="SkippedEdits">Edits skipped at apply time, each with a reason.</param>
public sealed record TestCategoryProjectOutcome(
    string Project,
    string Status,
    int ClassLevelAdded,
    int MethodLevelAdded,
    int RemovedStale,
    int SkippedExisting,
    int Failed,
    string? ChangeId,
    List<string> AffectedFiles,
    string? ErrorCode,
    string? Error,
    string? ErrorDetail,
    List<TestCategorySkippedEdit> SkippedEdits) : IOperationResult
{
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
    /// Explicit: the public <c>Status</c> is the string verdict (applied, no_changes, failed), so the IOperationResult view
    /// is exposed here. "failed" maps through ErrorCode; "no_changes" is AlreadyInState; anything else is Success.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    ResultStatus IOperationResult.Status => Status switch
    {
        "failed" => ResultStatusExtensions.FromFlag(true, ErrorCode),
        "no_changes" => ResultStatus.AlreadyInState,
        _ => ResultStatus.Success,
    };
}

/// <summary>An edit that was planned but not applied, with why.</summary>
public sealed record TestCategorySkippedEdit(string Kind, string Level, string File, int Line, string Category, string Reason);

/// <summary>
/// Result of <c>TagTestCategoriesTool(dryRun: false)</c>: the standard applied-change summary fields (changeId, affectedFiles,
/// description, dryRun, validated, workspaceVersion, status) plus totals and per-project counts. One write batch
/// (and so one undo changeId) exists per test project, so <see cref="ChangeIds"/> lists them all; <see cref="ChangeId"/>
/// is set only when exactly one batch was written.
/// </summary>
public sealed record TestCategoryAppliedSummary(
    string? ChangeId,
    List<string> ChangeIds,
    List<FilePathWrapper> AffectedFiles,
    string Description,
    bool DryRun,
    bool Validated,
    [property: System.Text.Json.Serialization.JsonIgnore] int? WorkspaceVersion,
    int ClassLevelAdded,
    int MethodLevelAdded,
    int RemovedStale,
    int SkippedExisting,
    int Failed,
    List<TestCategoryProjectOutcome> Projects,
    List<string> Warnings,
    List<OtherDataItem>? OtherData = null) : IOperationResult, IOtherDataResult
{
    /// <summary>Findings on the result. Null, and so omitted, when there are none.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; } = OtherData is { Count: > 0 } ? OtherData : null;

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    /// <summary>Next-call facts, rendered into the response hints.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts { get; init; } = [];

    /// <summary>
    /// "applied", "partially_applied" (some project failed and not every project failed, also when no file was written) or
    /// "no_changes".
    /// </summary>
    public string Status => (Failed > 0 && AffectedFiles.Count > 0) || (Projects.Any(p => p.IsError) && Projects.Any(p => !p.IsError))
        ? "partially_applied"
        : AffectedFiles.Count == 0 ? "no_changes" : "applied";

    /// <summary>True when every project failed; a "no_changes" project counts as not failed.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => ((IOperationResult)this).Status.IsErrorStatus();

    /// <summary>
    /// Explicit: the public <c>Status</c> is the string verdict, so the IOperationResult view is exposed here. With a failed
    /// project it is Failed or PartialSuccess by count; otherwise "no_changes" is AlreadyInState and anything else is Success.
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
    public string? Message => ResultStatusExtensions.FailureCountMessage(Projects.Count(p => !p.IsError), Projects.Count(p => p.IsError));
}

internal static class TestCategoryApplyReport
{
    private const int MaxErrorDetailChars = 1500;

    public static TestCategoryAppliedSummary Build(TestCategoryPlan plan, TestCategoryApplyResult result, int? workspaceVersion)
    {
        var projects = result.Projects.Select(ToOutcome).ToList();
        var changeIds = projects.Where(p => p.ChangeId is not null).Select(p => p.ChangeId!).ToList();
        var affected = result.Projects
            .SelectMany(p => p.AffectedFiles)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(f => new FilePathWrapper(f))
            .ToList();

        var classAdded = projects.Sum(p => p.ClassLevelAdded);
        var methodAdded = projects.Sum(p => p.MethodLevelAdded);
        var removed = projects.Sum(p => p.RemovedStale);
        var description = $"Applied test category attributes: {classAdded} class-level added, {methodAdded} method-level added, {removed} stale removed across {projects.Count(p => p.Status == "applied")} test project(s).";

        return new TestCategoryAppliedSummary(
            changeIds.Count == 1 ? changeIds[0] : null,
            changeIds,
            affected,
            description,
            DryRun: false,
            Validated: true,
            workspaceVersion,
            classAdded,
            methodAdded,
            removed,
            projects.Sum(p => p.SkippedExisting),
            projects.Sum(p => p.Failed),
            projects,
            plan.Warnings.ToList());
    }

    /// <summary>True when every project failed; a project that needed no change counts as not failed (D30).</summary>
    public static bool AllFailed(TestCategoryApplyResult result) =>
        result.Projects.Count > 0 && result.Projects.All(p => p.Error is not null);

    public static TestCategoryProjectOutcome ToOutcome(TestCategoryProjectApplyResult p)
    {
        var status = p.Error is not null ? "failed" : p.AffectedFiles.Count > 0 ? "applied" : "no_changes";
        return new TestCategoryProjectOutcome(
            p.ProjectName,
            status,
            p.ClassLevelAdded,
            p.MethodLevelAdded,
            p.RemovedStale,
            p.SkippedExisting,
            p.Failed,
            p.ChangeId,
            p.AffectedFiles.ToList(),
            p.Error?.ErrorCode,
            p.Error?.Message,
            Truncate(p.Error?.Detail),
            p.SkippedEdits
                .Select(s => new TestCategorySkippedEdit(
                    s.Edit.Kind.ToString(), s.Edit.Level.ToString(), s.Edit.FilePath, s.Edit.Line, s.Edit.CategoryName, s.Reason))
                .ToList());
    }

    private static string? Truncate(string? value) =>
        value is null || value.Length <= MaxErrorDetailChars ? value : value[..MaxErrorDetailChars] + "... (truncated)";
}
/// <summary>
/// The solution-wide view of <c>TagTestCategoriesTool(dryRun: true)</c> without reportProject. It is a named type, not an
/// anonymous one, so that it can carry the next-call fact.
/// </summary>
public sealed record TestCategoryDryRunSummary(
    string Mode,
    string View,
    object ParametersUsed,
    IReadOnlyList<string>? ApplyProjects,
    int TotalTestsScanned,
    object AutoExcludedTypes,
    object CollisionGroups,
    IReadOnlyList<string> Warnings,
    object Projects) : RoslynSentinel.Common.EngineHints.IHasFacts
{
    /// <summary>Next-call facts, rendered into the response hints.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts { get; init; } = [];
}

using System.Text.Json.Serialization;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.BuildTest;

public enum BuildOutcome { Succeeded, Failed }

public record BuildResult(
    BuildOutcome Outcome,
    BuildVerifyLevel Level,
    [property: JsonIgnore] List<string> ProjectsCompiled,
    bool DiagnosticsComplete,
    int ErrorCount,
    int WarningCount,
    [property: ResultRecords] List<DiagnosticInfo> Errors,
    List<DiagnosticInfo> Warnings,
    List<DiagnosticGroupSummary> ErrorSummary,
    List<DiagnosticGroupSummary> WarningSummary,
    string? StdoutTail,
    string? StderrTail,
    TimeSpan Duration,
    int? ExitCode = null,
    string? Detail = null,
    BuildFailureBreakdown? Breakdown = null,
    int DownstreamErrorCount = 0,
    // Full sha of the worktree's HEAD; set by the Build tool only when repoPath was supplied.
    string? WorktreeCommit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOperationSuccess, IOtherDataResult, IHasFacts
{
    /// <summary>Number of projects compiled; the wire form of <see cref="ProjectsCompiled"/>, which stays in process.</summary>
    public int ProjectCount => ProjectsCompiled.Count;

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    /// <summary>Facts about this build for the Rendering layer to render; never serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}

/// <summary>Error counts grouped by project and by file, plus the projects that are root causes.</summary>
public record BuildFailureBreakdown(List<BuildProjectErrorCount> ByProject, List<BuildFileErrorCount> ByFile);

/// <summary>Error count for one project in a failed build.</summary>
public record BuildProjectErrorCount(string Project, int ErrorCount, bool IsRootCause);

/// <summary>Error count for one file in a failed build.</summary>
public record BuildFileErrorCount(string File, int ErrorCount);

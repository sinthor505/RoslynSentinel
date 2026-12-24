using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Common.BuildModel;

public record DiagnosticReport(
    [property: System.Text.Json.Serialization.JsonIgnore] bool IsError,
    List<DiagnosticInfo> Diagnostics,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null
) : IOperationResult, IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.ValidationFailed : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => IsError ? $"{Diagnostics.Count(d => d.Severity == "Error")} error diagnostic(s)." : null;
}

public static class DiagnosticReportExtensions
{
    private static readonly System.Text.Json.JsonSerializerOptions _jsonOptions = new System.Text.Json.JsonSerializerOptions
    {
        WriteIndented = true
    };

    public static string ToInfo(this IEnumerable<DiagnosticInfo> diagnostics)
    {
        return string.Join(", ", diagnostics.Select(d => d.Message.ToString()));
    }

    public static string ToJson(this IEnumerable<DiagnosticInfo> diagnostics)
    {
        return System.Text.Json.JsonSerializer.Serialize(diagnostics, _jsonOptions);
    }

    /// <summary>
    /// Groups diagnostics by <see cref="DiagnosticInfo.Id"/>, sorted by group size descending and
    /// capped to the top <paramref name="topN"/> groups. Shared by GetDiagnostics' summarize=true
    /// path and Build's ErrorSummary/WarningSummary -> call this on the full, uncapped diagnostic
    /// list (before any maxDetails truncation) so the summary reflects the whole run.
    /// </summary>
    public static List<DiagnosticGroupSummary> GroupBySeverity(this IEnumerable<DiagnosticInfo> diagnostics, int topN)
    {
        return diagnostics.GroupBy(d => d.Id).Select(g =>
        {
            var first = g.FirstInOrder();
            var locations = g.Select(d => $"{d.FilePath}:{d.StartLine}").Distinct().Take(10).ToList();
            return new DiagnosticGroupSummary(DiagnosticId: g.Key, Severity: first.Severity, MessageTemplate: first.Message, Count: g.Count(), Locations: locations);
        }).OrderByDescending(g => g.Count).Take(topN).ToList();
    }
}

public record DiagnosticInfo(
    string Id,
    string Severity,
    string Message,
    FilePathWrapper FilePath,
    int StartLine,
    int StartColumn,
    int EndLine,
    int EndColumn,
    string? Project = null,
    string? SourceLine = null,
    string? SpanText = null
);

public static class DiagnosticExtensions
{
    public static DiagnosticInfo ToInfo(this Diagnostic diagnostic, bool includeSourceLine = false)
    {
        var lineSpan = diagnostic.Location.GetLineSpan();
        string? sourceLine = null;
        string? spanText = null;
        if (includeSourceLine && diagnostic.Location.SourceTree is { } tree)
        {
            var text = tree.GetText().Lines[lineSpan.StartLinePosition.Line].ToString().Trim();
            sourceLine = text.Length > 160 ? text[..160] + "..." : text;
            if (lineSpan.StartLinePosition.Line == lineSpan.EndLinePosition.Line)
            {
                var span = tree.GetText().ToString(diagnostic.Location.SourceSpan).Trim();
                if (span.Length > 0)
                {
                    spanText = span.Length > 80 ? span[..80] + "..." : span;
                }
            }
        }
        return new DiagnosticInfo(
            diagnostic.Id,
            diagnostic.Severity.ToString(),
            diagnostic.GetMessage(),
            lineSpan.Path,
            lineSpan.StartLinePosition.Line + 1,
            lineSpan.StartLinePosition.Character + 1,
            lineSpan.EndLinePosition.Line + 1,
            lineSpan.EndLinePosition.Character + 1,
            SourceLine: sourceLine,
            SpanText: spanText
        );
    }

    /// <summary>
    /// Returns a copy of this <see cref="DiagnosticInfo"/> with the file path made relative
    /// to <paramref name="solutionDir"/>, keeping output compact without losing location info.
    /// </summary>
    public static DiagnosticInfo WithRelativePath(this DiagnosticInfo info, string solutionDir)
    {
        if (string.IsNullOrEmpty(info.FilePath) || string.IsNullOrEmpty(solutionDir))
        {
            return info;
        }

        if (info.FilePath.StartsWith(solutionDir, StringComparison.OrdinalIgnoreCase))
        {
            return info with { FilePath = info.FilePath.ToString()[solutionDir.Length..].TrimStart('\\', '/') };
        }

        return info with { FilePath = Path.GetFileName(info.FilePath) };
    }
}

public record DiagnosticGroupSummary(
    string DiagnosticId,
    string Severity,
    string MessageTemplate,
    int Count,
    List<string> Locations
);

public record DiagnosticsSummaryResult(
    int TotalIssues,
    int Errors,
    int Warnings,
    List<DiagnosticGroupSummary> TopIssues,
    BuildResult? BuildVerification = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null
) : IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}

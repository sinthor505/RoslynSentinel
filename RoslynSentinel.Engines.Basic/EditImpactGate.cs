using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.EditValidation;
using RoslynSentinel.Engines.Basic.Support;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Common.EditApplication;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// Glue between a Tools-layer compile-gate site and <see cref="EditImpactAnalyzer"/>: fetches the committed solution (still the
/// baseline when the gate rejects), picks the active-tool check, and returns the analyzer's text or null. Static and
/// stateless, no MCP types, so the Basic and Advanced tool classes share one wiring. A null result means "nothing attributable":
/// the caller keeps its existing text (<c>CompilerErrorLookupHelper</c>, <c>ValidateAndApplyHelper.DescribeUntouchedFileErrors</c>).
/// </summary>
public static class EditImpactGate
{
    /// <summary>
    /// The callback shape <c>ValidateAndApplyService.ValidateAndApplyAsync(describeEditImpact:)</c> takes, closing over the
    /// change set the gate validates.
    /// </summary>
    /// <param name="workspaceManager">Supplies the committed (baseline) solution.</param>
    /// <param name="changes">Edited and created files with their proposed text.</param>
    /// <param name="activeToolSurface">Decides which tools the next step may name; null (unit tests, hosts without a surface) treats every tool as callable.</param>
    /// <param name="removePaths">Files the edit moves away (a rename's old path); their declarations count as removed.</param>
    /// <param name="deletePaths">Files the edit deletes; their declarations count as removed.</param>
    public static Func<DiagnosticReport, CancellationToken, Task<(string? Text, IReadOnlyList<object>? StructuredDetail)>> Describer(
        IWorkspaceManager workspaceManager,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        ActiveToolSurface? activeToolSurface,
        IReadOnlyCollection<FilePathWrapper>? removePaths = null,
        IReadOnlyCollection<FilePathWrapper>? deletePaths = null)
        => async (report, ct) =>
        {
            var impact = await AnalyzeAsync(workspaceManager, changes, report, activeToolSurface, removePaths, deletePaths, ct);
            // The detail is built even when nothing is attributable, so the shape never varies (same as a rejected ReplaceSnippet).
            var nearMisses = await DetectNearMissesAsync(workspaceManager, changes, report.Diagnostics, ct);
            return (impact?.Text, BuildDetail(impact, report.Diagnostics, nearMisses: nearMisses, solutionRoot: workspaceManager.GetSolutionRoot()));
        };

    /// <summary>
    /// The <c>errorData.structuredDetail</c> of a rejected edit, shared by every compile-gate site: one <see cref="EditImpactDetail"/> holding the verdicts
    /// (<paramref name="liftVerdicts"/> first when the edit was tried as a RenameSymbol, then the symbol-diff verdicts) and the compiler diagnostics, and the near-miss names when any were detected (null otherwise), as
    /// named lists. The verdicts and diagnostics lists may be empty; the shape does not vary.
    /// The diagnostics list holds only those that no verdict's brokenUses already carries, so no diagnostic is on the wire twice.
    /// </summary>
    /// <param name="solutionRoot">
    /// The loaded solution's root. When set, every file path in the detail (diagnostics, verdict brokenUses, near-miss file and candidate paths) that is under it
    /// is written root-relative and <see cref="EditImpactDetail.SolutionRoot"/> carries the root once, so a caller recombines root and relative path; the marshaller sizes the
    /// response before the wire path filter runs, so the source has to emit the short form. Null leaves every path absolute (unit tests, no solution on disk).
    /// The in-process <see cref="DiagnosticInfo"/> values stay absolute; only the copies placed in the detail change.
    /// </param>
    public static List<object> BuildDetail(EditImpactResult? impact, IReadOnlyList<DiagnosticInfo> diagnostics, IEnumerable<ImpactVerdict>? liftVerdicts = null, IReadOnlyList<NearMissName>? nearMisses = null, string? solutionRoot = null)
    {
        var verdicts = new List<ImpactVerdict>();
        if (liftVerdicts is not null)
            verdicts.AddRange(liftVerdicts);
        if (impact?.Verdicts is { } fromImpact)
            verdicts.AddRange(fromImpact);
        var carried = new HashSet<DiagnosticInfo>();
        foreach (var verdict in verdicts)
            carried.UnionWith(verdict.BrokenUses);
        IReadOnlyList<DiagnosticInfo> uncarried = diagnostics.Where(d => !carried.Contains(d)).ToList();
        var nearMissList = nearMisses is { Count: > 0 } ? nearMisses : null;
        // TODO: the diagnostics inside verdicts[].BrokenUses and the analyzer text (EditImpactAnalyzer.SourceLineOf) are not redacted under Hide; they describe errors in unedited files, not the slipped name
        if (NearMissOptions.NameDisplay == NearMissNameDisplay.Hide)
            uncarried = RedactWrongNames(uncarried, nearMissList);
        if (string.IsNullOrEmpty(solutionRoot))
            return [new EditImpactDetail(verdicts, uncarried, nearMissList)];

        // The comparisons above (carried, near-miss match in RedactWrongNames) ran on absolute paths; only now are the copies for the wire made root-relative.
        var wireVerdicts = verdicts.Select(v => v with { BrokenUses = v.BrokenUses.Select(d => ToWireDiagnostic(d, solutionRoot)).ToList() }).ToList();
        var wireDiagnostics = uncarried.Select(d => ToWireDiagnostic(d, solutionRoot)).ToList();
        var wireNearMisses = nearMissList?.Select(n => n with
        {
            FilePath = ToWirePath(n.FilePath, solutionRoot),
            Candidates = n.Candidates.Select(c => c.FilePath is null ? c : c with { FilePath = ToWirePath(c.FilePath, solutionRoot) }).ToList(),
        }).ToList();
        return [new EditImpactDetail(wireVerdicts, wireDiagnostics, wireNearMisses, solutionRoot)];
    }

    // A diagnostic's path is a FilePathWrapper, which writes native separators even for a relative value; the near-miss strings use the same form so one detail never mixes the two.
    private static string ToWirePath(string path, string solutionRoot)
        => WirePathRewriter.TryRelativize(path, solutionRoot, out var relative) ? relative.Replace('/', Path.DirectorySeparatorChar) : path;

    /// <summary>A copy of <paramref name="diagnostic"/> whose path is root-relative when it lies under <paramref name="solutionRoot"/>; otherwise the diagnostic itself.</summary>
    private static DiagnosticInfo ToWireDiagnostic(DiagnosticInfo diagnostic, string solutionRoot)
        => WirePathRewriter.TryRelativize(diagnostic.FilePath.ToString(), solutionRoot, out var relative) ? diagnostic with
        {
            FilePath = relative
        } : diagnostic;

    /// <summary>
    /// Under <see cref="NearMissNameDisplay.Hide"/>, the diagnostics with the misspelled name (CS0117, CS1061, CS0103) with that name
    /// removed from <see cref="DiagnosticInfo.Message"/>, <see cref="DiagnosticInfo.SourceLine"/> and <see cref="DiagnosticInfo.SpanText"/>;
    /// the source line is the matching near-miss's corrected line (same file, line and column) when there is one. Other diagnostics are returned as they are.
    /// </summary>
    private static List<DiagnosticInfo> RedactWrongNames(IReadOnlyList<DiagnosticInfo> diagnostics, IReadOnlyList<NearMissName>? nearMisses)
    {
        var redacted = new List<DiagnosticInfo>(diagnostics.Count);
        foreach (var diagnostic in diagnostics)
        {
            var wrongName = CompilerErrorLookupHelper.WrongNameOf(diagnostic);
            if (string.IsNullOrEmpty(wrongName))
            {
                redacted.Add(diagnostic);
                continue;
            }

            var path = diagnostic.FilePath.ToString();
            var correctedLine = nearMisses?
                .FirstInOrderOrDefault(n => n.Line == diagnostic.StartLine
                    && n.Column == diagnostic.StartColumn
                    && string.Equals(n.FilePath, path, StringComparison.OrdinalIgnoreCase))
                ?.CorrectedLine;
            redacted.Add(diagnostic with
            {
                Message = CompilerErrorLookupHelper.HideName(diagnostic.Message, wrongName),
                SourceLine = correctedLine ?? (diagnostic.SourceLine is null ? null : CompilerErrorLookupHelper.HideName(diagnostic.SourceLine, wrongName)),
                SpanText = diagnostic.SpanText is null ? null : CompilerErrorLookupHelper.HideName(diagnostic.SpanText, wrongName),
            });
        }

        return redacted;
    }

    /// <summary>
    /// For the sites that build their own rejection text (WriteFile, ApplyDiff, ApplyUnifiedDiff, CreateFile): the whole ValidationFailed error. The message is
    /// <paramref name="messagePrefix"/>, then the analyzer's report followed by <paramref name="existingText"/> (or <paramref name="existingText"/> alone when
    /// nothing is attributable); <c>structuredDetail[0]</c> is the <see cref="EditImpactDetail"/> (see <see cref="BuildDetail"/>), always present.
    /// Those sites add no untouched-file sentence, so nothing is duplicated.
    /// </summary>
    /// <param name="deletePaths">Files the edit deletes; their declarations count as removed.</param>
    public static Task<ResultError> RejectionAsync(
        IWorkspaceManager workspaceManager,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        DiagnosticReport report,
        ActiveToolSurface? activeToolSurface,
        string messagePrefix,
        ValidationFailureText existingText,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<FilePathWrapper>? deletePaths = null)
        => RejectionAsync(workspaceManager, changes, report, activeToolSurface, messagePrefix, _ => Task.FromResult(existingText), cancellationToken, deletePaths);

    /// <summary>
    /// Same as the <c>ValidationFailureText existingText</c> overload, but the caller's text is produced by <paramref name="describeExistingText"/> after the analyzer runs.
    /// The describer receives the names the edit renamed away (null when none), so the typo or closest-name text of a CS0103 can be dropped for them.
    /// Facts only: the describer's argument is the rename set, nothing more.
    /// </summary>
    /// <param name="describeExistingText">Builds the caller's text from the names the edit renamed away (null when none).</param>
    /// <param name="deletePaths">Files the edit deletes; their declarations count as removed.</param>
    public static async Task<ResultError> RejectionAsync(
        IWorkspaceManager workspaceManager,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        DiagnosticReport report,
        ActiveToolSurface? activeToolSurface,
        string messagePrefix,
        Func<IReadOnlyCollection<string>?, Task<ValidationFailureText>> describeExistingText,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<FilePathWrapper>? deletePaths = null)
    {
        var impact = await AnalyzeAsync(workspaceManager, changes, report, activeToolSurface, deletePaths: deletePaths, cancellationToken: cancellationToken);
        var renamedAwayNames = impact?.Changes.Where(c => c.Kind == SymbolChangeKind.Renamed).Select(c => c.OldName).Distinct(StringComparer.Ordinal).ToList();
        var existingText = await describeExistingText(renamedAwayNames);
        var text = impact is null ? existingText.Text : impact.Text + "\n" + existingText.Text;
        var nearMisses = await DetectNearMissesAsync(workspaceManager, changes, report.Diagnostics, cancellationToken);
        return new ResultError(FailureCode.ValidationFailed, messagePrefix + text, StructuredDetail: BuildDetail(impact, report.Diagnostics, nearMisses: nearMisses, solutionRoot: workspaceManager.GetSolutionRoot()))
        {
            Facts = existingText.Facts,
        };
    }

    /// <summary>The analyzer's report for a rejected edit, or null when no error in an unedited file can be attributed.</summary>
    public static async Task<string?> DescribeAsync(
        IWorkspaceManager workspaceManager,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        DiagnosticReport report,
        ActiveToolSurface? activeToolSurface,
        IReadOnlyCollection<FilePathWrapper>? removePaths = null,
        IReadOnlyCollection<FilePathWrapper>? deletePaths = null,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<FilePathWrapper, IReadOnlyList<TextChange>>? editedSpans = null,
        IReadOnlyDictionary<string, string>? rejectedSiblingTexts = null)
        => (await AnalyzeAsync(workspaceManager, changes, report, activeToolSurface, removePaths, deletePaths, cancellationToken, editedSpans, rejectedSiblingTexts))?.Text;

    /// <summary>
    /// The analyzer's structured result for a rejected edit (text, next step, diff, attributed diagnostics), or null when no error outside the edit can be
    /// attributed or the analysis failed.
    /// </summary>
    /// <param name="editedSpans">Per edited file, the model's replacements as spans of the baseline text; lets errors outside them in an edited file be attributed (see <see cref="EditImpactAnalyzer.AnalyzeAsync"/>).</param>
    /// <param name="rejectedSiblingTexts">Full file path to the newContent of other files' edits that were rejected or are still in flight (the analyzer keeps only this solution's documents), for names only an unapplied sibling declares.</param>
    public static async Task<EditImpactResult?> AnalyzeAsync(
        IWorkspaceManager workspaceManager,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        DiagnosticReport report,
        ActiveToolSurface? activeToolSurface,
        IReadOnlyCollection<FilePathWrapper>? removePaths = null,
        IReadOnlyCollection<FilePathWrapper>? deletePaths = null,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<FilePathWrapper, IReadOnlyList<TextChange>>? editedSpans = null,
        IReadOnlyDictionary<string, string>? rejectedSiblingTexts = null)
    {
        try
        {
            var baseline = await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            Func<string, bool> isToolActive = activeToolSurface is null ? _ => true : activeToolSurface.IsCallable;
            var removed = (removePaths ?? []).Concat(deletePaths ?? []).ToList();
            return await EditImpactAnalyzer.AnalyzeAsync(baseline, changes, report, isToolActive, removed, cancellationToken, editedSpans, rejectedSiblingTexts);
        }
        // The impact text is an optional extra on a rejection that is already being reported: any analyzer or workspace
        // failure falls back to the existing text instead of masking the real compiler errors with a second error.
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Near-miss names for a rejected edit (a CS0117/CS1061 whose target has a close name in the committed baseline), for the
    /// <c>nearMisses</c> list of <see cref="BuildDetail"/>. Null when there are none or the detection failed: the rejection is
    /// already being reported, so a detector failure must not mask the real compiler errors.
    /// </summary>
    /// <remarks>A null or empty result means no near misses; the caller passes it through unchanged.</remarks>
    public static async Task<IReadOnlyList<NearMissName>?> DetectNearMissesAsync(
        IWorkspaceManager workspaceManager,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IReadOnlyList<DiagnosticInfo> diagnostics,
        CancellationToken cancellationToken)
    {
        try
        {
            var baseline = await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            return await NearMissDetector.DetectAsync(baseline, changes, diagnostics, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }
}

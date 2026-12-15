using System.Diagnostics;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core;

namespace RoslynSentinel.Common.EditApplication;

public class ValidationEngine
{
    private readonly ILogger<ValidationEngine> _logger;
    private readonly ISolutionProvider _workspaceManager;
    private readonly DiffEngine _diffEngine;

    public ValidationEngine(ISolutionProvider workspaceManager)
    {
        _logger = NullLogger<ValidationEngine>.Instance;
        _workspaceManager = workspaceManager;
        _diffEngine = new DiffEngine();
    }

    public ValidationEngine(ISolutionProvider workspaceManager, DiffEngine diffEngine)
    {
        _logger = NullLogger<ValidationEngine>.Instance;
        _workspaceManager = workspaceManager;
        _diffEngine = diffEngine;
    }

    public ValidationEngine(ISolutionProvider workspaceManager, DiffEngine diffEngine, ILogger<ValidationEngine> logger)
    {
        _logger = logger;
        _workspaceManager = workspaceManager;
        _diffEngine = diffEngine;
    }

    public async Task<DiagnosticReport> ValidateDiffAsync(FilePathWrapper filePath, string unifiedDiff, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: _workspaceManager is ISolutionProvider-typed (55 construction sites
        // across the solution as of 2026-09-24 -- widening the constructor to IWorkspaceManager
        // would force touching all of them). Every real ISolutionProvider implementation
        // (PersistentWorkspaceManager, FakeWorkspaceManager) also implements IWorkspaceManager, so
        // this cast is safe today. Cleanup target: widen the constructor and drop this cast once
        // ValidationEngine's caller list has been consolidated. See docs/current/design/design_read_chokepoint.md.
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var documentId = solution.GetDocumentIdsWithFilePath(filePath).FirstOrDefault();

        if (documentId == null)
        {
            return new DiagnosticReport(true, new List<DiagnosticInfo>
            {
                new DiagnosticInfo("RS001", "Error", $"File not found: {filePath}", filePath, 0, 0, 0, 0)
            });
        }

        var document = solution.GetDocument(documentId)!;
        var oldText = await document.GetTextAsync(cancellationToken);

        try
        {
            var newText = _diffEngine.ApplyDiff(oldText, unifiedDiff).Text;
            return await ValidateChangesAsync(solution, new DocumentChangeSet { { filePath, newText.ToString() } }, cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new DiagnosticReport(true, new List<DiagnosticInfo>
            {
                new DiagnosticInfo("RS003", "Error", $"Failed to apply diff: {ex.Message}", filePath, 0, 0, 0, 0)
            });
        }
    }

    /// <summary>
    /// Validates proposed file changes using the current workspace snapshot.
    /// Returns only NEWLY INTRODUCED errors -> errors present after the change that were
    /// not already present before it (delta approach).
    /// When errors are found, writes a blob to .roslynsentinel/validation/ for manual review.
    /// </summary>
    public async Task<DiagnosticReport> ValidateChangesAsync(IReadOnlyDictionary<FilePathWrapper, string> fileChanges,
        CancellationToken cancellationToken = default)
        => await ValidateChangesAsync(fileChanges, removePaths: null, cancellationToken);

    /// <param name="removePaths">
    /// Paths whose existing Document (if any) should be removed from the candidate solution
    /// before <paramref name="fileChanges"/> is applied -> for a rename-shaped change where the
    /// old path's document would otherwise coexist with the new path's, causing a spurious
    /// duplicate-declaration diagnostic. See <see cref="ValidateChangesAsync(Solution, IReadOnlyDictionary{FilePathWrapper, string}, IReadOnlyCollection{FilePathWrapper}?, CancellationToken)"/>.
    /// </param>
    public async Task<DiagnosticReport> ValidateChangesAsync(IReadOnlyDictionary<FilePathWrapper, string> fileChanges,
        IReadOnlyCollection<FilePathWrapper>? removePaths, CancellationToken cancellationToken = default)
        => (await ValidateChangesWithCandidateAsync(fileChanges, removePaths, cancellationToken)).Report;

    /// <summary>
    /// Instance form of <see cref="ValidateChangesWithCandidateAsync(Solution, IReadOnlyDictionary{FilePathWrapper, string}, IReadOnlyCollection{FilePathWrapper}?, CancellationToken)"/>:
    /// validates against the committed workspace snapshot, writes the failure blob exactly as
    /// <see cref="ValidateChangesAsync(IReadOnlyDictionary{FilePathWrapper, string}, IReadOnlyCollection{FilePathWrapper}?, CancellationToken)"/>
    /// does, and also returns the candidate Solution that was compiled.
    /// </summary>
    // virtual: every instance-form compile funnels through here, so a test spy can count them (MoveFileCopyAndObsoleteTests).
    public virtual async Task<ValidationCandidateResult> ValidateChangesWithCandidateAsync(IReadOnlyDictionary<FilePathWrapper, string> fileChanges,
        IReadOnlyCollection<FilePathWrapper>? removePaths = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see ValidateDiffAsync above for rationale (55-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var outcome = await ValidateChangesWithCandidateAsync(solution, fileChanges, removePaths, cancellationToken);
        var report = outcome.Report;

        if (report.IsError && report.Diagnostics.Count > 0)
        {
            await OperationBlobWriter.WriteValidationFailureAsync(
                fileChanges.Keys.Select(p => p.ToString()),
                report.Diagnostics,
                _workspaceManager.GetSolutionRoot());
        }

        return outcome;
    }

    /// <summary>
    /// Static core -> takes a Solution snapshot directly so it can be called without a
    /// workspace manager instance (e.g. from inside ApplyProposedChangesAsync using
    /// CurrentSolution, avoiding re-acquiring the solution lock).
    ///
    /// A new file (no existing Document for its path) is added into the candidate solution
    /// so it participates in compilation like any edit -> this is what lets brand-new files
    /// with compile errors get caught here instead of being written to disk unvalidated.
    /// Only a new file whose containing project can't be inferred (no existing project's
    /// directory is an ancestor of its path) stays pass-through: there is no compilation to
    /// check it against.
    ///
    /// <paramref name="removePaths"/> lets a rename-shaped caller (e.g. SyncTypeAndFilename)
    /// drop the old path's Document from the candidate before <paramref name="fileChanges"/> is
    /// processed, so the type it declares isn't validated as if it existed under both the old
    /// and new path simultaneously (that previously produced a spurious duplicate-declaration
    /// diagnostic on the otherwise-normal case of renaming a file to match its unique type).
    /// </summary>
    public static async Task<DiagnosticReport> ValidateChangesAsync(
        Solution baseline, IReadOnlyDictionary<FilePathWrapper, string> fileChanges,
        IReadOnlyCollection<FilePathWrapper>? removePaths = null, CancellationToken cancellationToken = default)
        => (await ValidateChangesWithCandidateAsync(baseline, fileChanges, removePaths, cancellationToken)).Report;

    /// <summary>
    /// Same validation as <see cref="ValidateChangesAsync(Solution, IReadOnlyDictionary{FilePathWrapper, string}, IReadOnlyCollection{FilePathWrapper}?, CancellationToken)"/>,
    /// but also returns the candidate Solution that was compiled, so a caller can bind symbols in the exact text
    /// that was validated (instance-move preview classification) without building a second candidate. The
    /// candidate's compilations are the ones the diagnostics came from, so asking it for a SemanticModel reuses
    /// the already-built compilation. When no file could be mapped to a document the candidate is the baseline
    /// with any <paramref name="removePaths"/> removals applied.
    /// </summary>
    public static async Task<ValidationCandidateResult> ValidateChangesWithCandidateAsync(
        Solution baseline, IReadOnlyDictionary<FilePathWrapper, string> fileChanges,
        IReadOnlyCollection<FilePathWrapper>? removePaths = null, CancellationToken cancellationToken = default)
        => await ValidateChangesAgainstBaselineAsync(baseline, baseline, fileChanges, removePaths, cancellationToken);

    /// <summary>
    /// Like ValidateChangesWithCandidateAsync, but the candidate is built from candidateBase (for example the committed solution plus in-memory project references) while the introduced-error delta is taken against errorBaseline's compilation of the same project id. Projects whose ProjectReferences or document ids differ between errorBaseline and candidateBase are added to the compiled set even when no changed document is in them (a project that only gained a reference can gain errors, for example CS0433).
    /// </summary>
    public static async Task<ValidationCandidateResult> ValidateChangesAgainstBaselineAsync(
        Solution errorBaseline, Solution candidateBase, IReadOnlyDictionary<FilePathWrapper, string> fileChanges,
        IReadOnlyCollection<FilePathWrapper>? removePaths = null, CancellationToken cancellationToken = default)
    {
        Debug.WriteLine("Starting validation of proposed changes...");
        var candidate = candidateBase;
        var affectedProjectIds = new HashSet<ProjectId>();

        if (removePaths != null)
        {
            foreach (var removePath in removePaths)
            {
                var removed = LinkedDocuments.Remove(candidate, removePath);
                candidate = removed.Solution;
                affectedProjectIds.UnionWith(removed.ProjectIds);
            }
        }

        foreach (var change in fileChanges)
        {
            var filePath = change.Key;
            var newContent = change.Value;
            var updated = LinkedDocuments.WithText(candidate, filePath, SourceText.From(newContent));

            Debug.WriteLine($"Processing change for {filePath} (documents found in {updated.ProjectIds.Count} project(s))...");

            if (updated.ProjectIds.Count == 0)
            {
                // A text, markdown or json file is never a compile item, so it must not be added to the candidate as C# source.
                if (!string.Equals(Path.GetExtension((string)filePath), ".cs", StringComparison.OrdinalIgnoreCase))
                {
                    Debug.WriteLine($"New non-.cs file is not compiled, skipping in-memory validation: {filePath}");
                    continue;
                }

                // TODO: a new file in a multi-targeted project is added to the first target only, so the other targets are not
                // validated (BuildUncheckedFindings says so) and a type they need can be refused.
                var project = SolutionProjectLocator.FindContainingProject(candidateBase, filePath);
                if (project == null)
                {
                    Debug.WriteLine($"New file does not belong to any project, skipping in-memory validation: {filePath}");
                    continue;
                }

                var newDocumentId = DocumentId.CreateNewId(project.Id);
                candidate = candidate.AddDocument(newDocumentId, Path.GetFileName(filePath),
                    SourceText.From(newContent), filePath: filePath);
                affectedProjectIds.Add(project.Id);
                continue;
            }

            candidate = updated.Solution;
            affectedProjectIds.UnionWith(updated.ProjectIds);
        }

        if (!ReferenceEquals(errorBaseline, candidateBase))
        {
            // A project that only gained or lost a reference (or a document) has no changed document, but its errors can change.
            foreach (var project in candidateBase.Projects)
            {
                var baselineProject = errorBaseline.GetProject(project.Id);
                if (baselineProject == null)
                {
                    affectedProjectIds.Add(project.Id);
                    continue;
                }

                var candidateReferences = project.ProjectReferences.Select(r => r.ProjectId).ToHashSet();
                var baselineReferences = baselineProject.ProjectReferences.Select(r => r.ProjectId).ToHashSet();
                if (!candidateReferences.SetEquals(baselineReferences)
                    || !project.DocumentIds.ToHashSet().SetEquals(baselineProject.DocumentIds))
                {
                    affectedProjectIds.Add(project.Id);
                }
            }
        }

        if (affectedProjectIds.Count == 0)
        {
            Debug.WriteLine("No files could be mapped to solution documents, nothing to validate.");
            return new ValidationCandidateResult(new DiagnosticReport(false, new List<DiagnosticInfo>()), candidate);
        }

        // A change can compile cleanly within its own project (e.g. removing a public member
        // nothing in that project calls) while breaking every other project that references it.
        // Expand to transitive dependents so validation reflects solution-wide impact, not just
        // the edited project's own internal call graph.
        var dependencyGraph = candidateBase.GetProjectDependencyGraph();
        var directlyAffected = affectedProjectIds.ToList();
        foreach (var projectId in directlyAffected)
        {
            affectedProjectIds.UnionWith(dependencyGraph.GetProjectsThatTransitivelyDependOnThisProject(projectId));
        }

        var introducedDiagnostics = new List<DiagnosticInfo>();

        foreach (var projectId in affectedProjectIds)
        {
            var baselineProject = errorBaseline.GetProject(projectId);
            var candidateProject = candidate.GetProject(projectId)!;

            Debug.WriteLine($"Compiling project {candidateProject.Name} (baseline + candidate)...");

            // A project absent from the error baseline has no baseline errors, so every candidate error is introduced.
            var baselineErrors = new HashSet<string>();
            if (baselineProject != null)
            {
                var baselineCompilation = await baselineProject.GetCompilationAsync(cancellationToken);
                if (baselineCompilation == null)
                {
                    introducedDiagnostics.Add(new DiagnosticInfo("RS002", "Error",
                        $"Failed to create baseline compilation for project {baselineProject.Name}.", "", 0, 0, 0, 0));
                    continue;
                }

                baselineErrors = baselineCompilation
                    .GetDiagnostics(cancellationToken)
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .Select(DiagnosticKey)
                    .ToHashSet();
            }

            var candidateCompilation = await candidateProject.GetCompilationAsync(cancellationToken);
            if (candidateCompilation == null)
            {
                introducedDiagnostics.Add(new DiagnosticInfo("RS002", "Error",
                    $"Failed to create candidate compilation for project {candidateProject.Name}.", "", 0, 0, 0, 0));
                continue;
            }

            foreach (var diagnostic in candidateCompilation.GetDiagnostics(cancellationToken))
            {
                if (diagnostic.Severity != DiagnosticSeverity.Error)
                {
                    continue;
                }

                Debug.WriteLine($"Found new error in project {candidateProject.Name}: {diagnostic.GetMessage()}");
                if (!baselineErrors.Contains(DiagnosticKey(diagnostic)))
                {
                    introducedDiagnostics.Add(diagnostic.ToInfo(includeSourceLine: true));
                }
            }
        }

        Debug.WriteLine($"Validation complete. Introduced errors: {introducedDiagnostics.Count}");
        return new ValidationCandidateResult(new DiagnosticReport(!(introducedDiagnostics.Count == 0), introducedDiagnostics), candidate);
    }

    /// <summary><see cref="OtherDataItem.Source"/> of the warning for a .cs path that no compile check covered.</summary>
    public const string UncheckedFindingSource = "CompileCheck";

    /// <summary>
    /// The .cs and .csx paths among <paramref name="paths"/> that validation skips: <paramref name="solution"/> has no document
    /// for them and, for .cs, no project directory contains them (.csx is never compiled), so there is no compilation to check them against.
    /// </summary>
    public static IReadOnlyList<FilePathWrapper> FindUncheckedPaths(Solution solution, IEnumerable<FilePathWrapper> paths)
        => paths.Where(path =>
            {
                var extension = Path.GetExtension((string)path);
                var isScript = string.Equals(extension, ".csx", StringComparison.OrdinalIgnoreCase);
                return (isScript || string.Equals(extension, ".cs", StringComparison.OrdinalIgnoreCase))
                    && solution.GetDocumentIdsWithFilePath(path).IsEmpty
                    && (isScript || SolutionProjectLocator.FindContainingProject(solution, path) == null);
            })
            .ToList();

    /// <summary>
    /// One Warning finding per path of <see cref="FindUncheckedPaths"/>, then one per new .cs path of a multi-targeted project
    /// for the targets it did not reach; each names the file, never its folders.
    /// </summary>
    public static IReadOnlyList<OtherDataItem> BuildUncheckedFindings(Solution solution, IEnumerable<FilePathWrapper> paths)
    {
        var all = paths.ToList();
        var findings = FindUncheckedPaths(solution, all)
            .Select(path => new OtherDataItem(UncheckedFindingSource,
                $"{Path.GetFileName((string)path)}: no loaded project contains this path; it was not compile-checked.",
                FindingSeverity.Warning))
            .ToList();
        foreach (var path in all)
        {
            if (FindUncheckedTargets(solution, path) is { Count: > 0 } targets)
            {
                findings.Add(new OtherDataItem(UncheckedFindingSource,
                    $"{Path.GetFileName((string)path)}: not compile-checked for target project(s) {string.Join(", ", targets)}; the loaded workspace holds it for one target only until LoadSolution with forceReload.",
                    FindingSeverity.Warning));
            }
        }

        return findings;
    }

    // The sibling targets of the project a new .cs file was added to. A new file has no document, or (after the fold) one in
    // that project only; a file already in another target is not new.
    private static List<string> FindUncheckedTargets(Solution solution, FilePathWrapper path)
    {
        if (!string.Equals(Path.GetExtension((string)path), ".cs", StringComparison.OrdinalIgnoreCase)
            || SolutionProjectLocator.FindContainingProject(solution, path) is not { FilePath: { } projectFile } owner
            || solution.GetDocumentIdsWithFilePath(path).Any(id => id.ProjectId != owner.Id))
        {
            return [];
        }

        return solution.Projects
            .Where(p => p.Id != owner.Id && string.Equals(p.FilePath, projectFile, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Name)
            .ToList();
    }

    private static string DiagnosticKey(Diagnostic d)
    {
        // Deliberately excludes line position: an edit anywhere above a pre-existing error shifts
        // its line number, which would otherwise make the same baseline error look "newly introduced"
        // in the candidate. (Id, Message, Path) is stable across such line shifts.
        var location = d.Location.GetLineSpan();
        return $"{d.Id}|{d.GetMessage()}|{location.Path}";
    }
}
/// <summary>
/// Outcome of <see cref="ValidationEngine.ValidateChangesWithCandidateAsync(Solution, IReadOnlyDictionary{FilePathWrapper, string}, IReadOnlyCollection{FilePathWrapper}?, CancellationToken)"/>:
/// the delta diagnostics plus the candidate Solution (baseline with the proposed texts applied) they were computed from.
/// </summary>
/// <param name="Report">The newly introduced errors, identical to what <c>ValidateChangesAsync</c> returns.</param>
/// <param name="Candidate">The candidate Solution that was compiled; its text for each changed path equals the validated text.</param>
public sealed record ValidationCandidateResult(DiagnosticReport Report, Solution Candidate);

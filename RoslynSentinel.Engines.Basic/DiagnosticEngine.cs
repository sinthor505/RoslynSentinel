using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.ProjectStructure;

namespace RoslynSentinel.Engines.Basic;

public record DiagnosticSummary(
    int Errors,
    int Warnings,
    List<DiagnosticInfo> Details,
    BuildResult? BuildVerification = null,
    // Absolute paths of every file with an error, uncapped, for last-writer findings. Not sent: Details is the wire list.
    [property: JsonIgnore] IReadOnlyList<string>? ErrorFilePaths = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null
) : IOperationResult, IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    ResultStatus IOperationResult.Status => ResultStatus.Success;

    /// <summary>The build verification's facts, so they are not dropped by this wrapper; never serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts => BuildVerification?.Facts ?? [];
}

public class DiagnosticEngine
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger<DiagnosticEngine> _logger;

    public DiagnosticEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
        _logger = new NullLogger<DiagnosticEngine>();
    }

    public DiagnosticEngine(IWorkspaceManager workspaceManager, ILogger<DiagnosticEngine> logger)
    {
        _workspaceManager = workspaceManager;
        _logger = logger;
    }

    public async Task<DiagnosticSummary> GetFileDiagnosticsAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var compilation = await document.Project.GetCompilationAsync(cancellationToken);
        var tree = await document.GetSyntaxTreeAsync(cancellationToken);
        IEnumerable<Diagnostic> diagnostics = compilation is null || tree is null
            ? Enumerable.Empty<Diagnostic>()
            : await GetCompilerDiagnosticsAsync(document.Project, compilation, tree, cancellationToken);

        var list = diagnostics.Select(d => d.ToInfo() with { Project = document.Project.Name }).ToList();
        return new DiagnosticSummary(
            list.Count(d => d.Severity == "Error"),
            list.Count(d => d.Severity == "Warning"),
            list
        );
    }

    public async Task<DiagnosticSummary> GetProjectDiagnosticsAsync(string projectName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var project = ProjectLookup.FindProject(solution, projectName) ?? throw SolutionStructureEngine.ProjectNotFound(projectName, solution);
        var compilation = await project.GetCompilationAsync(cancellationToken);
        IEnumerable<Diagnostic> diagnostics = compilation is null
            ? Enumerable.Empty<Diagnostic>()
            : await GetCompilerDiagnosticsAsync(project, compilation, null, cancellationToken);

        var list = diagnostics.Select(d => d.ToInfo() with { Project = project.Name }).ToList();
        return new DiagnosticSummary(
            list.Count(d => d.Severity == "Error"),
            list.Count(d => d.Severity == "Warning"),
            list
        );
    }

    // DiagnosticSuppressor analyzers (e.g. NUnit3001) run only in the analyzer driver, which
    // compilation.GetDiagnostics never invokes. With suppressors present, run the driver and drop
    // suppressed diagnostics so the list matches the real build. Falls back to raw diagnostics on failure.
    private async Task<IReadOnlyList<Diagnostic>> GetCompilerDiagnosticsAsync(
        Project project, Compilation compilation, SyntaxTree? onlyTree, CancellationToken cancellationToken)
    {
        var suppressors = project.AnalyzerReferences
            .SelectMany(r => r.GetAnalyzers(LanguageNames.CSharp))
            .OfType<DiagnosticSuppressor>()
            .ToImmutableArray<DiagnosticAnalyzer>();

        if (suppressors.IsEmpty)
        {
            return RawCompilerDiagnostics(compilation, onlyTree, cancellationToken);
        }

        try
        {
            var withAnalyzers = compilation.WithAnalyzers(suppressors, new CompilationWithAnalyzersOptions(
                project.AnalyzerOptions,
                onAnalyzerException: null,
                concurrentAnalysis: true,
                logAnalyzerExecutionTime: false,
                reportSuppressedDiagnostics: false));
            var all = await withAnalyzers.GetAllDiagnosticsAsync(cancellationToken);
            return all
                .Where(d => !d.IsSuppressed && (onlyTree is null || d.Location.SourceTree == onlyTree))
                .ToList();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "DiagnosticSuppressor analysis failed for project {Project}; using unsuppressed diagnostics", project.Name);
            return RawCompilerDiagnostics(compilation, onlyTree, cancellationToken);
        }
    }

    private static IReadOnlyList<Diagnostic> RawCompilerDiagnostics(Compilation compilation, SyntaxTree? onlyTree, CancellationToken cancellationToken) =>
        onlyTree is null
            ? compilation.GetDiagnostics(cancellationToken)
            : compilation.GetSemanticModel(onlyTree).GetDiagnostics(null, cancellationToken);

    // Diagnostic IDs that are false positives in Blazor/Razor projects because Roslyn's
    // static workspace doesn't run the Razor source generator (which produces App, Routes, etc.)
    private static readonly HashSet<string> _blazorGeneratorFalsePositiveIds =
        new(StringComparer.OrdinalIgnoreCase) { "CS0234", "CS0246", "CS0103" };

    private static bool IsBlazorProject(Project project) =>
        project.Name.Contains("Blazor", StringComparison.OrdinalIgnoreCase) ||
        project.Name.Contains("Razor", StringComparison.OrdinalIgnoreCase) ||
        project.Documents.Any(d =>
            d.FilePath?.EndsWith(".razor.cs", StringComparison.OrdinalIgnoreCase) == true);

    private static int SeverityRank(DiagnosticInfo d) => d.Severity switch
    {
        "Error" => 0,
        "Warning" => 1,
        _ => 2
    };

    /// <summary>
    /// Returns solution-wide diagnostics, capped at <paramref name="maxDetails"/> items in the
    /// detail list (counts are always exact). Errors always appear before warnings regardless of
    /// the cap. File paths are made relative to the solution root for compact output.
    /// Filters Blazor source-generator false positives (CS0234/CS0246/CS0103).
    /// </summary>
    public async Task<DiagnosticSummary> GetSolutionDiagnosticsAsync(
        int maxDetails = 50,
        CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var solutionDir = Path.GetDirectoryName(solution.FilePath ?? "") ?? "";
        var allDiagnostics = new List<DiagnosticInfo>();

        var errorFilePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync(cancellationToken);
            if (compilation == null)
            {
                continue;
            }

            bool isBlazor = IsBlazorProject(project);
            var diagnostics = (await GetCompilerDiagnosticsAsync(project, compilation, null, cancellationToken))
                .Where(d => d.Severity != DiagnosticSeverity.Hidden)
                .Where(d => !(isBlazor && _blazorGeneratorFalsePositiveIds.Contains(d.Id)))
                .ToList();

            foreach (var info in diagnostics.Select(d => d.ToInfo()).Where(i => i.Severity == "Error"))
            {
                var path = info.FilePath.ToString();
                if (!string.IsNullOrEmpty(path))
                {
                    errorFilePaths.Add(path);
                }
            }

            allDiagnostics.AddRange(diagnostics.Select(d => d.ToInfo().WithRelativePath(solutionDir) with { Project = project.Name }));
        }

        int totalErrors = allDiagnostics.Count(d => d.Severity == "Error");
        int totalWarnings = allDiagnostics.Count(d => d.Severity == "Warning");

        // Sort errors first so the cap never hides an error behind warnings.
        var sorted = allDiagnostics.OrderBy(SeverityRank).ToList();

        var details = sorted.Count > maxDetails
            ? sorted.Take(maxDetails).ToList()
            : sorted;

        if (sorted.Count > maxDetails)
        {
            details.Add(new DiagnosticInfo(
                "SENTINEL-TRUNCATED", "Info",
                $"Showing {maxDetails} of {sorted.Count} diagnostics (errors first). " +
                $"Call with maxDetails={sorted.Count} or use get_project_diagnostics for full detail.",
                "", 0, 0, 0, 0));
        }

        return new DiagnosticSummary(totalErrors, totalWarnings, details, ErrorFilePaths: errorFilePaths.ToList());
    }
}

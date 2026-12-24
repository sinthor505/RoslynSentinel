using System.Diagnostics;
using System.Text.RegularExpressions;

using RoslynSentinel.Common;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.ChildProcess;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Git;

namespace RoslynSentinel.Engines.BuildTest;

public class BuildEngine
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly DiagnosticEngine _diagnosticEngine;
    private readonly ILogger<BuildEngine> _logger;

    public BuildEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
        _diagnosticEngine = new DiagnosticEngine(workspaceManager);
        _logger = new NullLogger<BuildEngine>();
    }
    public BuildEngine(IWorkspaceManager workspaceManager, ILogger<BuildEngine> logger)
    {
        _workspaceManager = workspaceManager;
        _diagnosticEngine = new DiagnosticEngine(workspaceManager);
        _logger = logger;
    }
    public BuildEngine(IWorkspaceManager workspaceManager, DiagnosticEngine diagnosticEngine)
    {
        _workspaceManager = workspaceManager;
        _diagnosticEngine = diagnosticEngine;
        _logger = new NullLogger<BuildEngine>();
    }
    public BuildEngine(IWorkspaceManager workspaceManager, DiagnosticEngine diagnosticEngine, ILogger<BuildEngine> logger)
    {
        _workspaceManager = workspaceManager;
        _diagnosticEngine = diagnosticEngine;
        _logger = logger;
    }

    /// <summary>Quick (in-memory) build of the scope: diagnostics only, no dotnet build.</summary>
    /// <exception cref="BuildFailedException">The build ran and failed; it carries the result.</exception>
    public async Task<BuildResult> RunQuickBuildAsync(
        ScopeLevel scope, string? scopeName, CancellationToken cancellationToken = default)
    {
        var start = DateTime.UtcNow;
        DiagnosticSummary? summary;
        List<string> projectsCompiled;

        if (scope == ScopeLevel.file)
        {
            if (string.IsNullOrEmpty(scopeName))
            {
                throw new InvalidArgumentException("scopeName (filePath) is required when scope=file.");
            }
            summary = await _diagnosticEngine.GetFileDiagnosticsAsync(scopeName, cancellationToken);
            var solutionForFile = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var documentId = solutionForFile.GetDocumentIdsWithFilePath(scopeName).FirstOrDefault();
            var owningProject = documentId is null ? null : solutionForFile.GetProject(documentId.ProjectId);
            projectsCompiled = owningProject is null ? [] : [owningProject.Name];
        }
        else if (scope == ScopeLevel.project)
        {
            if (string.IsNullOrEmpty(scopeName))
            {
                throw new InvalidArgumentException("scopeName (projectName) is required when scope=project.");
            }
            summary = await _diagnosticEngine.GetProjectDiagnosticsAsync(scopeName, cancellationToken);
            var solutionForProject = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            projectsCompiled = solutionForProject.Projects.Any(p => p.Name == scopeName) ? [scopeName] : [];
        }
        else
        {
            summary = await _diagnosticEngine.GetSolutionDiagnosticsAsync(int.MaxValue, cancellationToken);
            var solutionForAll = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var compiledProjects = new List<string>();
            foreach (var project in solutionForAll.Projects)
            {
                if (await project.GetCompilationAsync(cancellationToken) is not null)
                {
                    compiledProjects.Add(project.Name);
                }
            }
            projectsCompiled = compiledProjects;
        }

        if (projectsCompiled.Count == 0)
        {
            var zeroProjectsMessage =
                $"Quick build compiled zero projects. Scope '{scope}' with scopeName '{scopeName}' resolved to nothing -- no compile verdict is available.";
            if (scope == ScopeLevel.solution)
            {
                throw new NoProjectsException(zeroProjectsMessage) { Facts = [new BuildHint(BuildHintKey.ScopeResolvedNothing)] };
            }

            throw new NotFoundException(zeroProjectsMessage, missingTargetKind: scope == ScopeLevel.file ? MissingTargetKinds.Document : MissingTargetKinds.Project, missingTargetName: scopeName) { Facts = [new BuildHint(BuildHintKey.ScopeResolvedNothing)] };
        }

        // The engine returns every diagnostic: solution scope fetched the uncapped list (int.MaxValue) and
        // BuildResultProjector caps warnings by maxDetails; the result marshaller pages errors.
        var errors = summary!.Details.Where(d => d.Severity == "Error").ToList();
        var warnings = summary.Details.Where(d => d.Severity == "Warning").ToList();
        const int SummaryTopN = 50;

        var result = new BuildResult(
            Outcome: summary.Errors == 0 ? BuildOutcome.Succeeded : BuildOutcome.Failed,
            Level: BuildVerifyLevel.quickBuild,
            ProjectsCompiled: projectsCompiled,
            DiagnosticsComplete: true,
            ErrorCount: summary.Errors,
            WarningCount: summary.Warnings,
            Errors: errors,
            Warnings: warnings,
            ErrorSummary: errors.GroupBySeverity(SummaryTopN),
            WarningSummary: warnings.GroupBySeverity(SummaryTopN),
            StdoutTail: null,
            StderrTail: null,
            Duration: DateTime.UtcNow - start
        );
        return ThrowIfFailed(result);
    }

    // A red build throws with its whole result. RunDotnetBuildAsync keeps returning: TestRunEngine needs its result.
    private static BuildResult ThrowIfFailed(BuildResult result) =>
        result.Outcome == BuildOutcome.Failed ? throw new BuildFailedException(result) : result;

    private static readonly Regex DiagnosticLineRegex = new(
        @"^(?<path>.+?)(?:\((?<line>\d+),(?<col>\d+)\))?\s*:\s*(?<severity>error|warning)\s+(?<id>[A-Za-z0-9]+):\s*(?<message>.+?)\s*\[(?<project>[^\]]+?\.[A-Za-z]+proj)(?:::[^\]]*)?\]\r?$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    /// <summary>
    /// Parses MSBuild/dotnet build stdout into error and warning lists. Handles compiler lines
    /// (<c>path(line,col): error CS0000: msg [proj]</c>) and project-level lines with no
    /// position (<c>X.csproj : error NU1101: msg [X.csproj]</c>); a multi-target suffix
    /// (<c>[X.csproj::TargetFramework=net9.0]</c>) is accepted. Line/column default to 0 when absent;
    /// <see cref="DiagnosticInfo.Project"/> is the project file name without extension.
    /// </summary>
    public static (List<DiagnosticInfo> Errors, List<DiagnosticInfo> Warnings) ParseDiagnostics(string stdout)
    {
        var errors = new List<DiagnosticInfo>();
        var warnings = new List<DiagnosticInfo>();
        // Quiet verbosity prints each diagnostic inline and again in the "Build FAILED." summary,
        // so the same line is matched twice. Project is part of the key because the same file
        // can build in two projects. Path is lowered so the comparison is ordinal-ignore-case.
        var seen = new HashSet<(string Id, string Severity, string Path, int Line, int Col, string Message, string Project)>();
        foreach (Match m in DiagnosticLineRegex.Matches(stdout))
        {
            var severity = m.Groups["severity"].Value == "error" ? "Error" : "Warning";
            var lineNum = m.Groups["line"].Success ? int.Parse(m.Groups["line"].Value) : 0;
            var colNum = m.Groups["col"].Success ? int.Parse(m.Groups["col"].Value) : 0;
            var project = ProjectNameFromPath(m.Groups["project"].Value);
            var id = m.Groups["id"].Value;
            var path = m.Groups["path"].Value;
            var message = m.Groups["message"].Value;
            if (!seen.Add((id, severity, path.ToLowerInvariant(), lineNum, colNum, message, project)))
            {
                continue;
            }
            var info = new DiagnosticInfo(
                id,
                severity,
                message,
                path,
                lineNum,
                colNum,
                lineNum,
                colNum,
                Project: project
            );
            (severity == "Error" ? errors : warnings).Add(info);
        }

        return (errors, warnings);
    }

    // Path.GetFileNameWithoutExtension treats only the host's separators; MSBuild output may carry either.
    private static string ProjectNameFromPath(string projectPath)
    {
        var fileName = projectPath[(projectPath.LastIndexOfAny(['\\', '/']) + 1)..];
        var dot = fileName.LastIndexOf('.');
        return dot > 0 ? fileName[..dot] : fileName;
    }

    /// <summary>Prefix of <see cref="BuildResult.Detail"/> for a throwaway build that hit no problem; the tool
    /// layer treats a detail that is only this note as clean (it drops the stdout/stderr tails).</summary>
    public const string ThrowawayDetailPrefix = "fullBuildThrowaway: output went to ";

    /// <summary>Zero-project full build message; names LoadSolution and the listing tool only when they are callable.</summary>
    private const string NoProjectsHead = "Full build compiled zero projects. The loaded solution contains no projects -- no compile verdict is available.";

    /// <summary>The paths the competing-build probe matches: the loaded solution's own, or (worktree build) their counterparts under <paramref name="repoRoot"/>; a path with no counterpart is left out.</summary>
    private static IEnumerable<string> ProbeTargets(IEnumerable<string> loadedPaths, string? repoRoot) =>
        repoRoot is null
            ? loadedPaths
            : loadedPaths.Select(p => RepoWorktrees.MapToWorktree(p, repoRoot)).OfType<string>();

    /// <summary>Runs `dotnet build` on the whole solution (scope=solution, default), only the scoped project and its project references (scope=project), or the file's containing project and its references (scope=file). <paramref name="level"/> = fullBuild writes the projects'
    /// own bin/obj (and keeps the competing-build probe); fullBuildThrowaway writes to
    /// .roslynsentinel/build/&lt;instance&gt;/ and skips the probe. <paramref name="useScratchDir"/> is obsolete:
    /// true is the same as level = fullBuildThrowaway (and upgrades fullBuild to it). Both levels hold the server-wide <see cref="BuildGate"/>.</summary>
    /// <param name="repoRoot">A validated git worktree root (see <see cref="RepoWorktrees.TryResolve"/>) of the loaded solution's repository, or null for the loaded tree. When set, `dotnet build` runs in that worktree against its own copy of the solution/project (same repository-relative path), so fullBuild writes the worktree's bin/obj and a throwaway build writes the worktree's .roslynsentinel/build/&lt;instance&gt;/; the loaded tree's output is untouched. Project and file scope still name the loaded solution's project/file.</param>
    /// <exception cref="BuildFailedException">The build ran and failed; it carries the result.</exception>
    public async Task<BuildResult> RunFullBuildAsync(CancellationToken cancellationToken = default, bool useScratchDir = false, BuildVerifyLevel level = BuildVerifyLevel.fullBuild,
        ScopeLevel scope = ScopeLevel.solution, string? scopeName = null, string? repoRoot = null)
    {
        var throwaway = useScratchDir || level == BuildVerifyLevel.fullBuildThrowaway;
        var usedLevel = throwaway ? BuildVerifyLevel.fullBuildThrowaway : BuildVerifyLevel.fullBuild;
        var start = DateTime.UtcNow;
        var currentSolution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var solutionPath = currentSolution?.FilePath ?? _workspaceManager.SolutionPath;
        if (string.IsNullOrEmpty(solutionPath))
        {
            throw new SolutionNotLoadedException(SolutionNotLoadedMessage.Build(_workspaceManager.LoadState) + " A full build needs a loaded solution.") { Facts = SolutionNotLoadedMessage.FactsFor(_workspaceManager.LoadState) };
        }

        var projectNames = currentSolution?.Projects.Select(p => p.Name).ToList() ?? [];
        if (projectNames.Count == 0)
        {
            throw new NoProjectsException(NoProjectsHead) { Facts = [new BuildHint(BuildHintKey.SolutionHasNoProjects)] };
        }

        // A worktree build targets the worktree's copy of the solution; everything below (target, working directory,
        // artifacts directory, competing-build probe) then derives from that path.
        if (repoRoot is not null)
        {
            if (!RepoWorktrees.TryMapExisting(solutionPath, repoRoot, out var worktreeSolutionPath, out var mapError))
            {
                throw new BuildNotRunException(mapError);
            }

            solutionPath = worktreeSolutionPath;
        }

        string buildTargetPath = solutionPath;
        List<string> builtProjectNames = projectNames;
        List<string>? scopedProjectFilePaths = null;
        if (scope is ScopeLevel.project or ScopeLevel.file)
        {
            if (string.IsNullOrEmpty(scopeName))
            {
                throw new InvalidArgumentException(scope == ScopeLevel.project
                    ? "scopeName (projectName) is required when scope=project."
                    : "scopeName (filePath) is required when scope=file.");
            }

            Microsoft.CodeAnalysis.Project? scopedProject;
            if (scope == ScopeLevel.project)
            {
                scopedProject = ProjectLookup.FindProject(currentSolution!, scopeName, ignoreCase: true);
            }
            else
            {
                var documentId = currentSolution!.GetDocumentIdsWithFilePath(scopeName).FirstOrDefault();
                scopedProject = documentId is null ? null : currentSolution!.GetProject(documentId.ProjectId);
            }

            if (scopedProject is null)
            {
                throw new NotFoundException(
                    $"Full build compiled zero projects. Scope '{scope}' with scopeName '{scopeName}' resolved to no project in the loaded solution -- no compile verdict is available.",
                    missingTargetKind: scope == ScopeLevel.file ? MissingTargetKinds.Document : MissingTargetKinds.Project,
                    missingTargetName: scopeName) { Facts = [new BuildHint(BuildHintKey.ScopeResolvedNothing)] };
            }

            if (string.IsNullOrEmpty(scopedProject.FilePath))
            {
                throw new BuildNotRunException(
                    $"Full build compiled zero projects. Scope '{scope}' with scopeName '{scopeName}' resolved to project '{scopedProject.Name}', which has no project file path in the loaded solution, so `dotnet build` has no target for it -- no compile verdict is available. "
                    + "Options: scope=solution builds the whole loaded solution; level=quickBuild compiles in memory.");
            }

            // Scoped build: the project plus every project it transitively references.
            buildTargetPath = scopedProject.FilePath;
            if (repoRoot is not null)
            {
                if (!RepoWorktrees.TryMapExisting(buildTargetPath, repoRoot, out var worktreeProjectPath, out var mapError))
                {
                    throw new BuildNotRunException(mapError);
                }

                buildTargetPath = worktreeProjectPath;
            }

            var scopedProjects = new List<Microsoft.CodeAnalysis.Project> { scopedProject };
            foreach (var dependencyId in currentSolution!.GetProjectDependencyGraph().GetProjectsThatThisProjectTransitivelyDependsOn(scopedProject.Id))
            {
                var dependency = currentSolution!.GetProject(dependencyId);
                if (dependency is not null)
                {
                    scopedProjects.Add(dependency);
                }
            }

            builtProjectNames = scopedProjects.Select(p => p.Name).ToList();
            scopedProjectFilePaths = scopedProjects.Select(p => p.FilePath).OfType<string>().ToList();
        }

        // Held until the method returns (every path below, including cancellation and the timeout kill).
        var gateOperation = throwaway ? BuildGateOperation.FullBuildThrowaway : BuildGateOperation.FullBuild;
        using var gate = await BuildGate.Shared.AcquireAsync(gateOperation, BuildGate.DefaultMaxWait, cancellationToken);

        if (!throwaway)
        {
            // A throwaway build is isolated, so only a build writing to the repo's own obj/ and bin/ can collide.
            var targetPaths = scopedProjectFilePaths is null ? new List<string> { solutionPath } : new List<string>(ProbeTargets(scopedProjectFilePaths, repoRoot));
            if (scopedProjectFilePaths is null)
            {
                targetPaths.AddRange(ProbeTargets(currentSolution?.Projects.Select(p => p.FilePath).OfType<string>() ?? [], repoRoot));
            }
            var waitStart = DateTime.UtcNow;
            var competing = await BuildIsolation.WaitForNoCompetingBuildAsync(targetPaths, BuildIsolation.DefaultMaxWait, cancellationToken);
            if (competing.Count > 0)
            {
                throw new BuildNotRunException(BuildIsolation.DescribeCompetingBuilds(competing, DateTime.UtcNow - waitStart));
            }
        }

        return ThrowIfFailed(await RunDotnetBuildAsync(
            buildTargetPath,
            Path.GetDirectoryName(solutionPath)!,
            builtProjectNames,
            usedLevel,
            incremental: false,
            artifactsSolutionDirectory: throwaway ? Path.GetDirectoryName(solutionPath)! : null,
            extraArguments: [],
            extraEnvironment: null,
            timeout: TimeSpan.FromMinutes(5),
            startUtc: start,
            cancellationToken));
    }

    /// <summary>
    /// Runs `dotnet build` on <paramref name="buildTargetPath"/> and turns its output into a <see cref="BuildResult"/>.
    /// Takes no <see cref="BuildGate"/> lease and probes for no competing build: the caller owns both.
    /// </summary>
    /// <param name="incremental">False adds --no-incremental.</param>
    /// <param name="artifactsSolutionDirectory">Non-null sends the output to the throwaway artifacts folder under this directory.</param>
    /// <param name="extraEnvironment">Applied after the inherited MSBuild pins are removed; a null value removes the variable.</param>
    /// <param name="startUtc">Start of <see cref="BuildResult.Duration"/>.</param>
    internal static async Task<BuildResult> RunDotnetBuildAsync(
        string buildTargetPath, string workingDirectory, List<string> builtProjectNames, BuildVerifyLevel usedLevel,
        bool incremental, string? artifactsSolutionDirectory, IReadOnlyList<string> extraArguments,
        IReadOnlyDictionary<string, string?>? extraEnvironment, TimeSpan timeout, DateTime startUtc,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string> { "build", buildTargetPath, "--nologo", "-v", "quiet" };
        // Without this, MSBuild's incremental "up-to-date" check can skip recompiling a project
        // entirely if its outputs are newer than its inputs by mtime (e.g. built moments earlier by
        // this same tool, an IDE, or CI) -- and a skipped project emits no diagnostics at all, not
        // zero diagnostics. That silently produced "0 Warning(s)" while DiagnosticsComplete stayed
        // true even though real CS0618/Obsolete warnings existed on disk. fullBuild's whole purpose
        // is an authoritative from-scratch compile, so a caller passes incremental: true only when a skipped
        // project's missing diagnostics do not matter.
        if (!incremental)
        {
            arguments.Add("--no-incremental");
        }

        string? artifactsPath = null;
        if (artifactsSolutionDirectory is not null)
        {
            artifactsPath = BuildIsolation.ApplyArtifactsPath(arguments, artifactsSolutionDirectory);
        }

        arguments.AddRange(extraArguments);

        // MSBuildLocator.RegisterDefaults() (see PersistentWorkspaceManager) pins this process's
        // environment to a specific MSBuild toolset. Strip the pin from the spawned "dotnet build"
        // child so it resolves its own toolset independently, rather than inheriting ours.
        var environment = new Dictionary<string, string?>();
        MsBuildPins.RemoveInheritedMsBuildPins(environment);
        foreach (var (name, value) in extraEnvironment ?? new Dictionary<string, string?>())
        {
            environment[name] = value;
        }

        // A grandchild (e.g. an MSBuild worker node with /nodeReuse:true) can inherit and hold the redirected
        // stdout/stderr handles open after dotnet itself exited, so waiting for pipe EOF can last until the
        // timeout. ChildProcessCapture waits for process exit, then gives the reads a short drain grace.
        // The request closes the child's stdin, so it never inherits the server's MCP stdio pipe.
        var capture = await ChildProcessCapture.RunAsync(
            new ChildProcessRequest("dotnet", arguments, timeout, workingDirectory, environment),
            cancellationToken);
        if (capture.TimedOut)
        {
            var exitState = capture.RootExited
                ? $"the build process had exited, exit code {capture.ExitCode}"
                : "the build process had not exited";
            throw new TimedOutException($"The full build timed out after {timeout.TotalMinutes:0.##} minutes ({exitState}) and the process tree was terminated.");
        }

        var stdoutText = capture.StdOut;
        var stderrText = capture.StdErr;

        var (errors, warnings) = ParseDiagnostics(stdoutText);

        string? detail = null;
        if (stderrText.Contains("MSB3027") || stdoutText.Contains("MSB3027") ||
            stderrText.Contains("MSB3021") || stdoutText.Contains("MSB3021"))
        {
            detail = "Build failed to copy the output file - it is likely locked by a running process (e.g. this MCP server or an IDE holding the binary). Close the process holding the file and retry.";
        }

        if (capture.DrainTimedOut)
        {
            var drainNote = "The output streams were still held open by a child process after dotnet exited; the build output may be incomplete.";
            detail = detail is null ? drainNote : detail + " " + drainNote;
        }

        if (artifactsPath is not null)
        {
            var relativePath = Path.GetRelativePath(artifactsSolutionDirectory!, artifactsPath).Replace('\\', '/');
            var note = $"{ThrowawayDetailPrefix}{relativePath}/, not the projects' own bin/ and obj/ folders; the projects' bin/ was not updated (use level=fullBuild for that).";
            // Any problem text stays first so the tool layer can tell a clean throwaway build from a troubled one.
            detail = detail is null ? note : detail + " " + note;
        }

        const int TailLines = 40;
        static string Tail(string text) => string.Join(Environment.NewLine, text.Split(Environment.NewLine).TakeLast(TailLines));

        const int SummaryTopN = 50;
        return new BuildResult(
            Outcome: capture.ExitCode == 0 ? BuildOutcome.Succeeded : BuildOutcome.Failed,
            Level: usedLevel,
            ProjectsCompiled: builtProjectNames,
            DiagnosticsComplete: true,
            ExitCode: capture.ExitCode!.Value,
            ErrorCount: errors.Count,
            WarningCount: warnings.Count,
            // Every diagnostic: BuildResultProjector caps warnings by maxDetails and the result marshaller
            // pages errors, so the engine no longer caps. ErrorSummary/WarningSummary below are the
            // grouped-by-Id view for spotting one cause behind many errors.
            Errors: errors,
            Warnings: warnings,
            ErrorSummary: errors.GroupBySeverity(SummaryTopN),
            WarningSummary: warnings.GroupBySeverity(SummaryTopN),
            StdoutTail: Tail(stdoutText),
            StderrTail: string.IsNullOrWhiteSpace(stderrText) ? null : Tail(stderrText),
            Duration: DateTime.UtcNow - startUtc,
            Detail: detail
        );
    }
}

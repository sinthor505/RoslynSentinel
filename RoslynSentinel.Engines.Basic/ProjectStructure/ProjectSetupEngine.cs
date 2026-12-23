using System.Xml.Linq;

using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.ProjectStructure;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Basic.ProjectStructure;

public class ProjectSetupEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public ProjectSetupEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// Returns all project and NuGet dependencies for a specific project.
    /// </summary>
    public async Task<ProjectDependencyReport> GetProjectDependenciesAsync(string projectName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var project = ProjectLookup.FindProject(solution, projectName, ignoreCase: true) ?? throw ProjectLookup.NotFound(projectName, solution);
        var projectRefs = project.ProjectReferences
            .Select(r => solution.Projects.FirstInOrder(p => p.Id == r.ProjectId).Name)
            .ToList();

        var packageRefs = new List<string>();
        if (project.FilePath != null && File.Exists(project.FilePath))
        {
            var content = await File.ReadAllTextAsync(project.FilePath, cancellationToken: cancellationToken);
            var matches = System.Text.RegularExpressions.Regex.Matches(content, "<PackageReference\\s+Include=\"([^\"]+)\"");
            foreach (System.Text.RegularExpressions.Match match in matches)
            {
                packageRefs.Add(match.Groups[1].Value);
            }
        }

        return new ProjectDependencyReport(projectRefs, packageRefs);
    }

    /// <summary>
    /// Returns a structured summary of all project names and their TargetFramework values.
    /// Useful for a quick overview before diving into specific inconsistencies.
    /// </summary>
    public async Task<List<ProjectFrameworkSummary>> GetProjectFrameworkSummaryAsync(CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var results = new List<ProjectFrameworkSummary>();

        foreach (var project in solution.Projects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? framework = null;

            if (!string.IsNullOrEmpty(project.FilePath) && File.Exists(project.FilePath))
            {
                try
                {
                    var xml = await File.ReadAllTextAsync(project.FilePath, cancellationToken);
                    var doc = XDocument.Parse(xml);
                    framework = doc.Descendants("TargetFramework").FirstInOrderOrDefault()?.Value?.Trim()
                             ?? doc.Descendants("TargetFrameworks").FirstInOrderOrDefault()?.Value?.Trim();
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { /* malformed - leave null */ }
            }

            results.Add(new ProjectFrameworkSummary(project.Name, framework ?? "unknown", project.FilePath));
        }

        return results.OrderBy(r => r.ProjectName).ToList();
    }

    /// <summary>
    /// Creates a new project within the solution.
    /// </summary>
    public async Task<ProjectEditResult> CreateProjectAsync(string projectName, string projectType = "console", CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var slnPath = _workspaceManager.SolutionPath ?? solution.FilePath
            ?? throw new PreconditionNotMetException($"Solution path not found: no solution file path is known for the loaded workspace (SolutionPath and the solution's FilePath are both null), so a project cannot be placed next to the solution file.") { Facts = [new SolutionNotLoadedHint(SolutionNotLoadedHintKey.NotLoaded)] };
        var slnDir = Path.GetDirectoryName(slnPath)
            ?? throw new PreconditionNotMetException($"Solution path not found: '{slnPath}' has no parent directory, so a project cannot be placed next to the solution file.") { Facts = [new SolutionNotLoadedHint(SolutionNotLoadedHintKey.NotLoaded)] };
        var projectDir = Path.Combine(slnDir, projectName);
        Directory.CreateDirectory(projectDir);

        // We use dotnet CLI for project creation as Roslyn MSBuildWorkspace is better at reading than structural solution modification
        // Two dotnet commands, each started with an argument list so no shell parses the names or paths. Each is checked
        // (timeout and exit code) before the next runs, so a failed `dotnet new` never reaches `dotnet sln add`.
        var csprojPath = Path.Combine(projectDir, projectName + ".csproj");
        var createTimeout = TimeSpan.FromMinutes(5);
        var createRequest = new RoslynSentinel.Common.ChildProcess.ChildProcessRequest(
            "dotnet",
            ["new", projectType, "-n", projectName, "-o", projectDir],
            Timeout: createTimeout);

        // The runner pumps both redirected streams while waiting, closes stdin and kills the process tree on timeout or
        // cancellation; the text itself is not returned (it can contain absolute paths).
        var createResult = await RoslynSentinel.Common.ChildProcess.ChildProcessCapture.RunAsync(createRequest, cancellationToken);

        if (createResult.TimedOut)
        {
            throw new InvalidArgumentException($"Project {projectName} was not created or not added to the solution (the dotnet CLI timed out after {createTimeout.TotalMinutes:0} minutes and was stopped). Check that projectName is a valid project name and projectType is a valid dotnet template short name (for example console, classlib).");
        }

        if (createResult.ExitCode != 0)
        {
            throw new InvalidArgumentException($"Project {projectName} was not created or not added to the solution (dotnet exited with code {createResult.ExitCode}). Check that projectName is a valid project name and projectType is a valid dotnet template short name (for example console, classlib).");
        }

        var addTimeout = TimeSpan.FromMinutes(5);
        var addRequest = new RoslynSentinel.Common.ChildProcess.ChildProcessRequest(
            "dotnet",
            ["sln", solution.FilePath ?? slnPath, "add", csprojPath],
            Timeout: addTimeout);
        var addResult = await RoslynSentinel.Common.ChildProcess.ChildProcessCapture.RunAsync(addRequest, cancellationToken);

        if (addResult.TimedOut)
        {
            throw new InvalidArgumentException($"Project {projectName} was not created or not added to the solution (the dotnet CLI timed out after {addTimeout.TotalMinutes:0} minutes and was stopped). Check that projectName is a valid project name and projectType is a valid dotnet template short name (for example console, classlib).");
        }

        if (addResult.ExitCode != 0)
        {
            throw new InvalidArgumentException($"Project {projectName} was not created or not added to the solution (dotnet sln add exited with code {addResult.ExitCode}). Check that projectName is a valid project name and projectType is a valid dotnet template short name (for example console, classlib).");
        }

        // The template .cs files dotnet new writes bypass the chokepoint, so they get the resolved EOL here.
        string? eolRefusal = null;
        foreach (var templateFile in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories))
        {
            var relativeSegments = Path.GetRelativePath(projectDir, templateFile).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (relativeSegments.Any(segment => segment is "bin" or "obj"))
            {
                continue;
            }

            eolRefusal ??= await EolFileWriter.NormalizeNewFileAsync(templateFile, cancellationToken);
        }

        // Register every file this call caused (written by the child process or the EOL pass above, i.e. outside the
        // write chokepoint) so the drift guard does not treat them as external edits. bin/obj are excluded: the watcher
        // ignores them already.
        var ownWrites = new List<string> { csprojPath, slnPath };
        if (!string.IsNullOrEmpty(solution.FilePath))
        {
            ownWrites.Add(solution.FilePath);
        }

        foreach (var projectFile in Directory.EnumerateFiles(projectDir, "*", SearchOption.AllDirectories))
        {
            var segments = Path.GetRelativePath(projectDir, projectFile).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!segments.Any(segment => segment is "bin" or "obj"))
            {
                ownWrites.Add(projectFile);
            }
        }

        _workspaceManager.RegisterOwnWrites(ownWrites);

        var message = $"Project {projectName} created and added to solution; its files were registered so follow-up edits will not trip the external-drift halt.";
        if (eolRefusal != null)
        {
            message += "; EOL normalisation refused: " + eolRefusal;
        }

        return new ProjectEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = default,
            Message = message
        };
    }

    /// <summary>
    /// Splits a project by moving a folder's contents into a new project and updating references.
    /// </summary>
    public async Task<ProjectEditResult> SplitProjectByFolderAsync(string sourceProjectName, string folderName, string targetProjectName, CancellationToken cancellationToken = default)
    {
        // 1. Resolve the source project first: a name that does not resolve must not leave a created target project behind.
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var sourceProject = ProjectLookup.FindProject(solution, sourceProjectName) ?? throw ProjectLookup.NotFound(sourceProjectName, solution, nameof(sourceProjectName));

        // 2. The move itself is not implemented. The former body created the target project and reported "Moved N files"
        // without moving any file, a false success; it now fails before creating anything.
        // Option for later (owner decision D10): keep this stub, and consider turning it into a thin wrapper that composes CreateProject + MoveFile (folder pair in 'moves') + ChangeNamespace.
        // Manual route until then, in this order: create the target project (CreateProject, or its .csproj by hand), move the folder with one MoveFile folder pair in 'moves', then ChangeNamespace.
        // MoveFile has refused a just-created project (OutsideLoadedProject) until a forced reload (see docs/current/INBOX.md).
        // TODO: implement SplitProjectByFolderAsync: create the target project, move the folder's documents with references, IVT and package references
        var fileCount = sourceProject.Documents.Count(d => d.Folders.Contains(folderName));
        throw new OperationNotImplementedException(
            $"Splitting a project by folder is not implemented: it cannot move files between projects yet. Nothing was created or moved " +
            $"({fileCount} file(s) under {sourceProjectName}/{folderName}).");
    }
}

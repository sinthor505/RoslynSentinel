using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Basic.Data;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.ProjectAdmin;

// SolutionItemFile, ProjectInfoEntry, ProjectFilesAndDependencies, SolutionItemsAllResult remain
// declared in WorkspaceTools.cs (their original declaration site) to avoid a CS0101
// collision - SolutionItemsAllResult in particular already exists in
// RoslynSentinel.Common/LargeResultHelper.cs, confirming it must not be re-declared here.
public record SolutionFileInfo(string Path, string Format);

/// <summary>
/// Plain DI-constructed implementation backing the project-management tools on WorkspaceTools. Method bodies are
/// moved verbatim from WorkspaceTools (Decision 7 step 2) - not yet MCP-agnostic in return
/// type, per Decision 1-Amendment's explicit scope (mechanical shim only for this pass).
/// </summary>
public class WorkspaceProjectManagementService
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly StructuralRefinementEngine _structuralRefinementEngine;
    private readonly SolutionStructureEngine _solutionStructureEngine;
    private readonly ILogger _logger;
    private readonly Func<string, TimeSpan, CancellationToken, Task<SolutionRestoreResult>>? _restoreSolution;
    private readonly IBackgroundReloadSource? _backgroundReloadSource;
    private readonly IEditAttributionLedgerProvider? _editAttributionLedgerProvider;

    private const int ListWorkspaceSolutionsMaxFilesWalked = 5000;

    // dotnet restore of a large solution can take minutes; same ceiling as the full Build.
    private static readonly TimeSpan RestoreBeforeLoadTimeout = TimeSpan.FromMinutes(5);

    /// <param name="restoreSolution">Seam for the restore that LoadSolution (forceReload, or unrestored projects) and CreateProject run; null = resolved at call time to <see cref="SolutionRestore.AmbientRestore"/> when a test assembly set one, else the real <see cref="SolutionRestore.RestoreAsync"/>. A test that needs the real restore passes <see cref="SolutionRestore.RestoreAsync"/> here.</param>
    public WorkspaceProjectManagementService(IWorkspaceManager workspaceManager, StructuralRefinementEngine structuralRefinementEngine, ILogger logger, SolutionStructureEngine solutionStructureEngine,
        Func<string, TimeSpan, CancellationToken, Task<SolutionRestoreResult>>? restoreSolution = null,
        IBackgroundReloadSource? backgroundReloadSource = null, IEditAttributionLedgerProvider? editAttributionLedgerProvider = null)
    {
        _workspaceManager = workspaceManager;
        _structuralRefinementEngine = structuralRefinementEngine;
        _solutionStructureEngine = solutionStructureEngine;
        _logger = logger;
        _restoreSolution = restoreSolution;
        _backgroundReloadSource = backgroundReloadSource;
        _editAttributionLedgerProvider = editAttributionLedgerProvider;
    }

    public async Task<SentinelCallToolResult<object>> ListSolutionItems(ToolCallReason reason, SolutionItemsKind kind,
        string? projectName = null, CancellationToken cancellationToken = default)
    {
        try
        {
            if (kind == SolutionItemsKind.projects)
            {
                var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
                var projectInfos = solution.Projects.Select(p => new ProjectInfoEntry(p.Name, p.FilePath)).ToList();
                return new SentinelCallToolResult<object> { IsError = false, SuccessData = projectInfos };
            }

            if (kind == SolutionItemsKind.solutionItems)
            {
                var solutionRoot = _workspaceManager.GetSolutionRoot();
                if (solutionRoot is null)
                {
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = true,
                        ErrorData = new ResultError(ToolErrorCode.SolutionNotLoaded, SolutionNotLoadedMessage.Plain)
                    };
                }

                var items = _workspaceManager.GetSolutionFolderItems().Select(i => new SolutionItemFile(new FilePathWrapper(Path.GetFullPath(Path.Combine(solutionRoot, i.RelativePath)), solutionRoot), i.SolutionFolder)).ToList();
                return new SentinelCallToolResult<object> { IsError = false, SuccessData = items };
            }

            if (kind == SolutionItemsKind.files)
            {
                if (string.IsNullOrEmpty(projectName))
                {
                    // projectName omitted: every project's files, one group per project (the kind=all group shape, no dependencies).
                    var wholeSolution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
                    var fileGroups = wholeSolution.Projects.Select(p => new ProjectFilesAndDependencies(p.Name, SourceFilesOf(p), null)).ToList();
                    return new SentinelCallToolResult<object> { IsError = false, SuccessData = fileGroups };
                }

                try
                {
                    var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
                    var project = ProjectLookup.FindProject(solution, projectName, ignoreCase: true);
                    if (project == null)
                    {
                        // hint-ok: the prefix names the call that failed, it does not suggest a call
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = true,
                            ErrorData = new ResultError(ToolErrorCode.NotFound, "ListSolutionItems(kind: files): " + ProjectNotFoundDetail.Build(projectName, solution.Projects.Select(p => p.Name).ToList()))
                        };
                    }

                    var sep = Path.DirectorySeparatorChar;
                    var files = project.Documents.Select(d => d.FilePath ?? d.Name).Where(p => !p.Contains($"{sep}obj{sep}", StringComparison.OrdinalIgnoreCase) && !p.Contains($"{sep}bin{sep}", StringComparison.OrdinalIgnoreCase)).ToList();
                    return new SentinelCallToolResult<object> { IsError = false, SuccessData = files };
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "List files unexpected exception for project '{ProjectName}'", projectName);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = true,
                        ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, $"List files for project '{projectName}'")
                    };
                }
            }

            if (kind == SolutionItemsKind.dependencies)
            {
                if (string.IsNullOrEmpty(projectName))
                {
                    // projectName omitted: every project's dependencies, one group per project (the kind=all group shape, no files).
                    var wholeSolution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
                    var dependencyGroups = new List<ProjectFilesAndDependencies>();
                    foreach (var project in wholeSolution.Projects)
                    {
                        dependencyGroups.Add(new ProjectFilesAndDependencies(project.Name, null, await _solutionStructureEngine.GetProjectDependenciesAsync(project.Name, cancellationToken)));
                    }

                    return new SentinelCallToolResult<object> { IsError = false, SuccessData = dependencyGroups };
                }

                var result = await _solutionStructureEngine.GetProjectDependenciesAsync(projectName, cancellationToken);
                return new SentinelCallToolResult<object>()
                {
                    IsError = false,
                    SuccessData = result
                };
            }

            if (kind == SolutionItemsKind.all)
            {
                var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
                var solutionRoot = _workspaceManager.GetSolutionRoot();

                var projectInfos = solution.Projects.Select(p => new ProjectInfoEntry(p.Name, p.FilePath)).ToList();

                var solutionItems = new List<SolutionItemFile>();
                if (solutionRoot is not null)
                {
                    solutionItems = _workspaceManager.GetSolutionFolderItems()
                        .Select(i => new SolutionItemFile(new FilePathWrapper(Path.GetFullPath(Path.Combine(solutionRoot, i.RelativePath)), solutionRoot), i.SolutionFolder))
                        .ToList();
                }

                var sep = Path.DirectorySeparatorChar;
                var projectDetails = new List<ProjectFilesAndDependencies>();
                foreach (var project in solution.Projects)
                {
                    var filesByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var document in project.Documents)
                    {
                        var path = document.FilePath ?? document.Name;
                        if (path.Contains($"{sep}obj{sep}", StringComparison.OrdinalIgnoreCase) ||
                            path.Contains($"{sep}bin{sep}", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        filesByPath[path] = path;
                    }

                    var dependencies = await _solutionStructureEngine.GetProjectDependenciesAsync(project.Name, cancellationToken);
                    projectDetails.Add(new ProjectFilesAndDependencies(project.Name, filesByPath.Values.ToList(), dependencies));
                }

                var combined = new SolutionItemsAllResult(projectInfos, solutionItems, projectDetails);
                return new SentinelCallToolResult<object> { IsError = false, SuccessData = combined };
            }

            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"Unknown kind '{kind}'. Valid values: {string.Join(", ", Enum.GetNames<SolutionItemsKind>())}." + " " + ToolCallHint.Next("ListSolutionItems", "with one of the valid kinds.", ("kind", "projects")))
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "List ({Kind}) failed", kind);
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "List")
            };
        }
    }

    // A project's documents without the obj/bin build output, each path once.
    private static List<string> SourceFilesOf(Project project)
    {
        var sep = Path.DirectorySeparatorChar;
        return project.Documents.Select(d => d.FilePath ?? d.Name)
            .Where(p => !p.Contains($"{sep}obj{sep}", StringComparison.OrdinalIgnoreCase) && !p.Contains($"{sep}bin{sep}", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public SentinelCallToolResult<List<SolutionFileInfo>, ResultError> ListWorkspaceSolutions(ToolCallReason reason, string workspacePath, CancellationToken cancellationToken = default)
    {
        workspacePath = FilePathWrapper.NormalizeWirePath(workspacePath);
        if (!Directory.Exists(workspacePath))
        {
            return new SentinelCallToolResult<List<SolutionFileInfo>, ResultError>
            {
                IsError = true,
                ErrorData = new ResultError(File.Exists(workspacePath) ? ToolErrorCode.InvalidArgument : ToolErrorCode.NotFound, $"workspacePath '{workspacePath}' is not an existing directory" + (File.Exists(workspacePath) ? " ('" + workspacePath + "' is a file)." : " (nothing exists at that path)."))
            };
        }

        var fullWorkspacePath = Path.GetFullPath(workspacePath);
        var pathRoot = Path.GetPathRoot(fullWorkspacePath);
        if (!string.IsNullOrEmpty(pathRoot) && string.Equals(
                fullWorkspacePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                pathRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            return new SentinelCallToolResult<List<SolutionFileInfo>, ResultError>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"workspacePath '{workspacePath}' resolves to the drive root '{pathRoot}'. Pass a real project/repo directory instead - scanning an entire drive is not supported.")
            };
        }

        try
        {
            var files = new List<SolutionFileInfo>();
            foreach (var pattern in new[] { "*.sln", "*.slnx" })
            {
                foreach (var path in Directory.EnumerateFiles(fullWorkspacePath, pattern, SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    files.Add(new SolutionFileInfo(Path: path, Format: Path.GetExtension(path).TrimStart('.').ToLowerInvariant()));
                    if (files.Count > ListWorkspaceSolutionsMaxFilesWalked)
                    {
                        return new SentinelCallToolResult<List<SolutionFileInfo>, ResultError>
                        {
                            IsError = true,
                            ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"workspacePath '{workspacePath}' contains more than {ListWorkspaceSolutionsMaxFilesWalked} matching files - this looks like too broad a root. Pass a narrower project/repo directory instead.")
                        };
                    }
                }
            }

            files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            return new SentinelCallToolResult<List<SolutionFileInfo>, ResultError>
            {
                IsError = false,
                SuccessData = files
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ListWorkspaceSolutions failed for '{WorkspacePath}'", workspacePath);
            return new SentinelCallToolResult<List<SolutionFileInfo>, ResultError>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.Exception, $"ListWorkspaceSolutions failed unexpectedly ({ex.GetType().Name}) while scanning '{workspacePath}'. Data: {WorkspaceReloadCause.Sanitize(ex.Message)}")
            };
        }
    }

    private bool IsAlreadyLoadedPath(string solutionPath, out string? currentPath)
    {
        currentPath = _workspaceManager.GetSolutionRoot() != null ? _workspaceManager.SolutionPath : null;
        if (currentPath == null || !Path.IsPathRooted(solutionPath))
        {
            return false;
        }

        return string.Equals(Path.GetFullPath(currentPath), Path.GetFullPath(solutionPath), StringComparison.OrdinalIgnoreCase);
    }

    private static readonly (string Dir, string DocType)[] ProjectDocSubdirs = [("plans", "plan"), ("handoffs", "handoff"), ("completed", "completed_work"), ("documentation", "documentation"),];

    private string BuildPostLoadHint(string solutionRoot, IReadOnlyList<string> projectFilePaths)
    {
        var parts = new List<string>();
        var solutionItems = _workspaceManager.GetSolutionFolderItems();
        if (solutionItems.Count > 0)
        {
            parts.Add($"{solutionItems.Count} file(s) attached via Solution Folders in the .sln (not visible to SearchSolutionText - list them with {ToolCallHint.Call("ListSolutionItems", ("kind", "solutionItems"))}).");
        }

        var docsRoot = Path.Combine(solutionRoot, "docs");
        foreach (var (dir, docType) in ProjectDocSubdirs)
        {
            var fullDir = Path.Combine(docsRoot, dir);
            if (!Directory.Exists(fullDir))
            {
                continue;
            }

            var count = Directory.GetFiles(fullDir).Length;
            if (count > 0)
            {
                parts.Add($"docs/{dir}/ has {count} file(s) - read with {ToolCallHint.Call("ProjectDoc", ("action", "read"), ("docType", docType))}.");
            }
        }

        var unrestored = BuildUnrestoredHint(FindUnadvisedUnrestoredProjects(projectFilePaths, AdvisedRestoreStates));
        if (unrestored.Length > 0)
        {
            parts.Add(unrestored);
        }

        return parts.Count > 0 ? " " + string.Join(" ", parts) : "";
    }

    // Flags projects whose obj/project.assets.json is missing or older than the .csproj or the nearest
    // Directory.Packages.props. Cheap file-system checks only; a project whose files cannot be read is skipped.
    internal static IReadOnlyList<string> FindUnrestoredProjects(IEnumerable<string> csprojPaths)
        => AnalyzeRestoreState(csprojPaths).Select(f => f.Name).ToList();

    // Empty string when nothing is flagged. Names up to 3 projects, then "(+N more)".
    internal static string BuildUnrestoredHint(IReadOnlyList<string> names)
    {
        if (names.Count == 0)
        {
            return "";
        }

        var shown = string.Join(", ", names.Take(3));
        var more = names.Count > 3 ? $" (+{names.Count - 3} more)" : "";
        return $"Unrestored project(s) (no current obj/project.assets.json): {shown}{more}. {ToolCallHint.Call("LoadSolution", ("forceReload", "true"))} retries the restore and reloads.";
    }

    // "1.2" -> "1.2.0", "1.2.3.0" -> "1.2.3", prerelease lower-cased; null for floating/range/property versions,
    // which are not comparable and so never count as a mismatch.
    private static string? NormalizePlainVersion(string text)
    {
        var match = PlainVersionRegex.Match(text.Trim());
        if (!match.Success)
        {
            return null;
        }

        var parts = new List<int>();
        foreach (var part in match.Groups[1].Value.Split('.'))
        {
            if (!int.TryParse(part, out var number))
            {
                return null;
            }

            parts.Add(number);
        }

        while (parts.Count < 3)
        {
            parts.Add(0);
        }

        if (parts.Count == 4 && parts[3] == 0)
        {
            parts.RemoveAt(3);
        }

        return string.Join('.', parts) + match.Groups[2].Value.ToLowerInvariant();
    }

    // Only unconditional items are compared: a Condition may exclude the item from this restore, so its absence
    // from project.assets.json proves nothing.
    private static bool IsUnconditional(XElement element)
        => element.AncestorsAndSelf().All(e => e.Attribute("Condition") is null);

    // PackageVersion Include -> Version from Directory.Packages.props (unconditional entries only; an id declared
    // twice maps to null = not comparable). Empty when the file is absent or not parseable.
    private static Dictionary<string, string?> ReadCentralVersions(string? propsPath)
    {
        var versions = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (propsPath is null)
        {
            return versions;
        }

        try
        {
            foreach (var element in XDocument.Load(propsPath).Descendants().Where(e => e.Name.LocalName == "PackageVersion" && IsUnconditional(e)))
            {
                var id = (string?)element.Attribute("Include");
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                var version = (string?)element.Attribute("Version");
                versions[id] = versions.ContainsKey(id) ? null : version;
            }
        }
        catch (XmlException)
        {
            versions.Clear();
        }

        return versions;
    }

    // projectFileDependencyGroups: { "<tfm>": [ "<id> >= <version>", ... ] } -> id -> the range strings seen across TFMs.
    private static Dictionary<string, List<string>> ReadAssetPackageRanges(JsonElement root)
    {
        var ranges = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (!root.TryGetProperty("projectFileDependencyGroups", out var groups) || groups.ValueKind != JsonValueKind.Object)
        {
            return ranges;
        }

        foreach (var group in groups.EnumerateObject().Where(g => g.Value.ValueKind == JsonValueKind.Array))
        {
            foreach (var entry in group.Value.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String))
            {
                var text = entry.GetString() ?? "";
                var space = text.IndexOf(' ');
                var id = space < 0 ? text : text[..space];
                if (!ranges.TryGetValue(id, out var list))
                {
                    ranges[id] = list = [];
                }

                list.Add(space < 0 ? "" : text[(space + 1)..].Trim());
            }
        }

        return ranges;
    }

    // Target framework monikers the restore recorded: project.frameworks keys and project.restore.originalTargetFrameworks.
    private static List<string> ReadAssetFrameworks(JsonElement root)
    {
        var frameworks = new List<string>();
        if (!root.TryGetProperty("project", out var project) || project.ValueKind != JsonValueKind.Object)
        {
            return frameworks;
        }

        if (project.TryGetProperty("frameworks", out var keyed) && keyed.ValueKind == JsonValueKind.Object)
        {
            frameworks.AddRange(keyed.EnumerateObject().Select(p => p.Name));
        }

        if (project.TryGetProperty("restore", out var restore) && restore.ValueKind == JsonValueKind.Object
            && restore.TryGetProperty("originalTargetFrameworks", out var original) && original.ValueKind == JsonValueKind.Array)
        {
            frameworks.AddRange(original.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString() ?? ""));
        }

        return frameworks;
    }

    // project.restore.frameworks.<tfm>.projectReferences keys are absolute project paths; compare by file name so a
    // path-spelling difference (8.3 names, drive aliases) can never keep a project flagged forever.
    private static HashSet<string> ReadAssetProjectReferenceNames(JsonElement root)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("project", out var project) && project.ValueKind == JsonValueKind.Object
            && project.TryGetProperty("restore", out var restore) && restore.ValueKind == JsonValueKind.Object
            && restore.TryGetProperty("frameworks", out var frameworks) && frameworks.ValueKind == JsonValueKind.Object)
        {
            foreach (var framework in frameworks.EnumerateObject().Where(f => f.Value.ValueKind == JsonValueKind.Object))
            {
                if (framework.Value.TryGetProperty("projectReferences", out var references) && references.ValueKind == JsonValueKind.Object)
                {
                    names.UnionWith(references.EnumerateObject().Select(r => Path.GetFileName(r.Name.Replace('\\', '/'))));
                }
            }
        }

        return names;
    }

    // Every unconditional PackageReference must be recorded by the restore, at the same plain version when both
    // versions are comparable (csproj Version / VersionOverride, else the Directory.Packages.props PackageVersion).
    // Only additions and version changes are checked; packages the restore recorded that the csproj does not list
    // (Directory.Build.props, SDK-implicit) are not evidence of staleness.
    private static string? FindPackageMismatch(XDocument project, Dictionary<string, string?> central, Dictionary<string, List<string>> assetRanges)
    {
        foreach (var reference in project.Descendants().Where(e => e.Name.LocalName == "PackageReference" && IsUnconditional(e)))
        {
            var id = (string?)reference.Attribute("Include");
            if (string.IsNullOrWhiteSpace(id) || id.IndexOfAny(['$', '@', '*', ';']) >= 0)
            {
                continue;
            }

            if (!assetRanges.TryGetValue(id, out var ranges))
            {
                return $"package {id} added";
            }

            var wanted = (string?)reference.Attribute("Version")
                ?? reference.Elements().FirstInOrderOrDefault(e => e.Name.LocalName == "Version")?.Value
                ?? (string?)reference.Attribute("VersionOverride")
                ?? (central.TryGetValue(id, out var centralVersion) ? centralVersion : null);
            var wantedNormalized = wanted is null ? null : NormalizePlainVersion(wanted);
            if (wantedNormalized is null)
            {
                continue;
            }

            var recorded = ranges.Select(r => r.StartsWith(">=", StringComparison.Ordinal) ? NormalizePlainVersion(r[2..]) : null).ToList();
            if (recorded.Count > 0 && recorded.All(r => r is not null) && !recorded.Contains(wantedNormalized))
            {
                return $"package {id} version changed";
            }
        }

        return null;
    }

    // Unconditional TargetFramework(s) must be among the frameworks the restore recorded (prefix match covers
    // net8.0-windows -> net8.0-windows7.0), and unconditional ProjectReferences among the recorded project files.
    // Skipped when the assets file records no frameworks at all (nothing to compare against).
    private static string? FindFrameworkOrProjectReferenceMismatch(XDocument project, JsonElement assetsRoot)
    {
        var assetFrameworks = ReadAssetFrameworks(assetsRoot);
        if (assetFrameworks.Count > 0)
        {
            var wanted = project.Descendants()
                .Where(e => e.Name.LocalName is "TargetFramework" or "TargetFrameworks" && IsUnconditional(e))
                .SelectMany(e => e.Value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                .Where(t => !t.Contains('$'));
            foreach (var framework in wanted)
            {
                if (!assetFrameworks.Any(a => a.StartsWith(framework, StringComparison.OrdinalIgnoreCase)))
                {
                    return $"framework {framework} added";
                }
            }
        }

        var assetProjects = ReadAssetProjectReferenceNames(assetsRoot);
        foreach (var reference in project.Descendants().Where(e => e.Name.LocalName == "ProjectReference" && IsUnconditional(e)))
        {
            var include = (string?)reference.Attribute("Include");
            if (string.IsNullOrWhiteSpace(include) || include.IndexOfAny(['$', '@', '*', ';']) >= 0)
            {
                continue;
            }

            var fileName = Path.GetFileName(include.Replace('\\', '/'));
            if (!assetProjects.Contains(fileName))
            {
                return $"project reference {fileName} added";
            }
        }

        return null;
    }

    // Why the restore recorded in project.assets.json no longer describes the project, or null when it still does.
    // A csproj that cannot be parsed is skipped (null); an assets file that cannot be parsed counts as unrestored.
    private static string? FindRestoreInputMismatch(string csproj, string? packagesPropsPath, string assetsPath)
    {
        XDocument project;
        try
        {
            project = XDocument.Load(csproj);
        }
        catch (XmlException)
        {
            return null;
        }

        JsonDocument assets;
        try
        {
            using var stream = File.OpenRead(assetsPath);
            assets = JsonDocument.Parse(stream);
        }
        catch (JsonException)
        {
            return "assets file unreadable";
        }

        using (assets)
        {
            var root = assets.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return "assets file unreadable";
            }

            return FindPackageMismatch(project, ReadCentralVersions(packagesPropsPath), ReadAssetPackageRanges(root))
                ?? FindFrameworkOrProjectReferenceMismatch(project, root);
        }
    }

    // Flags a project when obj/project.assets.json is missing, or when it is older than the csproj / nearest
    // Directory.Packages.props AND its recorded restore inputs (package ids and versions, target frameworks, project
    // references) no longer match the project. The timestamp alone is not enough: a restore whose inputs are
    // unchanged is a no-op that never rewrites project.assets.json, so after a csproj touch without an input change
    // (checkout, non-package edit) no Build can ever make the assets file newer. Cheap in the common case: an assets
    // file newer than both files is accepted without being parsed. A project whose files cannot be read is skipped.
    // State is a signature of the flagged condition (file times + reason) used to avoid repeating advice.
    internal static List<(string Name, string Path, string State)> AnalyzeRestoreState(IEnumerable<string> csprojPaths)
    {
        var flagged = new List<(string Name, string Path, string State)>();
        foreach (var csproj in csprojPaths)
        {
            try
            {
                if (!File.Exists(csproj) || Path.GetDirectoryName(csproj) is not { } projectDir)
                {
                    continue;
                }

                var name = Path.GetFileNameWithoutExtension(csproj);
                var assets = Path.Combine(projectDir, "obj", "project.assets.json");
                if (!File.Exists(assets))
                {
                    flagged.Add((name, csproj, "assets missing"));
                    continue;
                }

                var assetsTime = File.GetLastWriteTimeUtc(assets);
                var csprojTime = File.GetLastWriteTimeUtc(csproj);
                string? propsPath = null;
                for (var dir = new DirectoryInfo(projectDir); dir is not null && propsPath is null; dir = dir.Parent)
                {
                    var candidate = Path.Combine(dir.FullName, "Directory.Packages.props");
                    propsPath = File.Exists(candidate) ? candidate : null;
                }

                var propsTime = propsPath is null ? DateTime.MinValue : File.GetLastWriteTimeUtc(propsPath);
                if (assetsTime >= csprojTime && assetsTime >= propsTime)
                {
                    continue;
                }

                var mismatch = FindRestoreInputMismatch(csproj, propsPath, assets);
                if (mismatch is not null)
                {
                    flagged.Add((name, csproj, $"{csprojTime.Ticks}|{propsTime.Ticks}|{assetsTime.Ticks}|{mismatch}"));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // Unreadable project: no hint for it rather than failing the load response.
            }
        }

        return flagged;
    }

    // Unrestored projects not yet advised about in their current state. A project already advised in an identical
    // state (same file times and reason) is dropped: the advised Build ran and changed nothing, so repeating it
    // cannot change the outcome. Entries for projects no longer flagged are forgotten, so a later change to the
    // project (new times) is advised again.
    internal static IReadOnlyList<string> FindUnadvisedUnrestoredProjects(IEnumerable<string> csprojPaths, ConcurrentDictionary<string, string> advised)
    {
        var paths = csprojPaths.ToList();
        var flagged = AnalyzeRestoreState(paths);
        var flaggedPaths = flagged.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths.Where(p => !flaggedPaths.Contains(p)))
        {
            advised.TryRemove(path, out _);
        }

        var fresh = new List<string>();
        foreach (var (name, path, state) in flagged)
        {
            if (advised.TryGetValue(path, out var previous) && previous == state)
            {
                continue;
            }

            advised[path] = state;
            fresh.Add(name);
        }

        return fresh;
    }

    private static readonly Regex PlainVersionRegex = new(@"^(\d+(?:\.\d+){0,3})(-[0-9A-Za-z.\-]+)?$", RegexOptions.Compiled);

    // Restore state already advised about, keyed by csproj path -> state signature (mtimes + mismatch reason).
    // Deliberate deviation from the stateless hint helpers: a project that is still flagged in an identical state
    // after the advised Build (a restore that rewrites nothing) must not make every LoadSolution repeat the
    // same advice. Process-wide because the workspace manager is a singleton per server process.
    private static readonly ConcurrentDictionary<string, string> AdvisedRestoreStates = new(StringComparer.OrdinalIgnoreCase);

    // Restores the solution before a load and returns whether the restore was skipped plus a fact sentence for the LoadSolution
    // result (leading space; may be empty when skipped). forceReload always restores. Otherwise it restores only when a project of the solution is flagged
    // by AnalyzeRestoreState and not already advised about in that identical state (a restore that already ran and left
    // the project flagged would only repeat itself). Never throws except for caller cancellation: any restore problem is
    // reported and the load goes ahead.
    private async Task<(bool Skipped, string Note)> RestoreBeforeLoadAsync(string solutionPath, string? baseRepoDir, bool forceReload, CancellationToken cancellationToken)
    {
        var resolved = ResolveSolutionPathForRestore(solutionPath, baseRepoDir);
        if (resolved is null)
        {
            return (true, forceReload
                ? " Restore before loading was skipped: the solution path did not resolve to an existing file before the load, so the load used the existing restore state."
                : "");
        }

        int? unrestoredCount = null;
        if (!forceReload)
        {
            var unrestored = AnalyzeRestoreState(SolutionProjectPaths.Read(resolved))
                .Where(f => !AdvisedRestoreStates.TryGetValue(f.Path, out var advised) || advised != f.State)
                .ToList();
            if (unrestored.Count == 0)
            {
                return (true, "");
            }

            unrestoredCount = unrestored.Count;
        }

        return (false, await RunRestoreAsync(resolved, "the solution", unrestoredCount, cancellationToken));
    }

    // Runs the resolved restore delegate (explicit seam, else the ambient test default, else the real restore) on one
    // solution or project file and returns the DescribeRestoreResult sentence. Logs the duration at Information so the
    // synchronous cost can be measured. Never throws except for caller cancellation.
    private async Task<string> RunRestoreAsync(string path, string target, int? unrestoredCount, CancellationToken cancellationToken)
    {
        try
        {
            var restore = _restoreSolution ?? SolutionRestore.ResolveDefault();
            var result = await restore(path, RestoreBeforeLoadTimeout, cancellationToken);
            _logger.LogInformation("Restore of {Target} '{Path}' finished: started {Started}, succeeded {Succeeded}, timed out {TimedOut}, {DurationSeconds:0.0} s",
                target, path, result.Started, result.Succeeded, result.TimedOut, result.Duration.TotalSeconds);
            return DescribeRestoreResult(result, RestoreBeforeLoadTimeout, unrestoredCount, target);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Restore of {Target} '{Path}' failed unexpectedly", target, path);
            return $" Restore of {target} could not run (unexpected error, details in the server log); the existing restore state was kept.";
        }
    }

    // Mirrors the rooted / baseRepoDir / working-directory candidates the workspace manager tries; null when none exists.
    private static string? ResolveSolutionPathForRestore(string solutionPath, string? baseRepoDir)
    {
        var path = solutionPath.Trim().Trim('"', '\'');
        if (path.Length == 0)
        {
            return null;
        }

        if (Path.IsPathRooted(path))
        {
            return File.Exists(path) ? path : null;
        }

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(baseRepoDir))
        {
            candidates.Add(Path.GetFullPath(Path.Combine(baseRepoDir.Trim().Trim('"', '\''), path)));
        }

        candidates.Add(Path.GetFullPath(path));
        return candidates.FirstInOrderOrDefault(File.Exists);
    }

    internal static string DescribeRestoreResult(SolutionRestoreResult result, TimeSpan timeout, int? unrestoredCount = null, string target = "the solution")
    {
        var seconds = result.Duration.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        if (!result.Started)
        {
            return $" Restore of {target} could not run: the dotnet CLI could not be started; the existing restore state was kept.";
        }

        if (result.TimedOut)
        {
            return $" Restore of {target} did not finish within {timeout.TotalSeconds:0} s and was terminated; the existing restore state was kept. Option: {ToolCallHint.Call("LoadSolution", ("forceReload", "true"))} retries the restore.";
        }

        if (!result.Succeeded)
        {
            var output = result.OutputTail.Length > 0 ? $" Last restore output: {result.OutputTail}" : "";
            return $" Restore of {target} ended with exit code {result.ExitCode} after {seconds} s; the existing restore state was kept.{output}";
        }

        var because = unrestoredCount is { } count ? $" because {count} project(s) had no current obj/project.assets.json" : "";
        return $" Restored {target} first{because} (dotnet restore, {seconds} s).";
    }

    // For a load whose pre-load restore was skipped: states how many projects remain unrestored. The post-load hint drops
    // projects already advised about, so without this a repeat load would say nothing about them. Null when none are.
    // TODO: a restore that did run (forceReload) and left already-advised projects flagged still reports no count.
    private static IReadOnlyList<OtherDataItem>? BuildStillUnrestoredFindings(IReadOnlyList<string> projectFilePaths)
    {
        var count = AnalyzeRestoreState(projectFilePaths.Distinct(StringComparer.OrdinalIgnoreCase)).Count;
        return count == 0
            ? null
            : [new OtherDataItem("RestoreState", $"{count} project(s) still unrestored; {ToolCallHint.Call("LoadSolution", ("forceReload", "true"))} retries the restore.")];
    }

    public async Task<SentinelCallToolResult<object>> LoadSolution(ToolCallReason reason, string solutionPath, string? baseRepoDir = null,
        bool forceReload = false, int timeoutSeconds = 30, CancellationToken cancellationToken = default)
    {
        try
        {
            if (timeoutSeconds < 1 || timeoutSeconds > 3600)
            {
                return new SentinelCallToolResult<object>()
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"LoadSolution: timeoutSeconds must be between 1 and 3600 (default 30); got {timeoutSeconds}." + " " + ToolCallHint.Next("LoadSolution", "with timeoutSeconds between 1 and 3600.", ("solutionPath", solutionPath)))
                };
            }
            var timeout = TimeSpan.FromSeconds(timeoutSeconds);
            if (_workspaceManager.SolutionLoadStatus == SolutionLoadStatus.Loading
                && await _workspaceManager.WaitForLoadAsync(timeout, cancellationToken) == SolutionLoadStatus.Loading)
            {
                return new SentinelCallToolResult<object>()
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.SolutionLoadTimeout, "LoadSolution timed out: " + SolutionNotLoadedMessage.LoadWaitTimedOutFor(_backgroundReloadSource, timeout))
                };
            }
            var wasAlreadyLoaded = IsAlreadyLoadedPath(solutionPath, out var currentPath);
            if (!forceReload && wasAlreadyLoaded)
            {
                return new SentinelCallToolResult<object>()
                {
                    IsError = false,
                    SuccessData = new LoadSolutionResult($"Solution '{currentPath}' is already loaded - no changes made. Pass forceReload:true to discard in-memory state and re-open it from disk.")
                };
            }

            // A project added since the last load (or a fresh checkout) has no obj/project.assets.json; Build restores into a
            // throwaway path, so only an explicit restore here lets the load see it. Restore time is not part of the load
            // timeout (the restore has its own). A restore problem never blocks the load.
            var (restoreSkipped, restoreNote) = await RestoreBeforeLoadAsync(solutionPath, baseRepoDir, forceReload, cancellationToken);
            await _workspaceManager.LoadSolutionAsync(solutionPath, baseRepoDir, timeout, cancellationToken);
            var solutionRoot = _workspaceManager.GetSolutionRoot();
            if (solutionRoot != null)
            {
                var projectFilePaths = (await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken))?.Projects
                    .Select(p => p.FilePath).OfType<string>().ToList() ?? new List<string>();
                var isReload = forceReload && wasAlreadyLoaded;
                var verb = isReload ? "reloaded" : "loaded";
                var reloadNote = isReload
                    ? " In-memory analysis state was discarded and rebuilt from what's on disk now - any edits made by tools since the last load are reflected; anything else is unaffected."
                    : "";
                return new SentinelCallToolResult<object>()
                {
                    IsError = false,
                    SuccessData = new LoadSolutionResult($"Solution {verb}: {solutionPath}.{reloadNote}{restoreNote}{BuildPostLoadHint(solutionRoot, projectFilePaths)}", (restoreSkipped ? BuildStillUnrestoredFindings(projectFilePaths) : null)?.ToList())
                };
            }
            else
            {
                return new SentinelCallToolResult<object>()
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.Exception, $"LoadSolution failed: Workspace root is null after loading '{solutionPath}'.")
                };
            }
        }
        catch (SolutionLoadTimeoutException ex)
        {
            _logger.LogError(ex, "LoadSolution timed out for '{SolutionPath}'", solutionPath);
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = new ResultError(ex.ErrorCode, $"LoadSolution '{solutionPath}' timed out: {ex.Message}")
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "LoadSolution failed for '{SolutionPath}'", solutionPath);
            var codeAndMessage = ex is ToolException toolEx
                ? (toolEx.ErrorCode, toolEx.Message)
                : (ToolErrorCode.Exception, $"failed unexpectedly ({ex.GetType().Name}): {WorkspaceReloadCause.Sanitize(ex.Message)}");
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = new ResultError(codeAndMessage.Item1, $"LoadSolution '{solutionPath}' {codeAndMessage.Item2}" + (codeAndMessage.Item1 == ToolErrorCode.NotFound ? " " + ToolCallHint.Next("ListWorkspaceSolutions", "to find the solution file path.") : " Check the server log for MSBuild errors first. " + ToolCallHint.Next("LoadSolution", "with forceReload: true if a solution is already loaded.", ("solutionPath", solutionPath))))
            };
        }
    }

    public async Task<SentinelCallToolResult<object>> CreateProject(ToolCallReason reason, string projectName, string projectType = "console",
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _solutionStructureEngine.CreateProjectAsync(projectName, projectType, cancellationToken);

            // The engine does not reload the workspace, so the earliest hook is right after it returns: the csproj exists on disk
            // and the new project is restored before anything loads it. A restore problem never fails the creation.
            var solutionDir = _workspaceManager.SolutionPath is { } slnPath ? Path.GetDirectoryName(slnPath) : null;
            var csprojPath = solutionDir is null ? null : Path.Combine(solutionDir, projectName, projectName + ".csproj");
            if (csprojPath is not null && File.Exists(csprojPath))
            {
                var restoreNote = await RunRestoreAsync(csprojPath, $"project '{projectName}'", null, cancellationToken);
                result = result with { Message = result.Message + restoreNote };
            }

            return new SentinelCallToolResult<object>()
            {
                IsError = false,
                SuccessData = result
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "CreateProject failed for '{ProjectName}'", projectName);
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "CreateProject")
            };
        }
    }

    public async Task<SentinelCallToolResult<object>> SplitProjectByFolder(ToolCallReason reason, string sourceProjectName, string folderName,
        string targetProjectName, CancellationToken cancellationToken = default)
    {
        try
        {
            // TODO: the target project this creates (engine CreateProjectAsync) is not restored the way CreateProject restores its project (punchlist #19 follow-up)
            var result = await _solutionStructureEngine.SplitProjectByFolderAsync(sourceProjectName, folderName, targetProjectName, cancellationToken);
            return new SentinelCallToolResult<object>()
            {
                IsError = false,
                SuccessData = result
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SplitProjectByFolder failed for '{SourceProjectName}'", sourceProjectName);
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "SplitProjectByFolder")
            };
        }
    }

    public async Task<SentinelCallToolResult<List<ProjectFrameworkSummary>, ResultError>> ListProjectFrameworkTargets(ToolCallReason reason, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _solutionStructureEngine.GetProjectFrameworkSummaryAsync(cancellationToken);
            return new SentinelCallToolResult<List<ProjectFrameworkSummary>, ResultError>
            {
                IsError = false,
                SuccessData = result
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetProjectFrameworkSummary failed");
            return new SentinelCallToolResult<List<ProjectFrameworkSummary>, ResultError>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetProjectFrameworkSummary")
            };
        }
    }

    /// <summary>
    /// Names each parameter combination DeleteUnusedSymbol cannot use when no resolution strategy was complete, so
    /// the agent can fix the call in one retry. Returns null when none applies (the caller keeps the generic message).
    /// </summary>
    private async Task<string?> DescribeMissingParameterAsync(FilePathWrapper filePathResolved, string projectName, string docCommentId, int line, int column, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        if (!string.IsNullOrEmpty(docCommentId) && string.IsNullOrEmpty(projectName))
        {
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var declaringProjects = solution is null
                ? new List<string>()
                : solution.GetDocumentIdsWithFilePath(filePathResolved)
                    .Select(id => solution.GetProject(id.ProjectId)?.Name)
                    .OfType<string>().Distinct().ToList();
            var sentence = "projectName is required with docCommentId.";
            if (declaringProjects.Count == 1)
                sentence += $" The file declares in project '{declaringProjects[0]}'; retry with projectName: \"{declaringProjects[0]}\" and the same docCommentId.";
            else if (declaringProjects.Count > 1)
                sentence += $" The file declares in projects {string.Join(", ", declaringProjects.Select(p => $"'{p}'"))}; retry with projectName set to one of them and the same docCommentId.";
            problems.Add(sentence);
        }

        if (!string.IsNullOrEmpty(projectName) && string.IsNullOrEmpty(docCommentId))
            problems.Add("docCommentId is required with projectName (a project name alone does not identify a symbol). Get the docCommentId from " + ToolCallHint.Call("Search", ("mode", "symbol"), ("query", "<name>")) + ", or pass symbolName, or line and column.");

        if (line > 0 && column <= 0)
            problems.Add($"column is required with line (got line {line}, column {column}). Pass the 1-based column of the declaration, or use symbolName instead.");

        if (column > 0 && line <= 0)
            problems.Add($"line is required with column (got column {column}, line {line}). Pass the 1-based line of the declaration, or use symbolName instead.");

        return problems.Count == 0 ? null : string.Join(" ", problems);
    }

    public async Task<SentinelCallToolResult<object>> DeleteUnusedSymbol(ToolCallReason reason, string filePath,
        string projectName = "", string docCommentId = "", string? symbolName = null,
        string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null,
        int line = 0, int column = 0, CancellationToken cancellationToken = default)
    {
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper filePathResolved = writeTarget.Path;
        async Task<SentinelCallToolResult<object>> ApplyAndRespondAsync(DocumentEditResult result, string? resolutionNote = null)
        {
            var changes = new DocumentChangeSet
            {
                [filePathResolved] = result.UpdatedText
            };
            var apply = await _workspaceManager.ApplyProposedChangesAsync(changes, retryCount: 3, validateChanges: true, cancellationToken: cancellationToken, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
            if (apply.IsError)
            {
                if (WriteRefusal.TryMap("DeleteUnusedSymbol", apply, out var refusal, WriteRefusal.LedgerOf(_editAttributionLedgerProvider)))
                    return new SentinelCallToolResult<object>() { IsError = true, ErrorData = refusal };
                return new SentinelCallToolResult<object>()
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.ValidationFailed, $"DeleteUnusedSymbol introduces new compiler errors - change not applied. Fix diagnostics and retry: {apply.ValidationResult!.Diagnostics.ToJson()}")
                };
            }

            var changeId = Guid.NewGuid().ToString("n")[..8];
            await OperationBlobHelper.WriteBlobForApplyAsync(_logger, _workspaceManager, "safe_delete_unused_symbol", apply, changeId, cancellationToken);
            // ApplyChangesResult has no ApplyOutcome, so From cannot take the change id: set it with 'with'.
            var deleteSummary = AppliedChangeSummary.From(new List<FileLineChange> { FileLineChange.Compute(filePathResolved, apply.PreImages != null && apply.PreImages.TryGetValue(filePathResolved, out var before) ? before : null, result.UpdatedText) }, apply.OtherData, [filePathResolved], $"Deleted unused symbol in {Path.GetFileName(filePathResolved)}.", dryRun: false) with { ChangeId = changeId };
            deleteSummary = writeTarget.WithFinding(deleteSummary);
            var deleteNotes = new[] { resolutionNote }.Concat(result.Warnings ?? []).Where(note => !string.IsNullOrEmpty(note));
            return new SentinelCallToolResult<object>()
            {
                IsError = false,
                SuccessData = deleteSummary with { OtherData = OtherDataItem.Merge(deleteSummary.OtherData, deleteNotes.Select(note => new OtherDataItem(OtherDataItem.Sources.DeleteUnusedSymbol, note!, FindingSeverity.Caution)).ToList()) }
            };
        }

        try
        {
            if (!string.IsNullOrEmpty(docCommentId) && !string.IsNullOrEmpty(projectName))
            {
                // Each not-found candidate is offered as this same call with only the id corrected (the request's own filePath and
                // projectName). The tool being called is by definition callable, so no isCallable check is needed (this impl has no
                // ActiveToolSurface). The delegate runs at render time only.
                SymbolResolution resolution = await _workspaceManager.ResolveFromWireAsync(projectName, docCommentId, cancellationToken,
                    candidateId => ToolCallHint.Call("DeleteUnusedSymbol", ("filePath", filePath), ("projectName", projectName), ("docCommentId", candidateId)));
                if (!resolution.Resolved)
                {
                    return new SentinelCallToolResult<object>
                    {
                        IsError = true,
                        ErrorData = SymbolWireResolver.ToResultError(resolution.Error!)
                    };
                }

                var result = await _structuralRefinementEngine.SafeDeleteSymbolAsync(filePathResolved, resolution.Symbol!, cancellationToken);
                return await ApplyAndRespondAsync(result, resolution.Note);
            }

            if (!string.IsNullOrEmpty(symbolName))
            {
                var result = await _structuralRefinementEngine.SafeDeleteSymbolAsync(filePathResolved, symbolName, contextSnippet, lineBefore, lineAfter, cancellationToken);
                return await ApplyAndRespondAsync(result);
            }

            if (line > 0 && column > 0)
            {
                var result = await _structuralRefinementEngine.SafeDeleteSymbolAsync(filePathResolved, line, column, cancellationToken);
                return await ApplyAndRespondAsync(result);
            }

            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.InvalidArgument, await DescribeMissingParameterAsync(filePathResolved, projectName, docCommentId, line, column, cancellationToken) ?? "DeleteUnusedSymbol requires one of: (projectName, docCommentId) for handle-based resolution, (symbolName, optionally with contextSnippet/lineBefore/lineAfter) for name-based resolution, or (line, column) for legacy line/column-based resolution.")
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DeleteUnusedSymbol failed for '{FilePathWrapper}' at {Line}:{Column} or handle {ProjectName}/{DocCommentId}", filePathResolved, line, column, projectName, docCommentId);
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "DeleteUnusedSymbol")
            };
        }
    }
}

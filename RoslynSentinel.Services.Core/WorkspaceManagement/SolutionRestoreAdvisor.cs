using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Engines.Core.ProjectStructure;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Services.Core.WorkspaceManagement;

// NEW-DTO (decision 5.5.10): no existing type carries these shapes; they replace tuples crossing the class and project boundary.
public sealed record ProjectRestoreState(string Name, string Path, string State);

public sealed record RestoreRunOutcome(string Note, bool TimedOut);

public sealed record RestoreBeforeLoadOutcome(bool Skipped, string Note, bool TimedOut);

/// <summary>
/// Restore analysis and advice for a solution load: detects unrestored projects, runs the restore and describes its outcome.
/// </summary>
public sealed class SolutionRestoreAdvisor
{
    private readonly ILogger _logger;
    private readonly Func<string, TimeSpan, CancellationToken, Task<SolutionRestoreResult>>? _restoreSolution;

    /// <param name="restoreSolution">Seam for the restore that LoadSolution (forceReload, or unrestored projects) and CreateProject run; null = resolved at call time to <see cref="SolutionRestore.AmbientRestore"/> when a test assembly set one, else the real <see cref="SolutionRestore.RestoreAsync"/>. A test that needs the real restore passes <see cref="SolutionRestore.RestoreAsync"/> here.</param>
    public SolutionRestoreAdvisor(ILogger logger, Func<string, TimeSpan, CancellationToken, Task<SolutionRestoreResult>>? restoreSolution = null)
    {
        _logger = logger;
        _restoreSolution = restoreSolution;
    }

    // dotnet restore of a large solution can take minutes; same ceiling as the full Build.
    private static readonly TimeSpan RestoreBeforeLoadTimeout = TimeSpan.FromMinutes(5);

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
        return $"Unrestored project(s) (no current obj/project.assets.json): {shown}{more}.";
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
    public static IReadOnlyList<ProjectRestoreState> AnalyzeRestoreState(IEnumerable<string> csprojPaths)
    {
        var flagged = new List<ProjectRestoreState>();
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
                    flagged.Add(new ProjectRestoreState(name, csproj, "assets missing"));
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
                    flagged.Add(new ProjectRestoreState(name, csproj, $"{csprojTime.Ticks}|{propsTime.Ticks}|{assetsTime.Ticks}|{mismatch}"));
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
    internal static readonly ConcurrentDictionary<string, string> AdvisedRestoreStates = new(StringComparer.OrdinalIgnoreCase);

    // Restores the solution before a load and returns whether the restore was skipped plus a fact sentence for the LoadSolution
    // result (leading space; may be empty when skipped). forceReload always restores. Otherwise it restores only when a project of the solution is flagged
    // by AnalyzeRestoreState and not already advised about in that identical state (a restore that already ran and left
    // the project flagged would only repeat itself). Never throws except for caller cancellation: any restore problem is
    // reported and the load goes ahead.
    public async Task<RestoreBeforeLoadOutcome> RestoreBeforeLoadAsync(string solutionPath, string? baseRepoDir, bool forceReload, CancellationToken cancellationToken)
    {
        var resolved = ResolveSolutionPathForRestore(solutionPath, baseRepoDir);
        if (resolved is null)
        {
            return new RestoreBeforeLoadOutcome(true, forceReload
                ? " Restore before loading was skipped: the solution path did not resolve to an existing file before the load, so the load used the existing restore state."
                : "", false);
        }

        int? unrestoredCount = null;
        if (!forceReload)
        {
            var unrestored = AnalyzeRestoreState(SolutionProjectPaths.Read(resolved))
                .Where(f => !AdvisedRestoreStates.TryGetValue(f.Path, out var advised) || advised != f.State)
                .ToList();
            if (unrestored.Count == 0)
            {
                return new RestoreBeforeLoadOutcome(true, "", false);
            }

            unrestoredCount = unrestored.Count;
        }

        var (note, timedOut) = await RunRestoreAsync(resolved, "the solution", unrestoredCount, cancellationToken);
        return new RestoreBeforeLoadOutcome(false, note, timedOut);
    }

    // Runs the resolved restore delegate (explicit seam, else the ambient test default, else the real restore) on one
    // solution or project file and returns the DescribeRestoreResult sentence. Logs the duration at Information so the
    // synchronous cost can be measured. Never throws except for caller cancellation.
    public async Task<RestoreRunOutcome> RunRestoreAsync(string path, string target, int? unrestoredCount, CancellationToken cancellationToken)
    {
        try
        {
            var restore = _restoreSolution ?? SolutionRestore.ResolveDefault();
            var result = await restore(path, RestoreBeforeLoadTimeout, cancellationToken);
            _logger.LogInformation("Restore of {Target} '{Path}' finished: started {Started}, succeeded {Succeeded}, timed out {TimedOut}, {DurationSeconds:0.0} s",
                target, path, result.Started, result.Succeeded, result.TimedOut, result.Duration.TotalSeconds);
            var note = DescribeRestoreResult(result, RestoreBeforeLoadTimeout, unrestoredCount, target);
            RecordRestoreOutcome(path, result.Started && result.Succeeded && !result.TimedOut, note);
            return new RestoreRunOutcome(note, result.Started && result.TimedOut);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Restore of {Target} '{Path}' failed unexpectedly", target, path);
            var note = $" Restore of {target} could not run (unexpected error, details in the server log); the existing restore state was kept.";
            RecordRestoreOutcome(path, false, note);
            return new RestoreRunOutcome(note, false);
        }
    }

    // Mirrors the rooted / baseRepoDir / working-directory candidates the workspace manager tries; null when none exists.
    internal static string? ResolveSolutionPathForRestore(string solutionPath, string? baseRepoDir)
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
            return $" Restore of {target} did not finish within {timeout.TotalSeconds:0} s and was terminated; the existing restore state was kept.";
        }

        if (!result.Succeeded)
        {
            var output = result.OutputTail.Length > 0 ? $" Last restore output: {result.OutputTail}" : "";
            return $" Restore of {target} ended with exit code {result.ExitCode} after {seconds} s; the existing restore state was kept.{output}";
        }

        var because = unrestoredCount is { } count ? $" because {count} project(s) had no current obj/project.assets.json" : "";
        return $" Restored {target} first{because} (dotnet restore, {seconds} s).";
    }

    // States how many projects remain unrestored, for a load whose pre-load restore was skipped or that leaves a project
    // flagged which was already advised about. The post-load hint drops those, so without this the load would say nothing
    // about them. Null when none are.
    internal static IReadOnlyList<OtherDataItem>? BuildStillUnrestoredFindings(IReadOnlyList<string> projectFilePaths, string solutionPath)
    {
        var count = AnalyzeRestoreState(projectFilePaths.Distinct(StringComparer.OrdinalIgnoreCase)).Count;
        return count == 0
            ? null
            : [new OtherDataItem("RestoreState", $"{count} project(s) still unrestored.") { Fact = new WorkspaceReloadHint(solutionPath) }];
    }

    // Projects a successful restore left flagged (csproj path -> state): another restore cannot clear them, so writes are not refused for them.
    private static readonly ConcurrentDictionary<string, string> FlaggedAfterSuccessfulRestore = new(StringComparer.OrdinalIgnoreCase);

    // Why the last restore of a solution or project file did not succeed (full path -> the DescribeRestoreResult sentence).
    private static readonly ConcurrentDictionary<string, string> LastRestoreFailures = new(StringComparer.OrdinalIgnoreCase);

    private static void RecordRestoreOutcome(string path, bool succeeded, string note)
    {
        var key = Path.GetFullPath(path);
        if (!succeeded)
        {
            LastRestoreFailures[key] = note.Trim();
            return;
        }

        LastRestoreFailures.TryRemove(key, out _);
        foreach (var project in AnalyzeRestoreState(SolutionProjectPaths.Read(key)))
        {
            FlaggedAfterSuccessfulRestore[project.Path] = project.State;
        }
    }

    /// <summary>
    /// Refuses a write that depends on a reference search while a project of the loaded solution is unrestored. A project without a
    /// file on disk, and one that a successful restore left flagged, do not count.
    /// </summary>
    // TODO: judged from the files on disk; a restore run outside the server after the load clears the flag although the loaded solution still lacks the references.
    public static async Task RequireRestoredAsync(IWorkspaceManager workspaceManager, CancellationToken cancellationToken)
    {
        var solution = await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var unrestored = AnalyzeRestoreState(solution.Projects.Select(p => p.FilePath).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            .Where(f => !FlaggedAfterSuccessfulRestore.TryGetValue(f.Path, out var state) || state != f.State)
            .ToList();
        if (unrestored.Count == 0)
        {
            return;
        }

        var solutionPath = solution.FilePath ?? workspaceManager.SolutionPath;
        var failure = solutionPath is not null && LastRestoreFailures.TryGetValue(Path.GetFullPath(solutionPath), out var note) ? " " + note : "";
        throw new PreconditionNotMetException(
            $"{BuildUnrestoredHint(unrestored.Select(f => f.Name).ToList())} Nothing was written: the loaded solution can lack their references, so uses in other projects would be missed.{failure}")
        {
            Facts = [new WorkspaceReloadHint(solutionPath)]
        };
    }
}

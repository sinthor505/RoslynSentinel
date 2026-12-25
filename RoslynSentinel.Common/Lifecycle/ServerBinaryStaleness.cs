using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.RepoQuery;

namespace RoslynSentinel.Common.Lifecycle;

/// <summary>A RoslynSentinel assembly the running server has loaded (identity read from the loaded module, not the file).</summary>
public sealed record LoadedBinary(string Name, string Path, Guid Mvid, string? Configuration);

/// <summary>A loaded assembly for which a newer, different build exists in the repo's bin folders.</summary>
public sealed record StaleAssembly(string Name, string LoadedPath, DateTime LoadedWriteTimeUtc, string NewerPath, DateTime NewerWriteTimeUtc);

/// <summary>A commit after the running binary's build sha that touches server source (hash is the abbreviated <c>%h</c>).</summary>
public sealed record StaleCommit(string Hash, string Subject);

/// <summary>
/// Result of comparing the running server to newer source. <paramref name="StaleAssemblies"/> is filled by the bin-folder
/// MVID scan (unstamped binary); <paramref name="StaleCommits"/> is non-null only on the git path (stamped binary),
/// where it lists the commits since the build sha that touch server source (empty when none).
/// </summary>
public sealed record ServerBinaryStalenessReport(bool IsStale, IReadOnlyList<StaleAssembly> StaleAssemblies, string? ScanRoot, IReadOnlyList<StaleCommit>? StaleCommits = null)
{
    /// <summary>How many <see cref="StaleAssemblies"/> entries <see cref="Capped"/> cut; null when none were cut.</summary>
    public int? OmittedStaleAssemblies { get; init; }

    /// <summary>How many <see cref="StaleCommits"/> entries <see cref="Capped"/> cut; null when none were cut or the list is null.</summary>
    public int? OmittedStaleCommits { get; init; }

    /// <summary>
    /// Returns a copy whose <see cref="StaleAssemblies"/> and <see cref="StaleCommits"/> keep only the first
    /// <paramref name="maxEntries"/> entries, recording in the Omitted* properties how many were cut.
    /// <see cref="IsStale"/>, <see cref="ScanRoot"/> and a null <see cref="StaleCommits"/> are unchanged.
    /// </summary>
    public ServerBinaryStalenessReport Capped(int maxEntries)
    {
        var assemblies = StaleAssemblies.Take(maxEntries).ToList();
        int omittedAssemblies = StaleAssemblies.Count - assemblies.Count;

        IReadOnlyList<StaleCommit>? commits = null;
        int? omittedCommits = null;
        if (StaleCommits is not null)
        {
            commits = StaleCommits.Take(maxEntries).ToList();
            int cut = StaleCommits.Count - commits.Count;
            omittedCommits = cut > 0 ? cut : null;
        }

        return this with
        {
            StaleAssemblies = assemblies,
            StaleCommits = commits,
            OmittedStaleAssemblies = omittedAssemblies > 0 ? omittedAssemblies : null,
            OmittedStaleCommits = omittedCommits,
        };
    }
}

// TODO: stays in Common because PersistentWorkspaceManager (Engines.Core.Workspace, references only Common) sets LoadedSolutionDirectory; Server.Advanced also uses it. Moves once the workspace manager's Common-only reference is lifted; re-check in 6e.
/// <summary>
/// Detects that the running server executes older code than the repo holds. Two paths:
/// a binary stamped with its build sha (<see cref="ServerBuildInfo.BuildSha"/>) is stale when the loaded solution's
/// repo has later commits touching server source (<see cref="EvaluateGit"/>); an unstamped binary falls back to scanning
/// the repo's bin folders, where a newer DLL counts only when its module version id (MVID) differs from the loaded one,
/// so a rebuild with identical content is not a false alarm.
/// </summary>
public static class ServerBinaryStaleness
{
    private const string AssemblyPrefix = "RoslynSentinel.";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(5);
    private static readonly Lock Gate = new();
    private static ServerBinaryStalenessReport? _cached;
    private static long _cachedAtTimestamp;
    private static volatile bool _cacheInvalidated;
    private static volatile string? _loadedSolutionDirectory;

    /// <summary>Repo-relative path prefixes whose changes make a stamped binary stale (server source, not tests/docs).</summary>
    // Keep in sync with scripts/server-source-paths.txt (a test enforces it); the two root files change the built server binary.
    internal static readonly string[] SourcePathPrefixes =
    [
        "RoslynSentinel.Common/",
        "RoslynSentinel.Git/",
        "RoslynSentinel.Rendering/",
        "RoslynSentinel.Engines.",
        "RoslynSentinel.Services.",
        "RoslynSentinel.SubAgent.",
        // TODO: RoslynSentinel.AgentLoop is linked into the server but is in none of the server-source lists, so its changes do not mark a binary stale.
        "RoslynSentinel.Tools.",
        "RoslynSentinel.Server.",
        "Directory.Build.props",
        "global.json",
    ];

    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Directory of the currently loaded solution, set by the workspace manager when a load completes; null until then.
    /// The git path uses it as the repo to inspect - the loaded solution's directory, not the binary's location,
    /// because the server binary may live outside the repo (per-sha prod builds). Changing it drops the cached result.
    /// </summary>
    public static string? LoadedSolutionDirectory
    {
        get => _loadedSolutionDirectory;
        set
        {
            if (!string.Equals(_loadedSolutionDirectory, value, StringComparison.Ordinal))
            {
                _loadedSolutionDirectory = value;
                _cacheInvalidated = true;
            }
        }
    }

    /// <summary>
    /// Full HEAD sha of the repo containing <see cref="LoadedSolutionDirectory"/>, or null when no solution is loaded, the
    /// directory is missing, git fails or times out, or the output is not 40 hex characters. Never throws; for the idle-restart guard.
    /// </summary>
    public static string? CurrentHeadSha()
    {
        try
        {
            var directory = LoadedSolutionDirectory;
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return null;
            }

            var sha = RepoQueryProvider.Current?.GetHeadSha(directory, shortForm: false, GitTimeout)?.Trim();
            return sha is { Length: 40 } && sha.All(char.IsAsciiHexDigit) ? sha : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    internal static List<LoadedBinary> GetLoadedBinaries() =>
        AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic
                && !string.IsNullOrEmpty(a.Location)
                && a.GetName().Name?.StartsWith(AssemblyPrefix, StringComparison.Ordinal) == true)
            .Select(a => new LoadedBinary(
                a.GetName().Name!,
                a.Location,
                a.ManifestModule.ModuleVersionId,
                a.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration))
            .ToList();

    /// <summary>Nearest ancestor of the server binary that holds a solution file (the repo root), or null.</summary>
    internal static string? FindRepoRoot(string binaryPath)
    {
        var dir = string.IsNullOrEmpty(binaryPath) ? null : Path.GetDirectoryName(binaryPath);
        while (!string.IsNullOrEmpty(dir))
        {
            if (Directory.EnumerateFiles(dir, "*.slnx").Any() || Directory.EnumerateFiles(dir, "*.sln").Any())
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        return null;
    }

    /// <summary>
    /// Build outputs under each top-level project's <c>bin</c> folder. Skips <c>bin-vscode</c> (the server's own
    /// per-window copies), worktree harness clones, and <c>ref</c> folders.
    /// </summary>
    public static IEnumerable<string> EnumerateRepoBinaries(string root)
    {
        foreach (var projectDir in Directory.EnumerateDirectories(root))
        {
            var bin = Path.Combine(projectDir, "bin");
            if (!Directory.Exists(bin) || projectDir.Contains("Worktree", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(bin, AssemblyPrefix + "*.dll", SearchOption.AllDirectories))
            {
                if (!HasSegment(file, "ref"))
                {
                    yield return file;
                }
            }
        }
    }

    internal static bool HasSegment(string path, string segment) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(s => s.Equals(segment, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads the MVID straight from the PE metadata; null when the file is unreadable (e.g. mid-write).</summary>
    internal static Guid? TryReadMvid(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                return null;
            }

            var reader = pe.GetMetadataReader();
            return reader.GetGuid(reader.GetModuleDefinition().Mvid);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Pure comparison used by <see cref="CheckNow"/>. A candidate is a newer build of a loaded assembly when it has the
    /// same assembly name, a later write time, a different MVID, and (when the loaded assembly records one) the same
    /// build configuration directory - so a Release build never flags a Debug-running server. Reports the newest
    /// candidate per assembly.
    /// </summary>
    public static ServerBinaryStalenessReport Evaluate(IReadOnlyList<LoadedBinary> loaded, IEnumerable<string> candidatePaths, string? scanRoot)
    {
        var byName = loaded.GroupBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.FirstInOrder(), StringComparer.OrdinalIgnoreCase);
        var newest = new Dictionary<string, StaleAssembly>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in candidatePaths)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (!byName.TryGetValue(name, out var binary)
                || string.Equals(Path.GetFullPath(path), Path.GetFullPath(binary.Path), StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(binary.Configuration) && !HasSegment(path, binary.Configuration)))
            {
                continue;
            }

            var loadedTime = File.GetLastWriteTimeUtc(binary.Path);
            var candidateTime = File.GetLastWriteTimeUtc(path);
            if (candidateTime <= loadedTime
                || (newest.TryGetValue(name, out var best) && best.NewerWriteTimeUtc >= candidateTime))
            {
                continue;
            }

            var mvid = TryReadMvid(path);
            if (mvid is null || mvid == binary.Mvid)
            {
                continue;
            }

            newest[name] = new StaleAssembly(name, binary.Path, loadedTime, path, candidateTime);
        }

        var stale = newest.Values.OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
        return new ServerBinaryStalenessReport(stale.Count > 0, stale, scanRoot);
    }

    /// <summary>
    /// Git path: lists commits in <c>&lt;buildSha&gt;..HEAD</c> of the repo containing <paramref name="solutionDirectory"/> that
    /// touch a path under <see cref="SourcePathPrefixes"/>; stale iff there is at least one. An unknown sha, missing git,
    /// timeout or a non-repo directory all yield "not stale" (the check is a diagnostic and must never throw).
    /// </summary>
    public static ServerBinaryStalenessReport EvaluateGit(string buildSha, string solutionDirectory)
    {
        var notStale = new ServerBinaryStalenessReport(false, [], solutionDirectory, []);
        try
        {
            // Hex only: also keeps a sha-looking argument from ever being read as a git option (the CLI fallback passes it to git).
            if (buildSha.Length is < 7 or > 40 || !buildSha.All(char.IsAsciiHexDigit) || !Directory.Exists(solutionDirectory))
            {
                return notStale;
            }

            // The reader lists each commit's paths WITHOUT rename detection, so a rename lists both its old and new path. The
            // old call (git log --name-only with git's default rename detection) listed only the new path. Staleness is "any path
            // under a server-source prefix", so the results differ only for a rename OUT of server source (old path under a
            // prefix, new path outside): it used to look not stale and is now stale, which is right (a source file left the tree).
            // A rename within or into server source is stale either way.
            var commits = RepoQueryProvider.Current?.GetCommitsSince(solutionDirectory, buildSha, GitTimeout);
            if (commits is null)
            {
                return notStale;
            }

            var stale = FilterServerSourceCommits(commits, SourcePathPrefixes);
            return new ServerBinaryStalenessReport(stale.Count > 0, [], solutionDirectory, stale);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return notStale;
        }
    }

    /// <summary>
    /// Uncommitted changes under <see cref="SourcePathPrefixes"/> in the repo containing <paramref name="solutionDirectory"/>, as a warning for StopServer (a restart builds committed code only); null when clean, when git/the directory is unavailable, or on any failure. Never throws.
    /// </summary>
    public static string? DescribeUncommittedServerSource(string solutionDirectory)
    {
        try
        {
            if (!Directory.Exists(solutionDirectory))
            {
                return null;
            }

            // No pathspecs: git matches a pathspec by whole leading components, so "RoslynSentinel.Tools." would match nothing.
            // The prefix filter in DescribeUncommittedChanges does the narrowing.
            var changes = RepoQueryProvider.Current?.GetStatus(solutionDirectory, pathspecs: null, GitTimeout);
            return changes is null ? null : DescribeUncommittedChanges(changes, SourcePathPrefixes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Counts the changes whose repo-relative path (the new path of a rename) starts with one of
    /// <paramref name="pathPrefixes"/> and describes the first one; null when none match.
    /// </summary>
    internal static string? DescribeUncommittedChanges(IReadOnlyList<WorkingTreeChange> changes, IReadOnlyList<string> pathPrefixes)
    {
        var matching = changes.Where(change => pathPrefixes.Any(prefix => change.Path.StartsWith(prefix, StringComparison.Ordinal))).ToList();
        return matching.Count == 0 ? null : FormatUncommitted(matching.Count, matching[0].Path);
    }

    private static string FormatUncommitted(int count, string? first) =>
    $"{count} uncommitted file(s) under server source (first: {first}); a restart builds committed code only, so the respawn may fall back to an older build if HEAD does not compile - commit them first.";

    /// <summary>
    /// The commits (kept in the given order) with at least one changed path that starts with one of
    /// <paramref name="pathPrefixes"/> (ordinal, '/' separators), as <see cref="StaleCommit"/>.
    /// </summary>
    internal static IReadOnlyList<StaleCommit> FilterServerSourceCommits(IReadOnlyList<ChangedCommit> commits, IReadOnlyList<string> pathPrefixes) =>
        [.. commits
            .Where(commit => commit.Paths.Any(path => pathPrefixes.Any(prefix => path.StartsWith(prefix, StringComparison.Ordinal))))
            .Select(commit => new StaleCommit(commit.ShortHash, commit.Subject))];

    /// <summary>Checks now (uncached) whether this process runs older code than the repo holds. Never throws.</summary>
    public static ServerBinaryStalenessReport CheckNow() => CheckNow(ServerBuildInfo.BuildSha, LoadedSolutionDirectory);

    /// <summary>
    /// Dispatch: a stamped binary with a known loaded-solution directory uses the git path; anything else (no sha, or
    /// no solution loaded yet) uses the bin-folder MVID scan so out-of-tool builds still register.
    /// </summary>
    internal static ServerBinaryStalenessReport CheckNow(string? buildSha, string? solutionDirectory)
    {
        if (buildSha is not null && solutionDirectory is not null)
        {
            return EvaluateGit(buildSha, solutionDirectory);
        }

        string? root = null;
        try
        {
            root = FindRepoRoot(ServerBuildInfo.BinaryPath);
            return root is null
                ? new ServerBinaryStalenessReport(false, [], null)
                : Evaluate(GetLoadedBinaries(), EnumerateRepoBinaries(root), root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A diagnostic must never fail a response: report "not stale" rather than throw.
            return new ServerBinaryStalenessReport(false, [], root);
        }
    }

    /// <summary>The latest <see cref="CheckNow"/> result, reused for a few seconds so per-response stamping stays cheap.</summary>
    public static ServerBinaryStalenessReport Current
    {
        get
        {
            lock (Gate)
            {
                if (_cached is null || _cacheInvalidated || Stopwatch.GetElapsedTime(_cachedAtTimestamp) > CacheTtl)
                {
                    _cacheInvalidated = false;
                    _cached = CheckNow();
                    _cachedAtTimestamp = Stopwatch.GetTimestamp();
                }

                return _cached;
            }
        }
    }

    /// <summary>
    /// Value the server stamps onto a response body under "isServerBinaryStale" (done by TransportStamp in
    /// RoslynSentinel.Server.Advanced; plain text because Common cannot reference it): <c>true</c> when stale, otherwise null so the
    /// field is omitted from the JSON. Always null outside a server process (entry assembly not RoslynSentinel.Server.*),
    /// so unit tests never scan the repo or see the flag.
    /// </summary>
    public static bool? EnvelopeFlag =>
        Assembly.GetEntryAssembly()?.GetName().Name?.StartsWith("RoslynSentinel.Server.", StringComparison.Ordinal) == true
        && Current.IsStale
            ? true
            : null;
}

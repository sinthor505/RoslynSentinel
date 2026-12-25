using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests;

/// <summary>
/// Real-disk fixture for tests that need <see cref="PersistentWorkspaceManager.LoadSolutionAsync(string, System.Threading.CancellationToken)"/>
/// to succeed against an actual MSBuild-openable solution (<c>RoslynSentinel.Tests.Fakes.FakeWorkspaceManager</c>
/// only covers the pure in-memory path via SetTestSolution, or a bare directory via its settable
/// SolutionPath when no Roslyn solution is needed at all - see <see cref="IWorkspaceManager"/>'s
/// doc comment for the full picture of which implementation to use). Copies the repo's
/// Samples/ContosoOrders scenario project into a fresh temp directory per instance so tests can
/// load/watch/write real files without touching the checked-in sample or colliding with other
/// tests. Dispose() deletes the copy. Prefer <c>RoslynSentinel.Tests.Fakes.InMemoryWorkspace</c> (a FakeWorkspaceManager over
/// source strings, no disk I/O) unless the test really needs file I/O, MSBuild load or watcher behavior.
/// <para>
/// <c>new TestSolutionFixture(restorePackages: true)</c> is opt-in (default off). It runs <c>dotnet restore</c>
/// once on the copied solution so projects that use NuGet packages get obj/project.assets.json. Without it,
/// ContosoOrders.Tests has no restore assets and an in-memory quickBuild reports CS0246 for every Xunit type
/// there. Restore needs the NuGet cache or network access and adds time to construction, so keep it off
/// unless the test needs package resolution. Throws InvalidOperationException if restore fails or exceeds 5 minutes.
/// </para>
/// </summary>
public sealed class TestSolutionFixture : IDisposable
{
    private static readonly string[] SourceExtensions = [".sln", ".csproj", ".cs", ".md"];

    // Full/parallel test runs contend on MSBuild loads; the 30 s default of PersistentWorkspaceManager.LoadSolutionAsync
    // flakes with SolutionLoadTimeoutException under that load, so fixtures that load a solution use this instead.
    public static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(120);

    public string SolutionPath { get; }

    public string SolutionDirectory { get; }

    public TestSolutionFixture(bool restorePackages = false)
    {
        var sampleRoot = Path.Combine(FindRepoRoot(), "Samples", "ContosoOrders");
        if (!Directory.Exists(sampleRoot))
        {
            throw new DirectoryNotFoundException(
                $"TestSolutionFixture could not find the ContosoOrders sample at '{sampleRoot}'.");
        }

        SolutionDirectory = Path.Combine(Path.GetTempPath(), "RoslynSentinelTests_" + Guid.NewGuid());
        Directory.CreateDirectory(SolutionDirectory);

        CopySourceFiles(sampleRoot, SolutionDirectory);
        // NOTE: the copy is deliberately not a git repo, so the ModelEval surfaces (eval-lean, eval-full) hide Git and GitRemote;
        // with Git exposed, host 112 run 20261110-081138-580's verify phase looped on GitRootNotFound to a turn cap.

        SolutionPath = Path.Combine(SolutionDirectory, "ContosoOrders.sln");
        if (!File.Exists(SolutionPath))
        {
            throw new FileNotFoundException(
                $"TestSolutionFixture copy did not produce a .sln at '{SolutionPath}'.");
        }

        if (restorePackages)
        {
            RestorePackages(SolutionPath, SolutionDirectory);
        }
    }

    public void Dispose()
    {
        // A dotnet/MSBuild worker node spawned by RunTest's real subprocess (TestRunEngine) can
        // briefly hold a file handle open inside SolutionDirectory after its parent process exits,
        // racing this delete under concurrent fixtures. Retry with backoff rather than serializing.
        // If the handle outlives every attempt, leave the temp folder behind: a leaked temp directory
        // is not a test failure, and throwing from Dispose fails an otherwise-passing test.
        const int maxAttempts = 8;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                if (Directory.Exists(SolutionDirectory))
                {
                    Directory.Delete(SolutionDirectory, recursive: true);
                }

                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == maxAttempts)
                {
                    return;
                }

                Thread.Sleep(200 * attempt);
            }
        }
    }

    /// <summary>
    /// Writes a new file directly to disk (relative to <see cref="SolutionDirectory"/>), then, by
    /// default, reloads the solution and acknowledges the resulting external-change entry. Bypasses
    /// <c>ApplyProposedChangesAsync</c> on purpose -> for tests that need a file present before a
    /// tool call without going through the normal propose/apply path (e.g. seeding a fixture's
    /// starting state, or reproducing a scenario the workspace didn't itself write). Pass
    /// <paramref name="reloadSolution"/> = false to defer the reload/drift-clear -> e.g. when the
    /// caller has more out-of-band writes to make first and will reload/clear once at the end.
    /// </summary>
    public async Task AddFileToSolution(IWorkspaceManager workspaceManager, string relativePath, string content, bool reloadSolution = true, CancellationToken cancellationToken = default)
    {
        var fullPath = Path.Combine(SolutionDirectory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllTextAsync(fullPath, content, cancellationToken);

        if (reloadSolution)
        {
            await workspaceManager.LoadSolutionAsync(SolutionPath, null, LoadTimeout, cancellationToken);
            workspaceManager.Drift.ClearExternalFileChanges();
        }
    }

    /// <summary>
    /// Overwrites an existing file directly on disk (relative to <see cref="SolutionDirectory"/>),
    /// then, by default, reloads the solution and acknowledges the resulting external-change entry.
    /// Same bypass-the-apply-path rationale as <see cref="AddFileToSolution"/>, including the
    /// <paramref name="reloadSolution"/> = false escape hatch for batching multiple writes.
    /// </summary>
    public async Task ModifyFileInSolution(IWorkspaceManager workspaceManager, string relativePath, string content, bool reloadSolution = true, CancellationToken cancellationToken = default)
    {
        var fullPath = Path.Combine(SolutionDirectory, relativePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"ModifyFileInSolution: '{relativePath}' does not exist under '{SolutionDirectory}'. Use AddFileToSolution for a new file.", fullPath);
        }

        // A reader of a just-added file (workspace text loader, background reload, virus scanner) can briefly deny write sharing.
        const int maxAttempts = 8;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await File.WriteAllTextAsync(fullPath, content, cancellationToken);
                break;
            }
            catch (IOException) when (attempt < maxAttempts)
            {
                await Task.Delay(100 * attempt, cancellationToken);
            }
        }

        if (reloadSolution)
        {
            await workspaceManager.LoadSolutionAsync(SolutionPath, null, LoadTimeout, cancellationToken);
            workspaceManager.Drift.ClearExternalFileChanges();
        }
    }

    /// <summary>
    /// Deletes an existing file directly from disk (relative to <see cref="SolutionDirectory"/>),
    /// then, by default, reloads the solution and acknowledges the resulting external-change entry.
    /// Same bypass-the-apply-path rationale as <see cref="AddFileToSolution"/>, including the
    /// <paramref name="reloadSolution"/> = false escape hatch for batching multiple writes.
    /// </summary>
    public async Task DeleteFileFromSolution(IWorkspaceManager workspaceManager, string relativePath, bool reloadSolution = true, CancellationToken cancellationToken = default)
    {
        var fullPath = Path.Combine(SolutionDirectory, relativePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"DeleteFileFromSolution: '{relativePath}' does not exist under '{SolutionDirectory}'.", fullPath);
        }

        File.Delete(fullPath);

        if (reloadSolution)
        {
            await workspaceManager.LoadSolutionAsync(SolutionPath, null, LoadTimeout, cancellationToken);
            workspaceManager.Drift.ClearExternalFileChanges();
        }
    }

    private static void CopySourceFiles(string sourceRoot, string destinationRoot)
    {
        foreach (var sourceFile in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            if (!SourceExtensions.Contains(Path.GetExtension(sourceFile), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var relativePath = Path.GetRelativePath(sourceRoot, sourceFile);
            if (relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Any(segment => segment is ".vs" or "bin" or "obj"))
            {
                continue;
            }

            var destinationFile = Path.Combine(destinationRoot, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destinationFile)!);
            File.Copy(sourceFile, destinationFile);
        }
    }

    private static void RestorePackages(string solutionPath, string workingDirectory)
    {
        // The binlog lives under the scratch root (never in the repo) and is deleted after a successful restore, so only failures leave one.
        var binlogPath = Path.Combine(ScratchRoot.Resolve(), "RestoreBinlogs", "restore_" + Guid.NewGuid().ToString("N") + ".binlog");
        Directory.CreateDirectory(Path.GetDirectoryName(binlogPath)!);

        // MSBuildLocator.RegisterDefaults() in this test process pins MSBuild toolset variables; the restore child must resolve its own (null removes the variable).
        var environment = new Dictionary<string, string?>();
        MsBuildPins.RemoveInheritedMsBuildPins(environment);
        environment["MSBUILDDISABLENODEREUSE"] = "1";
        environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";

        // A leaked MSBuild worker node (nodeReuse) keeps the redirected pipes open after restore exits, so stop it from being spawned.
        var request = new RoslynSentinel.Common.ChildProcess.ChildProcessRequest(
            "dotnet",
            ["restore", solutionPath, "-nodeReuse:false", "--disable-build-servers", "-bl:" + binlogPath],
            TimeSpan.FromMinutes(5),
            workingDirectory,
            environment);

        // Waits for the root process to exit, not for pipe EOF, so a grandchild holding the pipes cannot stall the fixture; stdin is closed by the runner.
        var result = RoslynSentinel.Common.ChildProcess.ChildProcessCapture
            .RunAsync(request, System.Threading.CancellationToken.None)
            .GetAwaiter().GetResult();

        var output = result.StdOut + result.StdErr;
        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var start = Math.Max(0, lines.Length - 40);
        var tail = string.Join(Environment.NewLine, lines, start, lines.Length - start);

        if (result.TimedOut)
        {
            throw new InvalidOperationException(
                $"TestSolutionFixture 'dotnet restore' for '{solutionPath}' did not finish within 5 minutes (RootExited={result.RootExited}, ExitCode={result.ExitCode?.ToString() ?? "none"}, DrainTimedOut={result.DrainTimedOut}, binlog '{binlogPath}'). Last 40 lines of output:{Environment.NewLine}{tail}");
        }

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"TestSolutionFixture 'dotnet restore' for '{solutionPath}' exited with code {result.ExitCode} (DrainTimedOut={result.DrainTimedOut}, binlog '{binlogPath}'). Last 40 lines of output:{Environment.NewLine}{tail}");
        }

        TryDeleteFile(binlogPath);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leaked scratch binlog is not a test failure.
        }
    }

    private static string FindRepoRoot()
    {
        return RepoRootLocator.Find();
    }
}

// McpServerControl test instances: pure helpers (freshness, build decision, working dir, howToCall), the structured
// error paths of the three operations, and one [Explicit] end-to-end launch of the real server.
using System.Diagnostics;
using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ChildProcess;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Tools.Basic;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

// KNOWN FLAKE on full/parallel runs (spawns git through GitProcess only when ReadGitStamp's libgit2 reader falls back to the CLI): disregard a failure here when the change did not touch process spawning; re-run the class alone first.
// Suspected cause: pipe EOF reads starved under load. Fix pointer: GitProcess.TryRun dedicated reader threads and GitTestRepo (docs/current/issues/closed/issue_process_spawn_test_flake.md).
[TestFixture]
[Category("AdminTools")] // sentinel:auto-category
[Category("TestInstanceLauncher")] // sentinel:auto-category
[Category("OutOfProcess")] // starts git/dotnet/powershell processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class TestInstanceLauncherTests
{
    private string _dir = null!;

    [SetUp]
    public void Setup()
    {
        _dir = Path.Combine(Path.GetTempPath(), "rs-testinstance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // Best effort cleanup of a temp folder.
        }
    }

    private string Touch(string relativePath, DateTime utc)
    {
        var path = Path.Combine(_dir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        File.SetLastWriteTimeUtc(path, utc);
        return path;
    }

    // ---- freshness (auto build decision) ----

    [Test]
    public void EvaluateOutputFreshness_NoDll_IsNotFresh()
    {
        var (fresh, reason) = TestInstanceLauncher.EvaluateOutputFreshness(Path.Combine(_dir, "missing.dll"), [_dir]);

        Assert.That(fresh, Is.False);
        Assert.That(reason, Does.Contain("no server build output"));
    }

    [Test]
    public void EvaluateOutputFreshness_DllNewerThanEverySource_IsFresh()
    {
        var now = DateTime.UtcNow;
        Touch("src/A.cs", now.AddMinutes(-10));
        Touch("src/B.csproj", now.AddMinutes(-9));
        var dll = Touch("out/Server.dll", now.AddMinutes(-1));

        var (fresh, _) = TestInstanceLauncher.EvaluateOutputFreshness(dll, [Path.Combine(_dir, "src")]);

        Assert.That(fresh, Is.True);
    }

    [Test]
    public void EvaluateOutputFreshness_OneSourceNewerThanDll_IsNotFreshAndNamesTheFile()
    {
        var now = DateTime.UtcNow;
        Touch("src/A.cs", now.AddMinutes(-10));
        Touch("src/deep/Changed.cs", now.AddMinutes(1));
        var dll = Touch("out/Server.dll", now.AddMinutes(-1));

        var (fresh, reason) = TestInstanceLauncher.EvaluateOutputFreshness(dll, [Path.Combine(_dir, "src")]);

        Assert.That(fresh, Is.False);
        Assert.That(reason, Does.Contain("Changed.cs"));
    }

    [Test]
    public void EvaluateOutputFreshness_NewerFilesUnderBinObjOrOfOtherKinds_AreIgnored()
    {
        var now = DateTime.UtcNow;
        Touch("src/A.cs", now.AddMinutes(-10));
        Touch("src/bin/Generated.cs", now.AddMinutes(5));
        Touch("src/obj/Debug/Generated.cs", now.AddMinutes(5));
        Touch("src/notes.txt", now.AddMinutes(5));
        var dll = Touch("out/Server.dll", now.AddMinutes(-1));

        var (fresh, _) = TestInstanceLauncher.EvaluateOutputFreshness(dll, [Path.Combine(_dir, "src")]);

        Assert.That(fresh, Is.True);
    }

    [Test]
    public void EvaluateOutputFreshness_AFileRootNewerThanDll_IsNotFresh()
    {
        var now = DateTime.UtcNow;
        var props = Touch("Directory.Build.props", now.AddMinutes(2));
        var dll = Touch("out/Server.dll", now.AddMinutes(-1));

        var (fresh, _) = TestInstanceLauncher.EvaluateOutputFreshness(dll, [props, Path.Combine(_dir, "nope")]);

        Assert.That(fresh, Is.False);
    }

    [Test]
    public void GetSourceRoots_PicksCommonGitEnginesToolsAndServerFoldersOnly()
    {
        foreach (var name in new[]
        {
            "RoslynSentinel.Common", "RoslynSentinel.Git", "RoslynSentinel.Rendering", "RoslynSentinel.Engines.Basic", "RoslynSentinel.Services.Basic", "RoslynSentinel.Tools.Advanced", "RoslynSentinel.Server.Advanced",
            "RoslynSentinel.Tests.Tools.Basic", "RoslynSentinel.Utilities.PlanStepRunner", "docs",
        })
        {
            Directory.CreateDirectory(Path.Combine(_dir, name));
        }

        var folders = TestInstanceLauncher.GetSourceRoots(_dir).Where(Directory.Exists).Select(Path.GetFileName).ToList();

        Assert.That(folders, Is.EquivalentTo(new[]
        {
            "RoslynSentinel.Common", "RoslynSentinel.Git", "RoslynSentinel.Rendering", "RoslynSentinel.Engines.Basic", "RoslynSentinel.Services.Basic", "RoslynSentinel.Tools.Advanced", "RoslynSentinel.Server.Advanced",
        }));
    }

    // ---- build decision ----

    [Test]
    public void DecideRebuild_SkipWithoutOutput_ThrowsToolNotFoundWithBuildOutputKindAndFact()
    {
        var ex = Assert.Throws<ToolNotFoundException>(() => TestInstanceLauncher.DecideRebuild(TestInstanceBuildMode.Skip, _dir));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.BuildOutput));
        Assert.That(ex.Facts.OfType<TestInstanceHint>().Select(h => h.Key), Is.EqualTo(new[] { TestInstanceHintKey.BuildOutputMissing }));
    }

    [Test]
    public void DecideRebuild_AlwaysSkipAndAuto_FollowTheirContract()
    {
        var now = DateTime.UtcNow;
        var dll = Path.Combine(TestInstanceLauncher.GetServerOutputDirectory(_dir), "RoslynSentinel.Server.Advanced.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        File.WriteAllText(dll, "x");
        File.SetLastWriteTimeUtc(dll, now);
        var source = Touch("RoslynSentinel.Tools.Basic/A.cs", now.AddMinutes(-5));

        Assert.That(TestInstanceLauncher.DecideRebuild(TestInstanceBuildMode.Always, _dir), Is.True);
        Assert.That(TestInstanceLauncher.DecideRebuild(TestInstanceBuildMode.Skip, _dir), Is.False);
        Assert.That(TestInstanceLauncher.DecideRebuild(TestInstanceBuildMode.Auto, _dir), Is.False, "dll newer than the only source");

        File.SetLastWriteTimeUtc(source, now.AddMinutes(5));
        Assert.That(TestInstanceLauncher.DecideRebuild(TestInstanceBuildMode.Auto, _dir), Is.True, "a source newer than the dll");
    }

    // ---- launch target validation ----

    [Test]
    public void ValidateLaunchTarget_NoSolution_ThrowsSolutionNotLoaded()
    {
        Assert.Throws<SolutionNotLoadedException>(() => TestInstanceLauncher.ValidateLaunchTarget(null, null));
        Assert.Throws<SolutionNotLoadedException>(() => TestInstanceLauncher.ValidateLaunchTarget("  ", ["RoslynSentinel.Server.Advanced"]));
    }

    [Test]
    public void ValidateLaunchTarget_SolutionWithoutServerProject_ThrowsTargetIneligibleNamingTheProject()
    {
        var ex = Assert.Throws<ToolTargetIneligibleException>(
            () => TestInstanceLauncher.ValidateLaunchTarget(@"C:\other\Other.slnx", ["Other.Core", "Other.Tests"]));

        Assert.That(ex!.Message, Does.Contain("RoslynSentinel.Server.Advanced"));
        Assert.That(ex.Message, Does.Contain("developing this server"));
    }

    [Test]
    public void ValidateLaunchTarget_SolutionWithServerProject_Passes()
    {
        Assert.DoesNotThrow(() => TestInstanceLauncher.ValidateLaunchTarget(@"C:\r\RoslynSentinel.slnx", ["RoslynSentinel.Common", "RoslynSentinel.Server.Advanced"]));
    }

    // ---- working dir ----

    [Test]
    public void ResolveInstanceWorkingDirectory_ExplicitOwner_UsesItsWorkingDirTestInstancesFolder()
    {
        var owner = ServerInstancePaths.Resolve(["--working-dir=" + Path.Combine(_dir, "owner")], _dir);

        var path = TestInstanceLauncher.ResolveInstanceWorkingDirectory(Path.Combine(_dir, "sol"), owner, 4242, 3);

        Assert.That(path, Is.EqualTo(Path.Combine(_dir, "owner", "test-instances", "3")));
    }

    [Test]
    public void ResolveInstanceWorkingDirectory_NoExplicitDir_UsesSolutionRoslynSentinelFolderKeyedByOwnerPid()
    {
        var owner = ServerInstancePaths.Resolve([], _dir);
        var solution = Path.Combine(_dir, "sol");

        var path = TestInstanceLauncher.ResolveInstanceWorkingDirectory(solution, owner, 4242, 3);

        Assert.That(path, Is.EqualTo(Path.Combine(solution, ".roslynsentinel", "test-instances", "4242-3")));
    }

    // ---- child instance id and output copy ----

    [Test]
    public void ResolveChildInstanceId_UsesParentPidAndWorkingDirLeaf()
    {
        var workingDir = Path.Combine(_dir, "test-instances", "3");

        var id = TestInstanceLauncher.ResolveChildInstanceId(4242, workingDir);

        Assert.That(id, Is.EqualTo("test-4242-3"));
    }

    [Test]
    public void ResolveChildInstanceId_DiffersFromTheParentInstanceId()
    {
        var id = TestInstanceLauncher.ResolveChildInstanceId(4242, Path.Combine(_dir, "test-instances", "3"));

        Assert.That(id, Is.Not.EqualTo(BuildIsolation.ResolveInstanceId()));
        Assert.That(id, Does.Contain("test-"));
    }

    [Test]
    public void CopyServerOutput_CopiesFilesIntoServerSubfolderAsRealCopies()
    {
        var source = Path.Combine(_dir, "bin");
        Directory.CreateDirectory(Path.Combine(source, "nested"));
        File.WriteAllText(Path.Combine(source, "RoslynSentinel.Server.Advanced.dll"), "top");
        File.WriteAllText(Path.Combine(source, "nested", "Engine.dll"), "nested");
        var workingDir = Path.Combine(_dir, "wd");
        Directory.CreateDirectory(workingDir);

        var copied = TestInstanceLauncher.CopyServerOutput(source, workingDir);

        Assert.That(copied, Is.EqualTo(Path.Combine(workingDir, "server")));
        Assert.That(copied, Is.Not.EqualTo(source));
        Assert.That(File.ReadAllText(Path.Combine(copied, "RoslynSentinel.Server.Advanced.dll")), Is.EqualTo("top"));
        Assert.That(File.ReadAllText(Path.Combine(copied, "nested", "Engine.dll")), Is.EqualTo("nested"));
    }

    [Test]
    public void CopyServerOutput_MissingSource_ReturnsSourceUnchanged()
    {
        var missing = Path.Combine(_dir, "missing");

        var copied = TestInstanceLauncher.CopyServerOutput(missing, Path.Combine(_dir, "wd"));

        Assert.That(copied, Is.EqualTo(missing));
        Assert.That(Directory.Exists(Path.Combine(_dir, "wd", "server")), Is.False);
    }

    // ---- howToCall ----

    [Test]
    public void BuildHowToCall_CarriesUrlBothAcceptValuesContentTypeAndSseRecipe()
    {
        const string url = "http://127.0.0.1:51234/mcp";

        var how = TestInstanceLauncher.BuildHowToCall(url, 777);

        foreach (var snippet in new[] { how.ToolsList, how.ToolsCall })
        {
            Assert.That(snippet, Does.Contain(url));
            Assert.That(snippet, Does.Contain("application/json, text/event-stream"), "both Accept values");
            Assert.That(snippet, Does.Contain("-ContentType 'application/json'"));
            Assert.That(snippet, Does.Contain("data:"), "SSE data: line recipe");
            Assert.That(snippet, Does.Contain("Substring(5)"));
            Assert.That(snippet, Does.Not.Contain("\""), "no double quotes: the snippet must survive JSON escaping");
            Assert.That(snippet, Does.Not.Contain("\\"), "no backslashes: the snippet must survive JSON escaping");
            Assert.That(snippet, Does.Contain("MCP-Protocol-Version").And.Contain("2026-07-28").And.Contain("Mcp-Method"), "protocol headers");
            Assert.That(snippet, Does.Contain("io.modelcontextprotocol/protocolVersion").And.Contain("io.modelcontextprotocol/clientCapabilities"), "params._meta");
        }

        Assert.That(how.ToolsList, Does.Contain("tools/list"));
        Assert.That(how.ToolsCall, Does.Contain("tools/call").And.Contain("McpServerStatus").And.Contain("reason"));
        Assert.That(how.Note, Does.Contain("406").And.Contain("text/event-stream").And.Contain("data:"));
        Assert.That(how.Note, Does.Contain("out of band"));
        Assert.That(how.ToolsList, Does.Not.Contain("Mcp-Name"), "only tools/call names the tool");
        Assert.That(how.ToolsCall, Does.Contain("Mcp-Name"), "tools/call names the tool");
    }

    // ---- the three operations: structured results and errors ----

    private static (AdminTools Tools, FakeWorkspaceManager Workspace) NewTools()
    {
        var workspace = FakeWorkspaceManager.ReadWrite();
        return (new AdminTools(workspace), workspace);
    }

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Test]
    public async Task LaunchTestInstance_NoSolutionLoaded_ReturnsStructuredSolutionNotLoadedError()
    {
        var (tools, workspace) = NewTools();
        using var _ = workspace;

        var json = Parse(await tools.ControlTestInstancesAsync(
            AdminTools.McpServerControlOperation.LaunchTestInstance, build: null, mode: null, includeTools: null, pid: null, CancellationToken.None));

        Assert.That(json.GetProperty("isError").GetBoolean(), Is.True);
        var error = json.GetProperty("errorData");
        Assert.That(error.GetProperty("errorCode").GetString(), Is.EqualTo(ToolErrorCode.SolutionNotLoaded));
        Assert.That(error.GetProperty("message").GetString(), Does.Contain("LoadSolution"));
        Assert.That(json.ToString(), Does.Not.Contain("   at "), "no stack trace on the wire");
    }

    [Test]
    public async Task StopTestInstance_UnknownPid_ReturnsNotFoundWithInstanceNotTrackedFact()
    {
        var (tools, workspace) = NewTools();
        using var _ = workspace;

        var result = await tools.ControlTestInstancesResultAsync(
            AdminTools.McpServerControlOperation.StopTestInstance, build: null, mode: null, includeTools: null, pid: 99999991, CancellationToken.None);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
        Assert.That(result.ErrorData.Facts.OfType<TestInstanceHint>().Select(h => h.Key), Is.EqualTo(new[] { TestInstanceHintKey.InstanceNotTracked }));
    }

    [Test]
    public async Task StopTestInstance_NoPidAndNothingRunning_ReportsNothingToStop()
    {
        var (tools, workspace) = NewTools();
        using var _ = workspace;

        var json = Parse(await tools.ControlTestInstancesAsync(
            AdminTools.McpServerControlOperation.StopTestInstance, build: null, mode: null, includeTools: null, pid: null, CancellationToken.None));

        Assert.That(json.GetProperty("stopped").GetArrayLength(), Is.EqualTo(0));
        Assert.That(json.GetProperty("note").GetString(), Does.Contain("No test instances"));
    }

    [Test]
    public async Task ListTestInstances_Empty_ReturnsEmptyListAndHowToStart()
    {
        var (tools, workspace) = NewTools();
        using var _ = workspace;

        var json = Parse(await tools.ControlTestInstancesAsync(
            AdminTools.McpServerControlOperation.ListTestInstances, build: null, mode: null, includeTools: null, pid: null, CancellationToken.None));

        Assert.That(json.GetProperty("instances").GetArrayLength(), Is.EqualTo(0));
        Assert.That(json.GetProperty("note").GetString(), Does.Contain("LaunchTestInstance"));
    }

    [Test]
    public void McpServerControl_NewOperationsAndParameters_AreInTheToolSignature()
    {
        Assert.That(Enum.GetNames<AdminTools.McpServerControlOperation>(),
            Is.SupersetOf(new[] { "LaunchTestInstance", "StopTestInstance", "ListTestInstances" }));

        var parameters = typeof(AdminTools).GetMethod(nameof(AdminTools.McpServerControlTool))!.GetParameters().Select(p => p.Name).ToList();
        Assert.That(parameters, Is.SupersetOf(new[] { "build", "mode", "includeTools", "pid" }));
        Assert.That(parameters.Last(), Is.EqualTo("cancellationToken"), "CancellationToken stays last");
    }

    [Test]
    public void BuildServerArguments_Toolsets_EmittedOnlyWhenNonBlank()
    {
        var withToolsets = TestInstanceLauncher.BuildServerArguments("claude-lean", null, "git", "C:\\repo\\RoslynSentinel.slnx", "C:\\wd").ToList();
        Assert.That(withToolsets, Does.Contain("--toolsets=git"));

        foreach (var blank in new string?[] { null, "", "   " })
        {
            var args = TestInstanceLauncher.BuildServerArguments("claude-lean", null, blank, "C:\\repo\\RoslynSentinel.slnx", "C:\\wd").ToList();
            Assert.That(args.Any(arg => arg.StartsWith("--toolsets=", StringComparison.Ordinal)), Is.False, $"blank toolsets '{blank}' emits no flag");
        }
    }

    [Test]
    public void ValidateToolSelection_UnknownNames_NameTheProblemAndTheCloseClass()
    {
        var known = new FakeKnownToolClasses().Names;

        var typo = TestInstanceLauncher.ValidateToolSelection("GitTool", null, known);
        Assert.That(typo, Does.Contain("'GitTool'").And.Contain("'GitTools'").And.Contain("not tool names"));

        var toolName = TestInstanceLauncher.ValidateToolSelection("Git", null, known);
        Assert.That(toolName, Does.Contain("'Git'").And.Contain("not tool names (Git)"));
    }

    [Test]
    public void ValidateToolSelection_ToolsetNames_AcceptedAndBlankEntryListRejected()
    {
        var known = new FakeKnownToolClasses().Names;

        // Toolset entries are tool, class or toolset names; the child server resolves them, so the launcher does not check them.
        Assert.That(TestInstanceLauncher.ValidateToolSelection(null, "ReadFile,FileTools,claude-lean", known), Is.Null);
        Assert.That(TestInstanceLauncher.ValidateToolSelection(null, "notASet", known), Is.Null);

        var emptyNames = TestInstanceLauncher.ValidateToolSelection(null, " , ", known);
        Assert.That(emptyNames, Does.Contain("toolsets").And.Contain("no name in it"));
    }

    [Test]
    public void ValidateToolSelection_KnownClassesAndToolsets_Pass()
    {
        var known = new FakeKnownToolClasses().Names;

        Assert.That(TestInstanceLauncher.ValidateToolSelection("GitTools", "GitRemoteTools,claude-lean", known), Is.Null);
        Assert.That(TestInstanceLauncher.ValidateToolSelection("SentinelGitTools", null, known), Is.Null);
        Assert.That(TestInstanceLauncher.ValidateToolSelection("symbolnavigationtools", null, known), Is.Null);
        Assert.That(TestInstanceLauncher.ValidateToolSelection("GitTool", null, null), Is.Null, "a null registry skips the class-name check");
    }

    [Test]
    public async Task LaunchAsync_UnknownIncludeTools_ThrowsInvalidArgumentBeforeReadingTheSolution()
    {
        var workspace = FakeWorkspaceManager.ReadWrite();
        using var _ = workspace;
        var launcher = new TestInstanceLauncher(workspace, TestEngines.BuildEngine(workspace), knownToolClasses: new FakeKnownToolClasses());

        var ex = await Assert.ThrowsAsync<TestInstanceException>(async () =>
            await launcher.LaunchAsync(TestInstanceBuildMode.Auto, "claude-lean", "GitTool", null, CancellationToken.None));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ToolErrorCode.InvalidArgument));
        Assert.That(ex.Message, Does.Contain("'GitTool'").And.Contain("'GitTools'"));
    }

    // ---- end to end (real server) ----

    /// <summary>Launches the real server from an existing built output (no build), calls tools/list over HTTP and through the
    /// returned PowerShell snippet, stops it and asserts the process is gone. Needs a prior Build/RunTest that produced
    /// RoslynSentinel.Server.Advanced.dll; ignored when none is found.</summary>
    [Test]
    [Explicit("Starts the real server process (~10-30 s); run by name: TestInstanceLauncher_EndToEnd")]
    public async Task TestInstanceLauncher_EndToEnd_LaunchListToolsAndStop()
    {
        var repoRoot = FindRepoRoot();
        var outputDirectory = FindBuiltServerOutput(repoRoot);
        if (outputDirectory is null)
        {
            Assert.Ignore("No built RoslynSentinel.Server.Advanced output found under .roslynsentinel/build; run Build first.");
            return;
        }

        TestContext.Out.WriteLine($"server output: {outputDirectory}");
        var solutionPath = Path.Combine(repoRoot, "RoslynSentinel.slnx");
        var workspace = FakeWorkspaceManager.ReadWrite();
        var launcher = new TestInstanceLauncher(workspace, TestEngines.BuildEngine(workspace));
        var buildSource = new TestInstanceBuildSource(outputDirectory, File.GetLastWriteTimeUtc(Path.Combine(outputDirectory, "RoslynSentinel.Server.Advanced.dll")), null, null, false);
        int? pid = null;
        try
        {
            var launched = await launcher.LaunchFromOutputAsync(solutionPath, outputDirectory, "claude-lean", null, buildSource, CancellationToken.None);
            pid = launched.Pid;
            var stopHint = launched.Facts.OfType<TestInstanceHint>().Single();
            Assert.That(stopHint.Key, Is.EqualTo(TestInstanceHintKey.StopWhenDone));
            Assert.That(stopHint.Pid, Is.EqualTo(launched.Pid));
            TestContext.Out.WriteLine($"launched pid={launched.Pid} url={launched.Url} workingDir={launched.WorkingDir}");

            Assert.That(launched.Url, Does.StartWith("http://127.0.0.1:").And.EndWith("/mcp"));
            Assert.That(File.Exists(launched.LogPaths.Stdout), Is.True);

            var listed = launcher.List();
            Assert.That(listed.Select(r => r.Pid), Does.Contain(launched.Pid));
            Assert.That(listed.Single(r => r.Pid == launched.Pid).IsAlive, Is.True);

            // An unknown pid names the pid the server does track (plan_not_found_error_orientation, Step 5e slice 4).
            var unknownPid = Assert.Throws<ToolNotFoundException>(() => launcher.Stop(99999991));
            Assert.That(unknownPid!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.TestInstance));
            Assert.That(unknownPid.Facts.OfType<TestInstanceHint>().Select(h => h.Key), Is.EqualTo(new[] { TestInstanceHintKey.InstanceNotTracked }));

            // tools/list over HTTP with both Accept values; the reply is a Server-Sent Events body.
            using var http = new HttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, launched.Url);
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
            request.Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}", System.Text.Encoding.UTF8, new System.Net.Http.Headers.MediaTypeHeaderValue("application/json"));
            using var response = await http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            Assert.That((int)response.StatusCode, Is.EqualTo(200), body);
            var dataLine = body.Split('\n').First(l => l.StartsWith("data:", StringComparison.Ordinal));
            var tools = Parse(dataLine[5..]).GetProperty("result").GetProperty("tools");
            TestContext.Out.WriteLine($"tools/list returned {tools.GetArrayLength()} tools");
            Assert.That(tools.GetArrayLength(), Is.GreaterThan(5));

            // The returned PowerShell snippet works verbatim.
            var snippetOutput = await RunPowerShellAsync(launched.HowToCall.ToolsList);
            if (snippetOutput is not null)
            {
                TestContext.Out.WriteLine("howToCall.toolsList output (first lines): " + string.Join(" | ", snippetOutput.Split('\n').Take(5).Select(l => l.Trim())));
                Assert.That(snippetOutput, Does.Contain("McpServerControl"));
            }

            var stopped = launcher.Stop(launched.Pid);
            Assert.That(stopped.Single().Pid, Is.EqualTo(launched.Pid));
            Assert.That(IsProcessGone(launched.Pid), Is.True, "stopped test instance must not be running");
            Assert.That(launcher.List(), Is.Empty);
            Assert.That(Directory.Exists(Path.Combine(launched.WorkingDir, "server")), Is.False, "the copied server folder is deleted on stop");
            Assert.That(Directory.Exists(outputDirectory), Is.True, "the source build output is never deleted");
            pid = null;
        }
        finally
        {
            launcher.KillAll();
            workspace.Dispose();
            if (pid is { } leaked && !IsProcessGone(leaked))
            {
                Assert.Fail($"test instance {leaked} outlived the test");
            }
        }
    }

    private static bool IsProcessGone(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static async Task<string?> RunPowerShellAsync(string command)
    {
        foreach (var shell in new[] { "pwsh", "powershell" })
        {
            var request = new ChildProcessRequest(shell, ["-NoProfile", "-NonInteractive", "-Command", command], TimeSpan.FromSeconds(60));
            try
            {
                // A missing shell surfaces as Win32Exception from the runner's Process.Start, caught below.
                var result = await ChildProcessCapture.RunAsync(request, CancellationToken.None);
                if (result.TimedOut)
                {
                    Assert.Fail($"{shell} snippet timed out");
                }

                Assert.That(result.ExitCode, Is.EqualTo(0), result.StdErr);
                return result.StdOut;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Shell not installed: try the next one.
            }
        }

        return null;
    }

    private static string FindRepoRoot()
    {
        string? found = RepoRootLocator.TryFind(AppContext.BaseDirectory);
        if (found is not null)
        {
            return found;
        }

        Assert.Ignore("RoslynSentinel.slnx not found above the test binary.");
        return string.Empty;
    }

    private static string? FindBuiltServerOutput(string repoRoot)
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("ROSLYNSENTINEL_TEST_SERVER_OUTPUT");
        if (!string.IsNullOrWhiteSpace(fromEnvironment) && File.Exists(Path.Combine(fromEnvironment, "RoslynSentinel.Server.Advanced.dll")))
        {
            return fromEnvironment;
        }

        var roots = new[]
        {
            Path.Combine(repoRoot, ".roslynsentinel", "build"),
        };
        return roots.Where(Directory.Exists)
            .SelectMany(Directory.GetDirectories)
            .Select(instance => Path.Combine(instance, "bin", "RoslynSentinel.Server.Advanced", "debug"))
            .Where(d => File.Exists(Path.Combine(d, "RoslynSentinel.Server.Advanced.dll")))
            .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, "RoslynSentinel.Server.Advanced.dll")))
            .FirstOrDefault();
    }
}
/// <summary>Stands in for the server's registry of tool-class names, so the launcher's class-name checks run without a server.</summary>
internal sealed class FakeKnownToolClasses : IKnownToolClassNames
{
    public IReadOnlySet<string> Names
    {
        get;
    } =
        new HashSet<string>(new[] { "GitTools", "WorkspaceTools", "SymbolNavigationTools" }, StringComparer.OrdinalIgnoreCase);
}

using Microsoft.Extensions.Logging;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.SubAgent;
using RoslynSentinel.SubAgent.Harness;
using RoslynSentinel.Tests.Harness;

namespace RoslynSentinel.Tests.Services.Advanced;

/// <summary>
/// Run naming, argument validation, and the recursion guard on the child server's launch arguments.
/// Pure unit tests, except RunProcessAsync_WhenTheChildOutlivesTheTimeout_* which starts one short-lived process.
/// </summary>
[TestFixture]
[NonParallelizable] // writes Environment.SetEnvironmentVariable
public class SubAgentLaunchTests
{
    // ── Run naming ──────────────────────────────────────────────────────────────

    [Test]
    [Category("SubAgentRunNaming")] // sentinel:auto-category
    public void NewRunId_CalledManyTimesAtTheSameInstant_NeverCollides()
    {
        // The same millisecond on purpose: a live server can start several calls inside one tick, and
        // the timestamp alone would collide. Only the GUID suffix keeps them apart.
        var instant = DateTimeOffset.UtcNow;
        // 200 ids on purpose: the suffix is 8 hex digits (32 bits), so 5000 ids collided by the birthday bound in about 0.3% of runs; 200 ids is about 5e-6. A longer suffix would break NewRunId_HasSortableTimestampPrefixAndShortSuffix, which pins 8 digits.
        var ids = Enumerable.Range(0, 200).Select(_ => SubAgentRunNaming.NewRunId(instant)).ToList();

        Assert.That(ids.Distinct().Count(), Is.EqualTo(ids.Count));
    }

    [Test]
    [Category("SubAgentRunNaming")] // sentinel:auto-category
    public void NewRunId_HasSortableTimestampPrefixAndShortSuffix()
    {
        var id = SubAgentRunNaming.NewRunId(new DateTimeOffset(2026, 10, 1, 13, 5, 9, 42, TimeSpan.Zero));

        Assert.That(id, Does.Match(@"^20261001-130509-042-[0-9a-f]{8}$"));
    }

    [Test]
    [Category("SubAgentRunNaming")] // sentinel:auto-category
    [NonParallelizable]
    public void RunDirectory_IsUnderTheScratchRoot_NotInsideTheRepo()
    {
        // Touches the ROSLYNSENTINEL_SCRATCH_ROOT environment variable, so it must not run in parallel.
        var saved = Environment.GetEnvironmentVariable(ScratchRoot.EnvironmentVariable);
        Environment.SetEnvironmentVariable(ScratchRoot.EnvironmentVariable, null);
        try
        {
            var repo = Path.Combine(Path.GetTempPath(), "somewhere", "RoslynSentinel");
            var runDirectory = SubAgentRunNaming.RunDirectory(repo, "run-1");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(runDirectory, Does.Not.StartWith(repo + Path.DirectorySeparatorChar),
                    "a run folder inside the repo would appear as untracked content in the live session's own git status");
                Assert.That(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(runDirectory)))),
                    Is.EqualTo(Path.GetDirectoryName(repo)));
                Assert.That(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(runDirectory)))),
                    Is.EqualTo("RoslynSentinel-ScratchDir"));
                Assert.That(Path.GetFileName(runDirectory), Is.EqualTo("run-1"));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(ScratchRoot.EnvironmentVariable, saved);
        }
    }

    [Test]
    [Category("SubAgentRunNaming")] // sentinel:auto-category
    [NonParallelizable]
    public void RunDirectory_ToleratesATrailingSeparator()
    {
        // Touches the ROSLYNSENTINEL_SCRATCH_ROOT environment variable, so it must not run in parallel.
        var saved = Environment.GetEnvironmentVariable(ScratchRoot.EnvironmentVariable);
        Environment.SetEnvironmentVariable(ScratchRoot.EnvironmentVariable, null);
        try
        {
            var repo = Path.Combine(Path.GetTempPath(), "somewhere", "RoslynSentinel") + Path.DirectorySeparatorChar;

            Assert.That(
                SubAgentRunNaming.RunDirectory(repo, "run-1"),
                Is.EqualTo(SubAgentRunNaming.RunDirectory(repo.TrimEnd(Path.DirectorySeparatorChar), "run-1")));
        }
        finally
        {
            Environment.SetEnvironmentVariable(ScratchRoot.EnvironmentVariable, saved);
        }
    }

    [Test]
    [Category("SubAgentRunNaming")] // sentinel:auto-category
    [NonParallelizable]
    public void RunDirectory_ScratchRootEnvironmentOverride_IsUsed()
    {
        // Touches the ROSLYNSENTINEL_SCRATCH_ROOT environment variable, so it must not run in parallel.
        var saved = Environment.GetEnvironmentVariable(ScratchRoot.EnvironmentVariable);
        var scratch = Path.Combine(Path.GetTempPath(), "RoslynSentinel-ScratchOverrideTest");
        Environment.SetEnvironmentVariable(ScratchRoot.EnvironmentVariable, scratch);
        try
        {
            var repo = Path.Combine(Path.GetTempPath(), "somewhere", "RoslynSentinel");

            Assert.That(
                SubAgentRunNaming.RunDirectory(repo, "run-1"),
                Is.EqualTo(Path.Combine(scratch, "TestRuns", "SubAgent", "run-1")));
        }
        finally
        {
            Environment.SetEnvironmentVariable(ScratchRoot.EnvironmentVariable, saved);
        }
    }

    [Test]
    [Category("SubAgentRunNaming")] // sentinel:auto-category
    [NonParallelizable]
    public void RunDirectory_RelativeScratchRoot_ThrowsSubAgentLaunchException()
    {
        // Touches the ROSLYNSENTINEL_SCRATCH_ROOT environment variable, so it must not run in parallel.
        var saved = Environment.GetEnvironmentVariable(ScratchRoot.EnvironmentVariable);
        Environment.SetEnvironmentVariable(ScratchRoot.EnvironmentVariable, @"relative\scratch");
        try
        {
            var repo = Path.Combine(Path.GetTempPath(), "somewhere", "RoslynSentinel");

            Assert.That(
                () => SubAgentRunNaming.RunDirectory(repo, "run-1"),
                Throws.TypeOf<SubAgentLaunchException>().With.Property("ErrorCode").EqualTo(FailureCode.InvalidArgument));
        }
        finally
        {
            Environment.SetEnvironmentVariable(ScratchRoot.EnvironmentVariable, saved);
        }
    }

    [Test]
    [Category("SubAgentRunNaming")] // sentinel:auto-category
    public void BranchName_IsNamespacedUnderSubagent()
    {
        Assert.That(SubAgentRunNaming.BranchName("run-1"), Is.EqualTo("subagent/run-1"));
    }

    // ── Validation ──────────────────────────────────────────────────────────────

    [Test]
    [Category("SubAgentModelRun")] // sentinel:auto-category
    public void Validate_AcceptsAWellFormedCall()
    {
        Assert.That(SubAgentModelRun.Validate("do a thing", "some-model", 4096, null, null), Is.Null);
    }

    [TestCase(null, "m", 1, "prompt")]
    [TestCase("  ", "m", 1, "prompt")]
    [TestCase("p", null, 1, "model")]
    [TestCase("p", "", 1, "model")]
    [TestCase("p", "m", 0, "maxTokensPerTurn")]
    [TestCase("p", "m", -5, "maxTokensPerTurn")]
    [Category("SubAgentModelRun")] // sentinel:auto-category
    public void Validate_RejectsBadArguments_NamingTheParameter(string? prompt, string? model, int maxTokens, string expectedParameter)
    {
        var error = SubAgentModelRun.Validate(prompt, model, maxTokens, null, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error, Is.Not.Null);
            Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(error.Message, Does.Contain(expectedParameter));
        }
    }

    [Test]
    [Category("SubAgentModelRun")] // sentinel:auto-category
    public void Validate_RejectsNonPositiveCaps()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(SubAgentModelRun.Validate("p", "m", 1, 0, null)?.Message, Does.Contain("turnCap"));
            Assert.That(SubAgentModelRun.Validate("p", "m", 1, null, 0)?.Message, Does.Contain("wallClockCapMinutes"));
        }
    }

    [Test]
    [Category("SubAgentImpl")] // sentinel:auto-category
    public void ApplyResponseFormat_JsonAddsTheInstruction_TextLeavesThePromptAlone()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(SubAgentService.ApplyResponseFormat("task", SubAgentResponseFormat.Text), Is.EqualTo("task"));
            Assert.That(SubAgentService.ApplyResponseFormat("task", SubAgentResponseFormat.Json),
                Is.EqualTo("task" + SubAgentService.JsonInstruction));
        }
    }

    [Test]
    [Category("SubAgentChildServerLauncher")] // sentinel:auto-category
    public void ChildServerArguments_CarryTheModelAndRunIdentity()
    {
        var args = SubAgentChildServerLauncher.BuildServerArguments(@"C:\wt", "some-model", @"C:\logs", "run-1");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(args, Does.Contain("--llm-model=some-model"));
            Assert.That(args, Does.Contain("--run-id=run-1"));
            Assert.That(args, Does.Contain("--base-repo-dir=" + @"C:\wt"));
            Assert.That(args, Does.Contain("--log-dir=" + @"C:\logs"));
            Assert.That(args, Does.Contain("--testing"));
            Assert.That(args, Has.None.StartsWith("--solution"), "auto-load is fire-and-forget; LoadSolution is called explicitly");
        }
    }

    [Test]
    [Category("SubAgentChildServerLauncher")]
    public void ChildServerArguments_PinTheDefaultWireShape()
    {
        var args = SubAgentChildServerLauncher.BuildServerArguments(@"C:\wt", "some-model", @"C:\logs", "run-1");

        Assert.That(args, Does.Contain("--wire-shape=default"));
    }

    [Test]
    [Category("SubAgentChildServerLauncher")] // sentinel:auto-category
    public void ChildServerArguments_UseTheSubAgentChildToolset()
    {
        var args = SubAgentChildArguments.ChildServerArguments();

        Assert.That(args, Does.Contain("--toolset=" + ToolSurfaceNames.SubAgentChild));
    }

    // ── Reading a child tool result ─────────────────────────────────────────────

    private static CallToolResult Result(string text, bool? isError = null) =>
        new()
        {
            Content = [new TextContentBlock { Text = text }],
            IsError = isError
        };

    [Test]
    [Category("ChildToolResult")] // sentinel:auto-category
    public void ChildToolResult_SuccessEnvelope_IsSuccess()
    {
        Assert.That(ChildToolResult.IsSuccess(Result("""{"isError":false,"successData":"ok"}"""), out var failure), Is.True);
        Assert.That(failure, Is.Null);
    }

    [Test]
    [Category("ChildToolResult")] // sentinel:auto-category
    public void ChildToolResult_FailureEnvelope_IsFailure_EvenWithoutTheMcpErrorFlag()
    {
        // RoslynSentinel reports failure inside the JSON envelope; MCP-level IsError is not set.
        var ok = ChildToolResult.IsSuccess(Result("""{"isError":true,"errorData":{"errorCode":"NotFound","message":"nope"}}"""), out var failure);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ok, Is.False);
            Assert.That(failure, Does.Contain("NotFound"));
        }
    }

    [Test]
    [Category("ChildToolResult")] // sentinel:auto-category
    public void ChildToolResult_McpErrorFlag_IsFailure_EvenForNonJsonText()
    {
        Assert.That(ChildToolResult.IsSuccess(Result("An error occurred invoking 'LoadSolution'.", isError: true), out _), Is.False);
    }

    // ── Build step ──────────────────────────────────────────────────────────────

    [Test]
    [Category("SubAgentChildServerLauncher")] // sentinel:auto-category
    public async Task BuildServerAsync_WhenTheBuildCannotStart_ReportsBuildNotRun()
    {
        var ex = await Assert.ThrowsAsync<SubAgentLaunchException>(() =>
            SubAgentChildServerLauncher.BuildServerAsync(
                @"C:\wt\RoslynSentinel.Server.Advanced\x.csproj", @"C:\out", CancellationToken.None,
                (_, _, _, _) => throw new System.ComponentModel.Win32Exception("dotnet not found")));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.BuildNotRun));
    }

    [Test]
    [Category("SubAgentChildServerLauncher")] // sentinel:auto-category
    public async Task BuildServerAsync_WhenTheBuildThrowsInvalidOperation_ReportsBuildNotRun()
    {
        var ex = await Assert.ThrowsAsync<SubAgentLaunchException>(() =>
            SubAgentChildServerLauncher.BuildServerAsync(
                @"C:\wt\RoslynSentinel.Server.Advanced\x.csproj", @"C:\out", CancellationToken.None,
                (_, _, _, _) => throw new InvalidOperationException("no dotnet")));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.BuildNotRun));
    }

    [Test]
    [Category("SubAgentChildServerLauncher")] // sentinel:auto-category
    public async Task BuildServerAsync_WhenTheBuildExitsNonZero_ReportsBuildFailed()
    {
        var ex = await Assert.ThrowsAsync<SubAgentLaunchException>(() =>
            SubAgentChildServerLauncher.BuildServerAsync(
                @"C:\wt\RoslynSentinel.Server.Advanced\x.csproj", @"C:\out", CancellationToken.None,
                (_, _, _, _) => Task.FromResult((1, "stdout text", "stderr text"))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.BuildFailed));
            Assert.That(ex.Detail, Does.Contain("stderr text"));
        }
    }

    [Test]
    [Category("SubAgentChildServerLauncher")] // sentinel:auto-category
    public async Task BuildServerAsync_WhenTheBuildSucceeds_DoesNotThrow()
    {
        await Assert.DoesNotThrowAsync(() =>
            SubAgentChildServerLauncher.BuildServerAsync(
                @"C:\wt\RoslynSentinel.Server.Advanced\x.csproj", @"C:\out", CancellationToken.None,
                (_, _, _, _) => Task.FromResult((0, "", ""))));
    }

    // This is the one test in the fixture that starts a process, so it alone carries the OutOfProcess category.
    [Test]
    [Category("SubAgentChildServerLauncher")]
    [Category("OutOfProcess")] // starts a powershell process; excluded from RunTest suite "fast" (the default), run with suite "full"
    public async Task RunProcessAsync_WhenTheChildOutlivesTheTimeout_ReturnsMinusOneWithATimeoutNoteQuickly()
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        var result = await SubAgentChildServerLauncher.RunProcessAsync(
            "powershell",
            ["-NoProfile", "-NonInteractive", "-Command", "Start-Sleep -Seconds 60"],
            Path.GetTempPath(),
            TimeSpan.FromMilliseconds(1500),
            CancellationToken.None);

        stopwatch.Stop();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ExitCode, Is.EqualTo(-1));
            Assert.That(result.StdErr, Does.Contain("'powershell' timed out after").And.Contain("and was stopped."));
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(30)), "the hanging child must be killed at the timeout, not run its 60 s sleep");
        }
    }

    /// <summary>
    /// The server process carries the MSBuildLocator pins; a <c>dotnet build</c> child that inherits them fails without a
    /// compiler error and leaves its worker nodes running.
    /// </summary>
    [Test]
    [Category("SubAgentChildServerLauncher")]
    [Category("OutOfProcess")] // starts a powershell process; excluded from RunTest suite "fast" (the default), run with suite "full"
    [NonParallelizable] // sets a process-wide environment variable
    public async Task RunProcessAsync_ChildDoesNotInheritMsBuildPins_AndDisablesNodeReuse()
    {
        const string pinned = "MSBUILD_EXE_PATH";
        var saved = Environment.GetEnvironmentVariable(pinned);
        Environment.SetEnvironmentVariable(pinned, "pinned-by-test");
        try
        {
            var result = await SubAgentChildServerLauncher.RunProcessAsync(
                "powershell",
                ["-NoProfile", "-NonInteractive", "-Command", "\"[$env:MSBUILD_EXE_PATH][$env:MSBUILDDISABLENODEREUSE]\""],
                Path.GetTempPath(),
                TimeSpan.FromSeconds(60),
                CancellationToken.None);

            Assert.That(result.StdOut.Trim(), Is.EqualTo("[][1]"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(pinned, saved);
        }
    }

    // Restore step

    [Test]
    [Category("SubAgentChildServerLauncher")] // sentinel:auto-category
    public async Task RestoreSolutionAsync_WhenTheRestoreSucceeds_LogsNoWarningAndPassesTheSolutionPath()
    {
        var logger = new CapturingLogger();
        var solutionPath = @"C:\wt\RoslynSentinel.sln";
        string? receivedPath = null;
        var receivedTimeout = TimeSpan.Zero;

        await SubAgentChildServerLauncher.RestoreSolutionAsync(
            solutionPath, @"C:\wt", "run-1", logger, CancellationToken.None,
            (path, timeout, _) =>
            {
                receivedPath = path;
                receivedTimeout = timeout;
                return Task.FromResult(new SolutionRestoreResult(true, true, false, 0, "", TimeSpan.FromSeconds(1)));
            });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(receivedPath, Is.EqualTo(solutionPath));
            Assert.That(receivedTimeout, Is.GreaterThan(TimeSpan.Zero));
            Assert.That(logger.Entries, Is.Empty);
        }
    }

    [Test]
    [Category("SubAgentChildServerLauncher")] // sentinel:auto-category
    public async Task RestoreSolutionAsync_WhenTheRestoreFails_LogsAWarningWithTheOutputTailAndDoesNotThrow()
    {
        var logger = new CapturingLogger();

        await Assert.DoesNotThrowAsync(() =>
            SubAgentChildServerLauncher.RestoreSolutionAsync(
                @"C:\wt\RoslynSentinel.sln", @"C:\wt", "run-1", logger, CancellationToken.None,
                (_, _, _) => Task.FromResult(new SolutionRestoreResult(false, true, false, 1, "error NU1301 detail", TimeSpan.FromSeconds(1)))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(logger.Entries, Has.Count.EqualTo(1));
            Assert.That(logger.Entries[0].Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(logger.Entries[0].Message, Does.Contain("exit code 1").And.Contain("error NU1301 detail"));
        }
    }

    [Test]
    [Category("SubAgentChildServerLauncher")] // sentinel:auto-category
    public async Task RestoreSolutionAsync_WhenTheRestoreCannotStart_LogsAWarningAndDoesNotThrow()
    {
        var logger = new CapturingLogger();

        await Assert.DoesNotThrowAsync(() =>
            SubAgentChildServerLauncher.RestoreSolutionAsync(
                @"C:\wt\RoslynSentinel.sln", @"C:\wt", "run-1", logger, CancellationToken.None,
                (_, _, _) => throw new InvalidOperationException("no dotnet")));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(logger.Entries, Has.Count.EqualTo(1));
            Assert.That(logger.Entries[0].Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(logger.Entries[0].Exception, Is.TypeOf<InvalidOperationException>());
        }
    }

    // No local path in caller-facing text

    private const string PrivateFolder = @"C:\private-parent-7f3a";
    private const string PrivateToken = "private-parent-7f3a";

    private static void AssertNoLocalPath(SubAgentLaunchException ex)
    {
        Assert.That($"{ex.Message} {ex.Detail}", Does.Not.Contain(PrivateToken));
    }

    [Test]
    [Category("SubAgentRunNaming")]
    [NonParallelizable]
    public void RunDirectory_UnusableScratchRoot_ReturnsNoLocalPath()
    {
        // Touches the ROSLYNSENTINEL_SCRATCH_ROOT environment variable, so it must not run in parallel.
        var saved = Environment.GetEnvironmentVariable(ScratchRoot.EnvironmentVariable);
        Environment.SetEnvironmentVariable(ScratchRoot.EnvironmentVariable, PrivateFolder + @"\%ROSLYNSENTINEL_UNSET_7F3A%");
        try
        {
            var ex = Assert.Throws<SubAgentLaunchException>(() => SubAgentRunNaming.RunDirectory(@"C:\repo", "run-1"));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            AssertNoLocalPath(ex);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ScratchRoot.EnvironmentVariable, saved);
        }
    }

    [Test]
    [Category("SubAgentChildServerLauncher")]
    public async Task BuildServerAsync_WhenTheStartFailureNamesAPath_ReturnsNoLocalPath()
    {
        var ex = await Assert.ThrowsAsync<SubAgentLaunchException>(() =>
            SubAgentChildServerLauncher.BuildServerAsync(
                @"C:\wt\RoslynSentinel.Server.Advanced\x.csproj", @"C:\out", CancellationToken.None,
                (_, _, _, _) => throw new System.ComponentModel.Win32Exception(
                    $"An error occurred trying to start process 'dotnet' with working directory '{PrivateFolder}\\wt'.")));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.BuildNotRun));
        AssertNoLocalPath(ex);
    }

    [Test]
    [Category("SubAgentChildServerLauncher")]
    public async Task LaunchAsync_WhenGitCannotStart_ReturnsNoLocalPath()
    {
        // The solution directory does not exist, so starting git there fails before any process runs.
        var solutionPath = Path.Combine(Path.GetTempPath(), "private-parent-7f3a", Guid.NewGuid().ToString("N"), "x.sln");

        var ex = await Assert.ThrowsAsync<SubAgentLaunchException>(() =>
            new SubAgentChildServerLauncher(new CapturingLogger())
                .LaunchAsync(solutionPath, "run-1", "HEAD", "some-model", true, CancellationToken.None));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Exception));
        AssertNoLocalPath(ex);
    }

    // Git's reason in the wire text is the behaviour under test, hence MessageTextSubject.
    [Test]
    [Category("SubAgentChildServerLauncher")]
    [Category("MessageTextSubject")]
    public void WorktreeCreationFailure_KeepsGitsReason_AndReturnsNoLocalPath()
    {
        var gitFailure = new InvalidOperationException(
            $"git worktree add {PrivateFolder}\\runs\\Worktree subagent/run-1 failed in {PrivateFolder}\\repo (exit 128):\n\n" +
            $"fatal: invalid reference: missing-ref-9c at '{PrivateFolder}\\repo'");

        var ex = SubAgentChildServerLauncher.WorktreeCreationFailure("HEAD", gitFailure);

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Exception));
        Assert.That(ex.Detail, Does.Contain("missing-ref-9c"));
        AssertNoLocalPath(ex);
    }

    [Test]
    [Category("SubAgentChildServerLauncher")]
    [Category("MessageTextSubject")]
    public async Task BuildServerAsync_WhenTheBuildLogNamesAPath_KeepsTheErrorCodes_AndReturnsNoLocalPath()
    {
        var buildLog =
            $"{PrivateFolder}\\wt\\Common\\Broken.cs(12,5): error CS1002: ; expected [{PrivateFolder}\\wt\\Common\\Common.csproj]\r\n" +
            $"  Restore log at {PrivateFolder}\\wt\\obj\\project.assets.json";

        var ex = await Assert.ThrowsAsync<SubAgentLaunchException>(() =>
            SubAgentChildServerLauncher.BuildServerAsync(
                @"C:\wt\RoslynSentinel.Server.Advanced\x.csproj", @"C:\out", CancellationToken.None,
                (_, _, _, _) => Task.FromResult((1, buildLog, $"MSB4018 in '{PrivateFolder}\\sdk folder\\x.targets'"))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.BuildFailed));
            Assert.That(ex.Detail, Does.Contain("CS1002").And.Contain("Broken.cs(12,5)").And.Contain("MSB4018"));
            AssertNoLocalPath(ex);
        }
    }

    [Test]
    [Category("SubAgentChildServerLauncher")]
    [Category("MessageTextSubject")]
    public void RepoRootFailure_KeepsGitsReason_AndReturnsNoLocalPath()
    {
        var ex = SubAgentChildServerLauncher.RepoRootFailure(
            $"fatal: detected dubious ownership in repository at '{PrivateFolder.Replace('\\', '/')}/repo'\n" +
            "To add an exception for this directory, call:\n");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(ex.Detail, Does.Contain("dubious ownership"));
            AssertNoLocalPath(ex);
        }
    }

    [Test]
    [Category("SubAgentChildServerLauncher")]
    [Category("MessageTextSubject")]
    public void SolutionLoadFailure_KeepsTheChildsCodeAndReason_AndReturnsNoLocalPath()
    {
        // Long enough to be cut by a per-line limit if the envelope were treated as one line of text.
        var envelope = System.Text.Json.JsonSerializer.Serialize(new
        {
            isError = true,
            errorData = new
            {
                errorCode = FailureCode.NotFound,
                message = $"LoadSolution could not open '{PrivateFolder}\\my runs\\Worktree\\x.sln'.\n" + new string('-', 300),
                detail = $"MSB4025 reading {PrivateFolder}\\my runs\\Worktree\\x.csproj",
            },
        });

        var ex = SubAgentChildServerLauncher.SolutionLoadFailure(envelope);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded));
            Assert.That(ex.Detail, Does.Contain(FailureCode.NotFound).And.Contain("x.sln").And.Contain("MSB4025"));
            AssertNoLocalPath(ex);
        }
    }

    [Test]
    [Category("SubAgentChildServerLauncher")]
    [Category("MessageTextSubject")]
    public void SolutionLoadFailure_ForNonEnvelopeText_ReturnsNoLocalPath()
    {
        var ex = SubAgentChildServerLauncher.SolutionLoadFailure(
            $"An error occurred invoking 'LoadSolution': MSB4025 at {PrivateFolder}\\x.csproj");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded));
            Assert.That(ex.Detail, Does.Contain("MSB4025"));
            AssertNoLocalPath(ex);
        }
    }

    /// <summary>Records every log entry so a test can assert on level, text and exception.</summary>
    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }
}

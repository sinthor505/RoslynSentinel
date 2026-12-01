using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ChildProcess;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tests.Tools.Basic;

/// <summary>
/// End to end for the rejected-filter branch of <see cref="TestRunEngine"/> (RunOneProjectAsync: the TRX exists, holds no tests, and
/// `dotnet test` exited non-zero because the adapter rejected the `--filter` text). The ContosoOrders sample cannot reach it: its xunit
/// adapter reports a malformed filter as 0 matched. NUnit3TestAdapter throws "Incorrect format for TestCaseFilter" and exits 1, so this
/// fixture generates a one-test NUnit project and solution in a temp directory (never inside the repo), restores it from the NuGet
/// cache the repo's own test projects already fill, loads it, and runs the real engine against it.
/// </summary>
// KNOWN FLAKE on full/parallel runs (spawns child processes through ChildProcessCapture): disregard a failure here when the change did not touch process spawning; re-run the class alone first.
// The process-wide MSBuild pins that MSBuildLocator sets are inherited by every child; the engine strips them, and this fixture strips them for its own restore.
[TestFixture]
[NonParallelizable]
[Category("OutOfProcess")] // starts dotnet processes and needs a package restore; excluded from RunTest suite "fast" (the default), run with suite "full"
public class RunTestRejectedFilterEndToEndTests
{
    private const string ProjectName = "RejectedFilterProbe.Tests";
    private const string MalformedFilter = "FullyQualifiedName~(Foo";

    private string _directory = null!;
    private string _solutionPath = null!;
    private PersistentWorkspaceManager _workspaceManager = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), "RoslynSentinelRejectedFilter_" + Guid.NewGuid().ToString("N"));
        var projectDirectory = Path.Combine(_directory, ProjectName);
        Directory.CreateDirectory(projectDirectory);

        await File.WriteAllTextAsync(Path.Combine(projectDirectory, ProjectName + ".csproj"), ProjectFile, Encoding.UTF8);
        await File.WriteAllTextAsync(Path.Combine(projectDirectory, "ProbeTests.cs"), TestSource, Encoding.UTF8);
        _solutionPath = Path.Combine(_directory, "RejectedFilterProbe.sln");
        await File.WriteAllTextAsync(_solutionPath, SolutionFile, Encoding.UTF8);

        await RestoreAsync(_solutionPath, _directory);

        _workspaceManager = Battery.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await _workspaceManager.LoadSolutionAsync(_solutionPath, null, RoslynSentinel.Tests.TestSolutionFixture.LoadTimeout, TestContext.CurrentContext.CancellationToken);
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _workspaceManager?.Dispose();
        DeleteDirectoryBestEffort(_directory);
    }

    [Test]
    public async Task RunAsync_MalformedFilterRejectedByTheNUnitAdapter_ReportsTheRejectedFilterWithoutAStackTrace()
    {
        var result = await RunProbeTestsAsync(MalformedFilter);

        Assert.That(result.Outcome, Is.EqualTo(TestRunOutcome.RunError), result.Detail);
        Assert.That(result.RanToCompletion, Is.False);
        Assert.That(result.TotalCount, Is.Zero);
        Assert.That(result.ExitCode, Is.Not.Zero);
        // RunAsync wraps a single project's detail in the aggregate "One or more projects did not complete their run" text, so the prefix is contained, not leading.
        Assert.That(result.Detail, Does.Contain(TestRunEngine.InvalidFilterDetailPrefix));
        Assert.That(TestRunEngine.IsInvalidFilterDetail(result.Detail), Is.True);
        Assert.That(result.Detail, Does.Contain(MalformedFilter));
        Assert.That(result.Detail, Does.Contain(TestRunEngine.InvalidFilterSignature));
        Assert.That(result.Detail, Does.Not.Contain("   at "), "the detail names the adapter line only, never a stack trace");
    }

    [Test]
    public async Task RunAsync_ValidFilterOnTheSameProject_RunsAndPassesTheOneTest()
    {
        var result = await RunProbeTestsAsync("FullyQualifiedName~ProbeTests");

        Assert.That(result.Outcome, Is.EqualTo(TestRunOutcome.Passed), result.Detail);
        Assert.That(result.TotalCount, Is.EqualTo(1));
        Assert.That(result.PassedCount, Is.EqualTo(1));
        Assert.That(TestRunEngine.IsInvalidFilterDetail(result.Detail), Is.False);
    }

    private Task<TestRunResult> RunProbeTestsAsync(string filter)
    {
        var engine = new TestRunEngine(_workspaceManager);
        return engine.RunAsync(
            ToolScope.project,
            ProjectName,
            filter,
            TestResultsFilter.failed,
            maxDetails: 50,
            timeoutSeconds: 240,
            summary: true,
            suite: TestSuite.full,
            cancellationToken: TestContext.CurrentContext.CancellationToken);
    }

    // Same restore the TestSolutionFixture runs: the MSBuildLocator pins of this process are removed and no MSBuild node is left behind to hold the pipes.
    private static async Task RestoreAsync(string solutionPath, string workingDirectory)
    {
        var environment = new Dictionary<string, string?>();
        BuildIsolation.RemoveInheritedMsBuildPins(environment);
        environment["MSBUILDDISABLENODEREUSE"] = "1";
        environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";

        var request = new ChildProcessRequest(
            "dotnet",
            ["restore", solutionPath, "-nodeReuse:false", "--disable-build-servers"],
            TimeSpan.FromMinutes(5),
            workingDirectory,
            environment);
        var capture = await ChildProcessCapture.RunAsync(request, CancellationToken.None);

        if (capture.TimedOut || capture.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"'dotnet restore' for the generated NUnit probe '{solutionPath}' ended with TimedOut={capture.TimedOut}, exit code {capture.ExitCode?.ToString() ?? "none"}. Output:{Environment.NewLine}{capture.StdOut}{capture.StdErr}");
        }
    }

    // A dotnet/MSBuild worker node can hold a handle in the directory for a moment after its parent exits; a leaked temp folder is not a test failure.
    private static void DeleteDirectoryBestEffort(string? directory)
    {
        if (directory is null)
        {
            return;
        }

        for (var attempt = 1; attempt <= 8; attempt++)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }

                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200 * attempt);
            }
        }
    }

    private const string ProjectFile = """
        <Project Sdk="Microsoft.NET.Sdk">

          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
            <IsPackable>false</IsPackable>
          </PropertyGroup>

          <ItemGroup>
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.12.0" />
            <PackageReference Include="NUnit" Version="5.0.0" />
            <PackageReference Include="NUnit3TestAdapter" Version="6.3.1" />
          </ItemGroup>

        </Project>
        """;

    private const string TestSource = """
        using NUnit.Framework;

        namespace RejectedFilterProbe.Tests;

        [TestFixture]
        public class ProbeTests
        {
            [Test]
            public void Passes()
            {
                Assert.That(1, Is.EqualTo(1));
            }
        }
        """;

    private const string SolutionFile = """
        Microsoft Visual Studio Solution File, Format Version 12.00
        # Visual Studio Version 18
        VisualStudioVersion = 18.9.12105.275
        MinimumVisualStudioVersion = 10.0.40219.1
        Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "RejectedFilterProbe.Tests", "RejectedFilterProbe.Tests\RejectedFilterProbe.Tests.csproj", "{C3333333-3333-3333-3333-333333333333}"
        EndProject
        Global
        	GlobalSection(SolutionConfigurationPlatforms) = preSolution
        		Debug|Any CPU = Debug|Any CPU
        		Release|Any CPU = Release|Any CPU
        	EndGlobalSection
        	GlobalSection(ProjectConfigurationPlatforms) = postSolution
        		{C3333333-3333-3333-3333-333333333333}.Debug|Any CPU.ActiveCfg = Debug|Any CPU
        		{C3333333-3333-3333-3333-333333333333}.Debug|Any CPU.Build.0 = Debug|Any CPU
        		{C3333333-3333-3333-3333-333333333333}.Release|Any CPU.ActiveCfg = Release|Any CPU
        		{C3333333-3333-3333-3333-333333333333}.Release|Any CPU.Build.0 = Release|Any CPU
        	EndGlobalSection
        	GlobalSection(SolutionProperties) = preSolution
        		HideSolutionNode = FALSE
        	EndGlobalSection
        EndGlobal
        """;
}

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Tests.Support.Basic;
using Microsoft.Extensions.DependencyInjection;


namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

// KNOWN FLAKE on full/parallel runs (spawns child processes through ChildProcessCapture): disregard a failure here when the change did not touch process spawning; re-run the class alone first.
// Suspected cause: ChildProcessCapture's pool-backed async pipe reads starved under load. Reference fix to copy if confirmed: GitProcess.TryRun dedicated reader threads (docs/current/issues/closed/issue_process_spawn_test_flake.md).
[TestFixture]
[Category("BuildEngine")]
[Category("OutOfProcess")] // starts git/dotnet/powershell processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class BuildCascadeFixtureTests
{
    // Characterises MSBuild's behaviour: a project whose ProjectReference failed to compile is not
    // compiled itself, so a full build reports only the root layer (here Base). Mid and Top are valid
    // code that would compile if Base succeeded, so any error from them would mean MSBuild cascaded.
    // FLAKY on full-suite runs (confirmed 2026-10-22): occasionally fails there yet passes alone; it may
    // always have been flaky and gone unnoticed. A build that did not run now throws BuildNotRunException
    // (the old result.Data read on a failed wrapper threw InvalidOperationException "No data on Failure
    // result"). Not worth chasing each time - re-run it alone before treating it as new.
    [Test]
    [NonParallelizable]
    // NOTE: hit the 5-minute full-build timeout on a full solution test run (2026-11-09, other sessions building); passes when run alone.
    public async Task FullBuild_UpstreamProjectFails_DownstreamProjectsReportNoErrors()
    {
        var root = Path.Combine(Path.GetTempPath(), "RoslynSentinelB1_" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        try
        {
            WriteFixtureSolution(root);
            using var workspaceManager = DiskProjectsWorkspace.Create(Path.Combine(root, "CascadeFixture.slnx"), "Base", "Mid", "Top");
            var buildEngine = TestTools.Create<BuildEngine>(workspaceManager);

            var result = (await Assert.ThrowsAsync<BuildFailedException>(async () =>
                await buildEngine.RunFullBuildAsync(CancellationToken.None, level: BuildVerifyLevel.fullBuildThrowaway)))!.Result;

            Assert.That(result, Is.Not.Null);
            Assert.That(result.Outcome, Is.EqualTo(BuildOutcome.Failed), result.StdoutTail);
            Assert.That(result.ErrorCount, Is.GreaterThan(0), result.StdoutTail);

            var outside = result.Errors
                .Where(e => !e.FilePath.ToString().Replace('/', '\\').Contains("Base\\", StringComparison.OrdinalIgnoreCase))
                .Select(e => $"{e.Id} {e.FilePath} :: {e.Message}")
                .ToList();
            Assert.That(outside, Is.Empty, "MSBuild reported errors outside Base: " + string.Join("; ", outside));
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort temp cleanup; a build worker node may still hold a handle briefly.
            }
            catch (UnauthorizedAccessException)
            {
                // Best-effort temp cleanup.
            }
        }
    }

    private static void WriteFixtureSolution(string root)
    {
        File.WriteAllText(Path.Combine(root, "CascadeFixture.slnx"), """
            <Solution>
              <Project Path="Base/Base.csproj" />
              <Project Path="Mid/Mid.csproj" />
              <Project Path="Top/Top.csproj" />
            </Solution>
            """);

        WriteProject(root, "Base", string.Empty, """
            namespace Cascade.Base;

            public static class BaseValue
            {
                public static string Name => "base";

                // Deliberate compile error inside a method body; the public surface stays valid.
                public static int Broken()
                {
                    int x = "text";
                    return x;
                }
            }
            """);

        WriteProject(root, "Mid", @"<ProjectReference Include=""..\Base\Base.csproj"" />", """
            using Cascade.Base;

            namespace Cascade.Mid;

            public static class MidValue
            {
                public static string Describe() => "mid:" + BaseValue.Name;
            }
            """);

        WriteProject(root, "Top", @"<ProjectReference Include=""..\Mid\Mid.csproj"" />", """
            using Cascade.Mid;

            namespace Cascade.Top;

            public static class TopValue
            {
                public static string Describe() => "top:" + MidValue.Describe();
            }
            """);
    }

    private static void WriteProject(string root, string name, string projectReference, string source)
    {
        var directory = Path.Combine(root, name);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, name + ".csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <ItemGroup>{projectReference}</ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(directory, name + "Value.cs"), source);
    }
}

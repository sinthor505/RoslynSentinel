using RoslynSentinel.Utilities.PlanStepRunner;

namespace RoslynSentinel.Tests.PlanStepRunner;

/// <summary>
/// DotnetProcess.BuildAsync runs `dotnet build` through the bounded child-process runner; these tests prove a
/// build that outlives its timeout ends in a timeout error instead of hanging the PlanStepRunner.
/// </summary>
[TestFixture]
[Category("OutOfProcess")] // starts a dotnet process; excluded from RunTest suite "fast" (the default), run with suite "full"
public class DotnetProcessTests
{
    [Test]
    public async Task BuildAsync_WhenTheBuildOutlivesTheTimeout_ThrowsATimeoutErrorNamingTheActualTimeout()
    {
        // A real tiny project: restore plus compile takes several seconds, far longer than the 750 ms timeout.
        var directory = Path.Combine(Path.GetTempPath(), "rs-dotnetprocess-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var projectPath = Path.Combine(directory, "Tiny.csproj");
            await File.WriteAllTextAsync(
                projectPath,
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(directory, "Class1.cs"), "public class Class1 { }");

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                DotnetProcess.BuildAsync(projectPath, Path.Combine(directory, "out"), TimeSpan.FromMilliseconds(750)));

            stopwatch.Stop();
            Assert.Multiple(() =>
            {
                Assert.That(ex.Message, Does.Contain("dotnet build timed out after 0.75 seconds"));
                Assert.That(ex.Message, Does.Not.Contain("10 minutes"));
                Assert.That(ex.Message, Does.Contain(projectPath));
                Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(30)), "the build must be stopped at the timeout");
            });
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                // A killed build node can hold a file for a moment; the temp folder is disposable.
            }
            catch (UnauthorizedAccessException)
            {
                // Same: leave the disposable temp folder behind rather than fail the test.
            }
        }
    }
}

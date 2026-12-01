using RoslynSentinel.Common.ChildProcess;

namespace RoslynSentinel.Utilities.PlanStepRunner;

/// <summary>
/// Builds a single project directly via `dotnet build`, deliberately NOT build.ps1 -> build.ps1
/// unconditionally kills every *RoslynSentinel* process system-wide by name (not by path) and
/// refreshes a shared bin-vscode\Advanced copy tied to the user's live VS Code MCP connection.
/// Running it from inside a worktree would risk killing that live session and any other
/// worktree's in-flight step, so each worktree instead gets its own isolated `dotnet build`
/// output directory it never shares with anything else.
/// </summary>
public static class DotnetProcess
{
    public static async Task BuildAsync(string projectPath, string outputDirectory, TimeSpan? timeout = null)
    {
        var buildTimeout = timeout ?? TimeSpan.FromMinutes(10);
        var request = new ChildProcessRequest(
            "dotnet",
            ["build", projectPath, "-c", "Debug", "-o", outputDirectory, "--nologo", "-v", "quiet"],
            Timeout: buildTimeout);

        var result = await ChildProcessCapture.RunAsync(request, CancellationToken.None);

        if (result.TimedOut)
        {
            throw new InvalidOperationException(
                $"dotnet build timed out after {FormatTimeout(buildTimeout)} for {projectPath} and was stopped:\n{result.StdOut}\n{result.StdErr}");
        }

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"dotnet build failed for {projectPath} (exit {result.ExitCode}):\n{result.StdOut}\n{result.StdErr}");
        }
    }

    // Whole minutes read as "10 minutes" (the default); a shorter timeout reads as seconds so the message never overstates it.
    private static string FormatTimeout(TimeSpan timeout) =>
        timeout >= TimeSpan.FromMinutes(1)
            ? $"{timeout.TotalMinutes.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} minutes"
            : $"{timeout.TotalSeconds.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} seconds";
}

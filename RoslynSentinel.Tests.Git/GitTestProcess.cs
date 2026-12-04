using RoslynSentinel.Common.ChildProcess;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Tools.Basic;

/// <summary>
/// Runs git for a test through <see cref="ChildProcessCapture"/>: the timeout is armed before any read and fires even when git or a grandchild
/// holds the pipes open, and stdin is never inherited (closed, or fed from a payload). The child always gets
/// <see cref="GitTestEnvironment.NonInteractive"/>; the caller adds its own variables on top.
/// </summary>
internal static class GitTestProcess
{
    /// <summary>
    /// Runs git and returns what it printed and its exit code; the caller judges the exit code. Throws <see cref="TimeoutException"/> (process tree killed)
    /// when git does not exit within <paramref name="timeout"/>. <paramref name="noSystemConfig"/> sets GIT_CONFIG_NOSYSTEM=1;
    /// <paramref name="extraEnvironment"/> is applied last, so it wins over both.
    /// </summary>
    internal static ChildProcessCaptureResult Run(
        string workingDirectory,
        IReadOnlyList<string> args,
        TimeSpan timeout,
        bool noSystemConfig = false,
        IReadOnlyDictionary<string, string?>? extraEnvironment = null,
        byte[]? stdIn = null,
        bool captureStdOutBytes = false)
    {
        var environment = new Dictionary<string, string?>(GitTestEnvironment.NonInteractive, StringComparer.OrdinalIgnoreCase);
        if (noSystemConfig)
        {
            environment["GIT_CONFIG_NOSYSTEM"] = "1";
        }

        if (extraEnvironment is not null)
        {
            foreach (var (name, value) in extraEnvironment)
            {
                environment[name] = value;
            }
        }

        var request = new ChildProcessRequest("git", args, timeout, workingDirectory, environment, stdIn, captureStdOutBytes);

        // Blocking is acceptable here: the callers are synchronous NUnit helpers with no synchronization context, and RunAsync never resumes on the caller's context (ConfigureAwait(false)).
        return ChildProcessCapture.RunAsync(request, CancellationToken.None).GetAwaiter().GetResult().ThrowIfTimedOut(request.Describe());
    }
}

namespace RoslynSentinel.Common.ChildProcess;

/// <summary>
/// Everything <see cref="ChildProcessCapture.RunAsync(ChildProcessRequest, CancellationToken)"/> needs to start a child
/// process, bound its lifetime and capture its output. Stdin is always redirected and closed, so a child never inherits
/// the parent's console or MCP pipe.
/// </summary>
/// <param name="FileName">Executable to start (UseShellExecute is always false, so this is a program, not a document).</param>
/// <param name="Arguments">Arguments added one by one through ArgumentList, never joined into a command-line string.</param>
/// <param name="Timeout">How long the child may run before the process tree is killed and TimedOut is reported (never thrown). Null means <see cref="DefaultTimeout"/>; an explicit value must be greater than zero. Slow commands (dotnet build, test, restore) must pass an explicit timeout.</param>
/// <param name="WorkingDirectory">Working directory of the child; null inherits the parent's.</param>
/// <param name="Environment">Variables applied on top of the inherited environment; a null value removes the variable. Null changes nothing.</param>
/// <param name="StdInBytes">Bytes written to the child's stdin, after which stdin is closed. Null closes stdin immediately, so a child that reads stdin sees EOF.</param>
/// <param name="CaptureStdOutBytes">True reads stdout as raw bytes into StdOutBytes (StdOut is their UTF-8 decoding); false reads text and leaves StdOutBytes null.</param>
/// <param name="DrainGrace">How long the output reads get to reach EOF after the process exited or was killed; null uses <see cref="ChildProcessCapture.DefaultDrainGrace"/>.</param>
// TODO: interim in Common (tool-surface names, child process): Engines.BuildTest (BuildEngine, TestRunEngine), Engines.Basic ProjectSetupEngine, SubAgent.Harness SubAgentChildServerLauncher and Utilities.PlanStepRunner DotnetProcess build one
public sealed record ChildProcessRequest(
    string FileName,
    IReadOnlyList<string> Arguments,
    TimeSpan? Timeout = null,
    string? WorkingDirectory = null,
    IReadOnlyDictionary<string, string?>? Environment = null,
    byte[]? StdInBytes = null,
    bool CaptureStdOutBytes = false,
    TimeSpan? DrainGrace = null)
{
    /// <summary>Timeout used when <c>Timeout</c> is null. Short on purpose: slow commands pass their own.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <summary>See the <c>Timeout</c> parameter. An explicit value is validated on construction; <see cref="ChildProcessCapture"/> re-checks it for a <c>with</c> copy.</summary>
    public TimeSpan? Timeout { get; init; } = Timeout is { } explicitTimeout && explicitTimeout <= TimeSpan.Zero
        ? throw new ArgumentOutOfRangeException(nameof(Timeout), Timeout, "Timeout must be greater than zero.")
        : Timeout;

    /// <summary>The timeout that will be applied: <c>Timeout</c> when set, else <see cref="DefaultTimeout"/>.</summary>
    public TimeSpan EffectiveTimeout => Timeout ?? DefaultTimeout;

    /// <summary>FileName followed by the arguments joined by spaces (an argument containing whitespace is double-quoted); for messages such as <c>ThrowIfTimedOut</c>, not for re-execution.</summary>
    public string Describe()
    {
        var parts = new List<string>(Arguments.Count + 1) { FileName };
        foreach (var argument in Arguments)
        {
            parts.Add(argument.Any(char.IsWhiteSpace) ? $"\"{argument}\"" : argument);
        }

        return string.Join(' ', parts);
    }
}

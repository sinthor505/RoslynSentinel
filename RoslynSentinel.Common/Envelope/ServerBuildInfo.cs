using System.Reflection;

namespace RoslynSentinel.Common.Envelope;

/// <summary>
/// Identifies the running server build. Computed once from the entry assembly and reported by the
/// McpServerStatus tool (not stamped on every response, to save tokens) so a stale-server bug
/// (running binaries older than the latest source) can be checked for on demand.
/// </summary>
// TODO: stays in Common because Common ServerBinaryStaleness and ToolTelemetry use it; re-check in 6e
public static class ServerBuildInfo
{
    public static readonly string Version;
    public static readonly DateTime BuildTimeUtc;
    /// <summary>
    /// Full path to the running server's entry assembly (.dll) on disk. Lets a caller compare the
    /// binary's actual location against the repo/worktree path it's editing -> resolving both which
    /// server instance it's talking to (multi-instance ambiguity) and whether that instance is even
    /// in the right repo, without a watcher, restart, or new failure mode. Empty when the entry
    /// assembly has no on-disk location (e.g. single-file publish).
    /// </summary>
    /// 
    public static readonly string BinaryPath;
    /// <summary>
    /// Process ID of the running server. Lets a caller that has already compared <see cref="BinaryPath"/>
    /// across multiple running instances (multi-instance ambiguity, see <see cref="BinaryPath"/>'s remarks)
    /// kill the exact stale process by PID, rather than correlating binary path back to a live process by
    /// hand. Read from <see cref="Environment.ProcessId"/> -> a static property, no I/O, cannot fail.
    /// </summary>
    public static readonly int Pid;
    /// <summary>
    /// Git commit the running binary was built from: the hex run after '+' in the entry assembly's
    /// <c>AssemblyInformationalVersion</c> (the SDK appends it when <c>SourceRevisionId</c> is set at build time).
    /// Null for an unstamped build (plain local <c>dotnet build</c>).
    /// </summary>
    public static readonly string? BuildSha;

    static ServerBuildInfo()
    {
        var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        Version = assembly.GetName().Version?.ToString() ?? "Unknown";
        BuildTimeUtc = File.Exists(assembly.Location) ? File.GetLastWriteTimeUtc(assembly.Location) : default;
        BinaryPath = assembly.Location;
        Pid = Environment.ProcessId;
        BuildSha = ParseBuildSha(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
    }

    /// <summary>
    /// Extracts the commit sha from an informational version such as <c>1.0.0+abc1234</c> or
    /// <c>1.0.0+&lt;40 hex&gt;.dirty</c>: the leading run of hex digits after the first '+', accepted only when it is
    /// 7 to 40 characters long. Null when there is no '+' suffix or no such run.
    /// </summary>
    public static string? ParseBuildSha(string? informationalVersion)
    {
        var plus = informationalVersion?.IndexOf('+') ?? -1;
        if (plus < 0)
        {
            return null;
        }

        var metadata = informationalVersion!.AsSpan(plus + 1);
        var length = 0;
        while (length < metadata.Length && char.IsAsciiHexDigit(metadata[length]))
        {
            length++;
        }

        return length is >= 7 and <= 40 ? metadata[..length].ToString() : null;
    }
}

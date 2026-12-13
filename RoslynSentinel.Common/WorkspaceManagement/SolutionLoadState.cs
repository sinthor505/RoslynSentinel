using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Serialization;

namespace RoslynSentinel.Common.WorkspaceManagement;

/// <summary>
/// The status of the solution load.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SolutionLoadStatus
{
    /// <summary>No solution has been loaded.</summary>
    NotLoaded,

    /// <summary>A solution load is in progress.</summary>
    Loading,

    /// <summary>A solution was successfully loaded.</summary>
    Loaded,

    /// <summary>The last load attempt failed.</summary>
    Failed,
}

/// <summary>
/// Static class holding timeout constants for solution loads.
/// </summary>
public static class SolutionLoadWait
{
    /// <summary>Default timeout for waiting on a solution to load (30 seconds).</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
}

/// <summary>
/// Whether this server process has ever loaded a solution. The state is per process, so a server
/// restarted by an update (or a crash) reports a fresh start even though the chat that is talking
/// to it never ended -> that is exactly what a "No solution is loaded" message needs to explain.
/// </summary>
/// <param name="ServerStartedUtc">When this server process started.</param>
/// <param name="LastLoadedUtc">When a solution last loaded successfully in this process, or null if none has.</param>
/// <param name="LoadInProgress">True while a LoadSolution call holds the workspace lock (typically the start-time auto-load); lets callers say "retry shortly" instead of "call LoadSolution".</param>
public sealed record SolutionLoadState(DateTime ServerStartedUtc, DateTime? LastLoadedUtc, bool LoadInProgress = false, string? LastLoadFailure = null)
{
    /// <summary>True once any solution has loaded successfully in this process.</summary>
    public bool HasLoadedSolutionSinceStart => LastLoadedUtc is not null;

    /// <summary>True while this process has not loaded any solution (a freshly started server).</summary>
    public bool IsFreshStartup => LastLoadedUtc is null;

    /// <summary>Start time of the current process, in UTC. Falls back to "now" if the OS will not say.</summary>
    public static DateTime ProcessStartedUtc
    {
        get;
    } = ReadProcessStartedUtc();

    private static DateTime ReadProcessStartedUtc()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return process.StartTime.ToUniversalTime();
        }
        catch (Exception)
        {
            return DateTime.UtcNow;
        }
    }
}

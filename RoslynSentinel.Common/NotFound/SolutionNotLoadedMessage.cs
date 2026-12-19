using System.Globalization;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Common.NotFound;

/// <summary>
/// The single source of the "No solution is loaded" wording, so every tool and engine says the same
/// thing and a freshly started server explains why the solution an agent was just using is gone.
/// The text states the situation only; the next step travels as a <see cref="SolutionNotLoadedHint"/> (see <see cref="FactsFor"/>).
/// </summary>
public static class SolutionNotLoadedMessage
{
    /// <summary>The message when the process has loaded a solution before, or when no state is available.</summary>
    public static string Plain => "No solution is loaded; loading one needs the path of a .sln, .slnx, or .csproj file.";

    /// <summary>
    /// The facts a not-loaded refusal carries: none while the load started at (re)start is still running (the text says to retry),
    /// else the load hint.
    /// </summary>
    public static IReadOnlyList<IEngineHint> FactsFor(SolutionLoadState? state)
        => IsStartupLoadRunning(state) ? [] : [new SolutionNotLoadedHint(SolutionNotLoadedHintKey.NotLoaded)];

    private static bool IsStartupLoadRunning(SolutionLoadState? state)
        => state is { LoadInProgress: true, HasLoadedSolutionSinceStart: false };

    /// <summary>Builds the message for the given state; adds the fresh-start explanation when nothing has loaded yet.</summary>
    public static string Build(SolutionLoadState? state, DateTime? nowUtc = null)
    {
        if (state is null)
        {
            return Plain;
        }

        if (IsStartupLoadRunning(state))
        {
            return "No solution is loaded yet: a solution load started when this server (re)started and is still in progress. Retry this call in a few seconds; calling LoadSolution is not needed.";
        }

        if (!state.IsFreshStartup)
        {
            return Plain;
        }

        var age = FormatAge((nowUtc ?? DateTime.UtcNow) - state.ServerStartedUtc);
        var started = state.ServerStartedUtc.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        var message = $"No solution is loaded. This server process was freshly (re)started at {started} UTC ({age} ago) "
            + "and no solution has been loaded since, so a solution loaded earlier in this chat was lost with the previous process. "
            + "Files on disk are unaffected. Loading one needs the path of a .sln, .slnx, or .csproj file.";

        if (state.LastLoadFailure is not null)
        {
            message += " The last load attempt failed: " + state.LastLoadFailure;
        }

        return message;
    }

    /// <summary>The message for a load that exceeded its timeout.</summary>
    public static string LoadWaitTimedOut(TimeSpan waited)
    {
        var seconds = (int)Math.Ceiling(waited.TotalSeconds);
        return $"The solution is still loading after waiting {seconds} s, so this call did not run. The load is continuing and has its own time limit. Retrying in a few seconds works once solutionLoadStatus is Loaded.";
    }

    /// <summary>The message for a wait that timed out while the load in progress is a background reload after a project-file write.</summary>
    public static string LoadWaitTimedOutAfterReload(TimeSpan waited)
    {
        var seconds = (int)Math.Ceiling(waited.TotalSeconds);
        return $"The solution is still loading after waiting {seconds} s, so this call did not run. The load in progress is a background reload after a project-file write (the write itself succeeded), and it is continuing. Retrying this call works once the reload finishes and solutionLoadStatus is Loaded; a few seconds is usually enough.";
    }

    /// <summary>
    /// Picks <see cref="LoadWaitTimedOutAfterReload"/> when <paramref name="reloadSource"/> reports a background reload in progress,
    /// else <see cref="LoadWaitTimedOut"/>.
    /// </summary>
    public static string LoadWaitTimedOutFor(IBackgroundReloadSource? reloadSource, TimeSpan waited)
        => reloadSource is { BackgroundReloadInProgress: true }
            ? LoadWaitTimedOutAfterReload(waited)
            : LoadWaitTimedOut(waited);

    /// <summary>The message for a load that was cancelled due to timeout.</summary>
    public static string LoadCancelledAfterTimeout(TimeSpan limit)
    {
        var seconds = (int)Math.Ceiling(limit.TotalSeconds);
        return $"The solution load did not finish within {seconds} s and was cancelled; no solution was loaded. A longer timeoutSeconds may let it finish; the server log holds any MSBuild errors.";
    }

    /// <summary>The message for a tool whose <c>filePath</c> could not be resolved because no solution is loaded.</summary>
    public static string ForFilePath(string toolName, SolutionLoadState? state)
        => $"{toolName}: 'filePath' could not be resolved. {Build(state)} Then retry with the same filePath.";

    private static string FormatAge(TimeSpan age)
    {
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero;
        }

        if (age.TotalSeconds < 60)
        {
            return $"{(int)age.TotalSeconds}s";
        }

        if (age.TotalMinutes < 60)
        {
            return $"{(int)age.TotalMinutes} min";
        }

        return $"{(int)age.TotalHours}h {age.Minutes} min";
    }
}

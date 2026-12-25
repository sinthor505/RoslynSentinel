using System;
using System.Collections.Generic;
using System.Globalization;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="SolutionNotLoadedHint"/> into a load or status call.</summary>
public sealed class SolutionNotLoadedHintRenderer : FactRenderer<SolutionNotLoadedHint>
{
    private const string LoadPurpose = "to load the solution.";
    private const string LoadUnknownPathPurpose = "to load the solution; it needs solutionPath, the path of the .sln, .slnx or .csproj file.";
    private const string LoadCandidatePurpose = "to load this solution file.";
    private const string ListPurpose = "to list the .sln and .slnx files under this directory.";
    private const string StatusPurpose = "to see solutionLoadStatus; the load is still running.";
    private const string ReloadAfterTimeoutPurpose = "to load the solution again with this time limit.";

    /// <summary>One sample per SolutionNotLoadedHintKey member.</summary>
    protected override IReadOnlyList<SolutionNotLoadedHint> SampleFacts =>
    [
        new(SolutionNotLoadedHintKey.NotLoaded, SolutionPath: "Sample.slnx"),
        new(SolutionNotLoadedHintKey.WaitTimedOut),
        new(SolutionNotLoadedHintKey.CancelledAfterTimeout, 60, "Sample.slnx"),
    ];

    /// <summary>
    /// Renders the calls for the fact's key. NotLoaded without a path renders one LoadSolution call per solution file found, or one with
    /// no argument (its purpose naming the one it needs) when none is found, then the listing of the searched directory;
    /// CancelledAfterTimeout without a path renders nothing.
    /// </summary>
    /// <param name="fact">The not-loaded fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    /// <exception cref="ArgumentOutOfRangeException">The key has no rendering.</exception>
    protected override IReadOnlyList<ResponseHint> Render(SolutionNotLoadedHint fact, RenderContext context)
    {
        if (fact.Key == SolutionNotLoadedHintKey.NotLoaded && string.IsNullOrWhiteSpace(fact.SolutionPath))
        {
            return LoadFromCandidates(context);
        }

        var hint = fact.Key switch
        {
            SolutionNotLoadedHintKey.NotLoaded => CallBuilder.Call(context, LoadPurpose, LoadSolutionCallArgs.SolutionPath(fact.SolutionPath!)),
            SolutionNotLoadedHintKey.WaitTimedOut => CallBuilder.Call<McpServerStatusCallArgs>(context, StatusPurpose),
            SolutionNotLoadedHintKey.CancelledAfterTimeout => ReloadAfterTimeout(fact, context),
            _ => throw new ArgumentOutOfRangeException(nameof(fact), fact.Key, "No rendering for this solution-not-loaded hint key."),
        };
        return hint is null ? [] : [hint];
    }

    private static IReadOnlyList<ResponseHint> LoadFromCandidates(RenderContext context)
    {
        var candidates = FindCandidates(context);
        var hints = new List<ResponseHint>();
        if (candidates is { Paths.Count: > 0 })
        {
            foreach (var path in candidates.Paths)
            {
                Add(hints, CallBuilder.Call(context, LoadCandidatePurpose, LoadSolutionCallArgs.SolutionPath(path)));
            }
        }
        else
        {
            Add(hints, CallBuilder.Call<LoadSolutionCallArgs>(context, LoadUnknownPathPurpose));
        }

        if (candidates?.SearchDirectory is { } directory)
        {
            Add(hints, CallBuilder.Call(context, ListPurpose, ListWorkspaceSolutionsCallArgs.WorkspacePath(directory)));
        }

        return hints;
    }

    private static SolutionCandidates? FindCandidates(RenderContext context)
    {
        try
        {
            return context.SolutionCandidates?.Invoke();
        }
        catch (Exception searchFailure)
        {
            // A failed search must not replace the error being rendered; the path-less hint still applies.
            System.Diagnostics.Debug.WriteLine($"Solution search failed: {searchFailure}");
            return null;
        }
    }

    private static void Add(List<ResponseHint> hints, ResponseHint? hint)
    {
        if (hint is not null)
        {
            hints.Add(hint);
        }
    }

    private static ResponseHint? ReloadAfterTimeout(SolutionNotLoadedHint fact, RenderContext context)
    {
        if (string.IsNullOrWhiteSpace(fact.SolutionPath))
        {
            return null;
        }

        var arguments = new List<CallArg<LoadSolutionCallArgs>> { LoadSolutionCallArgs.SolutionPath(fact.SolutionPath) };
        if (fact.TimeoutSeconds is { } seconds)
        {
            arguments.Add(LoadSolutionCallArgs.TimeoutSeconds(seconds.ToString(CultureInfo.InvariantCulture)));
        }

        return CallBuilder.Call(context, ReloadAfterTimeoutPurpose, arguments.ToArray());
    }
}

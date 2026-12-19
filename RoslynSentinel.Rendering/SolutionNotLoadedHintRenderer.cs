using System;
using System.Collections.Generic;
using System.Globalization;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="SolutionNotLoadedHint"/> into a load or status call.</summary>
public sealed class SolutionNotLoadedHintRenderer : FactRenderer<SolutionNotLoadedHint>
{
    private const string LoadPurpose = "to load the solution.";
    private const string LoadUnknownPathPurpose = "to load the solution; it needs solutionPath, the path of the .sln, .slnx or .csproj file.";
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
    /// Renders the call for the fact's key. NotLoaded without a path renders LoadSolution with no argument, its purpose naming the one
    /// it needs; CancelledAfterTimeout without a path renders nothing.
    /// </summary>
    /// <param name="fact">The not-loaded fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    /// <exception cref="ArgumentOutOfRangeException">The key has no rendering.</exception>
    protected override IReadOnlyList<ResponseHint> Render(SolutionNotLoadedHint fact, RenderContext context)
    {
        var hint = fact.Key switch
        {
            SolutionNotLoadedHintKey.NotLoaded => string.IsNullOrWhiteSpace(fact.SolutionPath)
                ? CallBuilder.Call<LoadSolutionCallArgs>(context, LoadUnknownPathPurpose)
                : CallBuilder.Call(context, LoadPurpose, LoadSolutionCallArgs.SolutionPath(fact.SolutionPath)),
            SolutionNotLoadedHintKey.WaitTimedOut => CallBuilder.Call<McpServerStatusCallArgs>(context, StatusPurpose),
            SolutionNotLoadedHintKey.CancelledAfterTimeout => ReloadAfterTimeout(fact, context),
            _ => throw new ArgumentOutOfRangeException(nameof(fact), fact.Key, "No rendering for this solution-not-loaded hint key."),
        };
        return hint is null ? [] : [hint];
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

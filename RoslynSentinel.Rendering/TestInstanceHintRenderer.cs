using System;
using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders test instance facts into the next-call hints for their situation.</summary>
public sealed class TestInstanceHintRenderer : FactRenderer<TestInstanceHint>
{
    /// <summary>One sample per TestInstanceHintKey member (none excluded), listed explicitly so a new key fails until a sample is added.</summary>
    protected override IReadOnlyList<TestInstanceHint> SampleFacts =>
    [
        new(TestInstanceHintKey.InstanceNotTracked, 1),
        new(TestInstanceHintKey.NotDevelopmentSolution, 1),
        new(TestInstanceHintKey.BuildOutputMissing, 1),
        new(TestInstanceHintKey.BuildFailed, 1),
        new(TestInstanceHintKey.StopWhenDone, 1),
    ];

    /// <summary>Renders the calls for the fact's key, in order, omitting calls to tools that are not callable.</summary>
    /// <param name="fact">The test instance fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    /// <exception cref="ArgumentOutOfRangeException">The key has no rendering.</exception>
    protected override IReadOnlyList<ResponseHint> Render(TestInstanceHint fact, RenderContext context)
    {
        ResponseHint? ListCall() =>
            CallBuilder.Call(
                context,
                "to list the tracked test instances.",
                McpServerControlCallArgs.Operation(McpServerControlOperation.ListTestInstances));

        ResponseHint? LoadCall() =>
            CallBuilder.Call<LoadSolutionCallArgs>(context, "with the RoslynSentinel solution.");

        ResponseHint? BuildCall(string purpose) =>
            CallBuilder.Call<BuildCallArgs>(context, purpose);

        ResponseHint? LaunchCall() =>
            CallBuilder.Call(
                context,
                "with build: Auto to build first.",
                McpServerControlCallArgs.Operation(McpServerControlOperation.LaunchTestInstance));

        ResponseHint? StopCall()
        {
            if (fact.Pid is not { } pid)
            {
                return null;
            }

            return CallBuilder.Call(
                context,
                "to stop the instance when done.",
                McpServerControlCallArgs.Operation(McpServerControlOperation.StopTestInstance),
                McpServerControlCallArgs.Pid(pid.ToString()));
        }

        ResponseHint?[] calls = fact.Key switch
        {
            TestInstanceHintKey.InstanceNotTracked =>
            [
                ListCall(),
            ],
            TestInstanceHintKey.NotDevelopmentSolution =>
            [
                LoadCall(),
            ],
            TestInstanceHintKey.BuildOutputMissing =>
            [
                BuildCall("(its default level writes the server build output) and retry."),
                LaunchCall(),
            ],
            TestInstanceHintKey.BuildFailed =>
            [
                BuildCall("to see the full error list, then launch again."),
            ],
            TestInstanceHintKey.StopWhenDone =>
            [
                StopCall(),
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(fact), fact.Key, "No rendering for this test instance hint key."),
        };

        return calls.OfType<ResponseHint>().ToList();
    }
}

using System;
using System.Collections.Generic;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders RunTest facts into the next-call hints for their situation.</summary>
public sealed class TestRunHintRenderer : FactRenderer<TestRunHint>
{
    private const string SearchPurpose = "to confirm the test name exists, or drop the filter. No test matched the filter, so nothing ran and nothing was verified.";

    /// <summary>One sample per TestRunHintKey member (none excluded), listed explicitly so a new key fails until a sample is added.</summary>
    protected override IReadOnlyList<TestRunHint> SampleFacts =>
    [
        new(TestRunHintKey.ZeroMatch, "Sample"),
        new(TestRunHintKey.ZeroMatchFastSuite, "Sample"),
        new(TestRunHintKey.AllSkipped, "Sample"),
        new(TestRunHintKey.IncompleteRun, "Sample"),
        new(TestRunHintKey.RejectedFilter, "Sample"),
        new(TestRunHintKey.RerunFirstFailure, "Sample"),
    ];

    /// <summary>Renders the calls for the fact's key, in order, omitting calls to tools that are not callable.</summary>
    /// <param name="fact">The RunTest fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    /// <exception cref="ArgumentOutOfRangeException">The key has no rendering.</exception>
    protected override IReadOnlyList<ResponseHint> Render(TestRunHint fact, RenderContext context)
    {
        ResponseHint? SearchCall() =>
            CallBuilder.Call(context, SearchPurpose, SearchCallArgs.Mode("method"), SearchCallArgs.Query("<TestMethodName>"));

        ResponseHint? FullRunCall(string purpose)
        {
            var arguments = new List<CallArg<RunTestCallArgs>>
            {
                RunTestCallArgs.Suite(TestSuite.full),
                RunTestCallArgs.Filter(fact.Filter),
            };
            if (fact.Scope != ScopeLevel.solution)
            {
                arguments.Add(RunTestCallArgs.Scope(fact.Scope));
                if (!string.IsNullOrWhiteSpace(fact.ScopeName))
                {
                    arguments.Add(RunTestCallArgs.ScopeName(fact.ScopeName));
                }
            }

            return CallBuilder.Call(context, purpose, arguments.ToArray());
        }

        ResponseHint?[] calls = fact.Key switch
        {
            TestRunHintKey.ZeroMatch =>
            [
                SearchCall(),
            ],
            TestRunHintKey.ZeroMatchFastSuite =>
            [
                SearchCall(),
                FullRunCall("to include the [Category(\"" + TestSuiteFilter.OutOfProcessCategory + "\")] fixtures the fast suite skips."),
            ],
            TestRunHintKey.AllSkipped =>
            [
                FullRunCall("to run the filter as written; the fast suite adds " + TestSuiteFilter.ExcludeOutOfProcess + ", which can keep the test adapter from treating the filter as an explicit selection of [Explicit] fixtures."),
            ],
            TestRunHintKey.IncompleteRun =>
            [
                CallBuilder.Call(context, "to rule out compile errors, then retry the test run.", BuildCallArgs.Level(BuildVerifyLevel.quickBuild)),
            ],
            TestRunHintKey.RejectedFilter =>
            [
                CallBuilder.Call(context, "with a corrected filter expression, for example FullyQualifiedName~ClassName.", RunTestCallArgs.Filter("FullyQualifiedName~ClassName")),
            ],
            TestRunHintKey.RerunFirstFailure =>
            [
                CallBuilder.Call(context, "to re-run only the first failing test.", RunTestCallArgs.Filter(fact.Filter)),
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(fact), fact.Key, "No rendering for this test run hint key."),
        };

        return calls.OfType<ResponseHint>().ToList();
    }
}

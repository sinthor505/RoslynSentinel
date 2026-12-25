using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders snippet-match facts into the next-call hints that recover from a failed match.</summary>
public sealed class SnippetHintRenderer : FactRenderer<SnippetHint>
{
    /// <summary>Purpose text for the hint that replaces the whole member with its edited source.</summary>
    public const string ReplaceMemberPurpose = "to replace the whole member with its edited source.";

    /// <summary>Purpose text for the hint that removes the member.</summary>
    public const string RemoveMemberPurpose = "to remove the member.";

    /// <summary>Purpose text for the hint that reads the part of a truncated candidate list.</summary>
    public const string ReadRemainderPurpose = "to read the part of the candidate that is not shown.";

    /// <summary>One sample fact per SnippetHintKey member, listed explicitly so a new key fails until a sample is added.</summary>
    protected override IReadOnlyList<SnippetHint> SampleFacts =>
    [
        new(SnippetHintKey.EditContentNoMatch),
    new(SnippetHintKey.CandidateTruncated),
];

    /// <summary>Renders the calls for the fact's key, in order, omitting calls to tools that are not callable.</summary>
    /// <param name="fact">The snippet-match fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(SnippetHint fact, RenderContext context)
    {
        ResponseHint?[] calls = fact.Key switch
        {
            SnippetHintKey.EditContentNoMatch =>
            [
                CallBuilder.Call(context, ReplaceMemberPurpose, MemberCallArgs.Operation(MemberAction.replace)),
                CallBuilder.Call(context, RemoveMemberPurpose, MemberCallArgs.Operation(MemberAction.remove)),
            ],
            SnippetHintKey.CandidateTruncated =>
            [
                CallBuilder.Call<ReadFileCallArgs>(context, ReadRemainderPurpose),
            ],
            _ => [],
        };

        return calls.OfType<ResponseHint>().ToList();
    }
}

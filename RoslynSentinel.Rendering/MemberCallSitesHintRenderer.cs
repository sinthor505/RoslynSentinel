using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="MemberCallSitesHint"/> into a call-site search for the member.</summary>
public sealed class MemberCallSitesHintRenderer : FactRenderer<MemberCallSitesHint>
{
    /// <summary>Search mode that finds the call sites of a member.</summary>
    public const string CallersMode = "callers";

    /// <summary>Purpose text for the hint that finds a member's call sites.</summary>
    public const string Purpose = "to find the call sites of this member.";

    /// <summary>One sample fact with a declaring type (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<MemberCallSitesHint> SampleFacts =>
    [
        new("Run", "Sample"),
    ];

    /// <inheritdoc />
    protected override IReadOnlyList<ResponseHint> Render(MemberCallSitesHint fact, RenderContext context)
    {
        var arguments = new List<CallArg<SearchCallArgs>> { SearchCallArgs.Mode(CallersMode), SearchCallArgs.Query(fact.MemberName) };
        if (!string.IsNullOrEmpty(fact.ContainerName))
        {
            arguments.Add(SearchCallArgs.ContainerName(fact.ContainerName));
        }

        var hint = CallBuilder.Call(context, Purpose, arguments.ToArray());
        return hint is null ? [] : [hint];
    }
}

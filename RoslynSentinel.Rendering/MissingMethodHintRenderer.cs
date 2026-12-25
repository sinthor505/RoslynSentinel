using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="MissingMethodHint"/> into a Member call that adds the missing method.</summary>
public sealed class MissingMethodHintRenderer : FactRenderer<MissingMethodHint>
{
    /// <summary>Purpose text for the Member call that adds the method.</summary>
    public const string Purpose = "to add the missing method, then apply the rejected edit again.";

    private const string FilePathPlaceholder = "<filePath>";

    private const string ContainerPlaceholder = "<the type that contains the call>";

    /// <summary>One sample: a method missing from a known type (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<MissingMethodHint> SampleFacts =>
    [
        new MissingMethodHint("Run", "Worker"),
    ];

    /// <summary>Renders the Member call; empty when the Member tool is not callable.</summary>
    /// <param name="fact">The missing-method fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(MissingMethodHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(
            context,
            Purpose,
            MemberCallArgs.Operation(MemberAction.addMember),
            MemberCallArgs.FilePath(FilePathPlaceholder),
            MemberCallArgs.ContainerName(string.IsNullOrEmpty(fact.ContainerName) ? ContainerPlaceholder : fact.ContainerName),
            MemberCallArgs.NewMemberSource($"<declaration of {fact.Name}>"));
        return hint is null ? [] : [hint];
    }
}

using System.Collections.Generic;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="ExtractMembersAlternativeHint"/> into the sentence naming the tools that do the extraction.</summary>
public sealed class ExtractMembersAlternativeHintRenderer : FactRenderer<ExtractMembersAlternativeHint>
{
    /// <summary>One sample per key.</summary>
    protected override IReadOnlyList<ExtractMembersAlternativeHint> SampleFacts =>
    [
        new ExtractMembersAlternativeHint(ExtractMembersAlternativeKey.Superclass),
        new ExtractMembersAlternativeHint(ExtractMembersAlternativeKey.Class),
    ];

    /// <summary>
    /// Renders the sentence; the names of the new class and the members are not known, so no call is built. Empty when a named
    /// tool is not callable.
    /// </summary>
    /// <param name="fact">The alternative fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(ExtractMembersAlternativeHint fact, RenderContext context)
    {
        var targetClassName = MoveMemberCallArgs.TargetClassName(string.Empty).Name;
        if (fact.Key == ExtractMembersAlternativeKey.Class)
        {
            var classText = $"{MoveMemberCallArgs.ToolName} moves members to the class given as {targetClassName}; "
                + "an unknown class name creates that class.";
            return context.IsCallable(MoveMemberCallArgs.ToolName) ? [new ResponseHint(ResponseHintKind.Caveat, classText)] : [];
        }

        var callable = context.IsCallable(CreateFileCallArgs.ToolName)
            && context.IsCallable(ModifyBaseTypeCallArgs.ToolName)
            && context.IsCallable(MoveMemberCallArgs.ToolName);
        if (!callable)
        {
            return [];
        }

        var add = ModifyBaseTypeCallArgs.Action(AddRemoveAction.add);
        var text = $"{CreateFileCallArgs.ToolName} creates the base class, {ModifyBaseTypeCallArgs.ToolName}({add.Name}: {add.Value}) "
            + $"on the derived class sets it as the base, and {MoveMemberCallArgs.ToolName} with {targetClassName} set to the base class "
            + "pulls members up.";
        return [new ResponseHint(ResponseHintKind.Caveat, text)];
    }
}

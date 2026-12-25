using System.Collections.Generic;
using System.Globalization;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="ReadTargetHint"/> into a ReadFile call for the same file, member or line range.</summary>
public sealed class ReadTargetHintRenderer : FactRenderer<ReadTargetHint>
{
    /// <summary>Purpose text for the ReadFile call that reads the target.</summary>
    public const string Purpose = "to read the current content of this file, member or lines.";

    /// <summary>One sample: a member with its container (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<ReadTargetHint> SampleFacts =>
    [
        new ReadTargetHint("Sample.cs", "Run", "Worker"),
    ];

    /// <summary>Renders the ReadFile call for the target; empty when the ReadFile tool is not callable.</summary>
    /// <param name="fact">The read-target fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(ReadTargetHint fact, RenderContext context)
    {
        var arguments = new List<CallArg<ReadFileCallArgs>> { ReadFileCallArgs.FilePath(fact.FilePath) };
        if (!string.IsNullOrEmpty(fact.MemberName))
        {
            arguments.Add(ReadFileCallArgs.MemberName(fact.MemberName));
        }

        if (!string.IsNullOrEmpty(fact.ContainerName))
        {
            arguments.Add(ReadFileCallArgs.ContainerName(fact.ContainerName));
        }

        if (fact.StartLine is { } startLine)
        {
            arguments.Add(ReadFileCallArgs.StartLine(startLine.ToString(CultureInfo.InvariantCulture)));
        }

        if (fact.EndLine is { } endLine)
        {
            arguments.Add(ReadFileCallArgs.EndLine(endLine.ToString(CultureInfo.InvariantCulture)));
        }

        var hint = CallBuilder.Call(context, Purpose, arguments.ToArray());
        return hint is null ? [] : [hint];
    }
}

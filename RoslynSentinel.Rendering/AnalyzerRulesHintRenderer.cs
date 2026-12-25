using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="AnalyzerRulesHint"/> into the AnalyzerRules call that enables the disabled rules.</summary>
public sealed class AnalyzerRulesHintRenderer : FactRenderer<AnalyzerRulesHint>
{
    /// <summary>One sample (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<AnalyzerRulesHint> SampleFacts =>
    [
        new AnalyzerRulesHint(["SampleRule"]),
    ];

    /// <summary>
    /// Renders which rules are disabled with the call that enables them; only the statement when the tool is not callable.
    /// </summary>
    /// <param name="fact">The disabled-rules fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(AnalyzerRulesHint fact, RenderContext context)
    {
        var one = fact.Rules.Count == 1;
        var statement = $"{(one ? "Disabled analyzer rule" : "Disabled analyzer rules")}: {string.Join(", ", fact.Rules)}. "
            + $"{(one ? "Its findings are" : "Their findings are")} absent from this result.";
        var enabled = JsonSerializer.Serialize(fact.Rules.Select(rule => new KeyValuePair<string, bool>(rule, true)).ToList());
        var hint = CallBuilder.Call(
            context,
            $"to enable them. {statement}",
            AnalyzerRulesCallArgs.Action(AnalyzerRulesAction.update),
            AnalyzerRulesCallArgs.Enabled(enabled));
        return [hint ?? new ResponseHint(ResponseHintKind.Caveat, statement)];
    }
}

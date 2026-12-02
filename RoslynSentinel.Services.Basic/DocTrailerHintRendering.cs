using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic;

/// <summary>Renders the doc trailer engine's facts into sentences and applies them to the ID and close results.</summary>
public sealed class DocTrailerHintRendering :
    IResultHintApplier<DocTrailerIdResult>,
    IResultHintApplier<DocCloseResult>,
    IEngineHintRenderer<DocHint>
{
    // Separator between the factual part (Message or Error, from the engine) and the sentence; the engine's literal text uses one space.
    private const string Separator = " ";

    public DocTrailerIdResult ApplyHints(DocTrailerIdResult result)
    {
        if (result.EngineHints.Count == 0 || result.HintsRendered)
        {
            return result;
        }

        return result with
        {
            Message = AppendSentences(result.Message, result.EngineHints, DocHintKey.IdNotFound),
            Error = AppendSentences(result.Error, result.EngineHints, DocHintKey.InvalidDocId),
            HintsRendered = true,
        };
    }

    public DocCloseResult ApplyHints(DocCloseResult result)
    {
        if (result.EngineHints.Count == 0 || result.HintsRendered)
        {
            return result;
        }

        return result with
        {
            Error = AppendSentences(
                AppendSentences(result.Error, result.EngineHints, DocHintKey.CloseIdNotFound),
                result.EngineHints,
                DocHintKey.InvalidDocId),
            HintsRendered = true,
        };
    }

    public string? Render(DocHint fact)
    {
        var role = HintRoles.Get(HintRole.DocTrailers);
        if (!HintRenderContext.IsCallable(role.ToolName))
        {
            return null;
        }

        var fixedArguments = role.FixedArguments.Select(pair => (pair.Key, pair.Value)).ToArray();
        return fact.Key switch
        {
            DocHintKey.IdNotFound => ToolCallHint.Next(role.ToolName, "to list the docs and trailer IDs in use, then correct the ID.", fixedArguments),
            DocHintKey.CloseIdNotFound => ToolCallHint.Next(role.ToolName, "to list the docs, then retry with the exact ID.", fixedArguments),
            DocHintKey.InvalidDocId => ToolCallHint.Next(role.ToolName, "to list the docs and trailer IDs in use.", fixedArguments),
            _ => null,
        };
    }

    // Renders the hints of one key and appends them to the factual text; text is unchanged when no sentence is produced.
    private static string? AppendSentences(string? text, IReadOnlyList<IEngineHint> hints, DocHintKey key)
    {
        var selected = hints.Where(hint => hint is DocHint fact && fact.Key == key).ToList();
        if (selected.Count == 0)
        {
            return text;
        }

        var sentences = HintDiscovery.RenderHints(selected);
        if (sentences.Count == 0)
        {
            return text;
        }

        var sentence = string.Join(Separator, sentences);
        return string.IsNullOrEmpty(text) ? sentence : text + Separator + sentence;
    }
}

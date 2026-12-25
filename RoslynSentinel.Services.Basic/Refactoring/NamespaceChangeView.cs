using System.Text.Json.Serialization;

using Microsoft.CodeAnalysis;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Rename;
using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>The result of a write that can change namespaces: the write summary plus the places that still spell an old name.</summary>
public sealed record NamespaceChangeView : AppliedChangeSummary
{
    public NamespaceChangeView(AppliedChangeSummary original) : base(original)
    {
    }

    /// <summary>Comments, string literals and non-source files that still spell a stale name. Null, and so omitted, when there are none.</summary>
    [JsonPropertyName("residualMentions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ResidualMentionsView? ResidualMentions { get; init; }

    /// <summary>One sentence about <see cref="ResidualMentions"/>. Null, and so omitted, together with it.</summary>
    [JsonPropertyName("residualMentionsNote")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ResidualMentionsNote { get; init; }

    /// <summary>MoveFile with movableSubsetOnly: the requested files that stayed, each with its blockers. Null, and so omitted, when none stayed.</summary>
    [JsonPropertyName("leftBehind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<MoveLeftBehind>? LeftBehind { get; init; }

    /// <summary>
    /// <paramref name="summary"/> plus the mentions of <paramref name="staleNames"/> found in <paramref name="changed"/> (the sources as they are after the
    /// change, also for a dry run) and in the non-source files under <paramref name="solutionRoot"/>. The full rows are stored for GetLargeResult.
    /// </summary>
    public static async Task<NamespaceChangeView> CreateAsync(AppliedChangeSummary summary, Solution? changed, IReadOnlyList<QualifiedNameChange> staleNames, string? solutionRoot, CancellationToken cancellationToken)
    {
        var view = new NamespaceChangeView(summary);
        if (changed is null || staleNames.Count == 0)
        {
            return view;
        }

        var mentions = await ResidualMentionScanner.ScanStaleNamesAsync(changed, solutionRoot, staleNames.Select(change => change.OldName).ToList(), cancellationToken);
        if (mentions.Count == 0)
        {
            return view;
        }

        var detailResultId = await ResidualMentionDetailStore.StoreAsync(mentions, solutionRoot, cancellationToken);
        var example = staleNames.Where(change => mentions.Any(mention => mention.LineText.Contains(change.OldName, StringComparison.Ordinal))).Take(1).ToList();
        var residual = ResidualMentionSummarizer.Summarize(mentions, string.Empty, detailResultId);
        return view with
        {
            ExtraFacts = [.. view.ExtraFacts, .. residual.Facts],
            ResidualMentions = residual,
            ResidualMentionsNote = ResidualMentionSummarizer.NamespaceNote(example.Count == 0 ? staleNames[0] : example[0], mentions.Count),
        };
    }
}

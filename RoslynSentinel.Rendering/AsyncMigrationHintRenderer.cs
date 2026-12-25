using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Advanced.Asyncify;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="AsyncMigrationHint"/> into the call, or the sentence, for the next migration step.</summary>
public sealed class AsyncMigrationHintRenderer : FactRenderer<AsyncMigrationHint>
{
    /// <summary>Purpose text for the AddCancellationToken call.</summary>
    public const string AddCancellationTokenPurpose =
        "to add a CancellationToken parameter to the existing overload; removing that overload and repeating the call is the other route.";

    // The lower score a LowerMinScore hint offers; a run already at or below it gets no ready call.
    private const int LoweredMinScore = 25;

    /// <summary>One sample per key.</summary>
    protected override IReadOnlyList<AsyncMigrationHint> SampleFacts =>
    [
        new AsyncMigrationHint(AsyncMigrationHintKey.AddCancellationToken, FilePath: "Sample.cs", MethodName: "RunAsync"),
        new AsyncMigrationHint(AsyncMigrationHintKey.RescanCandidates),
        new AsyncMigrationHint(AsyncMigrationHintKey.ScanForCandidates),
        new AsyncMigrationHint(AsyncMigrationHintKey.ScanHandlerCandidates),
        new AsyncMigrationHint(AsyncMigrationHintKey.LowerMinScore, MinScore: 50),
        new AsyncMigrationHint(AsyncMigrationHintKey.ProcessFlagged),
        new AsyncMigrationHint(AsyncMigrationHintKey.UpliftTargetsSource),
        new AsyncMigrationHint(AsyncMigrationHintKey.PropagateTargetsSource),
        new AsyncMigrationHint(AsyncMigrationHintKey.ReviewMethodSource, FilePath: "Sample.cs", MethodName: "Run"),
        new AsyncMigrationHint(AsyncMigrationHintKey.ExtractHandlerLogic),
        new AsyncMigrationHint(AsyncMigrationHintKey.ManualReviewDetail, ChangeId: "1a2b3c4d"),
        new AsyncMigrationHint(AsyncMigrationHintKey.SkippedDetail, ChangeId: "1a2b3c4d"),
        new AsyncMigrationHint(AsyncMigrationHintKey.FailureDetail, ChangeId: "1a2b3c4d"),
    ];

    /// <summary>
    /// Renders the call, or the sentence naming the tool and its input, for the fact's key; empty when the tool is not
    /// callable or the fact lacks a value the call needs.
    /// </summary>
    /// <param name="fact">The migration fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(AsyncMigrationHint fact, RenderContext context) => fact.Key switch
    {
        AsyncMigrationHintKey.AddCancellationToken => AddCancellationToken(fact, context),
        AsyncMigrationHintKey.RescanCandidates => One(CallBuilder.Call(context, "to re-score the methods and flag the qualifying ones.",
            ScanAsyncMigrationCandidatesCallArgs.ForceRescan("true"))),
        AsyncMigrationHintKey.ScanForCandidates => One(Scan(fact, context, "to flag and list async migration candidates.", fact.MinScore)),
        AsyncMigrationHintKey.ScanHandlerCandidates => One(CallBuilder.Call(context, "to flag and list handler extraction candidates to pass as targets.",
            ScanAsyncMigrationCandidatesCallArgs.Pattern(nameof(AsyncMigrationPattern.HandlerExtractCandidate)))),
        AsyncMigrationHintKey.LowerMinScore => LowerMinScore(fact, context),
        AsyncMigrationHintKey.ProcessFlagged => One(fact.ProjectName is null
            ? CallBuilder.Call<AsyncifyCallArgs>(context, "to process the flagged methods.")
            : CallBuilder.Call(context, "to process the flagged methods.", AsyncifyCallArgs.ProjectName(fact.ProjectName))),
        AsyncMigrationHintKey.UpliftTargetsSource => Sentence(context, BridgeAsyncMethodsCallArgs.ToolName,
            $"{BridgeAsyncMethodsCallArgs.ToolName} returns SuggestedUpliftTargets, which {UpliftCallersCallArgs.ToolName} takes as targets."),
        AsyncMigrationHintKey.PropagateTargetsSource => Sentence(context, UpliftCallersCallArgs.ToolName,
            $"{UpliftCallersCallArgs.ToolName} returns SuggestedPropagateTargets, which are ready to pass as targets."),
        AsyncMigrationHintKey.ReviewMethodSource => fact.FilePath is null || fact.MethodName is null
            ? []
            : One(CallBuilder.Call(context, "to read the synchronous calls that block automatic conversion.",
                GetMethodSourceCallArgs.FilePath(fact.FilePath), GetMethodSourceCallArgs.MethodName(fact.MethodName))),
        AsyncMigrationHintKey.ExtractHandlerLogic => Sentence(context, ExtractEventHandlersCallArgs.ToolName,
            $"{ExtractEventHandlersCallArgs.ToolName} moves a handler's logic into a new private method; its targets entries take filePath, newMethodName and either contextSnippet or extractEntireBody."),
        AsyncMigrationHintKey.ManualReviewDetail => Detail(fact, context, "to see the compiler diagnostics of each method that needs manual review.", "manual_review"),
        AsyncMigrationHintKey.SkippedDetail => Detail(fact, context, "to see the reason each item was skipped.", "skipped"),
        AsyncMigrationHintKey.FailureDetail => Detail(fact, context, "to see the failed items.", "failures"),
        _ => [],
    };

    private static IReadOnlyList<ResponseHint> AddCancellationToken(AsyncMigrationHint fact, RenderContext context)
    {
        if (!context.IsCallable(AddCancellationTokenCallArgs.ToolName))
        {
            return [];
        }

        if (fact.FilePath is null || fact.MethodName is null)
        {
            var text = $"{AddCancellationTokenCallArgs.ToolName} adds a CancellationToken parameter to an async method that lacks one; "
                + "its targets entries take filePath and methodNames.";
            return [new ResponseHint(ResponseHintKind.Caveat, text)];
        }

        var targets = JsonSerializer.Serialize(
            new[] { new BatchTarget { FilePath = fact.FilePath, MethodNames = [fact.MethodName] } },
            JsonSerializerOptions.Web);
        return One(CallBuilder.Call(context, AddCancellationTokenPurpose, AddCancellationTokenCallArgs.Targets(targets)));
    }

    // The scan call, scoped to the fact's project and minimum score when it has them.
    private static ResponseHint? Scan(AsyncMigrationHint fact, RenderContext context, string purpose, int? minScore)
    {
        var arguments = new List<CallArg<ScanAsyncMigrationCandidatesCallArgs>> { ScanAsyncMigrationCandidatesCallArgs.Summarize("true") };
        if (minScore is { } score)
        {
            arguments.Add(ScanAsyncMigrationCandidatesCallArgs.MinScore(score.ToString(CultureInfo.InvariantCulture)));
        }

        if (fact.ProjectName is { } projectName)
        {
            arguments.Add(ScanAsyncMigrationCandidatesCallArgs.Scope("project"));
            arguments.Add(ScanAsyncMigrationCandidatesCallArgs.ProjectName(projectName));
        }

        return CallBuilder.Call(context, purpose, arguments.ToArray());
    }

    // With a score above the lowered one: the caller's own run repeated at the lower score, and the scan at it. With no
    // score known: the parameter that takes it. At or below it: nothing to offer.
    private static IReadOnlyList<ResponseHint> LowerMinScore(AsyncMigrationHint fact, RenderContext context)
    {
        if (fact.MinScore is null)
        {
            return Sentence(context, ScanAsyncMigrationCandidatesCallArgs.ToolName,
                $"{ScanAsyncMigrationCandidatesCallArgs.ToolName} takes minScore; a lower value flags more methods.");
        }

        if (fact.MinScore <= LoweredMinScore)
        {
            return [];
        }

        var lowered = LoweredMinScore.ToString(CultureInfo.InvariantCulture);
        var repeat = CallBuilder.SameCall(context, $"to include methods that score {lowered} or higher.",
            new Dictionary<string, string>(StringComparer.Ordinal) { ["minScore"] = lowered }, []);
        var scan = Scan(fact, context, $"to review the candidates that score {lowered} or higher.", LoweredMinScore);
        return [.. One(repeat), .. One(scan)];
    }

    private static IReadOnlyList<ResponseHint> Detail(AsyncMigrationHint fact, RenderContext context, string purpose, string filter) =>
        fact.ChangeId is null
            ? []
            : One(CallBuilder.Call(context, purpose,
                GetOperationDetailCallArgs.ChangeId(fact.ChangeId), GetOperationDetailCallArgs.Filter(filter)));

    private static IReadOnlyList<ResponseHint> Sentence(RenderContext context, string toolName, string text) =>
        context.IsCallable(toolName) ? [new ResponseHint(ResponseHintKind.Caveat, text)] : [];

    private static IReadOnlyList<ResponseHint> One(ResponseHint? hint) => hint is null ? [] : [hint];
}

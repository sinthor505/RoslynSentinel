using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced.Paging;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Tools.Core.Hints;

namespace RoslynSentinel.Server.Advanced.ServerControl;

/// <summary>
/// Reads and pages stored large results for GetLargeResult (<see cref="LargeResultTools"/>).
/// Builds the response envelope itself, so it lives in the tool layer.
/// </summary>
public class LargeResultReader
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger _logger;
    private static readonly JsonSerializerOptions _jsonOptions = RoslynSentinel.Common.Utilities.SharedJsonOptions.Default;

    public LargeResultReader(IWorkspaceManager workspaceManager, ILogger<LargeResultReader> logger)
    {
        _workspaceManager = workspaceManager;
        _logger = logger;
    }

    // Paths a caller can page in a stored Envelope result: the marshaller's recorded omitted paths when the file has them (the
    // first is the default), else the largest arrays and strings of the stored envelope.
    private static IReadOnlyList<string> EnvelopePagePaths(ResultWrapper stored, JsonNode root)
    {
        var recorded = (stored.Omitted ?? [])
            .Select(p => p.Path)
            .Where(p => ResultPager.SelectNode(root, p) is JsonArray or JsonValue)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (recorded.Count > 0)
        {
            return recorded;
        }

        var pageable = ResultPager.PageablePaths(root, 8);
        if (pageable.Any())
        {
            return pageable;
        }

        return ResultPager.SelectNode(root, "errorData.message") is JsonValue message
            && message.TryGetValue(out string? messageText)
            && ResultPager.SplitLines(messageText).Count > 1
                ? ["errorData.message"]
                : pageable;
    }

    // GetLargeResult for a stored Envelope file that carries a Sequence (proposal_sequence_pager.md slice 6, Decided 10): offset
    // and limit count sequence units (list records interleaved, or lines), the page is built by SequencePager.BuildPage from the
    // stored full envelope, and path is ignored (with a note). The response is one EnvelopePageResult - the page cursor
    // (offset/returned/total/nextOffset/hasMoreData) plus the page in the full envelope shape - and the envelope level keeps no
    // cursor of its own beyond the hasMoreData flag (omitted when false). BuildPage gets the budget the marshaller uses (LargeResultHelper.DefaultBudgetChars
    // minus LargeResultHelper.PageSafetyMarginChars, a small digits margin; no echo reserve, as echo and stamps are added on top) for the WHOLE response: the wrapper around the page is measured and the
    // page budget reduced by the excess, so the marshaller finds the response within budget and neither re-pages it nor gives it
    // a new resultId. No ResultPager.Fit refit: the page is already built to the budget.
    private SentinelCallToolResult<object> PageSequence(
        ResultWrapper stored, string? path, int offset, int? limit, string resultId)
    {
        const int maxAttempts = 6;
        JsonSerializerOptions wire = SentinelToolFactory.NullOmittingSdkOptions;
        var full = (JsonObject)stored.Data!;
        SequenceDescriptor sequence = stored.Sequence!;
        int budget = LargeResultHelper.DefaultBudgetChars - LargeResultHelper.PageSafetyMarginChars;
        int unitLimit = limit is > 0 ? limit.Value : 0;
        string unit = sequence.Kind == SequenceKind.Lines ? "lines" : "records";

        string FetchHint(int nextOffset) => LargeResultHints.FetchCall(resultId, offset: nextOffset);

        SentinelCallToolResult<object> Wrap(SequencePage built)
        {
            bool more = built.NextOffset is not null;
            // The page record is the only cursor: the stored tool's own hasMoreData/nextOffset would contradict it,
            // so the inner envelope copy carries neither.
            SequenceMessages.StripToolPaging(built.Page);
            SequenceMessages.MarkPartialPage(full, sequence, built);
            string message = SequenceMessages.ForPage(full, sequence, built, built.NextOffset is { } next ? FetchHint(next) : null, includeCall: false);
            if (!string.IsNullOrWhiteSpace(path))
            {
                message += $" Note: this result is paged by sequence unit ({unit}), so offset counts {unit} and path '{WirePaths.ToWire(path.Trim())}' was ignored.";
            }

            // Hand-built envelope: a page sets HasMoreData and Paging, which ToolCall cannot, and is measured whole to fit the budget.
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = new EnvelopePageResult
                {
                    Path = EnvelopePageResult.DisplayPath(sequence.Paths),
                    Offset = built.Offset,
                    Returned = built.Returned,
                    Total = built.Total,
                    Unit = unit,
                    NextOffset = built.NextOffset,
                    HasMoreData = more,
                    Envelope = built.Page,
                    Facts = built.NextOffset is { } following ? [OffsetRetry(following)] : [],
                    OtherData = built.ContractViolation
                        ? new List<OtherDataItem>
                        {
                            new OtherDataItem(OtherDataItem.Sources.GetLargeResult, message),
                            // ViolationDetail starts with the oversize unit's internal path (or with no path at all).
                            new OtherDataItem(OtherDataItem.Sources.GetLargeResult, $"One unit is larger than a page ({WirePaths.ToWire(built.ViolationDetail ?? string.Empty)}); it is returned alone, whole, and paging continues after it.", FindingSeverity.Caution),
                        }
                        : new List<OtherDataItem>
                        {
                            new OtherDataItem(OtherDataItem.Sources.GetLargeResult, message),
                        },
                },
                // The non-optional envelope flag is kept truthful (a false here while the page has more would stop a reader);
                // nextOffset is not repeated at the envelope level.
                HasMoreData = more,
                // Server-side marker (never serialized): this page is already cut to the budget, so the marshaller must neither
                // re-page it nor store it under a new resultId when one oversize unit leaves it over budget. The factory also
                // raises OversizeUnitSignal, which keeps the offload filter from storing it in every mode (no marshaller runs in mode off).
                Paging = PagingHints.ForAlreadyPagedPage(),
            };
        }

        int innerBudget = budget;
        SequencePage page = SequencePager.BuildPage(full, sequence, offset, unitLimit, innerBudget, wire);
        SentinelCallToolResult<object> response = Wrap(page);
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            int excess = ResponseLength(response, wire) - budget;
            if (excess <= 0 || page.Returned <= 1)
            {
                break;
            }

            // Shrink from the size the page actually has, not from the budget it was given: the page stops up to one unit
            // short of that budget, so a small excess taken off the budget can leave the same units on every retry.
            innerBudget = page.EstimatedChars - excess;
            page = SequencePager.BuildPage(full, sequence, offset, unitLimit, innerBudget, wire);
            response = Wrap(page);
        }

        if (page.ContractViolation)
        {
            // A stored page is the one place a violation can be seen after the first response, and the static builder has no logger of
            // its own, so the server log gets it here (the marshaller logs the same page again when it sees it over budget).
            _logger.LogWarning(
                "Tool GetLargeResult page of result {ResultId} breaks the paging unit contract: {Detail}",
                resultId,
                page.ViolationDetail);
        }

        return response;
    }

    // GetLargeResult for a stored ResultWrapperType.Envelope file (plan_wire_result_marshaller.md Step 5): the stored Data is the
    // full wire envelope, so a page is a slice of one array (elements) or string (whole lines) addressed by an OmittedPart-style
    // path. The page is fitted to LargeResultHelper.DefaultBudgetChars minus LargeResultHelper.PageSafetyMarginChars (no echo reserve; echo and stamps are added on top) with ResultPager, so
    // the marshaller, which uses the same budget, never cuts it again, and the offload filter never sees it over its threshold.
    private static SentinelCallToolResult<object> PageEnvelope(
        ResultWrapper stored, string? path, int offset, int? limit, string resultId)
    {
        JsonSerializerOptions wire = SentinelToolFactory.NullOmittingSdkOptions;
        JsonNode root = stored.Data!;
        IReadOnlyList<string> available = EnvelopePagePaths(stored, root);
        string availableText = available.Count == 0 ? "none" : string.Join(", ", available.Select(p => WirePaths.ToWire(p)));

        string FetchHint(int? fromOffset, string forPath) => LargeResultHints.FetchCall(resultId, offset: fromOffset, path: forPath);

        string? effectivePath = string.IsNullOrWhiteSpace(path) ? available.FirstInOrderOrDefault() : path.Trim();
        if (effectivePath is null)
        {
            throw new NotFoundException("The stored result has no array or multi-line string to page. It was stored whole; re-run the tool with narrower arguments.", MissingTargetKinds.StoredResult);
        }

        JsonNode? node = ResultPager.SelectNode(root, effectivePath);
        if (node is null)
        {
            throw new NotFoundException(DescribeMissingPagePath(effectivePath, available, availableText, FetchHint), MissingTargetKinds.StoredResult);
        }

        JsonArray? array = node as JsonArray;
        string? text = node is JsonValue value && value.TryGetValue(out string? s) ? s : null;
        if (array is null && text is null)
        {
            var children = node is JsonObject obj ? $" Its properties: {string.Join(", ", obj.Select(p => WirePaths.ToWire(effectivePath + "." + p.Key)))}." : string.Empty;
            throw new InvalidArgumentException($"Path '{WirePaths.ToWire(effectivePath)}' is a {node.GetValueKind().ToString().ToLowerInvariant()}, and only arrays and strings can be paged.{children} Pageable paths: {availableText}.");
        }

        List<string>? lines = text is null ? null : ResultPager.SplitLines(text);
        string unit = array is not null ? ResultPager.UnitItems : ResultPager.UnitLines;
        int total = array?.Count ?? lines!.Count;
        int start = Math.Clamp(offset, 0, total);
        // Omitted limit: the page is as many elements or lines as fit the budget (default fills the budget; plan_wire_result_marshaller).
        int want = limit is null ? total - start : Math.Min(Math.Max(1, limit.Value), total - start);
        int budget = LargeResultHelper.DefaultBudgetChars - LargeResultHelper.PageSafetyMarginChars;

        SentinelCallToolResult<object> Build(int count, string? warning)
        {
            // count 0 with elements left means the next element or line alone is larger than a page: step over it.
            bool skippedOne = count == 0 && start < total;
            int next = skippedOne ? start + 1 : start + count;
            bool more = next < total;
            var facts = new List<IEngineHint>();
            if (skippedOne && array is not null && PathInside(array[start], $"{effectivePath}[{start}]") is { } inside)
            {
                facts.Add(new RetryInputsHint(new Dictionary<string, string> { ["path"] = WirePaths.ToWire(inside) }, ["offset"]));
            }

            // A skipped unit and a page shorter than the requested limit both leave the caller to ask for the next offset.
            if (more && (skippedOne || (limit is not null && count < want)))
            {
                facts.Add(OffsetRetry(next));
            }

            var page = new EnvelopePageResult
            {
                Facts = facts,
                Path = effectivePath,
                Offset = start,
                Returned = count,
                Total = total,
                Unit = unit,
                NextOffset = more ? next : null,
                HasMoreData = more,
                Items = array is null ? null : new JsonArray(array.Skip(start).Take(count).Select(n => n?.DeepClone()).ToArray()),
                Text = array is not null ? null : string.Concat(lines!.Skip(start).Take(count)),
                OtherData = warning is null
                    ? null
                    : new List<OtherDataItem> { new OtherDataItem(OtherDataItem.Sources.GetLargeResult, warning, FindingSeverity.Caution) },
            };
            // Hand-built envelope: a page sets HasMoreData, NextOffset and Paging, which ToolCall cannot, and is measured whole.
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = page,
                HasMoreData = more,
                NextOffset = more ? next : null,
                // This path-based page is already fitted to the budget by the loop below (an element larger than a page is stepped
                // over, never returned), so the marshaller must not cut or store it again.
                Paging = PagingHints.ForAlreadyPagedPage(),
            };
        }

        int count = want;
        if (want > 0 && ResponseLength(Build(want, null), wire) > budget)
        {
            string trial = JsonSerializer.Serialize(Build(want, null), wire.GetTypeInfo(typeof(object)));
            var (_, omitted) = ResultPager.Fit(JsonNode.Parse(trial)!, budget, wire, typeof(EnvelopePageResult));
            string mainPath = "successData." + (array is not null ? "items" : "text");
            // A cut anywhere but the page's own list or text means a single element is itself too big for a page.
            count = omitted.Any(p => p.Path != mainPath)
                ? 0
                : omitted.FirstInOrderOrDefault(p => p.Path == mainPath)?.Returned ?? want;
        }

        // The warning is part of the page, so it is measured with it (the warning names the count it explains).
        string? WarningFor(int pageCount)
        {
            if (pageCount == 0 && want > 0)
            {
                if (array is null)
                {
                    return $"Line {start} of '{WirePaths.ToWire(effectivePath)}' is longer than one page and was skipped.";
                }

                string reason = PathInside(array[start], $"{effectivePath}[{start}]") is null
                    ? " It holds no list or multi-line string to page inside."
                    : string.Empty;
                return $"Element {start} of '{WirePaths.ToWire(effectivePath)}' is larger than one page and was skipped.{reason}";
            }

            return limit is not null && pageCount < want
                ? $"Page shrunk from {want} to {pageCount} {unit} to stay under the size threshold."
                : null;
        }

        while (count > 0 && ResponseLength(Build(count, WarningFor(count)), wire) > budget)
        {
            count = count > 1 ? count - Math.Max(1, count / 10) : 0;
        }

        return Build(count, WarningFor(count));
    }

    // The caller's own GetLargeResult call with offset moved on; Rendering turns it into a hint.
    private static RetryInputsHint OffsetRetry(int offset) =>
        new(new Dictionary<string, string> { ["offset"] = offset.ToString(System.Globalization.CultureInfo.InvariantCulture) }, []);

    // The pageable path inside a skipped element: the element itself when it is a list or multi-line string, else its largest
    // direct property that is one. Null when there is none, so no path retry is offered that GetLargeResult would refuse.
    private static string? PathInside(JsonNode? element, string elementPath)
    {
        static bool Pageable(JsonNode? node) =>
            node is JsonArray { Count: > 0 }
            || (node is JsonValue value && value.TryGetValue(out string? text) && ResultPager.SplitLines(text).Count > 1);

        if (Pageable(element))
        {
            return elementPath;
        }

        return (element as JsonObject)?
            .Where(property => Pageable(property.Value))
            .OrderByDescending(property => property.Value!.ToJsonString().Length)
            .Select(property => $"{elementPath}.{property.Key}")
            .FirstInOrderOrDefault();
    }

    // Wire length of a page including the hints its facts will render to: the hints are added after this class returns, so the
    // page budget has to reserve their size.
    private static int ResponseLength(SentinelCallToolResult<object> result, JsonSerializerOptions wire)
    {
        var context = new RenderContext("GetLargeResult", _ => true, null, RoslynSentinel.Server.Advanced.Delivery.ToolCallContext.Current?.Arguments, null);
        var hints = result.Facts.OfType<RetryInputsHint>()
            .Select(fact => CallBuilder.SameCall(context, RetryInputsHintRenderer.Purpose, fact.Set, fact.Remove))
            .OfType<ResponseHint>()
            .ToList();
        object sent = hints.Count > 0 ? result.WithAddedHints(hints) : result;
        return JsonSerializer.Serialize(sent, wire.GetTypeInfo(typeof(object))).Length;
    }

    // Facts and options for a page path that selects nothing in the stored result: what was searched, pageable paths ranked by their
    // last segment (the shared prefix such as successData would make every path look similar) with a prefilled fetch call, or the
    // no-similar-name fact with a fetch call for the first pageable path, then the full list of pageable paths.
    private static string DescribeMissingPagePath(string wantedPath, IReadOnlyList<string> available, string availableText, Func<int?, string, string> fetchHint)
    {
        static string LastSegment(string path)
        {
            var segment = path[(path.LastIndexOf('.') + 1)..];
            var bracket = segment.IndexOf('[');
            return bracket >= 0 ? segment[..bracket] : segment;
        }

        var parts = new List<string>
        {
            $"Path '{WirePaths.ToWire(wantedPath)}' was not found in the stored result ({available.Count} pageable path(s) searched; paths use property names separated by dots and [i] array indexes, for example {WirePaths.ToWire("successData.items[0].list")})."
        };

        var candidates = NameCandidates.Rank(LastSegment(wantedPath), available, LastSegment);
        foreach (var candidate in candidates)
        {
            parts.Add($"Did you mean '{WirePaths.ToWire(candidate.Item)}'? Retry with {fetchHint(null, candidate.Item)}.");
        }

        if (candidates.Count == 0)
        {
            parts.Add($"No pageable path has a name similar to '{WirePaths.ToWire(wantedPath)}'.");
            if (available.Count > 0)
            {
                parts.Add($"{fetchHint(null, available[0])} pages the first pageable path.");
            }
        }

        parts.Add($"Pageable paths: {availableText}.");
        return string.Join(" ", parts);
    }

    // Facts for a GetLargeResult call that resolved to no stored result file: the resultId asked for, the number of stored
    // results, and a prefilled fetch call for the most recent one as an option.
    private static string DescribeLargeResultMiss(string solutionRoot, string resultId)
    {
        var dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(solutionRoot, ".roslynsentinel", "largeresults"));
        var stored = Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "largeresult_*.json").OrderByDescending(f => System.IO.Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToList()
            : [];
        var parts = new List<string> { $"No stored result matches resultId '{resultId}'." };

        var recentIds = stored.Take(3)
            .Select(f => System.IO.Path.GetFileNameWithoutExtension(f))
            .Select(n => n[(n.LastIndexOf('_') + 1)..])
            .ToList();
        parts.Add($"The largeresults directory (.roslynsentinel/largeresults under the solution root) holds {stored.Count} stored result(s).");
        if (recentIds.Count > 0)
        {
            parts.Add($"Most recent resultId: '{recentIds[0]}'; {LargeResultHints.FetchCall(recentIds[0])} pages it.");
        }

        return string.Join(" ", parts);
    }

    // Returned for a stored file GetLargeResult cannot read: one written before the result marshaller (Raw or a typed list wrapper,
    // plan_wire_result_marshaller.md Step 10) or with a Type name that no longer exists. Only Envelope files are written now.
    private const string StoredResultFromOlderServerMessage =
        "This stored result was written by an older server version and cannot be paged; repeat the original call.";

    private static ResultErrorException StoredResultFromOlderServer() =>
        new(new ResultError(FailureCode.NotFound, StoredResultFromOlderServerMessage));

    public Task<SentinelCallToolResult<object>> GetLargeResult(
        ToolCallReason reason,
        string resultId,
        int? limitOrNull = null,
        int offset = 0,
        string? path = null,
        CancellationToken cancellationToken = default)
        => ToolCall.RunPagedAsync("GetLargeResult", _logger, () => ReadStoredPageAsync(resultId, limitOrNull, offset, path, cancellationToken));

    private async Task<SentinelCallToolResult<object>> ReadStoredPageAsync(
        string resultId,
        int? limitOrNull,
        int offset,
        string? path,
        CancellationToken cancellationToken)
    {
        // The caller writes paths as its wire shape shows them; everything below works on the stored (internal) form.
        path = path is null ? null : WirePaths.ToInternal(path.Trim());

        var solutionRoot = _workspaceManager.GetSolutionRoot();
        string? resolvedPath = null;

        // resultId goes into a file search pattern: anything but letters and digits (a path, a wildcard) is a miss.
        if (!string.IsNullOrEmpty(resultId) && resultId.All(char.IsAsciiLetterOrDigit) && !string.IsNullOrEmpty(solutionRoot))
        {
            var dir = System.IO.Path.Combine(solutionRoot, ".roslynsentinel", "largeresults");
            if (Directory.Exists(dir))
            {
                resolvedPath = Directory
                    .EnumerateFiles(dir, $"largeresult_*_{resultId}.json")
                    .FirstInOrderOrDefault();
            }
        }
        if (resolvedPath == null)
        {
            if (string.IsNullOrEmpty(solutionRoot))
            {
                throw new SolutionNotLoadedException(SolutionNotLoadedMessage.Build(_workspaceManager.LoadState) + " Offloaded results are stored under the solution root, so they cannot be located until a solution is loaded; the file itself is still on disk under .roslynsentinel/largeresults.") { Facts = SolutionNotLoadedMessage.FactsFor(_workspaceManager.LoadState) };
            }

            throw new NotFoundException(DescribeLargeResultMiss(solutionRoot, resultId), MissingTargetKinds.StoredResult);
        }

        try
        {
            var json = await File.ReadAllTextAsync(resolvedPath, cancellationToken);
            ResultWrapper all = JsonSerializer.Deserialize<ResultWrapper>(json, _jsonOptions) ?? new ResultWrapper();

            if (all.Data == null)
            {
                throw new PreconditionNotMetException("Result file has no SuccessData payload - it may be corrupt.");
            }

            // Only Envelope files are written now. A numeric Type that names no member is the one old file that deserializes without a
            // JsonException (an unknown Type name throws one, handled below).
            if (all.Type != ResultWrapperType.Envelope)
            {
                throw StoredResultFromOlderServer();
            }

            // A stored sequence (marshaller sequence pager) is paged by unit; files without one (Fit-path results) keep the path flow.
            if (all.Sequence is { Kind: not SequenceKind.None } && all.Data is JsonObject)
            {
                return PageSequence(all, path, offset, limitOrNull, resultId);
            }

            return PageEnvelope(all, path, offset, limitOrNull, resultId);
        }
        catch (JsonException ex)
        {
            // An old file whose Type name was deleted (Raw, a typed list wrapper) cannot be deserialized. The exception text names
            // internal types and paths, so it goes to the server log only.
            _logger.LogInformation(ex, "GetLargeResult could not deserialize stored result {ResultId}; treating it as written by an older server", resultId);
            throw StoredResultFromOlderServer();
        }
        catch (Exception ex) when (ex is not SentinelException)
        {
            _logger.LogWarning(ex, "GetLargeResult failed to read stored result {ResultId}", resultId);
            throw new ResultErrorException(new ResultError(FailureCode.Exception,
                "Failed to read the stored result file. See the server log for details."));
        }
    }
}

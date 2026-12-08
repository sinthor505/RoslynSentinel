using System.Text.Json.Nodes;

namespace RoslynSentinel.Common;

/// <summary>The model-facing text of a sequence page (proposal_sequence_pager.md, Decided 5), one wording for the marshaller and GetLargeResult.</summary>
public static class SequenceMessages
{
    /// <summary>
    /// The model-facing text of one page of a sequence: what came back, out of how many, and the full next call. A line
    /// sequence names the line range, and the file line range when <c>successData.startLine</c> (or, absent that, <c>successData.readScope.returnedFromLine</c>) is present and no
    /// overlong line was chunked (a chunk is a unit, not a file line).
    /// </summary>
    /// <param name="full">The full wire envelope the sequence was resolved on.</param>
    /// <param name="sequence">The resolved sequence.</param>
    /// <param name="page">The page the message describes.</param>
    /// <param name="nextFetchCall">The complete call for the next page; null on the last page, which gets the "sequence complete" wording.</param>
    public static string ForPage(JsonObject full, SequenceDescriptor sequence, SequencePage page, string? nextFetchCall)
    {
        if (page.Returned == 0)
        {
            string units = sequence.Kind == SequenceKind.Lines ? "lines" : "records";
            return $"COMPLETE: the requested offset is at or past the end of the sequence ({page.Total} {units}); nothing is returned and there is nothing more to fetch.";
        }

        string prefix = nextFetchCall is null ? "COMPLETE:" : "INCOMPLETE:";
        string suffix = nextFetchCall is null
            ? " That is the end of the sequence; there is nothing more to fetch."
            : $" Call {nextFetchCall} for the next page.";
        int first = page.Offset + 1;
        int last = page.Offset + page.Returned;

        if (sequence.Kind != SequenceKind.Lines)
        {
            string what = page.Offset == 0 && nextFetchCall is not null
                ? $"{page.Returned} of {page.Total} records returned."
                : $"records {first}-{last} of {page.Total} returned.";
            // On the last page the tool's own totalRecords can exceed the stored rows when the tool capped the list.
            string capped = nextFetchCall is null && full["totalRecords"] is JsonValue totalNode && totalNode.TryGetValue(out int totalRecords) && totalRecords > page.Total
                ? $" The tool capped this list at {page.Total} of {totalRecords} records; narrow the query to see the rest."
                : string.Empty;
            return $"{prefix} {what}{suffix}{capped}";
        }

        bool chunked = IsChunked(full, sequence, page);
        string fileRange = string.Empty;
        // ReadFile reports startLine; GetMethodSource reports the same thing as readScope.returnedFromLine (the line its source begins on).
        var dataObject = full["successData"] as JsonObject;
        JsonNode? startNode = dataObject?["startLine"] ?? (dataObject?[ReadEnvelope.WireName] as JsonObject)?["returnedFromLine"];
        if (!chunked && page.Returned > 0 && startNode is JsonValue start && start.TryGetValue(out int startLine))
        {
            fileRange = $" (file lines {startLine + page.Offset}-{startLine + page.Offset + page.Returned - 1})";
        }

        string continues = chunked && nextFetchCall is not null
            ? $" A line longer than {sequence.MaxUnitChars} characters is split into several units, so a line can continue in the next page."
            : string.Empty;
        return $"{prefix} lines {first}-{last} of {page.Total} returned{fileRange}.{continues}{suffix}";
    }

    /// <summary>
    /// Removes the stored tool's own paging fields from the envelope copy of a sequence page that was cut, so the only paging
    /// instruction left is the sequence pager's (<c>largeResult</c> on the first response, the page record on later ones):
    /// the envelope-level <c>hasMoreData</c> and <c>nextOffset</c>, and the <c>statusMessage</c> when it carries a tool-call
    /// hint (for example ReadFile's "call ReadFile(startLine, endLine) for the rest"). A <c>statusMessage</c> without a call
    /// hint is information about the result and stays, as does <c>totalRecords</c> (the tool's own count, not an instruction);
    /// data, findings and warnings are never touched.
    /// </summary>
    public static void StripToolPaging(JsonObject envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        foreach (string key in envelope.Select(kv => kv.Key).ToList())
        {
            bool tool = key.Equals("hasMoreData", StringComparison.OrdinalIgnoreCase)
                || key.Equals("nextOffset", StringComparison.OrdinalIgnoreCase);
            bool hint = key.Equals("statusMessage", StringComparison.OrdinalIgnoreCase)
                && envelope[key] is JsonValue value && value.TryGetValue(out string? text) && System.Text.RegularExpressions.Regex.IsMatch(text, @"\w+\(reason:");
            if (tool || hint)
            {
                envelope.Remove(key);
            }
        }
    }

    /// <summary>
    /// Makes the self-description of a read result agree with the part a sequence page holds: <c>successData.readScope.isComplete</c>
    /// becomes false, and for a line sequence the line range (<c>readScope.returnedFromLine</c>/<c>returnedToLine</c>,
    /// <c>successData.startLine</c>/<c>endLine</c>) is narrowed to the page's lines. When an overlong line was chunked, units are
    /// not file lines: the end line is removed, and so is the start line on any page after the first. An empty page gets neither.
    /// Totals (<c>lineCount</c>, <c>totalLines</c>) are left as they are and nothing is added. A page that holds the whole
    /// sequence is not changed. Only <see cref="SequencePage.Page"/> (a copy) is modified, never <paramref name="full"/>.
    /// </summary>
    /// <param name="full">The full wire envelope the sequence was resolved on.</param>
    /// <param name="sequence">The resolved sequence.</param>
    /// <param name="page">The page to mark.</param>
    public static void MarkPartialPage(JsonObject full, SequenceDescriptor sequence, SequencePage page)
    {
        ArgumentNullException.ThrowIfNull(full);
        ArgumentNullException.ThrowIfNull(sequence);
        ArgumentNullException.ThrowIfNull(page);
        bool holdsAll = page.Offset == 0 && page.NextOffset is null;
        if (holdsAll || page.Page["successData"] is not JsonObject data)
        {
            return;
        }

        var readScope = data[ReadEnvelope.WireName] as JsonObject;
        MarkIncomplete(readScope);

        if (sequence.Kind != SequenceKind.Lines)
        {
            return;
        }

        bool chunked = IsChunked(full, sequence, page);
        NarrowRange(readScope, "returnedFromLine", "returnedToLine", page.Offset, page.Returned, chunked);
        NarrowRange(data, "startLine", "endLine", page.Offset, page.Returned, chunked);
    }

    /// <summary>
    /// The <see cref="ResultPager"/> Fit counterpart of <see cref="MarkPartialPage"/>: any cut under <c>successData</c> sets
    /// <c>successData.readScope.isComplete</c> to false. Where a <c>source</c> string was cut, the object holding it is marked
    /// too (its <c>isComplete</c> and its <c>readScope</c>) and the returned line range is narrowed to the kept lines (removed
    /// when none were kept). A holder with its own <c>isComplete</c> (a member view) keeps <c>startLine</c>/<c>endLine</c>,
    /// which there are the member's extent, not the returned range. Nothing is added.
    /// </summary>
    /// <param name="fitted">The fitted copy of the envelope; it is modified.</param>
    /// <param name="omitted">The cuts that produced it.</param>
    public static void MarkFitCut(JsonObject fitted, IReadOnlyList<OmittedPart> omitted)
    {
        ArgumentNullException.ThrowIfNull(fitted);
        ArgumentNullException.ThrowIfNull(omitted);
        const string successKey = "successData";
        const string sourceSuffix = ".source";
        foreach (OmittedPart part in omitted)
        {
            bool underSuccess = part.Path == successKey
                || part.Path.StartsWith(successKey + ".", StringComparison.Ordinal)
                || part.Path.StartsWith(successKey + "[", StringComparison.Ordinal);
            if (!underSuccess || fitted[successKey] is not JsonObject data)
            {
                continue;
            }

            MarkIncomplete(data[ReadEnvelope.WireName] as JsonObject);

            // The holder is null when a later cut removed the element that contained it.
            if (part.Unit != ResultPager.UnitLines
                || !part.Path.EndsWith(sourceSuffix, StringComparison.Ordinal)
                || ResultPager.SelectNode(fitted, part.Path[..^sourceSuffix.Length]) is not JsonObject holder)
            {
                continue;
            }

            var readScope = holder[ReadEnvelope.WireName] as JsonObject;
            MarkIncomplete(readScope);
            NarrowRange(readScope, "returnedFromLine", "returnedToLine", offset: 0, part.Returned, chunked: false);
            if (readScope?.ContainsKey("continuationOffset") == true && readScope["returnedFromLine"] is JsonValue from && from.TryGetValue(out int fromLine))
            {
                readScope["continuationOffset"] = fromLine + part.Returned;
            }

            if (holder.ContainsKey("isComplete"))
            {
                MarkIncomplete(holder);
            }
            else
            {
                NarrowRange(holder, "startLine", "endLine", offset: 0, part.Returned, chunked: false);
            }
        }
    }

    private static void MarkIncomplete(JsonObject? holder)
    {
        if (holder?.ContainsKey("isComplete") == true)
        {
            holder["isComplete"] = false;
        }
    }

    // A chunk of an overlong line is a unit of its own, so the unit count then differs from the line count.
    private static bool IsChunked(JsonObject full, SequenceDescriptor sequence, SequencePage page)
    {
        string text = ResultPager.SelectNode(full, sequence.Paths[0]) is JsonValue value && value.TryGetValue(out string? s) ? s : string.Empty;
        return ResultPager.SplitLines(text).Count != page.Total;
    }

    // Moves a from/to line pair, when the object has one, onto the returned lines (see MarkPartialPage and MarkFitCut).
    private static void NarrowRange(JsonObject? holder, string fromKey, string toKey, int offset, int returned, bool chunked)
    {
        if (holder?[fromKey] is not JsonValue fromNode || !fromNode.TryGetValue(out int start))
        {
            return;
        }

        if (returned == 0 || (chunked && offset > 0))
        {
            holder.Remove(fromKey);
            holder.Remove(toKey);
            return;
        }

        holder[fromKey] = start + offset;
        if (chunked)
        {
            holder.Remove(toKey);
        }
        else if (holder.ContainsKey(toKey))
        {
            holder[toKey] = start + offset + returned - 1;
        }
    }
}

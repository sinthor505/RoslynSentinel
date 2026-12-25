using System.Text.Json.Nodes;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Basic.Navigation;

/// <summary>
/// One page of one node of a stored <see cref="ResultWrapperType.Envelope"/> result: <c>GetLargeResult</c> by <c>path</c>.
/// Exactly one of <see cref="Items"/> (a JSON array node, <see cref="Unit"/> <c>items</c>) and <see cref="Text"/> (a string
/// node, <see cref="Unit"/> <c>lines</c>) is set. The page is fitted to the inline budget by <c>ResultPager</c>
/// before it is returned, so the result marshaller never cuts it again.
/// </summary>
public sealed record EnvelopePageResult : IOtherDataResult, IHasFacts
{
    /// <summary>The next calls this page offers, rendered into the response's <c>hints</c>. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts
    {
        get; init;
    } = [];

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData
    {
        get; init;
    }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    /// <summary>Wire path of the paged node, as listed in <c>largeResult.omitted[].path</c>.</summary>
    public required string Path
    {
        get; init;
    }

    /// <summary>Index of the first returned element or line.</summary>
    public required int Offset
    {
        get; init;
    }

    /// <summary>Elements or lines in this page.</summary>
    public required int Returned
    {
        get; init;
    }

    /// <summary>Elements or lines the stored node holds.</summary>
    public required int Total
    {
        get; init;
    }

    /// <summary><c>items</c> (array elements) or <c>lines</c> (string lines).</summary>
    public required string Unit
    {
        get; init;
    }

    /// <summary>Offset to pass on the next call; null when the node is read to its end.</summary>
    public int? NextOffset
    {
        get; init;
    }

    /// <summary>True when elements or lines remain after this page.</summary>
    public required bool HasMoreData
    {
        get; init;
    }

    /// <summary>The page of an array node. Declared as the records of this result so the pager cuts it first.</summary>
    [ResultRecords]
    public JsonArray? Items
    {
        get; init;
    }

    /// <summary>The page of a string node: whole lines, line terminators kept, so consecutive pages concatenate to the stored text.</summary>
    public string? Text
    {
        get; init;
    }

    /// <summary>
    /// Sequence-stored results only (proposal_sequence_pager.md slice 6): the page in the full envelope shape of the original
    /// result - each list under <c>successData</c> holds its share of this page, or the string holds the page's lines, and
    /// every other field is unchanged. <see cref="Path"/> then names the sequence node(s), <see cref="Unit"/> is
    /// <c>records</c> or <c>lines</c>, and <see cref="Offset"/>/<see cref="NextOffset"/> count sequence units.
    /// <see cref="Items"/> and <see cref="Text"/> are null.
    /// </summary>
    public JsonObject? Envelope
    {
        get; init;
    }

    /// <summary>
    /// Display only (D10): joins the sequence paths for <see cref="Path"/>. Paths that differ only by array index
    /// collapse to one entry with <c>[*]</c> when they name two or more distinct indexes; a single path keeps its index.
    /// </summary>
    public static string DisplayPath(IReadOnlyList<string> paths)
    {
        var originalsByKey = new Dictionary<string, List<string>>();
        var keyOrder = new List<string>();
        foreach (var path in paths)
        {
            var key = System.Text.RegularExpressions.Regex.Replace(path, @"\[\d+\]", "[*]");
            if (!originalsByKey.TryGetValue(key, out var originals))
            {
                originals = new List<string>();
                originalsByKey[key] = originals;
                keyOrder.Add(key);
            }

            if (!originals.Contains(path))
            {
                originals.Add(path);
            }
        }

        var outputs = new List<string>();
        foreach (var key in keyOrder)
        {
            var originals = originalsByKey[key];
            outputs.Add(originals.Count == 1 ? originals[0] : key);
        }

        return string.Join(", ", outputs);
    }
}

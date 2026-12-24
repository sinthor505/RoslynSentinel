namespace RoslynSentinel.Common.Envelope;

/// <summary>
/// Key names the wire shapes read or write, beyond those in <see cref="WireKeys"/> (which is tied to the keys the
/// default envelope serializes).
/// </summary>
// TODO: stays in Common because the Common stayers WirePaths and WireShapeConverter use it; re-check in 6e
public static class WireShapeKeys
{
    public const string Data = "data";
    public const string Detail = "detail";
    public const string StructuredDetail = "structuredDetail";
    public const string Path = "path";
    public const string Offset = "offset";
    public const string Returned = "returned";
    public const string Total = "total";
    public const string Unit = "unit";
    public const string NextOffset = "nextOffset";
    public const string HasMoreData = "hasMoreData";
    public const string Envelope = "envelope";
    public const string Offloaded = "offloaded";
    public const string Omitted = "omitted";
    public const string Items = "items";
    public const string Text = "text";
}

using RoslynSentinel.Common.CallContext;

namespace RoslynSentinel.Common.Envelope;

/// <summary>
/// Maps a data path between its internal form (the default envelope's keys, as stored and compared in process) and the
/// form the caller sees under a wire shape. Only the leading key of a path differs; a comma-joined list of paths is
/// mapped entry by entry. Under <see cref="WireShapeKind.Default"/> every mapping is the identity.
/// </summary>
// TODO: stays in Common because Common LargeResultHints (called by Services.Basic ResidualMentionSummarizer) and WireShapeConverter use it; re-check in 6e
public static class WirePaths
{
    // Internal leading key(s) and the key that replaces them under SingleData.
    private static readonly (string Internal, string Wire)[] SingleDataKeys =
    [
        (WireKeys.SuccessData, WireShapeKeys.Data),
        (WireKeys.ErrorData + "." + WireKeys.Message, WireKeys.Message),
        (WireKeys.ErrorData + "." + WireShapeKeys.Detail, WireShapeKeys.Detail),
        (WireKeys.ErrorData + "." + WireShapeKeys.StructuredDetail, WireShapeKeys.StructuredDetail),
    ];

    /// <summary>The shape of the current call, or the startup setting outside a call (and in client processes).</summary>
    public static WireShapeKind Current => WireShapeOptions.Selected;

    /// <summary>The internal <paramref name="path"/> as the current call's caller sees it.</summary>
    public static string ToWire(string path) => ToWire(path, Current);

    /// <summary>The internal <paramref name="path"/> as a caller under <paramref name="shape"/> sees it.</summary>
    public static string ToWire(string path, WireShapeKind shape) => Map(path, shape, toWire: true);

    /// <summary>A <paramref name="path"/> the current call's caller sent, in internal form.</summary>
    public static string ToInternal(string path) => ToInternal(path, Current);

    /// <summary>A <paramref name="path"/> written under <paramref name="shape"/>, in internal form.</summary>
    public static string ToInternal(string path, WireShapeKind shape) => Map(path, shape, toWire: false);

    private static string Map(string path, WireShapeKind shape, bool toWire)
    {
        if (shape != WireShapeKind.SingleData)
        {
            return path;
        }

        var entries = path.Split(',');
        for (var i = 0; i < entries.Length; i++)
        {
            entries[i] = MapEntry(entries[i], toWire);
        }

        return string.Join(",", entries);
    }

    private static string MapEntry(string entry, bool toWire)
    {
        var path = entry.TrimStart();
        foreach (var (internalKey, wireKey) in SingleDataKeys)
        {
            var from = toWire ? internalKey : wireKey;
            if (path.StartsWith(from, StringComparison.Ordinal) && (path.Length == from.Length || path[from.Length] is '.' or '['))
            {
                return string.Concat(entry.AsSpan(0, entry.Length - path.Length), toWire ? wireKey : internalKey, path.AsSpan(from.Length));
            }
        }

        return entry;
    }
}

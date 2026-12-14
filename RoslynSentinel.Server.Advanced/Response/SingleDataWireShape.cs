using System.Text.Json;
using System.Text.Json.Nodes;

using RoslynSentinel.Common.Envelope;

namespace RoslynSentinel.Server.Advanced.Response;

/// <summary>
/// The <see cref="WireShapeKind.SingleData"/> shape: the payload is under <c>data</c>, error fields and a
/// <c>GetLargeResult</c> page's cursor are top-level, and structured data paths use the shaped keys. Outside page
/// flattening a transform keeps an existing top-level key rather than overwrite it.
/// </summary>
public sealed class SingleDataWireShape : WireShape
{
    private const string PagingToolName = "GetLargeResult";

    // The order the cursor keys are written in when the body does not have them yet.
    private static readonly string[] CursorKeys =
    [
        WireShapeKeys.Path,
        WireShapeKeys.Offset,
        WireShapeKeys.Returned,
        WireShapeKeys.Total,
        WireShapeKeys.Unit,
        WireShapeKeys.NextOffset,
        WireShapeKeys.HasMoreData,
    ];

    private static readonly Action<JsonObject, string?>[] Steps =
    [
        FlattenPage,
        RenameSuccessData,
        HoistErrorData,
        MapPaths,
    ];

    public override IReadOnlyList<Action<JsonObject, string?>> Transforms => Steps;

    // Lifts a GetLargeResult page to the top level: the stored envelope's fields (sequence page), the cursor, and for a
    // path page its items or text back as the payload.
    private static void FlattenPage(JsonObject body, string? toolName)
    {
        if (toolName != PagingToolName
            || body[WireKeys.SuccessData] is not JsonObject page
            || !page.ContainsKey(WireShapeKeys.Unit)
            || !page.ContainsKey(WireShapeKeys.Offset))
        {
            return;
        }

        body.Remove(WireKeys.SuccessData);

        var envelope = Detach(page, WireShapeKeys.Envelope) as JsonObject;
        if (envelope is not null)
        {
            foreach (var key in envelope.Select(p => p.Key).ToList())
            {
                var value = Detach(envelope, key);
                if (key == WireKeys.OtherData)
                {
                    // Both are message lists, so the stored ones join the fetch's own instead of replacing them.
                    AppendOtherData(body, value);
                }
                else
                {
                    body[key] = value;
                }
            }
        }

        // The page record is the only cursor.
        foreach (var key in CursorKeys)
        {
            if (page.ContainsKey(key))
            {
                body[key] = Detach(page, key);
            }
            else
            {
                body.Remove(key);
            }
        }

        AppendOtherData(body, Detach(page, WireKeys.OtherData));

        if (envelope is not null)
        {
            return;
        }

        var payload = new JsonObject();
        foreach (var key in new[] { WireShapeKeys.Items, WireShapeKeys.Text })
        {
            if (page.ContainsKey(key))
            {
                payload[key] = Detach(page, key);
            }
        }

        if (payload.Count > 0)
        {
            body[WireKeys.SuccessData] = payload;
        }
    }

    private static void RenameSuccessData(JsonObject body, string? toolName)
    {
        if (!body.ContainsKey(WireKeys.SuccessData) || body.ContainsKey(WireShapeKeys.Data))
        {
            return;
        }

        var index = body.IndexOf(WireKeys.SuccessData);
        var value = body[WireKeys.SuccessData];
        body.RemoveAt(index);
        body.Insert(index, WireShapeKeys.Data, value);
    }

    private static void HoistErrorData(JsonObject body, string? toolName)
    {
        // TODO: an offload pointer already has a top-level message, so its errorData is left nested under single-data.
        if (body.ContainsKey(WireShapeKeys.Offloaded) || body[WireKeys.ErrorData] is not JsonObject error)
        {
            return;
        }

        var index = body.IndexOf(WireKeys.ErrorData);
        body.RemoveAt(index);
        foreach (var key in error.Select(p => p.Key).ToList())
        {
            var value = Detach(error, key);
            if (key == WireKeys.OtherData)
            {
                AppendOtherData(body, value);
            }
            else if (!body.ContainsKey(key))
            {
                body.Insert(index++, key, value);
            }
        }
    }

    private static void MapPaths(JsonObject body, string? toolName)
    {
        if (body[WireKeys.LargeResult] is JsonObject largeResult && largeResult[WireShapeKeys.Omitted] is JsonArray omitted)
        {
            foreach (var part in omitted.OfType<JsonObject>())
            {
                MapPath(part);
            }
        }

        // A top-level path is a data path only on a flattened page.
        if (toolName == PagingToolName && body.ContainsKey(WireShapeKeys.Unit) && body.ContainsKey(WireShapeKeys.Offset))
        {
            MapPath(body);
        }
    }

    private static void MapPath(JsonObject owner)
    {
        if (owner[WireShapeKeys.Path] is JsonValue value && value.GetValueKind() == JsonValueKind.String)
        {
            owner[WireShapeKeys.Path] = WirePaths.ToWire(value.GetValue<string>(), WireShapeKind.SingleData);
        }
    }

    // Takes a property out of its object so the node can be attached elsewhere.
    private static JsonNode? Detach(JsonObject owner, string key)
    {
        var value = owner[key];
        owner.Remove(key);
        return value;
    }

    private static void AppendOtherData(JsonObject body, JsonNode? items)
    {
        if (items is not JsonArray added)
        {
            return;
        }

        if (body[WireKeys.OtherData] is not JsonArray existing)
        {
            if (!body.ContainsKey(WireKeys.OtherData))
            {
                body[WireKeys.OtherData] = added;
            }

            return;
        }

        foreach (var item in added.ToList())
        {
            added.Remove(item);
            existing.Add(item);
        }
    }
}

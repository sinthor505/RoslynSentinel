using System.Text.Json;
using System.Text.Json.Nodes;

namespace RoslynSentinel.Common.Envelope;

/// <summary>
/// Converts a response body written in the single-data wire shape back to the default envelope shape, so a client
/// can read either. Bodies that are not in the single-data shape are returned unchanged.
/// </summary>
// TODO: stays in Common because AgentLoop (LoopAssistTracker), Services.Advanced SubAgentSnapshotReader, Utilities.PlanStepRunner RunnerServerLaunch and Common LoopLatchRefusal use it; re-check in 6e
public static class WireShapeConverter
{
    /// <summary>
    /// Returns the default-shape JSON for a single-data shaped body. Returns <paramref name="body"/> unchanged when
    /// it is not shaped, is not a JSON object, or cannot be parsed. Never throws.
    /// </summary>
    public static string ToDefaultShape(string body)
    {
        try
        {
            if (JsonNode.Parse(body) is not JsonObject root || !IsShaped(root))
            {
                return body;
            }

            if (root.Remove(WireShapeKeys.Data, out JsonNode? data))
            {
                root[WireKeys.SuccessData] = data;
            }

            if (root.ContainsKey(WireKeys.Message))
            {
                var errorData = new JsonObject();
                foreach (var key in new[] { WireKeys.ErrorCode, WireKeys.Message, WireShapeKeys.Detail, WireShapeKeys.StructuredDetail, WireKeys.OtherData })
                {
                    if (root.Remove(key, out JsonNode? value))
                    {
                        errorData[key] = value;
                    }
                }

                root[WireKeys.ErrorData] = errorData;
            }

            MapOmittedPaths(root);
            return root.ToJsonString();
        }
        catch (JsonException)
        {
            return body;
        }
    }

    private static bool IsShaped(JsonObject root)
    {
        if (!root.ContainsKey(WireKeys.IsError))
        {
            return false;
        }

        if (root.ContainsKey(WireShapeKeys.Data))
        {
            return true;
        }

        return IsTrue(root[WireKeys.IsError])
            && root.ContainsKey(WireKeys.Message)
            && !root.ContainsKey(WireKeys.SuccessData)
            && !root.ContainsKey(WireKeys.ErrorData)
            && !root.ContainsKey(WireShapeKeys.Offloaded);
    }

    private static bool IsTrue(JsonNode? node)
    {
        return node is JsonValue value && value.TryGetValue<bool>(out bool flag) && flag;
    }

    private static void MapOmittedPaths(JsonObject root)
    {
        if (root[WireKeys.LargeResult] is not JsonObject largeResult || largeResult[WireShapeKeys.Omitted] is not JsonArray omitted)
        {
            return;
        }

        foreach (JsonNode? entry in omitted)
        {
            if (entry is JsonObject item
                && item[WireShapeKeys.Path] is JsonValue pathValue
                && pathValue.TryGetValue<string>(out string? path)
                && path is not null)
            {
                item[WireShapeKeys.Path] = WirePaths.ToInternal(path, WireShapeKind.SingleData);
            }
        }
    }
}

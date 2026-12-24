using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Server.Advanced.Paging;

/// <summary>
/// The pointer that replaces an over-threshold tool result body in the offload filter. Serialized with
/// <c>SentinelToolFactory.WireSerializerOptions</c> (camelCase, nulls omitted, relaxed encoder).
/// </summary>
public sealed record OffloadPointerResult
{
    /// <summary>Solution root the offloaded result belongs to.</summary>
    public string? SolutionRoot { get; init; }

    /// <summary>True when the body was moved behind <see cref="ResultId"/>.</summary>
    public bool Offloaded { get; init; }

    /// <summary>Id to fetch the stored body with GetLargeResult.</summary>
    public string? ResultId { get; init; }

    /// <summary>Size of the offloaded body in UTF-8 bytes (the budget and <see cref="SizeChars"/> count characters).</summary>
    public int SizeBytes { get; init; }

    /// <summary>Size of the offloaded body in characters.</summary>
    public int SizeChars { get; init; }

    /// <summary>Number of items in the offloaded body, when it is a list.</summary>
    public int? ItemCount { get; init; }

    /// <summary>Whether the offloaded body reports an error.</summary>
    public bool? IsError { get; init; }

    /// <summary>The offloaded write's change id (successData.changeId or successData.result.changeId); omitted when null.</summary>
    public string? ChangeId { get; init; }

    /// <summary>The offloaded body's successData.status string; omitted when null.</summary>
    public string? Status { get; init; }

    /// <summary>The offloaded body's root hints, copied as sent; omitted when null.</summary>
    public System.Text.Json.Nodes.JsonArray? Hints { get; init; }

    /// <summary>Human-readable pointer text for the caller.</summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>Structured error of the offloaded body, when it failed.</summary>
    public ResultError? ErrorData { get; init; }

    /// <summary>Total characters of the error message before any trimming.</summary>
    public int? ErrorMessageTotalChars { get; init; }

    /// <summary>Error code of the offloaded failure when the pointer has no ErrorData; omitted when null.</summary>
    public string? ErrorCode
    {
        get; init;
    }
}

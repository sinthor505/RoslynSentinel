namespace RoslynSentinel.Common.Envelope;

/// <summary>Non-generic view of a <see cref="SentinelCallToolResult{TSuccess}"/>, so a caller holding the result as an object can add items to an error without reflection.</summary>
// TODO: IErrorItemsEnvelope moves to Tools.Core in Phase 6d (plan_common_phase6d_delivery_move 6d.3)
public interface IErrorItemsEnvelope
{
    /// <summary>True when the operation did not succeed.</summary>
    bool IsError
    {
        get;
    }

    /// <summary>The error code of a failure, or null on success.</summary>
    string? Code
    {
        get;
    }

    /// <summary>True when error data is present (a failure reported by the payload alone has none).</summary>
    bool HasErrorData
    {
        get;
    }

    /// <summary>True when success data is present (a failure may still carry it, e.g. Build).</summary>
    bool HasSuccessData
    {
        get;
    }

    /// <summary>
    /// A copy of this result, of the same runtime type, with <paramref name="items"/> appended to <c>errorData.otherData</c>.
    /// With no error data they go on a success payload that is an <see cref="IOtherDataResult"/>; otherwise they are dropped,
    /// with a warning on <paramref name="logger"/> when one is given.
    /// </summary>
    object WithAddedErrorItems(IReadOnlyList<OtherDataItem> items, Microsoft.Extensions.Logging.ILogger? logger = null);

    /// <summary>The success payload as an object, or null when there is none.</summary>
    object? UntypedSuccessData
    {
        get;
    }

    /// <summary>The resolution trace of a <see cref="ResultError"/>, or null.</summary>
    RoslynSentinel.Common.Resolution.ResolutionTrace? ErrorTrace
    {
        get;
    }

    /// <summary>A copy of this result, of the same runtime type, with <paramref name="extra"/> appended to its hints.</summary>
    object WithAddedHints(IReadOnlyList<ResponseHint> extra);

    /// <summary>The <c>errorData.structuredDetail</c> of a failure, or null.</summary>
    IReadOnlyList<object>? StructuredDetail
    {
        get;
    }

    /// <summary>A copy of this result with <c>errorData.structuredDetail</c> replaced; this result when it has no error data.</summary>
    object WithStructuredDetail(IReadOnlyList<object> detail);
}

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Tools.Core.Envelope;

/// <summary>
/// Typed envelope returned by Tool scan tools.
/// <see cref="SuccessData"/>, <see cref="ErrorData"/> or both are populated: a failure may carry its payload beside
/// the error, or report itself through the payload alone (then <see cref="ErrorCode"/> names the cause). A result with
/// neither is an error. A <c>largeResult</c> pointer is written onto the wire envelope by the result marshaller,
/// never carried on this type.
/// </summary>
/// <remarks>
/// <typeparamref name="TSuccess"/> is the type of <see cref="SuccessData"/>; <see cref="ErrorData"/> is always the shared <see cref="ResultError"/>.
/// </remarks>
public record SentinelCallToolResult<TSuccess> : IOperationResult, IErrorItemsEnvelope, IDetachedPayloadSource
{
    // Fails closed: an envelope nobody marked successful is an error, so a construction site that forgets to
    // set a flag reports failure rather than success.
    private bool _isError = true;

    /// <summary>
    /// <see cref="IOperationResult.IsError"/>: true when the operation did not succeed. The one canonical success flag on
    /// the wire, same polarity and name as the MCP <c>CallToolResult.isError</c> the server sets from it.
    /// </summary>
    public bool IsError
    {
        // The payload outranks the flag: an IOperationResult payload knows its own outcome, so the flag only decides
        // for a plain payload. ErrorData outranks both, and a result with neither payload nor error is an error.
        get => ErrorData is not null || SuccessData switch
        {
            null => true,
            IOperationResult payload => payload.IsError,
            _ => _isError,
        };
        init => _isError = value;
    }

    /// <summary>
    /// <see cref="IOperationResult.Status"/>: <see cref="ResultStatus.Success"/> on success, otherwise the status for
    /// <see cref="Code"/> (<see cref="ResultStatus.Failed"/> when there is no code or it is unrecognized). Not serialized.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status
    {
        get
        {
            if (!IsError)
            {
                return ResultStatus.Success;
            }

            var status = ResultStatusExtensions.FromErrorCode(Code);
            return status == ResultStatus.Success ? ResultStatus.Failed : status;
        }
    }

    /// <summary>
    /// <see cref="IOperationResult.Code"/>: the <see cref="ResultError.ErrorCode"/> when <see cref="ErrorData"/> is a
    /// <see cref="ResultError"/>; for any other failure the payload's code, else <see cref="FailureCode.UnknownError"/>;
    /// null on success. Not serialized (see <see cref="ErrorCode"/>).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => (ErrorData as ResultError)?.ErrorCode
        ?? (IsError ? (SuccessData as IOperationResult)?.Code ?? FailureCode.UnknownError : null);

    /// <summary><see cref="Message"/>: the <see cref="ResultError.Message"/> when <see cref="ErrorData"/> is a <see cref="ResultError"/>, else null. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => (ErrorData as ResultError)?.Message;

    /// <summary>
    /// Inline payload. A plain passthrough - this record does not decide on its own whether a
    /// value is "too large," since doing that here would need an async disk write inside a
    /// property accessor, which isn't possible. Callers that might produce an oversized payload
    /// the result marshaller offloads oversized results centrally, so callers set this directly.
    /// </summary>
    public TSuccess? SuccessData
    {
        get; init;
    }

    /// <summary><see cref="IErrorItemsEnvelope.HasSuccessData"/>: true when <see cref="SuccessData"/> is present. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasSuccessData => SuccessData is not null;

    /// <summary>
    /// Server-side mark on a page the tool already cut to the inline budget, so the marshaller leaves it unchanged
    /// (see <see cref="PagingHints"/>, proposal_sequence_pager.md). Not serialized, like <see cref="Status"/>,
    /// <see cref="Code"/> and <see cref="Message"/>. Null on every other result.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public PagingHints? Paging
    {
        get; init;
    }

    private List<(string Name, object Payload)>? _detached;

    /// <summary>
    /// Payloads that belong in the result store, not in the wire text (proposal_side_stores_never_inline.md, slice 2), added by
    /// <see cref="Detach"/>. Not serialized, like <see cref="Paging"/>. In mode <c>on</c> the marshaller grafts each one into the tree
    /// at <c>successData.&lt;name&gt;</c>, stores the full tree as one Envelope and returns the text with that path moved out; in
    /// <c>off</c> and <c>passthrough</c> they are dropped. A <c>with</c> copy shares this list with the original.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<(string Name, object Payload)> Detached => _detached ?? [];

    /// <summary>
    /// Declares <paramref name="payload"/> (a list or a string) as stored, not inline, under <c>successData.&lt;name&gt;</c>.
    /// Throws <see cref="ArgumentException"/> for a bad name, a null payload, a dictionary or any other non-list, non-string value,
    /// or a name already detached on this result.
    /// </summary>
    public void Detach(string name, object payload)
    {
        DetachedPayloads.Validate(name, payload);
        if (_detached is not null && _detached.Exists(d => d.Name == name))
        {
            throw new ArgumentException($"A payload named '{name}' is already detached on this result.", nameof(name));
        }

        (_detached ??= []).Add((name, payload));
    }

    /// <summary>Error details. Null on success, and on a failure that only the payload reports.</summary>
    public ResultError? ErrorData
    {
        get; init;
    }

    /// <summary><see cref="IErrorItemsEnvelope.HasErrorData"/>: true when <see cref="ErrorData"/> is present. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasErrorData => ErrorData is not null;

    /// <summary>
    /// <see cref="Code"/> on the wire, only for a failure with no <see cref="ErrorData"/>, so the code is never sent
    /// twice. Omitted from JSON when null.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorCode => ErrorData is null ? Code : null;

    /// <summary>
    /// Typed advice for the caller, kept apart from SuccessData; null when none; serialized inline, never paged or stored;
    /// text must not embed absolute paths (WirePathRewriter leaves the <c>text</c> key verbatim).
    /// </summary>
    public IReadOnlyList<ResponseHint>? Hints
    {
        get; init;
    }

    /// <inheritdoc />
    public object WithAddedErrorItems(IReadOnlyList<OtherDataItem> items, Microsoft.Extensions.Logging.ILogger? logger = null)
    {
        if (items.Count == 0)
        {
            return this;
        }

        if (ErrorData is ResultError error)
        {
            return this with { ErrorData = error with { OtherData = OtherDataItem.Merge(error.OtherData?.ToList(), items) } };
        }

        if (ErrorData is null && SuccessData is IOtherDataResult payload)
        {
            return this with { SuccessData = (TSuccess)payload.WithOtherData(items) };
        }

        if (logger is not null)
        {
            Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(
                logger,
                "Dropped {Count} otherData item(s) from {Sources}: the result payload {PayloadType} cannot carry them.",
                items.Count,
                string.Join(", ", items.Select(i => i.Source).Distinct()),
                ((object?)ErrorData ?? SuccessData)?.GetType().Name ?? "(none)");
        }

        return this;
    }

    /// <summary><see cref="IErrorItemsEnvelope.UntypedSuccessData"/>. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public object? UntypedSuccessData => SuccessData;

    /// <summary><see cref="IErrorItemsEnvelope.ErrorTrace"/>. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public RoslynSentinel.Common.Resolution.ResolutionTrace? ErrorTrace => (ErrorData as ResultError)?.Trace;

    /// <inheritdoc />
    public object WithAddedHints(IReadOnlyList<ResponseHint> extra) => this with { Hints = [.. Hints ?? [], .. extra] };

    // Explicit, so it is not serialized.
    IReadOnlyList<object>? IErrorItemsEnvelope.StructuredDetail => ErrorData?.StructuredDetail;

    /// <inheritdoc />
    public object WithStructuredDetail(IReadOnlyList<object> detail) =>
        ErrorData is { } error ? this with
        {
            ErrorData = error with
            {
                StructuredDetail = detail
            }
        } : this;

    /// <summary>The facts of <see cref="SuccessData"/> when it has any, else the facts of <see cref="ErrorData"/>. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts =>
        (SuccessData as IHasFacts)?.Facts is { Count: > 0 } successFacts ? successFacts : (ErrorData as IHasFacts)?.Facts ?? [];

    /// <summary>True when there are additional pages beyond the current offset+limit window. Omitted from JSON when false.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasMoreData
    {
        get; init;
    }

    /// <summary>
    /// Offset to pass as <c>offset</c> on the next call to continue past this page. Null when no
    /// further rows remain or the tool does not page. Omitted from JSON when null.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? NextOffset
    {
        get; init;
    }

    /// <summary>Builds a successful result carrying <paramref name="data"/>.</summary>
    public static SentinelCallToolResult<TSuccess> Ok(TSuccess data) => new() { IsError = false, SuccessData = data };

    /// <summary>Builds a failed result carrying <paramref name="error"/>.</summary>
    public static SentinelCallToolResult<TSuccess> Fail(ResultError error) => new() { IsError = true, ErrorData = error };

    /// <summary>
    /// Builds a failed result carrying <paramref name="error"/>, and the result <paramref name="exception"/> carries
    /// (<see cref="SentinelException.CarriedResult"/>) as <see cref="SuccessData"/> when it is a <typeparamref name="TSuccess"/>.
    /// </summary>
    public static SentinelCallToolResult<TSuccess> Fail(ResultError error, Exception exception)
    {
        var failed = Fail(error);
        // NOTE: a carried result of another type is not sent; no production path carries one (2026-12-25).
        return (exception as SentinelException)?.CarriedResult is TSuccess carried ? failed with { SuccessData = carried } : failed;
    }
}

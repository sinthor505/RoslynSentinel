namespace RoslynSentinel.Common.Envelope;

/// <summary>
/// Metadata for a large result written to <c>.roslynsentinel/largeresults/largeresult_*.json</c>.
/// </summary>
// TODO: LargeResultInfo moves to Tools.Core in Phase 6d (plan_common_phase6d_delivery_move 6d.3)
public record LargeResultInfo
{
    public string ResultType
    {
        get; init;
    }
    public bool WrittenToFile
    {
        get; init;
    }
    public string ResultId
    {
        get; init;
    }
    public long SizeBytes
    {
        get; init;
    }
    public int TotalRecords
    {
        get; init;
    }
    public string? Message
    {
        get; init;
    }

    /// <summary>
    /// The cuts <see cref="ResultPager"/> made to fit this result inline, one per node (path, returned, total, unit,
    /// inferred). Authoritative for what was omitted; <see cref="TotalRecords"/> stays only for older readers. Null - and so
    /// omitted from the JSON - for every result type that is not an <c>Envelope</c>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<OmittedPart>? Omitted
    {
        get; init;
    }

    /// <summary>
    /// Sequence-paged results (proposal_sequence_pager.md): the number of units of the sequence on this response's page
    /// (records, or lines for a text sequence); <see cref="TotalRecords"/> is then the sequence total. Null - and so
    /// omitted from the JSON - for every other result.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Returned
    {
        get; init;
    }

    /// <summary>
    /// Sequence-paged results: the <c>offset</c> to pass to <c>GetLargeResult</c> for the next page. Null - and so omitted
    /// from the JSON - when there is no next page or the result is not sequence-paged.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? NextOffset
    {
        get; init;
    }

    /// <summary>
    /// Length of the full result's wire text in characters, the unit the inline budget is measured in (<see cref="SizeBytes"/>
    /// is the UTF-8 byte count of the same text). Null, so omitted, when the writer did not measure chars.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? SizeChars
    {
        get; init;
    }

    public LargeResultInfo(
    string resultType,
    bool writtenToFile,
    string resultId,
    long sizeBytes,
    int totalRecords,
    string? message = null
)
    {
        this.ResultType = resultType ?? throw new ArgumentNullException(nameof(resultType));
        this.WrittenToFile = writtenToFile;
        this.ResultId = resultId ?? throw new ArgumentNullException(nameof(resultId));
        this.SizeBytes = sizeBytes == 0 ? throw new ArgumentOutOfRangeException(nameof(sizeBytes)) : sizeBytes;
        this.TotalRecords = totalRecords < 0 ? throw new ArgumentOutOfRangeException(nameof(totalRecords)) : totalRecords;
        this.Message = message;
    }
}

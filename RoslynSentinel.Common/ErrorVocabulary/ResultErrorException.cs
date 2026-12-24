namespace RoslynSentinel.Common.ErrorVocabulary;

/// <summary>
/// Carries a finished <see cref="RoslynSentinel.Common.ResultContract.ResultError"/> to the wire unchanged. Throw it
/// when the error has already been built (code, message, structured detail, facts and trace), so the
/// exception-to-ResultError mappers return that instance as-is instead of rebuilding it from the message.
/// </summary>
public sealed class ResultErrorException : SentinelException, RoslynSentinel.Common.EngineHints.IHasFacts
{
    public ResultErrorException(RoslynSentinel.Common.ResultContract.ResultError error) : base(error.Message)
    {
        Error = error;
        base.Facts = error.Facts;
    }

    /// <summary>The finished error this exception carries to the wire.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public RoslynSentinel.Common.ResultContract.ResultError Error { get; }

    /// <summary>The carried error's facts.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public new IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts => Error.Facts;

    public override string ErrorCode => Error.ErrorCode;
}

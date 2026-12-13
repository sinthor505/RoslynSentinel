namespace RoslynSentinel.Common.ErrorVocabulary;

/// <summary>
/// Carries a finished <see cref="RoslynSentinel.Common.ResultError"/> to the wire unchanged. Throw it
/// when the error has already been built (code, message, structured detail, facts and trace), so the
/// exception-to-ResultError mappers return that instance as-is instead of rebuilding it from the message.
/// </summary>
public sealed class ResultErrorException : ToolException
{
    public ResultErrorException(RoslynSentinel.Common.ResultError error) : base(error.Message)
    {
        Error = error;
    }

    /// <summary>The finished error this exception carries to the wire.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public RoslynSentinel.Common.ResultError Error { get; }

    public override string ErrorCode => Error.ErrorCode;
}

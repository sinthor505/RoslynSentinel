using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Engines.Basic.Docs;

/// <summary>
/// A trailer scan, ID check or doc close that failed. <see cref="Outcome"/> tells the refusals apart without reading the message.
/// Nothing was written, unless the outcome is <see cref="DocumentationOutcome.WriteInterrupted"/>: then the message lists the steps that completed.
/// </summary>
public sealed class DocumentationRefusedException : EditRefusedException
{
    public DocumentationRefusedException(DocumentationOutcome outcome, string errorCode, string message, Exception? innerException = null)
        : base(errorCode, message, innerException)
    {
        Outcome = outcome;
    }

    /// <summary>What the operation ended with.</summary>
    public DocumentationOutcome Outcome
    {
        get;
    }
}

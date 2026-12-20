using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Basic;

/// <summary>One call site of a member being moved. <paramref name="Receiver"/> is a receiver expression and is set only on Valid rows.</summary>
public record PreviewCallSite(FilePathWrapper FilePath, int Line, string CallExpression, CallSiteStatus Status, string? BlockReason, string? Receiver, IReadOnlyList<string> Candidates)
{
    /// <summary>Appended to the BlockReason of a site that needs a new field of the destination type.</summary>
    public const string InitializeNewFieldSentence = "Initialize the new field with the same constructor arguments as the current receiver.";
}

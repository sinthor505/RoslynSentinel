using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Basic;

public record PreviewCallSite(FilePathWrapper FilePath, int Line, string CallExpression, CallSiteStatus Status, string? BlockReason, string? SuggestedFix, IReadOnlyList<string> Candidates);

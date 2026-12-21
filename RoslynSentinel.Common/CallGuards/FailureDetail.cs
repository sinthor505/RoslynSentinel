using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.OperationLedger;

namespace RoslynSentinel.Common.CallGuards;

/// <summary>Per-failure detail included inline in BatchResultSummary (capped at 10 when Failed>10).</summary>
public class FailureDetail
{
    public string FilePath { get; set; } = "";
    public string? MethodName
    {
        get; set;
    }
    public string Reason { get; set; } = "";
    /// <summary>"failed" | "rolledback" | "skipped"</summary>
    public ItemRecordOutcome Outcome { get; set; } = ItemRecordOutcome.Unset;
    /// <summary>Structured Roslyn diagnostics that caused the failure. Null when failure is not compiler-error-related.</summary>
    public List<DiagnosticInfo>? CompilerDiagnostics
    {
        get; set;
    }
}

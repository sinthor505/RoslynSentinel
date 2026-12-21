using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.OperationLedger;

namespace RoslynSentinel.Services.Advanced.Asyncify;

/// <summary>Canonical batch input -> used by all batch-first mutation tools.</summary>
public class BatchTargetInput
{
    public List<BatchTarget> Targets { get; set; } = new();
    public bool DryRun { get; set; } = false;
    public int MaxItems { get; set; } = 100;
}

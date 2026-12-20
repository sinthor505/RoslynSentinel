using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Advanced;

/// <summary>Builds typed arguments for a call to the DescribeScanDetectors tool.</summary>
public sealed class DescribeScanDetectorsCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "DescribeScanDetectors";
}

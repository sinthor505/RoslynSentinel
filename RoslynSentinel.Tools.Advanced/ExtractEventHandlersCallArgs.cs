using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Advanced;

/// <summary>Builds typed arguments for a call to the ExtractEventHandlers tool.</summary>
public sealed class ExtractEventHandlersCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ExtractEventHandlers";

    /// <summary>The <c>targets</c> argument, passed as its wire string (a JSON array).</summary>
    public static CallArg<ExtractEventHandlersCallArgs> Targets(string value) => new("targets", value);
}

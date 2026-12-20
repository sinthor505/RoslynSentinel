using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the AnalyzerRules tool.</summary>
public sealed class AnalyzerRulesCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "AnalyzerRules";

    /// <summary>The <c>action</c> argument.</summary>
    public static CallArg<AnalyzerRulesCallArgs> Action(AnalyzerRulesAction value) => new("action", value.ToString());

    /// <summary>The <c>enabled</c> argument, passed as its wire string (a JSON array of Key/Value pairs).</summary>
    public static CallArg<AnalyzerRulesCallArgs> Enabled(string value) => new("enabled", value);
}

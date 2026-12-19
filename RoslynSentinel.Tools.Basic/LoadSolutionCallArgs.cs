using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the LoadSolution tool.</summary>
public sealed class LoadSolutionCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "LoadSolution";

    /// <summary>The <c>solutionPath</c> argument.</summary>
    public static CallArg<LoadSolutionCallArgs> SolutionPath(string value) => new("solutionPath", value);

    /// <summary>The <c>forceReload</c> flag, set to true.</summary>
    public static CallArg<LoadSolutionCallArgs> ForceReload() => new("forceReload", "true");

    /// <summary>The <c>timeoutSeconds</c> argument, passed as its string form.</summary>
    public static CallArg<LoadSolutionCallArgs> TimeoutSeconds(string value) => new("timeoutSeconds", value);
}

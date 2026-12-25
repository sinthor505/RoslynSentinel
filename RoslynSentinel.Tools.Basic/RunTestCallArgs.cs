using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the RunTest tool.</summary>
public sealed class RunTestCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "RunTest";

    /// <summary>The <c>suite</c> argument, spelled as the enum's wire name.</summary>
    public static CallArg<RunTestCallArgs> Suite(TestSuite value) => new("suite", value.ToString());

    /// <summary>The <c>filter</c> argument.</summary>
    public static CallArg<RunTestCallArgs> Filter(string value) => new("filter", value);

    /// <summary>The <c>scope</c> argument, spelled as the enum's wire name.</summary>
    public static CallArg<RunTestCallArgs> Scope(ScopeLevel value) => new("scope", value.ToString());

    /// <summary>The <c>scopeName</c> argument.</summary>
    public static CallArg<RunTestCallArgs> ScopeName(string value) => new("scopeName", value);
}

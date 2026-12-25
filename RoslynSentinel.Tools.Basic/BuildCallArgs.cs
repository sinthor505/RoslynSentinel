using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the Build tool.</summary>
public sealed class BuildCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "Build";

    /// <summary>The <c>level</c> argument, spelled as the enum's wire name.</summary>
    public static CallArg<BuildCallArgs> Level(BuildVerifyLevel value) => new("level", value.ToString());

    /// <summary>The <c>scope</c> argument, spelled as the enum's wire name.</summary>
    public static CallArg<BuildCallArgs> Scope(ScopeLevel value) => new("scope", value.ToString());

    /// <summary>The <c>scopeName</c> argument.</summary>
    public static CallArg<BuildCallArgs> ScopeName(string value) => new("scopeName", value);
}

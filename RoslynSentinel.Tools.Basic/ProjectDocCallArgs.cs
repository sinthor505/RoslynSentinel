using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the ProjectDoc tool.</summary>
public sealed class ProjectDocCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ProjectDoc";

    /// <summary>The <c>action</c> argument, spelled as the enum's lowercase wire name.</summary>
    public static CallArg<ProjectDocCallArgs> Action(DocAction value) => new("action", value.ToString());

    /// <summary>The <c>docType</c> argument, spelled as the enum's wire name.</summary>
    public static CallArg<ProjectDocCallArgs> DocType(string value) => new("docType", value);
}

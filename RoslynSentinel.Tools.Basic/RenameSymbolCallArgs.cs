using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the RenameSymbol tool.</summary>
public sealed class RenameSymbolCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "RenameSymbol";

    /// <summary>The <c>projectName</c> argument.</summary>
    public static CallArg<RenameSymbolCallArgs> ProjectName(string value) => new("projectName", value);

    /// <summary>The <c>docCommentId</c> argument.</summary>
    public static CallArg<RenameSymbolCallArgs> DocCommentId(string value) => new("docCommentId", value);

    /// <summary>The <c>newName</c> argument.</summary>
    public static CallArg<RenameSymbolCallArgs> NewName(string value) => new("newName", value);
}

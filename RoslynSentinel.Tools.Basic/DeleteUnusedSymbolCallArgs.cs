using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the DeleteUnusedSymbol tool.</summary>
public sealed class DeleteUnusedSymbolCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "DeleteUnusedSymbol";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<DeleteUnusedSymbolCallArgs> FilePath(string value) => new("filePath", value);

    /// <summary>The <c>symbolName</c> argument.</summary>
    public static CallArg<DeleteUnusedSymbolCallArgs> SymbolName(string value) => new("symbolName", value);
}

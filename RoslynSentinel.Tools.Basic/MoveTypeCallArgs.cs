using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the MoveType tool.</summary>
// The MoveType tool is in Tools.Advanced; this class is here because Rendering does not reference Tools.Advanced.
public sealed class MoveTypeCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "MoveType";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<MoveTypeCallArgs> FilePath(string value) => new("filePath", value);

    /// <summary>The <c>typeName</c> argument.</summary>
    public static CallArg<MoveTypeCallArgs> TypeName(string value) => new("typeName", value);

    /// <summary>The <c>destination</c> argument, passed as its wire string (<c>ownFile</c> or <c>outerScope</c>).</summary>
    public static CallArg<MoveTypeCallArgs> Destination(string value) => new("destination", value);
}

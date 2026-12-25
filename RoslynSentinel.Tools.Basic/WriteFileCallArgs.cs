using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the WriteFile tool.</summary>
public sealed class WriteFileCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "WriteFile";

    /// <summary>The <c>operation</c> argument, spelled as the enum member name.</summary>
    public static CallArg<WriteFileCallArgs> Operation(WriteFileOperation value) => new("operation", value.ToString());

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<WriteFileCallArgs> FilePath(string value) => new("filePath", value);

    /// <summary>The <c>content</c> argument.</summary>
    public static CallArg<WriteFileCallArgs> Content(string value) => new("content", value);
}

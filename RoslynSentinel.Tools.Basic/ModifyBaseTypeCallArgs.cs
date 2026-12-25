using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the ModifyBaseType tool.</summary>
public sealed class ModifyBaseTypeCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ModifyBaseType";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<ModifyBaseTypeCallArgs> FilePath(string value) => new("filePath", value);

    /// <summary>The <c>typeName</c> argument.</summary>
    public static CallArg<ModifyBaseTypeCallArgs> TypeName(string value) => new("typeName", value);

    /// <summary>The <c>baseTypeName</c> argument.</summary>
    public static CallArg<ModifyBaseTypeCallArgs> BaseTypeName(string value) => new("baseTypeName", value);

    /// <summary>The <c>action</c> argument.</summary>
    public static CallArg<ModifyBaseTypeCallArgs> Action(AddRemoveAction value) => new("action", value.ToString());
}

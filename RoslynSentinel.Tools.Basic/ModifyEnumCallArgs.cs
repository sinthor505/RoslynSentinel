using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the ModifyEnum tool.</summary>
public sealed class ModifyEnumCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ModifyEnum";

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<ModifyEnumCallArgs> FilePath(string value) => new("filePath", value);

    /// <summary>The <c>enumName</c> argument.</summary>
    public static CallArg<ModifyEnumCallArgs> EnumName(string value) => new("enumName", value);

    /// <summary>The <c>values</c> argument: the complete final member list.</summary>
    public static CallArg<ModifyEnumCallArgs> Values(string value) => new("values", value);
}

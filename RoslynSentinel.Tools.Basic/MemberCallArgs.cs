using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the Member tool.</summary>
public sealed class MemberCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "Member";

    /// <summary>The <c>operation</c> argument, spelled as the enum member name.</summary>
    public static CallArg<MemberCallArgs> Operation(MemberAction value) => new("operation", value.ToString());

    /// <summary>The <c>filePath</c> argument.</summary>
    public static CallArg<MemberCallArgs> FilePath(string value) => new("filePath", value);

    /// <summary>The <c>containerName</c> argument.</summary>
    public static CallArg<MemberCallArgs> ContainerName(string value) => new("containerName", value);

    /// <summary>The <c>memberName</c> argument.</summary>
    public static CallArg<MemberCallArgs> MemberName(string value) => new("memberName", value);

    /// <summary>The <c>newMemberSource</c> argument.</summary>
    public static CallArg<MemberCallArgs> NewMemberSource(string value) => new("newMemberSource", value);

    /// <summary>The <c>preferredTarget</c> argument, spelled as the enum member name.</summary>
    public static CallArg<MemberCallArgs> PreferredTarget(PreferredTarget value) => new("preferredTarget", value.ToString());
}

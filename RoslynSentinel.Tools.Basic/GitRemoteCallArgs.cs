using RoslynSentinel.Git.Vocabulary;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the GitRemote tool.</summary>
public sealed class GitRemoteCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "GitRemote";

    /// <summary>The <c>operation</c> argument, spelled as the enum's lowercase wire name.</summary>
    public static CallArg<GitRemoteCallArgs> Operation(GitRemoteOperation value) => new("operation", value.ToString());

    /// <summary>The <c>action</c> argument, spelled as the enum's lowercase wire name.</summary>
    public static CallArg<GitRemoteCallArgs> Action(GitAction value) => new("action", value.ToString());

    /// <summary>The <c>tagName</c> argument.</summary>
    public static CallArg<GitRemoteCallArgs> TagName(string value) => new("tagName", value);

    /// <summary>The <c>ref</c> argument.</summary>
    public static CallArg<GitRemoteCallArgs> Ref(string value) => new("ref", value);

    /// <summary>The <c>worktreePath</c> argument.</summary>
    public static CallArg<GitRemoteCallArgs> WorktreePath(string value) => new("worktreePath", value);

    /// <summary>The <c>configKey</c> argument.</summary>
    public static CallArg<GitRemoteCallArgs> ConfigKey(string value) => new("configKey", value);

    /// <summary>The <c>configValue</c> argument.</summary>
    public static CallArg<GitRemoteCallArgs> ConfigValue(string value) => new("configValue", value);

    /// <summary>The <c>discardUncommittedChanges</c> flag, set to true.</summary>
    public static CallArg<GitRemoteCallArgs> DiscardUncommittedChanges() => new("discardUncommittedChanges", "true");

    /// <summary>The <c>branchName</c> argument.</summary>
    public static CallArg<GitRemoteCallArgs> BranchName(string value) => new("branchName", value);

    /// <summary>The <c>deleteBranch</c> flag, set to true.</summary>
    public static CallArg<GitRemoteCallArgs> DeleteBranch() => new("deleteBranch", "true");
}

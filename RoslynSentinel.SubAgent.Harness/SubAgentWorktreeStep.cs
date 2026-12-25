using RoslynSentinel.Git.Worktrees;

namespace RoslynSentinel.SubAgent.Harness;

/// <summary>
/// The single pseudo-step a SubAgentTool run hands to <see cref="GitWorktreeManager"/>, which is keyed by
/// a step file name. Its only job is to fix the worktree's folder name (<c>&lt;runDir&gt;/subagent/Worktree</c>).
/// </summary>
public sealed class SubAgentWorktreeStep : IWorktreeStep
{
    /// <summary>Folder name (without extension) holding Worktree, Logs and Build under the run directory.</summary>
    public const string FolderName = "subagent";

    /// <summary>Shared instance; the step carries no state.</summary>
    public static SubAgentWorktreeStep Instance { get; } = new();

    public string FileName => FolderName + ".md";
}

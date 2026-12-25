using System.Text.Json.Serialization;

namespace RoslynSentinel.Git.Vocabulary;

/// <summary>
/// Action for the tag, stash, worktree and config operations. Required for those four operations (no default),
/// so a destructive action can never be reached by omission. Each member lists the operation(s) that use it.
/// get, set and unset are declared last so the numeric values of the earlier members do not change.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitAction
{
    /// <summary>List entries. Used by tag, stash and worktree.</summary>
    list,

    /// <summary>Create a tag. Used by tag.</summary>
    create,

    /// <summary>Delete a local tag. Used by tag.</summary>
    delete,

    /// <summary>Stash the working tree changes. Used by stash.</summary>
    push,

    /// <summary>Apply a stash entry and drop it on success. Used by stash.</summary>
    pop,

    /// <summary>Apply a stash entry and keep it. Used by stash.</summary>
    apply,

    /// <summary>Add a worktree. Used by worktree.</summary>
    add,

    /// <summary>Remove a worktree. Used by worktree.</summary>
    remove,

    /// <summary>Read one git config value. Used by config.</summary>
    get,

    /// <summary>Set one allowlisted git config key in the repository's local config. Used by config.</summary>
    set,

    /// <summary>Remove one allowlisted git config key from the repository's local config. Used by config.</summary>
    unset
}

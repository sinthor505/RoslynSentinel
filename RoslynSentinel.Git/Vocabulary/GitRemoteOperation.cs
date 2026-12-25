using System.Text.Json.Serialization;

namespace RoslynSentinel.Git.Vocabulary;

/// <summary>
/// Branch, remote and ref-management operations, kept apart from the everyday git operations
/// so the always-loaded schema stays small.
/// config is declared last so the numeric values of the earlier members do not change.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitRemoteOperation
{
    branch,
    checkout,
    push,
    fetch,
    pull,
    tag,
    stash,
    worktree,

    /// <summary>Read, set or unset one git config value (action get, set or unset). get reads any key except credential-bearing ones; set and unset write only an allowlisted set of keys in the repository's local config.</summary>
    config
}

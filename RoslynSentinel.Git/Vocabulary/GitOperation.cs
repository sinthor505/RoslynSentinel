using System.Text.Json.Serialization;

namespace RoslynSentinel.Git.Vocabulary;

// ── Git ───────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitOperation
{
    status,
    log,
    diff,
    show,
    stage,
    add,
    unstage,
    commit,
    revert,
    reset,
    abort,
    hunks
}

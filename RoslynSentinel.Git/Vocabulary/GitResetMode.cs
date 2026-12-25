using System.Text.Json.Serialization;

namespace RoslynSentinel.Git.Vocabulary;

// Added by AddTopLevelType (expected - used for diagnostics)
/// <summary>
/// How far a <c>reset</c> operation unwinds history. Deliberately excludes <c>hard</c> -- that mode
/// discards working-tree changes irrecoverably, matching <c>UnstageAsync</c>'s existing precedent of
/// never exposing a destructive git mode.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitResetMode
{
    /// <summary>Move HEAD/branch only; the index and working tree are untouched, so everything the moved-past commit(s) changed reappears as staged. (git reset --soft)</summary>
    soft,

    /// <summary>Move HEAD/branch and reset the index to match, but leave the working tree untouched, so those changes reappear as unstaged modifications. (git reset --mixed)</summary>
    mixed
}

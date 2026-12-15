using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.Basic;

/// <summary>Why one name of a Member(remove, memberNames) set stopped the whole removal.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MemberRemovalCause>))]
public enum MemberRemovalCause
{
    /// <summary>The file (and container, when given) declares nothing of that name.</summary>
    NotFound,

    /// <summary>Several declarations match; a set cannot select one of them.</summary>
    Ambiguous,

    /// <summary>A type, enum member or local function, which a set does not remove.</summary>
    UnsupportedShape,

    /// <summary>Used from outside the set.</summary>
    Referenced,

    /// <summary>Implemented or overridden outside the set.</summary>
    Implemented,
}

/// <summary>One row of errorData.structuredDetail on a refused Member(remove, memberNames).</summary>
/// <param name="MemberName">The requested name.</param>
/// <param name="Cause">Why it stopped the removal.</param>
/// <param name="FilePath">The file of the declaration, usage or implementation; null for a name that resolved to nothing.</param>
/// <param name="Line">1-based line in that file; null with a null FilePath.</param>
public sealed record MemberRemovalBlocker(string MemberName, MemberRemovalCause Cause, string? FilePath = null, int? Line = null);

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Engines.Core.NotFound;

/// <summary>The situation a <see cref="TargetNotFoundHint"/> reports. Names are situations, not wording.</summary>
public enum TargetNotFoundHintKey
{
    /// <summary>The missing target is a symbol.</summary>
    Symbol,

    /// <summary>The missing target is a file.</summary>
    File,

    /// <summary>The missing target is a git ref, commit or path.</summary>
    GitTarget,

    /// <summary>The missing target is of another kind.</summary>
    Other,
}

/// <summary>A fallback fact about a missing target of any kind; rendered only when no more specific fact of the call rendered a hint.</summary>
/// <param name="Key">The situation reported.</param>
/// <param name="MissingTargetKind">The kind of target that was not found, as the not-found exception names it.</param>
/// <param name="MissingTargetName">The name of the target that was not found, when one is known.</param>
public sealed record TargetNotFoundHint(TargetNotFoundHintKey Key, string? MissingTargetKind, string? MissingTargetName) : IFallbackHint
{
    /// <inheritdoc />
    public bool IsFallback { get; init; } = true;

    /// <summary>Builds the fact from the target kind and name a not-found exception carries.</summary>
    /// <param name="missingTargetKind">The kind of target that was not found.</param>
    /// <param name="missingTargetName">The name of the target that was not found, when known.</param>
    /// <returns>The fact with its key chosen from the kind.</returns>
    public static TargetNotFoundHint From(string missingTargetKind, string? missingTargetName)
    {
        // GitTarget is also a member of SymbolKinds, so it is checked first.
        TargetNotFoundHintKey key =
            string.Equals(missingTargetKind, MissingTargetKinds.GitTarget, StringComparison.OrdinalIgnoreCase) ? TargetNotFoundHintKey.GitTarget
            : MissingTargetKinds.SymbolKinds.Contains(missingTargetKind) ? TargetNotFoundHintKey.Symbol
            : MissingTargetKinds.FileKinds.Contains(missingTargetKind) ? TargetNotFoundHintKey.File
            : TargetNotFoundHintKey.Other;
        return new TargetNotFoundHint(key, missingTargetKind, missingTargetName);
    }
}

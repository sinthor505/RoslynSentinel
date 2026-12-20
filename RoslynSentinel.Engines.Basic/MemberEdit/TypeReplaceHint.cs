using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Basic.MemberEdit;

/// <summary>How the text of a type declaration is addressed for replacement.</summary>
public enum TypeReplaceHintKey
{
    /// <summary>The declaration is one line: its own text, pinned by its line number.</summary>
    SingleLine,

    /// <summary>The declaration spans several lines: addressed by its first and last line text.</summary>
    Range,
}

/// <summary>A type declaration that has to be replaced as text.</summary>
/// <param name="Key">How the declaration is addressed.</param>
/// <param name="FilePath">The file that holds the declaration.</param>
/// <param name="MatchLine">The declaration's first line, 1-based.</param>
/// <param name="OldContent">The declaration's text; set for <see cref="TypeReplaceHintKey.SingleLine"/>.</param>
/// <param name="FirstLineText">The first line text; set for <see cref="TypeReplaceHintKey.Range"/>.</param>
/// <param name="LastLineText">The last line text; set for <see cref="TypeReplaceHintKey.Range"/>.</param>
public sealed record TypeReplaceHint(
    TypeReplaceHintKey Key,
    string FilePath,
    int MatchLine,
    string? OldContent,
    string? FirstLineText,
    string? LastLineText) : IEngineHint;

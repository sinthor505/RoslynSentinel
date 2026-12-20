using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Basic.MemberMove;

/// <summary>
/// An engine fact: the named member can be made internal so that other types can call it.
/// The Rendering layer renders it into that call; the fact itself carries no wording.
/// </summary>
/// <param name="FilePath">The file that declares the member.</param>
/// <param name="Name">The member's name.</param>
public sealed record AccessibilityChangeHint(string FilePath, string Name) : IEngineHint;

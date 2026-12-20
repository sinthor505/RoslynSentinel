using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Basic.MemberMove;

/// <summary>
/// An engine fact: the whole type can be moved into its own file.
/// The Rendering layer renders it into that call; the fact itself carries no wording.
/// </summary>
/// <param name="FilePath">The file that declares the type.</param>
/// <param name="TypeName">The type's name.</param>
public sealed record TypeMoveHint(string FilePath, string TypeName) : IEngineHint;

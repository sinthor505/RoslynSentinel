using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// A service fact: the file's name can be synchronized with the type it declares.
/// The Rendering layer renders it into that call; the fact itself carries no wording.
/// </summary>
/// <param name="FilePath">The file whose name can be synchronized.</param>
/// <param name="TypeName">The top-level type the file is to be named after; picks it when the file declares several.</param>
public sealed record TypeFileSyncHint(string FilePath, string TypeName) : IEngineHint;

using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// A service fact: the file's name can be synchronized with the type it declares.
/// The Rendering layer renders it into that call; the fact itself carries no wording.
/// </summary>
/// <param name="FilePath">The file whose name can be synchronized.</param>
// TODO: carries no type name, so SyncTypeAndFilename refuses the rendered call on a file with several top-level types.
public sealed record TypeFileSyncHint(string FilePath) : IEngineHint;

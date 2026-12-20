using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// A service fact: the callers of a class's forwarders can be retargeted and the forwarders removed.
/// The Rendering layer renders it into that call; the fact itself carries no wording.
/// </summary>
/// <param name="FilePath">The file that declares the class.</param>
/// <param name="ClassName">The class that holds the forwarders.</param>
public sealed record ForwarderRetargetHint(string FilePath, string ClassName) : IEngineHint;

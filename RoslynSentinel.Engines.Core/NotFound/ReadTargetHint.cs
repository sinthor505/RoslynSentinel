using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.NotFound;

/// <summary>
/// An engine fact: the caller can read this file, member or line range with a ReadFile call.
/// The Rendering layer renders it into that call; the fact itself carries no wording.
/// </summary>
/// <param name="FilePath">The file to read.</param>
/// <param name="MemberName">The member to read, when the target is one member.</param>
/// <param name="ContainerName">The type that holds <paramref name="MemberName"/>, when it needs disambiguating.</param>
/// <param name="StartLine">The first line to read, when the target is a line range.</param>
/// <param name="EndLine">The last line to read, when the target is a line range.</param>
public sealed record ReadTargetHint(string FilePath, string? MemberName = null, string? ContainerName = null, int? StartLine = null, int? EndLine = null) : IEngineHint;

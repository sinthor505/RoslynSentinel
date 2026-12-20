using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Basic.MemberEdit;

/// <summary>The change concerns an enum's member list, which is edited as a whole.</summary>
/// <param name="FilePath">The file that declares the enum.</param>
/// <param name="EnumName">The enum's name.</param>
public sealed record EnumEditHint(string FilePath, string EnumName) : IEngineHint;

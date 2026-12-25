using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>A fact: an applied change can be reverted.</summary>
/// <param name="ChangeId">Id of the applied change.</param>
public sealed record UndoChangeHint(string ChangeId) : IEngineHint;

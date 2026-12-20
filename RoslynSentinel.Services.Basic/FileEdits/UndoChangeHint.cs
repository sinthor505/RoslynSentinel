using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>A fact: an applied change can be reverted.</summary>
/// <param name="ChangeId">Id of the applied change.</param>
public sealed record UndoChangeHint(string ChangeId) : IEngineHint;

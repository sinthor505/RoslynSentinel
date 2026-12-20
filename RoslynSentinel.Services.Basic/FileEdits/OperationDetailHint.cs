using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>A fact: the recorded operation shows which files a change touched.</summary>
/// <param name="ChangeId">Id of the recorded change.</param>
public sealed record OperationDetailHint(string ChangeId) : IEngineHint;

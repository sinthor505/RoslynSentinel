using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>A fact: the refused edit needs changes in further files, which have to be made in the same call.</summary>
public sealed record BatchEditHint : IEngineHint;

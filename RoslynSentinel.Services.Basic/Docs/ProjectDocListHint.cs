using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.Docs;

/// <summary>A service fact: the documents of one category can be listed.</summary>
/// <param name="DocType">The document category, spelled as its wire name.</param>
public sealed record ProjectDocListHint(string DocType) : IEngineHint;

using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>A fact: an edit found its file empty, so no existing text can be matched and the content has to be written whole.</summary>
/// <param name="FilePath">The empty file.</param>
public sealed record EmptyFileHint(string FilePath) : IEngineHint;

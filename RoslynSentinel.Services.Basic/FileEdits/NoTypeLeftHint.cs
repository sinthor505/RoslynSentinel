using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>A fact: a refused edit would have left a .cs file without any type declaration.</summary>
/// <param name="FilePath">The file the edit targeted.</param>
/// <param name="TypeNames">Names of the top-level types the file declares; empty when it declares only delegates or global statements.</param>
public sealed record NoTypeLeftHint(string FilePath, IReadOnlyList<string> TypeNames) : IEngineHint;

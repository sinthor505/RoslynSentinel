using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>A fact: a file that was to be created already exists, so it is changed by editing it.</summary>
/// <param name="FilePath">The existing file.</param>
public sealed record ExistingFileEditHint(string FilePath) : IEngineHint;

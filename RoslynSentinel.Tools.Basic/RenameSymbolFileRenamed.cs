namespace RoslynSentinel.Tools.Basic;

// A top-level type's file is renamed together with the type (paths relative to the solution root where one is loaded).
public sealed record RenameSymbolFileRenamed(string From, string To);

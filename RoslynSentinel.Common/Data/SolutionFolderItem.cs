namespace RoslynSentinel.Common.Data;

/// <summary>One solution-folder item: a path relative to the solution root plus the name of the enclosing solution folder.</summary>
public sealed record SolutionFolderItem(string RelativePath, string SolutionFolder);

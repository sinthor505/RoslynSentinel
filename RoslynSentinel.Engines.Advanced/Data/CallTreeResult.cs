using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Advanced.Data;

/// <summary>A method's call tree as indented text, one "- ReturnType Container.Method()" line per node.</summary>
public record CallTreeResult(FilePathWrapper FilePath, string Tree) : IOperationSuccess;

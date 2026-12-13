using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Basic.Data;

public record VariableAccess(
    FilePathWrapper FilePath,
    int Line,
    int Column,
    string AccessKind,
    string ContextStack,
    bool IsInLoop,
    bool IsInConditional
);

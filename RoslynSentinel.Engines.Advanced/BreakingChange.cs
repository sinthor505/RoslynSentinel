namespace RoslynSentinel.Engines.Advanced;

public record BreakingChange(string ChangeKind, string Description, string AffectedMember, string? FilePath, int Line);

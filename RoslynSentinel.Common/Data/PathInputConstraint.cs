namespace RoslynSentinel.Common.Data;

public record PathInputConstraint(
    string ParameterName,
    string ConstraintDescription,
    string? SuggestedValue);

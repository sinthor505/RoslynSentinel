namespace RoslynSentinel.Engines.Advanced.Data;

public record PathInputConstraint(
    string ParameterName,
    string ConstraintDescription,
    string? SuggestedValue);

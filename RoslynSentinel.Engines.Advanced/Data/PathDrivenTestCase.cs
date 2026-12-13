namespace RoslynSentinel.Engines.Advanced.Data;

public record PathDrivenTestCase(
    string TestMethodName,
    string ScenarioDescription,
    List<PathInputConstraint> InputConstraints,
    string ExpectedOutcome,
    string ArrangeCode,
    string ActCode,
    string AssertCode,
    string? Notes = null);

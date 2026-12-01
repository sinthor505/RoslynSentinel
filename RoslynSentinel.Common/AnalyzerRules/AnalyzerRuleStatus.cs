namespace RoslynSentinel.Common.AnalyzerRules;

/// <summary>One analyzer rule with its category, description and current enabled state.</summary>
public sealed record AnalyzerRuleStatus(string Name, AnalyzerRuleCategory Category, string Description, bool Enabled);

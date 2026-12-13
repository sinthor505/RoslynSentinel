using System.Text.Json.Serialization;

using RoslynSentinel.Common.AnalyzerRules;

namespace RoslynSentinel.Services.Advanced.Scan;

// Rules is null in the static table; DescribeScanDetectors fills it for a detector that has gating analyzer rules (ScanDetectorRuleMap).
internal sealed record ScanDescriptor(DetectorId Id, string Domain, string ScopeHint, string Description, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<AnalyzerRuleStatus>? Rules = null);

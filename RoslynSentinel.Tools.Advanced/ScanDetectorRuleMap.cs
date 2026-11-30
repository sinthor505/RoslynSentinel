namespace RoslynSentinel.Tools.Advanced;

/// <summary>
/// Which analyzer rules (AnalyzerRuleCatalog names) gate each RunScanDetector detector. A detector is listed only when
/// the engine method it calls checks SentinelConfiguration.IsRuleEnabled; an unlisted detector has no gate. One rule
/// maps to several detectors when they share an engine method, and structural_smells maps to every rule its engine
/// method checks. ScanDetectorRuleMapTests holds the expected table and the catalog check.
/// </summary>
public static class ScanDetectorRuleMap
{
    private static readonly IReadOnlyList<string> NoRules = [];

    private static readonly IReadOnlyDictionary<ScanTools.DetectorId, IReadOnlyList<string>> RulesByDetector = new Dictionary<ScanTools.DetectorId, IReadOnlyList<string>>
    {
        // AntiPatternEngine gates
        [ScanTools.DetectorId.long_parameter_list] = ["LongParameterLists"],
        [ScanTools.DetectorId.large_types] = ["LargeTypes"],
        [ScanTools.DetectorId.large_methods] = ["LargeMethods"],
        [ScanTools.DetectorId.duplicate_methods] = ["DuplicateMethods"],
        [ScanTools.DetectorId.interface_extraction_candidates] = ["InterfaceExtractionCandidates"],
        [ScanTools.DetectorId.semaphore_usage] = ["SemaphoreLeaks"],
        [ScanTools.DetectorId.mismatched_await] = ["MismatchedAwait"],
        [ScanTools.DetectorId.empty_catch_blocks] = ["EmptyCatchBlocks"],
        [ScanTools.DetectorId.large_switch_statements] = ["LargeSwitchStatements"],
        [ScanTools.DetectorId.redundant_cast] = ["RedundantCasts"],
        [ScanTools.DetectorId.reflection_usage] = ["ReflectionUsage"],
        [ScanTools.DetectorId.possible_deadlocks] = ["Deadlocks"],
        // DeadCodeEngine gates
        [ScanTools.DetectorId.uninstantiated_types] = ["UninstantiatedTypes"],
        [ScanTools.DetectorId.unused_interfaces] = ["UnusedInterfaces"],
        // PerformanceEngine gates
        [ScanTools.DetectorId.resource_disposal] = ["ResourceDisposal"],
        [ScanTools.DetectorId.inefficient_string_comparisons] = ["InefficientStringComparison"],
        [ScanTools.DetectorId.boxing_allocations] = ["BoxingAllocation"],
        // ResourceSafetyEngine gate
        [ScanTools.DetectorId.memory_leaks] = ["MemoryLeaks"],
        // ProjectStructureEngine.FindStructuralSmellsAsync gates (the detector runs it with the All filter)
        [ScanTools.DetectorId.structural_smells] =
        [
            "MultiTypeFile",
            "NameMismatch",
            "UnboundNameof",
            "ModernGuardClauses",
            "RedundantTypeSpecification",
            "VerbositySmells",
            "ThreadSafety",
            "TimeAbstraction",
        ],
    };

    /// <summary>Every detector that has at least one gating rule.</summary>
    public static IReadOnlyCollection<ScanTools.DetectorId> MappedDetectors => RulesByDetector.Keys.ToList();

    /// <summary>The analyzer rule names that gate the detector; empty when the detector has no gate.</summary>
    public static IReadOnlyList<string> RulesFor(ScanTools.DetectorId detector)
    {
        return RulesByDetector.TryGetValue(detector, out var rules) ? rules : NoRules;
    }
}

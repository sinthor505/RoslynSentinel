namespace RoslynSentinel.Services.Advanced.Scan;

/// <summary>
/// Which analyzer rules (AnalyzerRuleCatalog names) gate each RunScanDetector detector. A detector is listed only when
/// the engine method it calls checks SentinelConfiguration.IsRuleEnabled; an unlisted detector has no gate. One rule
/// maps to several detectors when they share an engine method, and structural_smells maps to every rule its engine
/// method checks. ScanDetectorRuleMapTests holds the expected table and the catalog check.
/// </summary>
public static class ScanDetectorRuleMap
{
    private static readonly IReadOnlyList<string> NoRules = [];

    private static readonly IReadOnlyDictionary<DetectorId, IReadOnlyList<string>> RulesByDetector = new Dictionary<DetectorId, IReadOnlyList<string>>
    {
        // AntiPatternEngine gates
        [DetectorId.long_parameter_list] = ["LongParameterLists"],
        [DetectorId.large_types] = ["LargeTypes"],
        [DetectorId.large_methods] = ["LargeMethods"],
        [DetectorId.duplicate_methods] = ["DuplicateMethods"],
        [DetectorId.interface_extraction_candidates] = ["InterfaceExtractionCandidates"],
        [DetectorId.semaphore_usage] = ["SemaphoreLeaks"],
        [DetectorId.mismatched_await] = ["MismatchedAwait"],
        [DetectorId.empty_catch_blocks] = ["EmptyCatchBlocks"],
        [DetectorId.large_switch_statements] = ["LargeSwitchStatements"],
        [DetectorId.redundant_cast] = ["RedundantCasts"],
        [DetectorId.reflection_usage] = ["ReflectionUsage"],
        [DetectorId.possible_deadlocks] = ["Deadlocks"],
        // DeadCodeEngine gates
        [DetectorId.uninstantiated_types] = ["UninstantiatedTypes"],
        [DetectorId.unused_interfaces] = ["UnusedInterfaces"],
        // PerformanceEngine gates
        [DetectorId.resource_disposal] = ["ResourceDisposal"],
        [DetectorId.inefficient_string_comparisons] = ["InefficientStringComparison"],
        [DetectorId.boxing_allocations] = ["BoxingAllocation"],
        // ResourceSafetyEngine gate
        [DetectorId.memory_leaks] = ["MemoryLeaks"],
        // ProjectStructureEngine.FindStructuralSmellsAsync gates (the detector runs it with the All filter)
        [DetectorId.structural_smells] =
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
    public static IReadOnlyCollection<DetectorId> MappedDetectors => RulesByDetector.Keys.ToList();

    /// <summary>The analyzer rule names that gate the detector; empty when the detector has no gate.</summary>
    public static IReadOnlyList<string> RulesFor(DetectorId detector)
    {
        return RulesByDetector.TryGetValue(detector, out var rules) ? rules : NoRules;
    }
}

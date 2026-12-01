using System.Text.Json.Serialization;

namespace RoslynSentinel.Common.AnalyzerRules;

/// <summary>The family an analyzer rule belongs to.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AnalyzerRuleCategory
{
    Structure,
    AntiPattern,
    DeadCode,
    Performance,
    Safety,
}

/// <summary>One analyzer rule: its stable name, category and a one-line description.</summary>
public sealed record AnalyzerRule(string Name, AnalyzerRuleCategory Category, string Description);

/// <summary>
/// Static catalog of the analyzer rules. Pure data plus a case-sensitive name lookup; the order of
/// <see cref="All"/> is the order rules are listed in.
/// </summary>
public static class AnalyzerRuleCatalog
{
    public static readonly IReadOnlyList<AnalyzerRule> All = new AnalyzerRule[]
    {
        new("LargeTypes", AnalyzerRuleCategory.Structure, "Types whose size exceeds the configured member or line threshold"),
        new("LargeMethods", AnalyzerRuleCategory.Structure, "Methods whose body length exceeds the configured threshold"),
        new("LargeSwitchStatements", AnalyzerRuleCategory.Structure, "Switch statements with many cases that should be split or table-driven"),
        new("LongParameterLists", AnalyzerRuleCategory.Structure, "Methods or constructors with too many parameters to call readably"),
        new("MultiTypeFile", AnalyzerRuleCategory.Structure, "A file that declares more than one top-level type"),
        new("NameMismatch", AnalyzerRuleCategory.Structure, "Type name differs from the file name that declares it"),
        new("InterfaceExtractionCandidates", AnalyzerRuleCategory.Structure, "Classes whose public surface could be exposed through an interface"),
        new("VerbositySmells", AnalyzerRuleCategory.Structure, "Verbose idioms, such as empty-array and null-check patterns, with simpler forms"),
        new("RedundantTypeSpecification", AnalyzerRuleCategory.Structure, "Explicit type arguments or declarations the compiler can infer"),
        new("UnboundNameof", AnalyzerRuleCategory.Structure, "nameof expressions that reference an unbound or unresolved name"),
        new("ModernGuardClauses", AnalyzerRuleCategory.Structure, "Guard clauses that could use modern throw helpers or pattern forms"),
        new("MismatchedAwait", AnalyzerRuleCategory.AntiPattern, "Async calls whose result is not awaited or is awaited inconsistently"),
        new("EmptyCatchBlocks", AnalyzerRuleCategory.AntiPattern, "catch blocks that swallow exceptions without handling or logging them"),
        new("RedundantCasts", AnalyzerRuleCategory.AntiPattern, "Casts that do not change the expression type and can be removed"),
        new("ReflectionUsage", AnalyzerRuleCategory.AntiPattern, "Reflection calls that bypass compile-time checking"),
        new("Deadlocks", AnalyzerRuleCategory.AntiPattern, "Blocking on async work with Result or Wait that can deadlock a sync context"),
        new("AsyncVoidUsage", AnalyzerRuleCategory.AntiPattern, "async void methods whose exceptions callers cannot observe"),
        new("ThreadSafety", AnalyzerRuleCategory.AntiPattern, "Shared mutable state accessed from several threads without synchronization"),
        new("DuplicateMethods", AnalyzerRuleCategory.AntiPattern, "Methods with identical or near-identical bodies that could be consolidated"),
        new("TimeAbstraction", AnalyzerRuleCategory.AntiPattern, "Direct DateTime or clock use where TimeProvider should be injected"),
        new("UnusedInterfaces", AnalyzerRuleCategory.DeadCode, "Interfaces declared but never implemented or referenced"),
        new("UninstantiatedTypes", AnalyzerRuleCategory.DeadCode, "Types declared but never constructed or referenced"),
        new("InefficientStringComparison", AnalyzerRuleCategory.Performance, "String comparisons that use culture-sensitive or allocating forms"),
        new("BoxingAllocation", AnalyzerRuleCategory.Performance, "Value types boxed to object or interface, causing avoidable allocations"),
        new("SemaphoreLeaks", AnalyzerRuleCategory.Safety, "SemaphoreSlim acquired without a matching release on every path"),
        new("ResourceDisposal", AnalyzerRuleCategory.Safety, "IDisposable instances created without Dispose or a using declaration"),
        new("MemoryLeaks", AnalyzerRuleCategory.Safety, "Event handlers or static references that keep objects alive unintentionally"),
    };

    private static readonly HashSet<string> KnownNames = new(All.Select(rule => rule.Name), StringComparer.Ordinal);

    /// <summary>True when <paramref name="name"/> is exactly (ordinal, case-sensitive) the name of a rule in <see cref="All"/>.</summary>
    public static bool IsKnown(string name)
    {
        return !string.IsNullOrEmpty(name) && KnownNames.Contains(name);
    }
}

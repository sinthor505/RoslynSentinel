using System.ComponentModel;
using System.Text;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Advanced.Data;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Advanced;

[McpServerToolType]
public class ScanTools
{
    private readonly ResourceSafetyEngine _resourceSafetyEngine;
    private readonly SecurityEngine _securityEngine;
    private readonly AntiPatternEngine _antiPatternEngine;
    private readonly AsyncAnalysisEngine _asyncSafetyEngine;
    private readonly ThreadSafetyEngine _threadSafetyEngine;
    private readonly ControlFlowEngine _controlFlowEngine;
    private readonly PerformanceEngine _performanceEngine;
    private readonly DeadCodeEngine _deadCodeEngine;
    private readonly SolutionStructureEngine _solutionStructureEngine;
    private readonly DependencyInjectionEngine _dependencyInjectionEngine;
    private readonly MetricsEngine _metricsEngine;
    private readonly CloneDetectionEngine _cloneDetectionEngine;
    private readonly DiscoveryEngine _discoveryEngine;
    private readonly StackOverflowEngine _stackOverflowEngine;
    private readonly CodeStyleEngine _codeStyleEngine;
    private readonly CodeStyleAnalysisEngine _codeStyleAnalysisEngine;
    private readonly BasicRefactoringEngine _refactoringEngine;
    private readonly SymbolNavigationEngine _symbolNavigationEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger<ScanTools> _logger;
    // The shared singleton the engines read, so a rule update through AnalyzerRules is seen here too. The fallback only
    // applies to a hand-built ScanTools: a private default instance would ignore runtime updates, as in the engines' own ctors.
    private readonly SentinelConfiguration _config;
    public ScanTools(SecurityEngine securityEngine, AntiPatternEngine antiPatternEngine, AsyncAnalysisEngine asyncSafetyEngine, ThreadSafetyEngine threadSafetyEngine, ControlFlowEngine controlFlowEngine, PerformanceEngine performanceEngine, DeadCodeEngine deadCodeEngine, SolutionStructureEngine solutionStructureEngine, DependencyInjectionEngine dependencyInjectionEngine, MetricsEngine metricsEngine, CloneDetectionEngine cloneDetectionEngine, DiscoveryEngine discoveryEngine, StackOverflowEngine stackOverflowEngine, CodeStyleEngine codeStyleEngine, CodeStyleAnalysisEngine codeStyleAnalysisEngine, BasicRefactoringEngine refactoringEngine, SymbolNavigationEngine symbolNavigationEngine, IWorkspaceManager workspaceManager, ResourceSafetyEngine resourceSafetyEngine, ILogger<ScanTools> logger, SentinelConfiguration? config = null)
    {
        _securityEngine = securityEngine;
        _antiPatternEngine = antiPatternEngine;
        _asyncSafetyEngine = asyncSafetyEngine;
        _threadSafetyEngine = threadSafetyEngine;
        _controlFlowEngine = controlFlowEngine;
        _performanceEngine = performanceEngine;
        _deadCodeEngine = deadCodeEngine;
        _solutionStructureEngine = solutionStructureEngine;
        _dependencyInjectionEngine = dependencyInjectionEngine;
        _metricsEngine = metricsEngine;
        _cloneDetectionEngine = cloneDetectionEngine;
        _discoveryEngine = discoveryEngine;
        _stackOverflowEngine = stackOverflowEngine;
        _codeStyleEngine = codeStyleEngine;
        _codeStyleAnalysisEngine = codeStyleAnalysisEngine;
        _refactoringEngine = refactoringEngine;
        _symbolNavigationEngine = symbolNavigationEngine;
        _workspaceManager = workspaceManager;
        _logger = logger;
        _resourceSafetyEngine = resourceSafetyEngine;
        _config = config ?? new SentinelConfiguration();
    }

    [McpServerTool(Name = "RunScanDetector")]
    [Produces(DataTag.ResultId)]
    [Description("Dispatches a named scan detector across a file, project, or solution.")]
    public async Task<SentinelCallToolResult<object>> RunScanDetectorTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.DetectorName)] DetectorId detector, [Description("Some detectors require a specific scope - see DescribeScanDetectors.")][ExternalInputRequired(DataTag.Scope)] ToolScope scope, [Description("Required when scope=file.")][Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null, [Description("Required when scope=project. Also the root type name for duplicate_blocks_in_hierarchy.")][Consumes(DataTag.ProjectName, required: false)] string? scopeName = null, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default)
    {
        var result = await RunScanDetectorCoreAsync(detector, scope, filePath, scopeName, cancellationToken);
        if (result.IsError)
        {
            return result;
        }

        // Every list payload is wrapped, so the shape does not depend on whether there is a note. The two report payloads
        // (stack_overflow_risks, namespace_path_mismatches) are not lists and carry their own OtherData.
        var payload = result.SuccessData is System.Collections.IEnumerable list
            ? new ScanDetectorResult(list.Cast<object>().ToList())
            : result.SuccessData;

        // The engines already return an empty result of the right type for a disabled rule; this only says so.
        var disabledRules = ScanDetectorRuleMap.RulesFor(detector).Where(rule => !_config.IsRuleEnabled(rule)).ToList();
        if (disabledRules.Count > 0 && payload is IOtherDataResult annotatable)
        {
            payload = annotatable.WithOtherData([new OtherDataItem(OtherDataItem.Sources.RunScanDetector, DisabledRulesNote(disabledRules), FindingSeverity.Caution)]);
        }

        return result with { SuccessData = payload };
    }

    // Facts and options only: which rules are disabled, that their findings are absent, and the call that re-enables them.
    private static string DisabledRulesNote(IReadOnlyList<string> disabledRules)
    {
        var enabledUpdates = "[" + string.Join(", ", disabledRules.Select(rule => "{\"Key\": \"" + rule + "\", \"Value\": true}")) + "]";
        var reEnable = ToolCallHint.Call("AnalyzerRules", ("action", "update"), ("enabled", enabledUpdates));
        var subject = disabledRules.Count == 1 ? "Disabled analyzer rule" : "Disabled analyzer rules";
        var findings = disabledRules.Count == 1 ? "Its findings are" : "Their findings are";
        return $"{subject}: {string.Join(", ", disabledRules)}. {findings} absent from this result. Re-enable with {reEnable}.";
    }

    private async Task<SentinelCallToolResult<object>> RunScanDetectorCoreAsync(DetectorId detector, ToolScope scope, string? filePath, string? scopeName, CancellationToken cancellationToken)
    {
        //string? resolvedFilePath = scope == "file" ? scopeName : null;
        string? projectName = scope == ToolScope.project ? scopeName : null;
        try
        {
            FilePathWrapper resolvedFilePath = String.IsNullOrEmpty(filePath) && scope == ToolScope.file ? default : _workspaceManager.ResolveFromWire(filePath!);
            switch (detector)
            {
                // ── async ──────────────────────────────────────────────────────────
                case DetectorId.async_in_constructor:
                    var result = await _asyncSafetyEngine.FindAsyncInConstructorAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result
                    };
                case DetectorId.async_over_sync:
                    var result2 = await _asyncSafetyEngine.FindAsyncOverSyncAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result2
                    };
                case DetectorId.async_void_without_try_catch:
                    var result3 = await _asyncSafetyEngine.FindAsyncVoidWithoutTryCatchAsync(resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result3
                    };
                case DetectorId.blocking_calls_in:
                    var result4 = await _asyncSafetyEngine.FindBlockingCallsInAsyncAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result4
                    };
                case DetectorId.cancellation_token_not_forwarded:
                    var result5 = await _asyncSafetyEngine.FindCancellationTokenNotForwardedAsync(resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result5
                    };
                case DetectorId.configure_await_missing:
                    var result6 = await _asyncSafetyEngine.FindConfigureAwaitMissingAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result6
                    };
                case DetectorId.inconsistent_async_suffix:
                    var result7 = await _antiPatternEngine.FindInconsistentAsyncSuffixAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result7
                    };
                case DetectorId.mismatched_await:
                    var result8 = await _antiPatternEngine.DetectMismatchedAwaitAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result8
                    };
                case DetectorId.missing_cancellation_tokens:
                    var result9 = await _antiPatternEngine.FindMissingCancellationTokensAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result9
                    };
                case DetectorId.sequential_independent_awaits:
                    var result10 = await _asyncSafetyEngine.FindSequentialIndependentAwaitsAsync(resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result10
                    };
                case DetectorId.task_delay_usage:
                    var result11 = await _asyncSafetyEngine.FindTaskDelayUsageAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result11
                    };
                case DetectorId.task_delay_zero_usage:
                    var result12 = await _asyncSafetyEngine.FindTaskDelayZeroUsageAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result12
                    };
                case DetectorId.task_run_in:
                    var result13 = await _asyncSafetyEngine.FindTaskRunInAsyncAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result13
                    };
                case DetectorId.task_void_usage:
                    var result14 = await _asyncSafetyEngine.DetectAsyncVoidMethodsAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result14
                    };
                case DetectorId.task_when_all_usage:
                    var result15 = await _asyncSafetyEngine.FindTaskWhenAllUsageAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result15
                    };
                case DetectorId.task_yield_usage:
                    var result16 = await _asyncSafetyEngine.FindTaskYieldUsageAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result16
                    };
                case DetectorId.unawaited_fire_and_forget:
                    var result17 = await _asyncSafetyEngine.FindUnawaitedFireAndForgetAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result17
                    };
                case DetectorId.unawaited_dispose:
                    var result18 = await _asyncSafetyEngine.FindUnawaitedDisposeAsyncAsync(resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result18
                    };
                case DetectorId.unobserved_task_in_field:
                    var result19 = await _asyncSafetyEngine.FindUnobservedTaskInFieldAsync(resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result19
                    };
                case DetectorId.value_task_misuse:
                    var result20 = await _asyncSafetyEngine.DetectValueTaskMisuseAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result20
                    };
                // ── concurrency ────────────────────────────────────────────────────
                case DetectorId.cas_loop_without_backoff:
                    var result21 = await _threadSafetyEngine.FindCasLoopWithoutBackoffAsync(projectName, resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result21
                    };
                case DetectorId.check_then_act_on_dictionary:
                    var result22 = await _threadSafetyEngine.FindCheckThenActOnDictionaryAsync(projectName, resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result22
                    };
                case DetectorId.concurrent_collection_opportunities:
                    var result23 = await _asyncSafetyEngine.FindConcurrentCollectionOpportunitiesAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result23
                    };
                case DetectorId.double_checked_locking:
                    var result24 = await _threadSafetyEngine.FindDoubleCheckedLockingAsync(projectName, resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result24
                    };
                case DetectorId.possible_deadlocks:
                    var result25 = await _antiPatternEngine.FindPossibleDeadlocksAsync(projectName, resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result25
                    };
                case DetectorId.semaphore_usage:
                    var result26 = await _antiPatternEngine.AnalyzeSemaphoreUsageAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result26
                    };
                case DetectorId.unsafe_lazy_init:
                    var result27 = await _asyncSafetyEngine.FindUnsafeLazyInitAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result27
                    };
                case DetectorId.unsafe_lazy_init_thread:
                    var result28 = await _threadSafetyEngine.FindUnsafeLazyInitAsync(projectName, resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result28
                    };
                // ── config ─────────────────────────────────────────────────────────
                case DetectorId.json_anti_patterns:
                    var result29 = await _securityEngine.DetectJsonAntiPatternsAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result29
                    };
                case DetectorId.package_inconsistency:
                    var result30 = await _solutionStructureEngine.CheckPackageInconsistencyAsync(cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result30
                    };
                case DetectorId.project_consistency:
                    var result31 = await _solutionStructureEngine.CheckConsistencyAsync(cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result31
                    };
                // ── convention ─────────────────────────────────────────────────────
                case DetectorId.mutable_public_collection_properties:
                    var result32 = await _codeStyleAnalysisEngine.FindMutablePublicCollectionPropertiesAsync(projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result32
                    };
                case DetectorId.mutable_public_properties:
                    var result33 = await _antiPatternEngine.FindMutablePublicPropertiesAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result33
                    };
                case DetectorId.naming_violations:
                    var result34 = await _antiPatternEngine.FindNamingViolationsAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result34
                    };
                case DetectorId.readonly_field_candidates:
                    var result35 = await _symbolNavigationEngine.FindReadonlyFieldCandidatesAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result35
                    };
                case DetectorId.string_magic_values:
                    var result36 = await _antiPatternEngine.FindStringMagicValuesAsync(resolvedFilePath, projectName, 3, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result36
                    };
                case DetectorId.todo_fixme_comments:
                    var result37 = await _discoveryEngine.FindTodoFixmeCommentsAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result37
                    };
                // ── correctness ────────────────────────────────────────────────────
                case DetectorId.all_throw_sites:
                    var result38 = await _discoveryEngine.FindAllThrowSitesAsync(null, resolvedFilePath, projectName, false, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result38
                    };
                case DetectorId.empty_catch_blocks:
                    var result39 = await _antiPatternEngine.CheckForEmptyCatchBlocksAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result39
                    };
                case DetectorId.exception_handling:
                    var result40 = await _antiPatternEngine.AnalyzeExceptionHandlingAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result40
                    };
                case DetectorId.memory_leaks:
                    var result41 = await _resourceSafetyEngine.DetectMemoryLeaksAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result41
                    };
                case DetectorId.misbound_overload_chains:
                    var result42 = await _antiPatternEngine.FindMisboundOverloadChainsAsync(projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result42
                    };
                case DetectorId.missing_generic_constraints:
                    var result43 = await _antiPatternEngine.FindMissingGenericConstraintsAsync(projectName, resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result43
                    };
                case DetectorId.multiple_out_parameter_methods:
                    var result44 = await _antiPatternEngine.FindMultipleOutParameterMethodsAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result44
                    };
                case DetectorId.non_exhaustive_enum_switches:
                    var result45 = await _controlFlowEngine.FindNonExhaustiveEnumSwitchesAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result45
                    };
                case DetectorId.possible_infinite_loops:
                    var result46 = await _antiPatternEngine.FindPossibleInfiniteLoopsAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result46
                    };
                case DetectorId.redundant_cast:
                    var result47 = await _antiPatternEngine.CheckForRedundantCastAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result47
                    };
                case DetectorId.resource_disposal:
                    var result48 = await _performanceEngine.OptimizeResourceDisposalAsync(resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result48
                    };
                case DetectorId.services_not_registered:
                    var result49 = await _dependencyInjectionEngine.FindServicesNotRegisteredAsync(projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result49
                    };
                case DetectorId.stack_overflow_risks:
                    var result50 = await _stackOverflowEngine.AnalyzeStackOverflowRisksAsync(RequireFile(scope, scopeName), false, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result50
                    };
                case DetectorId.unbounded_recursion:
                    var result51 = await _antiPatternEngine.FindUnboundedRecursionAsync(projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result51
                    };
                case DetectorId.unbounded_static_collections:
                    var result52 = await _antiPatternEngine.FindUnboundedStaticCollectionsAsync(projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result52
                    };
                case DetectorId.value_type_mutation_intent:
                    var result53 = await _antiPatternEngine.FindValueTypeMutationIntentAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result53
                    };
                // ── dead-code ──────────────────────────────────────────────────────
                case DetectorId.obsolete_callers:
                    var result54 = await _antiPatternEngine.FindObsoleteCallersAsync(null, resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result54
                    };
                case DetectorId.uninstantiated_types:
                    var result55 = await _deadCodeEngine.FindUninstantiatedTypesAsync(projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result55
                    };
                case DetectorId.unused_constructors:
                    var result56 = await _deadCodeEngine.FindUnusedConstructorsAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result56
                    };
                case DetectorId.unused_event_subscriptions:
                    var result57 = await _deadCodeEngine.CheckForUnusedEventSubscriptionsAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken) ?? new List<DeadCodeReport>();
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result57
                    };
                case DetectorId.unused_interfaces:
                    var result58 = await _deadCodeEngine.FindUnusedInterfacesAsync(projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result58
                    };
                case DetectorId.unused_local_variables:
                    var result59 = await _deadCodeEngine.DetectUnusedLocalVariablesAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result59
                    };
                case DetectorId.unused_private_fields:
                    var result60 = await _deadCodeEngine.DetectUnusedPrivateFieldsAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result60
                    };
                case DetectorId.unused_references:
                    var result61 = await _solutionStructureEngine.FindUnusedReferencesAsync(RequireProject(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result61
                    };
                // ── misc ───────────────────────────────────────────────────────────
                case DetectorId.anti_patterns:
                    var result62 = await _antiPatternEngine.DetectAntiPatternsAsync(resolvedFilePath, projectName, null, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result62
                    };
                case DetectorId.finalizer_on_disposable:
                    var result63 = await _resourceSafetyEngine.FindFinalizerOnDisposableAsync(projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result63
                    };
                // ── performance ────────────────────────────────────────────────────
                case DetectorId.boxing_allocations:
                    var result64 = await _performanceEngine.FindBoxingAllocationsAsync(resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result64
                    };
                case DetectorId.implicit_nullable_boxing:
                    var result65 = await _performanceEngine.FindImplicitNullableBoxingAsync(resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result65
                    };
                case DetectorId.inefficient_string_comparisons:
                    var result66 = await _performanceEngine.DetectInefficientStringComparisonsAsync(resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result66
                    };
                case DetectorId.linq_n1_patterns:
                    var result67 = await _performanceEngine.FindLinqN1PatternsAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result67
                    };
                case DetectorId.linq_redundant_where:
                    var result68 = await _performanceEngine.FindLinqRedundantWhereAsync(resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result68
                    };
                case DetectorId.multiple_enumeration:
                    var result69 = await _performanceEngine.FindMultipleEnumerationAsync(resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result69
                    };
                case DetectorId.performance:
                    var result70 = await _performanceEngine.AnalyzePerformanceAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result70
                    };
                case DetectorId.re_do_s_patterns:
                    var result71 = await _securityEngine.FindReDoSPatternsAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result71
                    };
                case DetectorId.regex_new_in_loop:
                    var result72 = await _securityEngine.FindRegexNewInLoopAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result72
                    };
                case DetectorId.string_format_in_loops:
                    var result73 = await _performanceEngine.FindStringFormatInLoopsAsync(resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result73
                    };
                case DetectorId.use_frozen_collections:
                    var result74 = await _codeStyleEngine.FindUseFrozenCollectionsAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result74
                    };
                // ── security ───────────────────────────────────────────────────────
                case DetectorId.hardcoded_paths:
                    var result75 = await _securityEngine.FindHardcodedPathsAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result75
                    };
                case DetectorId.reflection_usage:
                    var result76 = await _antiPatternEngine.DetectReflectionUsageAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result76
                    };
                case DetectorId.security:
                    var result77 = await _securityEngine.AnalyzeSecurityAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result77
                    };
                case DetectorId.sql_injection:
                    var result78 = await _securityEngine.CheckForSqlInjectionAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result78
                    };
                case DetectorId.unvalidated_regex_source:
                    var result79 = await _securityEngine.FindUnvalidatedRegexSourceAsync(RequireFile(scope, scopeName), cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result79
                    };
                // ── structure ──────────────────────────────────────────────────────
                case DetectorId.circular_dependencies:
                    var result80 = await _solutionStructureEngine.FindCircularDependenciesAsync(cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result80
                    };
                case DetectorId.circular_type_references:
                    var result81 = await _solutionStructureEngine.FindCircularTypeReferencesAsync(projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result81
                    };
                case DetectorId.duplicate_blocks_in_hierarchy:
                    {
                        if (string.IsNullOrEmpty(scopeName))
                        {
                            return SentinelCallToolResult<object>.Fail(new ResultError(ToolErrorCode.InvalidArgument, "duplicate_blocks_in_hierarchy requires scopeName to be the root type name."));
                        }

                        var result82 = await _cloneDetectionEngine.FindDuplicateBlocksInHierarchyAsync(scopeName, null, 4, cancellationToken: cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result82
                        };
                    }

                case DetectorId.duplicate_methods:
                    var result83 = await _antiPatternEngine.FindDuplicateMethodsAsync(5, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result83
                    };
                case DetectorId.interface_extraction_candidates:
                    var result84 = await _antiPatternEngine.FindInterfaceExtractionCandidatesAsync(3, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result84
                    };
                case DetectorId.internal_classes_that_could_be_private:
                    var result85 = await _deadCodeEngine.FindInternalClassesThatCouldBePrivateAsync(projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result85
                    };
                case DetectorId.large_methods:
                    var result86 = await _antiPatternEngine.FindLargeMethodsAsync(50, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result86
                    };
                case DetectorId.large_switch_statements:
                    var result87 = await _antiPatternEngine.FindLargeSwitchStatementsAsync(10, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result87
                    };
                case DetectorId.large_types:
                    var result88 = await _antiPatternEngine.FindLargeTypesAsync(500, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result88
                    };
                case DetectorId.layer_violations:
                    var result89 = await _solutionStructureEngine.DetectLayerViolationsAsync(projectName, resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result89
                    };
                case DetectorId.long_parameter_list:
                    var result90 = await _antiPatternEngine.FindLongParameterListAsync(resolvedFilePath, projectName, 4, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result90
                    };
                case DetectorId.namespace_path_mismatches:
                    {
                        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
                        var result91 = await _solutionStructureEngine.FindNamespacePathMismatchesAsync(solution, projectName, cancellationToken: cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result91
                        };
                    }

                case DetectorId.primitive_obsession:
                    var result92 = await _antiPatternEngine.FindPrimitiveObsessionAsync(resolvedFilePath, projectName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result92
                    };
                case DetectorId.structural_smells:
                    var result93 = await _solutionStructureEngine.FindStructuralSmellsAsync(SolutionStructureEngine.StructuralSmellType.All, projectName, resolvedFilePath, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result93
                    };
                case DetectorId.type_cohesion:
                    var result94 = await _metricsEngine.AnalyzeTypeCohesionAsync(RequireFile(scope, scopeName), null, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result94
                    };
                default:
                    return SentinelCallToolResult<object>.Fail(new ResultError(ToolErrorCode.InvalidArgument, $"Unknown detector '{detector}'. Call {ToolCallHint.Call("DescribeScanDetectors")} for the full list."));
            }
        }
        catch (ArgumentException aex)
        {
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.InvalidArgument, aex.Message)
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Scan ({Detector}) failed", detector);
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, $"Scan ({detector})")
            };
        }
    }

    [McpServerTool(Name = "DescribeScanDetectors", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Lists available scan detectors with their id, domain, and scope requirements. A detector gated by analyzer rules also lists them in rules, each with its enabled state (see AnalyzerRules).")]
    public Task<SentinelCallToolResult<object>> DescribeScanDetectorsTool([Description(ToolParams.Reason)] ToolCallReason reason, [Description("Filter by domain (async/concurrency/config/convention/correctness/dead-code/misc/performance/security/structure). Omit for all.")][ToolOption(ToolOptionTag.Domain)] string? domain = null, [Description("Look up one detector by exact id. Omit for all.")][ToolOption(ToolOptionTag.Detector)] string? detector = null, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        try
        {
            IEnumerable<ScanDescriptor> entries = scan_descriptors;
            if (!string.IsNullOrEmpty(domain))
            {
                string domainFilter = domain;
                entries = entries.Where(e => e.Domain.Equals(domainFilter, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrEmpty(detector))
            {
                if (!Enum.TryParse<DetectorId>(detector, ignoreCase: true, out var detectorEnum))
                {
                    return Task.FromResult(SentinelCallToolResult<object>.Fail(new ResultError(ToolErrorCode.InvalidArgument, $"Unknown detector '{detector}'.")));
                }

                entries = entries.Where(e => e.Id == detectorEnum);
            }

            return Task.FromResult(new SentinelCallToolResult<object>() { IsError = false, SuccessData = entries.Select(WithRuleStates).ToList() });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DescribeScanDetectors failed");
            return Task.FromResult(new SentinelCallToolResult<object>() { IsError = true, ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "DescribeScanDetectors") });
        }
    }

    private ScanDescriptor WithRuleStates(ScanDescriptor descriptor)
    {
        var ruleNames = ScanDetectorRuleMap.RulesFor(descriptor.Id);
        return ruleNames.Count == 0 ? descriptor : descriptor with { Rules = _config.GetRuleStatuses(ruleNames.ToList()) };
    }

    [McpServerTool(Name = "AnalyzeMethod", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Analyses a method from a chosen angle: control flow, data flow, path coverage, or unreachable code.")]
    public async Task<SentinelCallToolResult<object>> AnalyzeMethodTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.SymbolName, required: true)] string methodName, [Description("controlFlow: return paths, throw sites, infinite loop detection. dataFlow: unassigned reads, written/read variables, closure captures. pathCoverage: execution paths for test coverage. unreachableCode: statements after an unconditional return/throw.")][ToolOption(ToolOptionTag.Aspect)] string aspect, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            switch (aspect)
            {
                case "controlFlow":
                    var resultControlFlow = await _refactoringEngine.AnalyzeControlFlowAsync(resolvedFilePath, methodName, null, null, null, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = resultControlFlow
                    };
                case "dataFlow":
                    var resultDataFlow = await _refactoringEngine.AnalyzeDataFlowAsync(resolvedFilePath, methodName, null, null, null, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = resultDataFlow
                    };
                case "pathCoverage":
                    var resultPathCoverage = await _controlFlowEngine.AnalyzePathCoverageAsync(resolvedFilePath, methodName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = resultPathCoverage
                    };
                case "unreachableCode":
                    var resultUnreachableCode = await _antiPatternEngine.DetectUnreachableCodeAsync(resolvedFilePath, methodName, cancellationToken: cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = resultUnreachableCode
                    };
                default:
                    return SentinelCallToolResult<object>.Fail(new ResultError(ToolErrorCode.InvalidArgument, $"Unknown aspect '{aspect}'. Valid values: controlFlow, dataFlow, pathCoverage, unreachableCode."));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AnalyzeMethod ({Aspect}) failed for '{MethodName}' in '{FilePathWrapper}'", aspect, methodName, resolvedFilePath);
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "AnalyzeMethod")
            };
        }
    }

    private static FilePathWrapper RequireFile(ToolScope scope, string? scopeName)
    {
        if (scope != ToolScope.file || string.IsNullOrEmpty(scopeName))
            throw new ArgumentException($"This detector requires scope=\"file\" with a valid resolvedFilePath as scopeName. " + $"Received scope=\"{scope}\", scopeName={(scopeName == null ? "null" : $"\"{scopeName}\"")}.");
        return scopeName;
    }

    private static string RequireProject(ToolScope scope, string? scopeName)
    {
        if (scope != ToolScope.project || string.IsNullOrEmpty(scopeName))
            throw new ArgumentException($"This detector requires scope=\"project\" with a valid projectName as scopeName. " + $"Received scope=\"{scope}\", scopeName={(scopeName == null ? "null" : $"\"{scopeName}\"")}.");
        return scopeName;
    }

    // Rules is null in the static table; DescribeScanDetectors fills it for a detector that has gating analyzer rules (ScanDetectorRuleMap).
    internal sealed record ScanDescriptor(DetectorId Id, string Domain, string ScopeHint, string Description, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<AnalyzerRuleStatus>? Rules = null);
    internal static readonly ScanDescriptor[] scan_descriptors = [ // async (20)
    new(DetectorId.async_in_constructor, "async", "file", "Finds constructors that call async methods or contain await expressions. Constructors cannot be async."), new(DetectorId.async_over_sync, "async", "file", "Finds async methods with no real await - wraps only completed tasks (async over sync anti-pattern)."), new(DetectorId.async_void_without_try_catch, "async", "file|solution", "Finds async void methods whose body is not wrapped in a try/catch. Unhandled exceptions crash the process."), new(DetectorId.blocking_calls_in, "async", "file", "Finds .Result/.Wait()/.GetAwaiter().GetResult() inside async methods - deadlock risk."), new(DetectorId.cancellation_token_not_forwarded, "async", "file|solution", "Finds async methods that have a CancellationToken parameter but don't forward it to awaitable callees."), new(DetectorId.configure_await_missing, "async", "file", "Finds awaits missing .ConfigureAwait(false) in library code."), new(DetectorId.inconsistent_async_suffix, "async", "any", "Finds async methods not ending with 'Async', and non-async methods that end with 'Async'."), new(DetectorId.mismatched_await, "async", "any", "Detects Task-returning method calls that are not awaited (potential fire-and-forget bugs)."), new(DetectorId.missing_cancellation_tokens, "async", "any", "Finds async Task/ValueTask methods lacking CancellationToken but calling cancellable methods."), new(DetectorId.sequential_independent_awaits, "async", "file|solution", "Detects consecutive independent awaits that could be parallelized with Task.WhenAll."), new(DetectorId.task_delay_usage, "async", "file", "Detects Task.Delay() usage patterns."), new(DetectorId.task_delay_zero_usage, "async", "file", "Detects redundant Task.Delay(0) calls."), new(DetectorId.task_run_in, "async", "file", "Detects 'await Task.Run(...)' patterns in server-side code - wasteful thread pool allocation."), new(DetectorId.task_void_usage, "async", "file", "Detects dangerous async void methods that can crash the process on unhandled exceptions."), new(DetectorId.task_when_all_usage, "async", "file", "Detects sequential awaits that could be parallelized with Task.WhenAll."), new(DetectorId.task_yield_usage, "async", "file", "Detects Task.Yield() calls."), new(DetectorId.unawaited_fire_and_forget, "async", "any", "Finds Task-returning method calls not awaited (fire-and-forget). Exceptions are silently swallowed."), new(DetectorId.unawaited_dispose, "async", "file|solution", "Detects DisposeAsync() calls that are not awaited - async cleanup finishes after the method returns."), new(DetectorId.unobserved_task_in_field, "async", "file|solution", "Finds Task/ValueTask assigned to fields without being awaited - silent failure risk."), new(DetectorId.value_task_misuse, "async", "file", "Detects invalid ValueTask usage: double-await, deferred-await, .Result access."), // concurrency (8)
 new(DetectorId.cas_loop_without_backoff, "concurrency", "any", "Detects CAS loops using Interlocked.CompareExchange with no back-off - can pin a CPU core under contention."), new(DetectorId.check_then_act_on_dictionary, "concurrency", "any", "Detects ContainsKey()+Add() race on Dictionary/ConcurrentDictionary outside a lock. Use GetOrAdd()/TryAdd()."), new(DetectorId.concurrent_collection_opportunities, "concurrency", "file", "Finds lock-protected List/Dictionary fields that could use ConcurrentDictionary or ImmutableDictionary."), new(DetectorId.double_checked_locking, "concurrency", "any", "Detects DCL pattern where the lazily-initialized field is not declared volatile (memory model violation)."), new(DetectorId.possible_deadlocks, "concurrency", "any", "Detects potential deadlock patterns."), new(DetectorId.semaphore_usage, "concurrency", "file", "Finds SemaphoreSlim usage with potentially missing Release() calls."), new(DetectorId.unsafe_lazy_init, "concurrency", "file", "Detects unsafe lazy initialization (if (_field == null) { _field = new X(); }) without volatile or Lazy<T>."), new(DetectorId.unsafe_lazy_init_thread, "concurrency", "any", "Detects DCL-style unsafe lazy init: non-volatile field, non-atomic check-then-set outside a lock."), // config (3)
 new(DetectorId.json_anti_patterns, "config", "file", "Detects unsafe System.Text.Json patterns: un-wrapped Parse (memory leak), GetProperty instead of TryGetProperty."), new(DetectorId.package_inconsistency, "config", "solution", "Checks for NuGet package version inconsistencies across projects in the solution."), new(DetectorId.project_consistency, "config", "solution", "Checks TargetFramework alignment and project naming convention adherence across the solution."), // convention (6)
 new(DetectorId.mutable_public_collection_properties, "convention", "project|solution", "Detects public collection properties (List/Dict/HashSet) with public non-init setters."), new(DetectorId.mutable_public_properties, "convention", "any", "Finds public mutable properties (public setter) on non-DTO public classes."), new(DetectorId.naming_violations, "convention", "any", "Checks _camelCase private fields, PascalCase methods, camelCase parameters."), new(DetectorId.readonly_field_candidates, "convention", "file", "Finds private non-readonly fields only ever assigned in constructors - can be marked readonly."), new(DetectorId.string_magic_values, "convention", "any", "Finds string literals appearing 3+ times - candidates for named constants."), new(DetectorId.todo_fixme_comments, "convention", "any", "Scans for TODO/FIXME/HACK/BUG/REVIEW comments sorted by severity."), // correctness (16)
 new(DetectorId.all_throw_sites, "correctness", "any", "Finds all throw statements across the scope, optionally sortable by exception-type frequency."), new(DetectorId.empty_catch_blocks, "correctness", "any", "Scans for empty catch blocks that silently swallow exceptions."), new(DetectorId.exception_handling, "correctness", "file", "Detects CatchAll, EmptyRethrow (throw ex;), SwallowedException, ExceptionAsControlFlow patterns."), new(DetectorId.memory_leaks, "correctness", "file", "Detects potential memory leaks (unhooked event subscriptions, etc.)."), new(DetectorId.misbound_overload_chains, "correctness", "project|solution", "Finds overload chains where a method calls the wrong overload (not the next-level one)."), new(DetectorId.missing_generic_constraints, "correctness", "any", "Finds 'new T()' without 'where T : new()' and similar missing generic constraints."), new(DetectorId.multiple_out_parameter_methods, "correctness", "any", "Finds methods with 2+ out parameters - suggests ValueTuple return instead."), new(DetectorId.non_exhaustive_enum_switches, "correctness", "any", "Finds switch statements on enums that don't handle all members and have no default case."), new(DetectorId.possible_infinite_loops, "correctness", "file", "Detects loops with no reachable exit condition on any code path."), new(DetectorId.redundant_cast, "correctness", "any", "Detects unnecessary type casts that can be removed."), new(DetectorId.resource_disposal, "correctness", "any", "Finds IDisposable objects not properly disposed (missing using/Dispose call)."), new(DetectorId.services_not_registered, "correctness", "project|solution", "Finds injected service types (interfaces, Service/Repository/etc. suffixed types) missing from DI registrations."), new(DetectorId.stack_overflow_risks, "correctness", "file", "Detects direct recursion, property self-read/write, override-calls-self, and mutual recursion patterns."), new(DetectorId.unbounded_recursion, "correctness", "project|solution", "Finds recursive methods without a depth guard or base-case check - StackOverflowException risk."), new(DetectorId.unbounded_static_collections, "correctness", "project|solution", "Finds static collections populated with .Add() but never .Clear()ed - memory exhaustion risk."), new(DetectorId.value_type_mutation_intent, "correctness", "any", "Flags value-type parameter reassignment inside the method body - change is invisible to the caller."), // dead-code (8)
 new(DetectorId.obsolete_callers, "dead-code", "any", "Finds all call sites invoking [Obsolete]-decorated methods."), new(DetectorId.uninstantiated_types, "dead-code", "project|solution", "Finds classes never instantiated anywhere in the solution or project."), new(DetectorId.unused_constructors, "dead-code", "file", "Identifies constructors never called anywhere in the solution."), new(DetectorId.unused_event_subscriptions, "dead-code", "file", "Finds event subscriptions that are never unsubscribed - potential memory leaks."), new(DetectorId.unused_interfaces, "dead-code", "project|solution", "Finds interfaces declared but never implemented."), new(DetectorId.unused_local_variables, "dead-code", "file", "Identifies local variables declared but never used within their scope."), new(DetectorId.unused_private_fields, "dead-code", "file", "Detects private fields never read or written."), new(DetectorId.unused_references, "dead-code", "project", "Finds unused NuGet package references in a project. Requires scope='project'."), // misc (2)
 new(DetectorId.anti_patterns, "misc", "any", "Detects AI-generated code anti-patterns: blocking waits, async void, string concat in loop, magic numbers, etc."), new(DetectorId.finalizer_on_disposable, "misc", "project|solution", "Finds IDisposable+finalizer combinations without a disposed-flag guard (double-free of unmanaged resources)."), // performance (11)
 new(DetectorId.boxing_allocations, "performance", "any", "Finds potential boxing allocations (value types cast to object, interface)."), new(DetectorId.implicit_nullable_boxing, "performance", "file|solution", "Detects Nullable<T> values cast to object - boxes the nullable, surprising null-equality behavior."), new(DetectorId.inefficient_string_comparisons, "performance", "any", "Finds string comparison pitfalls: case-insensitive without OrdinalIgnoreCase, etc."), new(DetectorId.linq_n1_patterns, "performance", "any", "Detects LINQ queries (Where/First/Any/Count) inside loop bodies - N+1 execution pattern."), new(DetectorId.linq_redundant_where, "performance", "file|solution", "Finds .Where(pred).First()/.Any()/.Count() collapsible to single-pass overloads."), new(DetectorId.multiple_enumeration, "performance", "file|solution", "Detects IEnumerable locals iterated more than once without a materializing call (ToList/ToArray)."), new(DetectorId.performance, "performance", "file", "Broad performance analysis of a single file."), new(DetectorId.re_do_s_patterns, "performance", "file", "Detects Regex patterns with nested quantifiers - catastrophic backtracking / ReDoS vulnerability."), new(DetectorId.regex_new_in_loop, "performance", "file", "Detects new Regex() construction inside loop bodies - recompiles the pattern every iteration."), new(DetectorId.string_format_in_loops, "performance", "file|solution", "Detects string interpolation or string.Format() inside loops - per-iteration allocation."), new(DetectorId.use_frozen_collections, "performance", "any", "Finds static readonly Dict/HashSet fields that could use FrozenDictionary/FrozenSet for better read performance."), // security (5)
 new(DetectorId.hardcoded_paths, "security", "any", "Finds hardcoded file system paths in the code."), new(DetectorId.reflection_usage, "security", "any", "Scans for System.Reflection usage (potential for dynamic invocation attacks)."), new(DetectorId.security, "security", "file", "Broad security vulnerability analysis of a single file."), new(DetectorId.sql_injection, "security", "any", "Detects possible SQL injection via dynamic string arguments to Execute*/FromSqlRaw/Query methods."), new(DetectorId.unvalidated_regex_source, "security", "file", "Detects Regex() calls with a non-literal pattern argument - regex injection and ReDoS attack vector."), // structure (15)
 new(DetectorId.circular_dependencies, "structure", "solution", "Identifies circular project references (A -> B -> A) in the solution."), new(DetectorId.circular_type_references, "structure", "project|solution", "Finds circular constructor-injection dependencies - the cycle that causes .NET DI container to throw at startup."), new(DetectorId.duplicate_blocks_in_hierarchy, "structure", "any", "Finds duplicate code blocks across a type hierarchy. scopeName = root type name (class or interface)."), new(DetectorId.duplicate_methods, "structure", "project|solution", "Finds structurally duplicate method implementations (same control-flow shape regardless of names)."), new(DetectorId.interface_extraction_candidates, "structure", "project|solution", "Finds public classes with 3+ public methods but no corresponding interface."), new(DetectorId.internal_classes_that_could_be_private, "structure", "project|solution", "Finds internal classes used only in a single file - could be made private or nested."), new(DetectorId.large_methods, "structure", "project|solution", "Finds methods exceeding 50 lines - extract-method candidates."), new(DetectorId.large_switch_statements, "structure", "project|solution", "Finds switch statements with 10+ cases - refactoring candidates."), new(DetectorId.large_types, "structure", "project|solution", "Finds types exceeding 500 lines - extract-class candidates."), new(DetectorId.layer_violations, "structure", "any", "Detects namespace-level layer architecture violations based on using directives."), new(DetectorId.long_parameter_list, "structure", "any", "Finds methods/constructors with 4+ parameters - suggests parameter object or builder."), new(DetectorId.namespace_path_mismatches, "structure", "project|solution", "Finds files where the declared namespace doesn't match the folder path (syntax-only, no compilation required)."), new(DetectorId.primitive_obsession, "structure", "any", "Finds methods where the same primitive type appears 3+ times as distinct parameters."), new(DetectorId.structural_smells, "structure", "any", "Scans for structural file issues: multiple types in one file, file/type name mismatches."), new(DetectorId.type_cohesion, "structure", "file", "Analyses LCOM cohesion metric per class - identifies god classes with low cohesion."), ];
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum DetectorId
    {
        // async
        async_in_constructor,
        async_over_sync,
        async_void_without_try_catch,
        blocking_calls_in,
        cancellation_token_not_forwarded,
        configure_await_missing,
        inconsistent_async_suffix,
        mismatched_await,
        missing_cancellation_tokens,
        sequential_independent_awaits,
        task_delay_usage,
        task_delay_zero_usage,
        task_run_in,
        task_void_usage,
        task_when_all_usage,
        task_yield_usage,
        unawaited_fire_and_forget,
        unawaited_dispose,
        unobserved_task_in_field,
        value_task_misuse,
        // concurrency
        cas_loop_without_backoff,
        check_then_act_on_dictionary,
        concurrent_collection_opportunities,
        double_checked_locking,
        possible_deadlocks,
        semaphore_usage,
        unsafe_lazy_init,
        unsafe_lazy_init_thread,
        // config
        json_anti_patterns,
        package_inconsistency,
        project_consistency,
        // convention
        mutable_public_collection_properties,
        mutable_public_properties,
        naming_violations,
        readonly_field_candidates,
        string_magic_values,
        todo_fixme_comments,
        // correctness
        all_throw_sites,
        empty_catch_blocks,
        exception_handling,
        memory_leaks,
        misbound_overload_chains,
        missing_generic_constraints,
        multiple_out_parameter_methods,
        non_exhaustive_enum_switches,
        possible_infinite_loops,
        redundant_cast,
        resource_disposal,
        services_not_registered,
        stack_overflow_risks,
        unbounded_recursion,
        unbounded_static_collections,
        value_type_mutation_intent,
        // dead-code
        obsolete_callers,
        uninstantiated_types,
        unused_constructors,
        unused_event_subscriptions,
        unused_interfaces,
        unused_local_variables,
        unused_private_fields,
        unused_references,
        // misc
        anti_patterns,
        finalizer_on_disposable,
        // performance
        boxing_allocations,
        implicit_nullable_boxing,
        inefficient_string_comparisons,
        linq_n1_patterns,
        linq_redundant_where,
        multiple_enumeration,
        performance,
        re_do_s_patterns,
        regex_new_in_loop,
        string_format_in_loops,
        use_frozen_collections,
        // security
        hardcoded_paths,
        reflection_usage,
        security,
        sql_injection,
        unvalidated_regex_source,
        // structure
        circular_dependencies,
        circular_type_references,
        duplicate_blocks_in_hierarchy,
        duplicate_methods,
        interface_extraction_candidates,
        internal_classes_that_could_be_private,
        large_methods,
        large_switch_statements,
        large_types,
        layer_violations,
        long_parameter_list,
        namespace_path_mismatches,
        primitive_obsession,
        structural_smells,
        type_cohesion
    }

    [McpServerTool(Name = "ScanBreakingChanges", ReadOnly = true)]
    [Produces(DataTag.ApiBaseline)]
    [Description("Compares a captured API baseline against current code and reports breaking changes.")]
    public async Task<SentinelCallToolResult<object>> ScanBreakingChangesTool([Description(ToolParams.Reason)] ToolCallReason reason, [Description("From GetPublicApiSurface(persistBaseline: true).")][ExternalInputRequired(DataTag.ApiBaseline)] List<PublicApiMember> baseline, [Description("Scope to the project the baseline was captured from.")][Consumes(DataTag.ProjectName)] string? projectName = null, [Description("Scope to the file the baseline was captured from.")][Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default)
    {
        try
        {
            FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
            var result = await _solutionStructureEngine.DetectBreakingChangesAsync(baseline, projectName, resolvedFilePath, cancellationToken: cancellationToken);
            return new SentinelCallToolResult<object> { IsError = false, SuccessData = result };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ScanBreakingChanges failed");
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "ScanBreakingChanges")
            };
        }
    }

    [McpServerTool(Name = "ScanDuplicateBlocksInClass", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Finds duplicate statement sequences within a single class's methods via structural hashing.")]
    public async Task<SentinelCallToolResult<object>> ScanDuplicateBlocksInClassTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.ClassName)] string className, [Description("Minimum statement-sequence length to report. Lower finds more/smaller clones.")][ToolOption(ToolOptionTag.Filter)] int minStatements = 4, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            var result = await _cloneDetectionEngine.FindDuplicateBlocksInClassAsync(resolvedFilePath, className, minStatements, cancellationToken: cancellationToken);
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = result
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ScanDuplicateBlocksInClass failed for '{ClassName}' in '{FilePathWrapper}'", className, resolvedFilePath);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "ScanDuplicateBlocksInClass")
            };
        }
    }

    [McpServerTool(Name = "GetPublicApiSurface")]
    [Produces(DataTag.Report)]
    [Description("Returns a project's public API surface (signatures, virtuality, XML docs), or a compact baseline for ScanBreakingChanges.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: projectName is required when persistBaseline=false (the default), but optional when persistBaseline=true (omit to scan the whole solution). Enforced at runtime, not by the schema.
    public async Task<SentinelCallToolResult<object>> GetPublicApiSurfaceTool([Description(ToolParams.Reason)] ToolCallReason reason, [Description("Required when persistBaseline=false; optional (whole solution) when true.")][Consumes(DataTag.ProjectName, required: true)] string? projectName = null, [Description("false (default): full API surface. true: compact baseline for ScanBreakingChanges.")][ToolOption(ToolOptionTag.PersistBaseline)] bool persistBaseline = false, [Description("Narrows to one file. Only used when persistBaseline=true.")][Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null, [Description("Only used when persistBaseline=false.")][ToolOption(ToolOptionTag.IncludeMethods)] bool includeMethods = true, [Description("Only used when persistBaseline=false.")][ToolOption(ToolOptionTag.IncludeProperties)] bool includeProperties = true, [Description("Only used when persistBaseline=false.")][ToolOption(ToolOptionTag.IncludeTypes)] bool includeTypes = true, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default)
    {
        try
        {
            FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
            SentinelCallToolResult<object> toolResult = new SentinelCallToolResult<object>()
            {
                IsError = true
            };
            if (persistBaseline)
            {
                var apiResult = await _solutionStructureEngine.GetPublicApiSurfaceAsync(projectName, resolvedFilePath, cancellationToken: cancellationToken);
                return new SentinelCallToolResult<object> { IsError = false, SuccessData = apiResult };
            }
            else
            {
                if (string.IsNullOrEmpty(projectName))
                {
                    toolResult = new SentinelCallToolResult<object>()
                    {
                        IsError = true,
                        ErrorData = new ResultError(ToolErrorCode.InvalidArgument, "projectName is required when persistBaseline=false.")
                    };
                    return toolResult;
                }

                var apiResult = await _discoveryEngine.GetPublicApiSurfaceAsync(projectName, includeMethods, includeProperties, includeTypes, cancellationToken: cancellationToken);
                return new SentinelCallToolResult<object> { IsError = false, SuccessData = apiResult };
            }
        }
        // Match the exception type, not its message text: only the persistBaseline=false path (DiscoveryEngine) produced this text; the persistBaseline=true path keeps going to the general catch.
        catch (ToolNotFoundException ex) when (!persistBaseline)
        {
            // The engine's message already states the project miss with ranked candidates (ProjectNotFoundDetail); keep it.
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.NotFound, $"GetPublicApiSurface failed: {ex.Message}")
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetPublicApiSurface failed");
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetPublicApiSurface")
            };
        }
    }

    internal static ToolOptionsResult ScanOptions()
    {
        // Single source of truth: derived from ScanTools.scan_descriptors.
        // Adding, removing, or reclassifying a detector in scan_descriptors automatically
        // propagates here -> no manual sync required.
        var byDomain = ScanTools.scan_descriptors.GroupBy(d => d.Domain).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Select(d => d.Id).ToArray());
        int total = ScanTools.scan_descriptors.Length;
        var sb = new StringBuilder();
        sb.AppendLine($"scan - valid detector IDs grouped by domain ({total} total):");
        sb.AppendLine();
        foreach (var (domain, ids) in byDomain)
        {
            sb.AppendLine($"{domain} ({ids.Length}):");
            // Wrap ids at ~80 chars, indented two spaces
            const int Indent = 2;
            const int WrapAt = 80;
            var line = new StringBuilder(new string(' ', Indent));
            foreach (var id in ids)
            {
                string candidate = line.Length == Indent ? id.ToString() : ", " + id.ToString();
                if (line.Length + candidate.Length > WrapAt && line.Length > Indent)
                {
                    sb.AppendLine(line.ToString());
                    line.Clear().Append(new string(' ', Indent)).Append(id.ToString());
                }
                else
                {
                    line.Append(candidate);
                }
            }

            if (line.Length > Indent)
            {
                sb.AppendLine(line.ToString());
            }

            sb.AppendLine();
        }

        sb.AppendLine("scope values: \"file\" | \"project\" | \"solution\"");
        sb.AppendLine("scopeName: resolvedFilePath for scope=file; projectName for scope=project; omit for solution.");
        sb.AppendLine("  For duplicate_blocks_in_hierarchy, scopeName is the root type name.");
        sb.AppendLine("File-scope-only detectors require scope=\"file\". unused_references requires scope=\"project\".");
        sb.Append("Call " + ToolCallHint.Call("DescribeScanDetectors") + " for per-detector scope hints and descriptions.");
        return new ToolOptionsResult
        {
            HasOptionsTable = true,
            Description = sb.ToString(),
            StructuredOptions = new Dictionary<string, object>(byDomain.Select(kvp => new KeyValuePair<string, object>(kvp.Key, kvp.Value)))
        };
    }
} // v2 -> async domain extracted from concurrency; blocking_calls_in and unawaited_dispose relocated
// v2 -> async domain extracted; scan_descriptors made internal; ScanOptions derived from scan_descriptors

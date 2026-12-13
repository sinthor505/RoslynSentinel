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
            IEnumerable<ScanDescriptor> entries = ScanDetectorCatalog.scan_descriptors;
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
        var byDomain = ScanDetectorCatalog.scan_descriptors.GroupBy(d => d.Domain).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Select(d => d.Id).ToArray());
        int total = ScanDetectorCatalog.scan_descriptors.Length;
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

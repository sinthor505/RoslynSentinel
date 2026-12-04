# Reference: Common family map (which family each RoslynSentinel.Common file belongs to)

**Status:** CURRENT 2026-12-01. Per-file family assignment for the namespace sweep ([plan_common_family_namespace_sweep.md](../plans/closed/plan_common_family_namespace_sweep.md), roadmap Phase 4.0b). Name-based hypothesis for rows not marked body-verified; a slice corrects a wrong row when its dry run disagrees.

## Purpose

One row per `Common` file: family, tier and top-level types. A family `X` becomes folder `RoslynSentinel.Common/X/` and namespace `RoslynSentinel.Common.X`. Tiers decide which plan sweeps it: EASY and MEDIUM here, HUB-deferred in the hub plan, TOOL-LAYER in Phase 6 (they move to `Services.*`), MULTI files split across families.

## How it works

Generated 2026-12-01 from the loaded solution (read-only). Project: RoslynSentinel.Common, **324 .cs files, 37,726 lines** (obj/bin excluded; roadmap Appendix B said 308 / 39,583 on 2026-11-27, so the tree moved).
Method: line count = highest line number reported by a per-line text search (matches GetFileOutline totalLinesInFile on 2 spot checks); namespaces and top-level types from text searches of column-0 declarations (nested types are not listed; types not marked (i) are public, (i) = internal/other). Family assignment is from type names and, for 9 files, a header read; the rest is NOT body-verified (hypotheses where noted).
Tiers: EASY = leaf, few inbound; MEDIUM = single family but wide consumers / EXT / many types; HUB-deferred = the 5 hubs named in plan Decision Q3; TOOL-LAYER = Phase 6 moves it to Services; MULTI = types split across families.
Family names added beyond the preferred list (all valid identifiers, no System.*/Microsoft.* collision): Locking, ErrorPolicy, CallContext, CallGuards, ContentHash, AnalyzerRules, RepoQuery, Utilities; hubs WorkspaceManagement, ResultEnvelope, EditApplication, OperationLedger, NotFound; tool layer ToolSurface, Hints, ToolMetadata, ToolVocabulary, ResultDelivery. Not used: Process, Workspace, Text (shadows System.Text).

## (d) Per-family totals

| Family | Tier | Files | Lines |
| --- | --- | ---: | ---: |
| Configuration | EASY | 9 | 1322 |
| ErrorPolicy | EASY | 4 | 716 |
| Data | EASY | 54 | 654 |
| Telemetry | EASY | 3 | 637 |
| Llm | EASY | 5 | 481 |
| ChildProcess | EASY | 2 | 413 |
| BuildModel | EASY | 3 | 375 |
| Locking | EASY | 2 | 295 |
| AnalyzerRules | EASY | 3 | 152 |
| ContentHash | EASY | 3 | 104 |
| Utilities | EASY | 2 | 98 |
| RepoQuery | EASY | 1 | 61 |
| Snippets | EASY/MEDIUM | 17 | 1416 |
| Lifecycle | EASY/MEDIUM | 12 | 1390 |
| CallGuards | EASY/MEDIUM | 12 | 1157 |
| LineEndings | EASY/MEDIUM | 12 | 955 |
| Paths | EASY/MEDIUM | 7 | 749 |
| WorkspaceManagement | HUB-deferred | 20 | 4903 |
| EditApplication | HUB-deferred | 21 | 3619 |
| OperationLedger | HUB-deferred | 21 | 2619 |
| NotFound | HUB-deferred | 8 | 1956 |
| ResultEnvelope | HUB-deferred | 8 | 387 |
| ErrorVocabulary | HUB-deferred/TOOL-LAYER | 3 | 498 |
| Lookup | MEDIUM | 12 | 719 |
| Migration | MEDIUM | 8 | 587 |
| CallContext | MEDIUM | 4 | 555 |
| ResultDelivery | TOOL-LAYER | 20 | 3287 |
| ToolSurface | TOOL-LAYER | 22 | 3266 |
| Hints | TOOL-LAYER | 11 | 1197 |
| ToolVocabulary | TOOL-LAYER | 3 | 884 |
| ToolMetadata | TOOL-LAYER | 8 | 204 |
| Migration / ToolVocabulary | MULTI | 1 | 709 |
| Lifecycle / ErrorVocabulary / ResultEnvelope / ResultDelivery | MULTI | 1 | 631 |
| Paths / Lookup | MULTI | 1 | 560 |
| WorkspaceManagement / NotFound | MULTI | 1 | 170 |
| **Total** | | **324** | **37726** |

Added after the 2026-12-01 snapshot (Phase 4.1, owner exception D16): family `EngineHints`, tier EASY (new kind: engine-to-service contract; moves with the result envelope in Phase 6), 3 files, 52 lines: `RoslynSentinel.Common/EngineHints/IEngineHint.cs`, `IHasEngineHints.cs`, `HintRenderingGuard.cs`, namespace `RoslynSentinel.Common.EngineHints`. The totals above are the snapshot and exclude it. Since 2026-12-04 (plan_render_hints_at_top_layer): 2 files, `IEngineHint.cs` and `IHasFacts.cs`; `HintRenderingGuard.cs` and the root `GuidanceHint.cs` (listed below) are deleted.

By tier: 
- EASY: 143 files, 8894 lines
- HUB-deferred: 80 files, 13908 lines
- MEDIUM: 32 files, 3942 lines
- MULTI: 4 files, 2070 lines
- TOOL-LAYER: 65 files, 8912 lines

## (a) Static classes with extension methods (EXT)

- RoslynSentinel.Common/ContextHelper.cs (543 lines): ContextHelper -> EditApplication (HUB-deferred); plan D-Q16: wait for ChangeNamespace fix
- RoslynSentinel.Common/DiagnosticReport.cs (137 lines): DiagnosticReportExtensions, DiagnosticExtensions -> BuildModel (EASY); plan D-Q16: wait for ChangeNamespace fix
- RoslynSentinel.Common/EditOutcomeExtensions.cs (32 lines): EditOutcomeExtensions -> EditApplication (HUB-deferred); plan D-Q16: wait for ChangeNamespace fix
- RoslynSentinel.Common/IResultStatus.cs (94 lines): ResultStatusExtensions -> ResultEnvelope (HUB-deferred); plan D-Q16: wait for ChangeNamespace fix
- RoslynSentinel.Common/McpProgressAdapter.cs (21 lines): McpProgressExtensions -> ResultDelivery (TOOL-LAYER); plan D-Q16: wait for ChangeNamespace fix
- RoslynSentinel.Common/ObservedContentExtensions.cs (32 lines): ObservedContentExtensions -> OperationLedger (HUB-deferred); plan D-Q16: wait for ChangeNamespace fix
- RoslynSentinel.Common/WorkspaceMutatorEolExtensions.cs (22 lines): WorkspaceMutatorEolExtensions -> LineEndings (MEDIUM); plan D-Q16: wait for ChangeNamespace fix

## (b) Files whose namespace is not RoslynSentinel.Common

- RoslynSentinel.Common/UnrecoverableBreakerAttribute.cs: `RoslynSentinel` -> CallGuards
- RoslynSentinel.Common/AgentLoop/ErrorPolicyDocument.cs: `RoslynSentinel.Common.AgentLoop` -> ErrorPolicy
- RoslynSentinel.Common/ToolSurface/ToolRegistry.cs: `RoslynSentinel.Common.ToolSurface` -> ToolSurface
- RoslynSentinel.Common/ToolSurface/ToolsetFileLoader.cs: `RoslynSentinel.Common.ToolSurface` -> ToolSurface
- RoslynSentinel.Common/ToolSurface/ToolsetModels.cs: `RoslynSentinel.Common.ToolSurface` -> ToolSurface
- RoslynSentinel.Common/ToolSurface/ToolsetResolver.cs: `RoslynSentinel.Common.ToolSurface` -> ToolSurface
- RoslynSentinel.Common/ToolSurface/ToolSurfaceFilter.cs: `RoslynSentinel.Common.ToolSurface` -> ToolSurface
- RoslynSentinel.Common/ToolErrorMapper.cs: `RoslynSentinel.Services.Core` -> ErrorVocabulary
- RoslynSentinel.Common/ToolCallHint.cs: `RoslynSentinel.Services.Core.Hints` -> Hints
- RoslynSentinel.Common/ToolParameterSpec.cs: `RoslynSentinel.Services.Core.Hints` -> Hints
- RoslynSentinel.Common/ToolSignatureCatalog.cs: `RoslynSentinel.Services.Core.Hints` -> Hints
- RoslynSentinel.Common/ToolSignatureCatalogReflection.cs: `RoslynSentinel.Services.Core.Hints` -> Hints

Note: 5 of 14 files in Common/ToolSurface declare `RoslynSentinel.Common.ToolSurface` (ToolRegistry, ToolsetFileLoader, ToolsetModels, ToolsetResolver, ToolSurfaceFilter); the other 9 declare plain `RoslynSentinel.Common`.

## (c) Existing subfolders

- **ToolSurface/** (14 files, 1564 lines): families ToolSurface x14; namespaces RoslynSentinel.Common x9; RoslynSentinel.Common.ToolSurface x5. Does NOT fit one family.
- **Workspace/** (9 files, 514 lines): families LineEndings x2, OperationLedger x1, Paths x1, WorkspaceManagement x5; namespaces RoslynSentinel.Common x9. Does NOT fit one family.
- **Configuration/** (3 files, 933 lines): families Configuration x3; namespaces RoslynSentinel.Common x3. Does NOT fit one family.
- **AgentLoop/** (1 files, 160 lines): families ErrorPolicy x1; namespaces RoslynSentinel.Common.AgentLoop x1. Fits ONE family.

(AgentLoop/ is a 4th subfolder beyond the three named in the brief; it holds 1 file.)

## MULTI rows

- RoslynSentinel.Common/BatchTypes.cs (709 lines): Migration (17 types): BatchTargetInput, BatchTarget, AsyncifyPhaseCount, AsyncifyPhaseBreakdown, BatchResultSummary, AsyncifyLoopResult (implements IOperationResult), FailureDetail, FailureSummary, HandlerExtractTarget, UpliftTarget, RunUpliftInput, FlagCandidateTarget, FlagCandidatesInput, AsyncifyInput, BridgeAsyncMethodsResult, UpliftCallersResult, AsyncMigrateInput; ToolVocabulary (tool layer, 4 types): SnippetEdit, ModifierEdit, AttributeEdit, BaseTypeEdit
- RoslynSentinel.Common/DocumentLookup.cs (560 lines): PathComparison->Paths; DocumentLookupStatus, DocumentLookupResult, DocumentScopeKind, DocumentScope, FileCandidate, DocumentLookup->Lookup
- RoslynSentinel.Common/SentinelCallToolResult.cs (631 lines): ServerBuildInfo->Lifecycle; ToolErrorCode->ErrorVocabulary; IFindingsEnvelope, SentinelCallToolResult (2 decls), ResultError->ResultEnvelope (hub); LargeResultInfo, ToolOptionsResult->ResultDelivery (tool layer)
- RoslynSentinel.Common/SolutionLoadState.cs (170 lines): SolutionLoadStatus, SolutionLoadWait, SolutionLoadState->WorkspaceManagement (hub); SolutionNotLoadedMessage->NotFound (hub; hypothesis from name)

## Full table (one row per file)

| File | Lines | Top-level types | Namespace | Family | Tier | Note |
| --- | ---: | --- | --- | --- | --- | --- |
| RoslynSentinel.Common/AnalyzerRuleCatalog.cs | 64 | AnalyzerRuleCategory, AnalyzerRule, AnalyzerRuleCatalog | ~ | AnalyzerRules | EASY |  |
| RoslynSentinel.Common/AnalyzerRuleStatus.cs | 5 | AnalyzerRuleStatus | ~ | AnalyzerRules | EASY |  |
| RoslynSentinel.Common/AnalyzerRuleStore.cs | 83 | AnalyzerRuleStore | ~ | AnalyzerRules | EASY |  |
| RoslynSentinel.Common/BuildResult.cs | 55 | BuildOutcome, BuildResult, BuildFailureBreakdown, BuildProjectErrorCount, BuildFileErrorCount | ~ | BuildModel | EASY |  |
| RoslynSentinel.Common/BuildResultProjector.cs | 183 | BuildProjection, BuildResultProjector | ~ | BuildModel | EASY |  |
| RoslynSentinel.Common/DiagnosticReport.cs | 137 | DiagnosticReport, DiagnosticReportExtensions, DiagnosticInfo, DiagnosticExtensions, DiagnosticGroupSummary, DiagnosticsSummaryResult  [EXT: DiagnosticReportExtensions, DiagnosticExtensions] | ~ | BuildModel | EASY | EXT: waits for ChangeNamespace fix (D-Q16). |
| RoslynSentinel.Common/ToolCallContext.cs | 276 | ToolCallContext | ~ | CallContext | MEDIUM |  |
| RoslynSentinel.Common/ToolCallEchoOptions.cs | 36 | ToolCallEchoOptions | ~ | CallContext | MEDIUM |  |
| RoslynSentinel.Common/ToolCallReason.cs | 53 | ToolCallReason, ToolCallReasonJsonConverter | ~ | CallContext | MEDIUM |  |
| RoslynSentinel.Common/ToolCallTranscript.cs | 190 | ToolCallTranscript | ~ | CallContext | MEDIUM |  |
| RoslynSentinel.Common/BreakerStatusReport.cs | 20 | BreakerStatusReport | ~ | CallGuards | EASY |  |
| RoslynSentinel.Common/HaltInfo.cs | 88 | HaltInfo | ~ | CallGuards | EASY |  |
| RoslynSentinel.Common/ICircuitBreaker.cs | 102 | ICircuitBreaker, IManualCircuitBreaker, IAutomaticCircuitBreaker, IUnrecoverableBreaker | ~ | CallGuards | EASY |  |
| RoslynSentinel.Common/IRateLimiter.cs | 9 | IRateLimiter | ~ | CallGuards | EASY |  |
| RoslynSentinel.Common/LoopLatchOptions.cs | 32 | LoopLatchOptions | ~ | CallGuards | EASY |  |
| RoslynSentinel.Common/MutationCircuitBreaker.cs | 227 | MutationCircuitBreaker | ~ | CallGuards | EASY |  |
| RoslynSentinel.Common/OrientationBreakerOptions.cs | 16 | OrientationBreakerOptions | ~ | CallGuards | EASY |  |
| RoslynSentinel.Common/OrientationCircuitBreaker.cs | 124 | OrientationCircuitBreaker | ~ | CallGuards | EASY |  |
| RoslynSentinel.Common/ToolCallRateLimiter.cs | 100 | ToolCallRateLimiter | ~ | CallGuards | EASY |  |
| RoslynSentinel.Common/ToolLoopLatch.cs | 225 | LoopLatchAgentState, ToolLoopLatch | ~ | CallGuards | EASY |  |
| RoslynSentinel.Common/UnrecoverableBreakerAttribute.cs | 133 | UnrecoverableBreakerAccess, UnrecoverableBreakerAttribute, UnrecoverableBreakerPolicy | RoslynSentinel | CallGuards | MEDIUM | namespace RoslynSentinel (not Common); uses MCP SDK |
| RoslynSentinel.Common/UnrecoverableCircuitBreaker.cs | 81 | UnrecoverableCircuitBreaker | ~ | CallGuards | EASY |  |
| RoslynSentinel.Common/ChildProcessCapture.cs | 364 | ChildProcessCaptureResult, ChildProcessCapture | ~ | ChildProcess | EASY |  |
| RoslynSentinel.Common/ChildProcessRequest.cs | 49 | ChildProcessRequest | ~ | ChildProcess | EASY |  |
| RoslynSentinel.Common/AgentOperatingModeOptions.cs | 108 | AgentOperatingMode, AgentOperatingModeOptions | ~ | Configuration | EASY |  |
| RoslynSentinel.Common/ChangedContentOptions.cs | 13 | ChangedContentOptions | ~ | Configuration | EASY |  |
| RoslynSentinel.Common/Configuration/ExternalEnvironmentSettings.cs | 14 | ExternalEnvironmentSettings | ~ | Configuration | EASY |  |
| RoslynSentinel.Common/Configuration/StartupSetting.cs | 445 | SettingScope, SettingSource, SettingKind, ConfigurationProblemKind, StartupSettingGroupAttribute, TryParseSetting, StartupArgs, SettingRead, StartupSetting, StartupSetting | ~ | Configuration | EASY |  |
| RoslynSentinel.Common/Configuration/StartupSettings.cs | 474 | ConfigurationProblem, ConfigurationReport, ConfigurationInvalidException, StartupSettingDeclarationException, StartupSettings | ~ | Configuration | EASY |  |
| RoslynSentinel.Common/FullSuiteStalenessOptions.cs | 41 | FullSuiteStalenessOptions | ~ | Configuration | EASY |  |
| RoslynSentinel.Common/LiftRenamesOptions.cs | 42 | LiftRenamesOptions | ~ | Configuration | EASY |  |
| RoslynSentinel.Common/SentinelConfiguration.cs | 112 | SentinelConfiguration | ~ | Configuration | EASY |  |
| RoslynSentinel.Common/SentinelHostOptions.cs | 73 | OperatingMode, SentinelHostOptions, HostTransport, RespawnPolicy, HttpBindScope | ~ | Configuration | EASY | also holds OperatingMode, RespawnPolicy, HttpBindScope |
| RoslynSentinel.Common/ContentFingerprint.cs | 21 | ContentFingerprint | ~ | ContentHash | EASY |  |
| RoslynSentinel.Common/ContentHashAttributeGenerator.cs | 63 | ContentHashAttributeSource, ContentHashAttribute(i) | ~ | ContentHash | EASY |  |
| RoslynSentinel.Common/ContentHasher.cs | 20 | ContentHasher | ~ | ContentHash | EASY |  |
| RoslynSentinel.Common/AntiPatternFinding.cs | 14 | AntiPatternFinding | ~ | Data | EASY |  |
| RoslynSentinel.Common/AsyncSafetyReport.cs | 4 | AsyncSafetyReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/BestInsertionResult.cs | 35 | BestInsertionResult | ~ | Data | EASY |  |
| RoslynSentinel.Common/CallGraphNode.cs | 10 | CallGraphNode | ~ | Data | EASY |  |
| RoslynSentinel.Common/ChangedFile.cs | 12 | ChangedFile | ~ | Data | EASY |  |
| RoslynSentinel.Common/CircularDependencyChain.cs | 4 | CircularDependencyChain | ~ | Data | EASY |  |
| RoslynSentinel.Common/CodeInventoryReport.cs | 11 | CodeInventoryReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/CommentingResult.cs | 48 | CommentingResult | ~ | Data | EASY |  |
| RoslynSentinel.Common/ComprehensiveHealthReport.cs | 12 | ComprehensiveHealthReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/DeadCodeReport.cs | 4 | DeadCodeReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/DependencyReport.cs | 4 | DependencyReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/DirectiveKind.cs | 8 | DirectiveKind | ~ | Data | EASY |  |
| RoslynSentinel.Common/EngineProgress.cs | 8 | EngineProgress | ~ | Data | EASY |  |
| RoslynSentinel.Common/FileOutlineResult.cs | 23 | FileOutlineResult | ~ | Data | EASY |  |
| RoslynSentinel.Common/GenerateToStringResult.cs | 34 | GenerateToStringResult | ~ | Data | EASY |  |
| RoslynSentinel.Common/GroupedCountSummary.cs | 16 | GroupedCountSummary | ~ | Data | EASY |  |
| RoslynSentinel.Common/ImpactReport.cs | 26 | ImpactReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/InterfaceCandidateReport.cs | 4 | InterfaceCandidateReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/IssueCategoryCount.cs | 4 | IssueCategoryCount | ~ | Data | EASY |  |
| RoslynSentinel.Common/LargeMethodReport.cs | 4 | LargeMethodReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/LargeTypeReport.cs | 4 | LargeTypeReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/NamespacePathMismatch.cs | 13 | NamespacePathMismatch | ~ | Data | EASY |  |
| RoslynSentinel.Common/NamespacePathMismatchReport.cs | 21 | NamespacePathMismatchReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/OutlineItem.cs | 8 | OutlineItem | ~ | Data | EASY |  |
| RoslynSentinel.Common/OutlineTypeItem.cs | 7 | OutlineTypeItem | ~ | Data | EASY |  |
| RoslynSentinel.Common/PathCoverageReport.cs | 4 | PathCoverageReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/PathDrivenTestCase.cs | 12 | PathDrivenTestCase | ~ | Data | EASY |  |
| RoslynSentinel.Common/PathDrivenTestReport.cs | 11 | PathDrivenTestReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/PathInputConstraint.cs | 7 | PathInputConstraint | ~ | Data | EASY |  |
| RoslynSentinel.Common/PerformanceIssueReport.cs | 4 | PerformanceIssueReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/ProjectDependencyReport.cs | 8 | ProjectDependencyReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/ProjectFilesAndDependencies.cs | 9 | ProjectFilesAndDependencies | ~ | Data | EASY |  |
| RoslynSentinel.Common/ProjectHealthSummary.cs | 4 | ProjectHealthSummary | ~ | Data | EASY |  |
| RoslynSentinel.Common/ProjectInfoEntry.cs | 5 | ProjectInfoEntry | ~ | Data | EASY |  |
| RoslynSentinel.Common/ReferenceInfo.cs | 9 | ReferenceInfo | ~ | Data | EASY |  |
| RoslynSentinel.Common/ReplaceNodesResult.cs | 19 | ReplaceNodesResult | ~ | Data | EASY |  |
| RoslynSentinel.Common/ReverseCallGraphNode.cs | 10 | ReverseCallGraphNode | ~ | Data | EASY |  |
| RoslynSentinel.Common/SecurityIssueReport.cs | 4 | SecurityIssueReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/SolutionFolderItem.cs | 5 | SolutionFolderItem | ~ | Data | EASY |  |
| RoslynSentinel.Common/SolutionItemFile.cs | 9 | SolutionItemFile | ~ | Data | EASY |  |
| RoslynSentinel.Common/SolutionItemsAllResult.cs | 5 | SolutionItemsAllResult | ~ | Data | EASY |  |
| RoslynSentinel.Common/SolutionSymbolEntry.cs | 5 | SolutionSymbolEntry | ~ | Data | EASY |  |
| RoslynSentinel.Common/SourceTransformResult.cs | 17 | SourceTransformResult | ~ | Data | EASY |  |
| RoslynSentinel.Common/StackOverflowFinding.cs | 12 | StackOverflowFinding | ~ | Data | EASY |  |
| RoslynSentinel.Common/StackOverflowReport.cs | 10 | StackOverflowReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/StackOverflowRisk.cs | 7 | StackOverflowRisk | ~ | Data | EASY |  |
| RoslynSentinel.Common/TestComplexityReport.cs | 4 | TestComplexityReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/TestSkeletonReport.cs | 4 | TestSkeletonReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/TextSearchMatch.cs | 5 | TextSearchMatch | ~ | Data | EASY |  |
| RoslynSentinel.Common/TextSearchResult.cs | 14 | TextSearchResult | ~ | Data | EASY |  |
| RoslynSentinel.Common/TypeHierarchyEntry.cs | 9 | TypeHierarchyEntry | ~ | Data | EASY |  |
| RoslynSentinel.Common/TypeHierarchyReport.cs | 43 | TypeHierarchyReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/VariableAccess.cs | 12 | VariableAccess | ~ | Data | EASY |  |
| RoslynSentinel.Common/VariableLifetimeReport.cs | 49 | VariableLifetimeReport | ~ | Data | EASY |  |
| RoslynSentinel.Common/AppliedChangeSummary.cs | 206 | AppliedChangeSummary | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/AppliedEditSpan.cs | 40 | AppliedEditSpan | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/ApplyCancellationTokenToFileResult.cs | 28 | ApplyCancellationTokenToFileResult | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/ApplyChangesResult.cs | 71 | ApplyChangesResult | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/ApplyOutcome.cs | 50 | ApplyOutcome | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/CollateralChangeGuard.cs | 154 | CollateralChangeKind, CollateralChangeViolation, CollateralChangeGuard | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/ContextHelper.cs | 543 | ContextHelper  [EXT: ContextHelper] | ~ | EditApplication | HUB-deferred | EXT; hub assignment is a hypothesis (543 lines, not read) |
| RoslynSentinel.Common/DocumentChangeSet.cs | 48 | DocumentChangeSet | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/DocumentEditResult.cs | 111 | EditOutcome, DocumentEditResult | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditOutcomeExtensions.cs | 32 | EditOutcomeExtensions  [EXT: EditOutcomeExtensions] | ~ | EditApplication | HUB-deferred | EXT: waits for ChangeNamespace fix (D-Q16). |
| RoslynSentinel.Common/FileLineChange.cs | 150 | FileLineChange | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/FileMoveMemory.cs | 102 | FileMoveMemory | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/MultiDocumentEditResult.cs | 20 | MultiDocumentEditResult | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/ProjectEditResult.cs | 49 | ProjectEditResult | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/RoslynFormattingHelper.cs | 585 | RoslynFormattingHelper | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/UndoLastOnlyGuard.cs | 190 | UndoLastOnlyGuard | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/ValidateAndApplyHelper.cs | 227 | ValidateAndApplyHelper | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/ValidateAndApplyService.cs | 339 | ValidateAndApplyService | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/ValidationEngine.cs | 324 | ValidationEngine, ValidationCandidateResult | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/WriteRefusal.cs | 105 | WriteRefusal | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/WriteToolAdviceHelper.cs | 245 | WriteEscapeRoute, RejectedContentShape, WriteAdvice, WriteToolAdviceHelper | ~ | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/AgentLoop/ErrorPolicyDocument.cs | 160 | ErrorPolicyDocument | ~.AgentLoop | ErrorPolicy | EASY | namespace Common.AgentLoop (4th subfolder); shared with server (Phase 6) |
| RoslynSentinel.Common/ErrorPolicyClassifier.cs | 104 | ErrorPolicyTargetKind, ErrorPolicyClassifier | ~ | ErrorPolicy | EASY |  |
| RoslynSentinel.Common/ErrorPolicyIntentTable.cs | 258 | ErrorPolicyIntent, ErrorPolicyIntentTable | ~ | ErrorPolicy | EASY |  |
| RoslynSentinel.Common/ErrorPolicyOptions.cs | 194 | ErrorPolicyOptions, ErrorPolicyMode, ErrorPolicyKey, ErrorPolicyKeys | ~ | ErrorPolicy | EASY |  |
| RoslynSentinel.Common/EngineError.cs | 58 | EngineErrorCode, EngineError | ~ | ErrorVocabulary | HUB-deferred |  |
| RoslynSentinel.Common/ToolErrorMapper.cs | 74 | ToolErrorMapper | RoslynSentinel.Services.Core | ErrorVocabulary | TOOL-LAYER | namespace Services.Core |
| RoslynSentinel.Common/ToolException.cs | 366 | ToolException, SolutionNotLoadedException, SolutionLoadTimeoutException, ToolNotFoundException, ToolInvalidArgumentException, BuildNotRunException, TestRunNotRunException, ToolTimedOutException, NoProjectsException, ToolAmbiguousMatchException, ToolTargetIneligibleException, ToolPreconditionException, DiffApplyException, ToolNotImplementedException, SessionHaltedException, GlobSyntaxException, BatchEditFailure, ToolBatchEditException | ~ | ErrorVocabulary | HUB-deferred | deferred (D-Q5); BatchEditFailure/ToolBatchEditException may belong to EditApplication (unverified) |
| RoslynSentinel.Common/DataTag.cs | 72 | DataTag | ~ | Hints | TOOL-LAYER |  |
| RoslynSentinel.Common/FailureRouter.cs | 213 | FailureRouter | ~ | Hints | TOOL-LAYER |  |
| RoslynSentinel.Common/GuidanceHint.cs | 18 | GuidanceHint | ~ | Hints | TOOL-LAYER |  |
| RoslynSentinel.Common/ItemFailure.cs | 63 | FailureReason, ToolHint, ItemFailure, ItemContext | ~ | Hints | TOOL-LAYER |  |
| RoslynSentinel.Common/NextStepText.cs | 24 | NextStepText | ~ | Hints | TOOL-LAYER |  |
| RoslynSentinel.Common/ResponseHint.cs | 20 | ResponseHintKind, ResponseHint | ~ | Hints | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolCallHint.cs | 321 | ToolCallHint | RoslynSentinel.Services.Core.Hints | Hints | TOOL-LAYER | namespace Services.Core.Hints |
| RoslynSentinel.Common/ToolGraph.cs | 126 | ToolDescriptor, ToolGraph, ToolHints | ~ | Hints | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolParameterSpec.cs | 7 | ToolParameterSpec | RoslynSentinel.Services.Core.Hints | Hints | TOOL-LAYER | namespace Services.Core.Hints |
| RoslynSentinel.Common/ToolSignatureCatalog.cs | 233 | ToolSignatureCatalog | RoslynSentinel.Services.Core.Hints | Hints | TOOL-LAYER | namespace Services.Core.Hints |
| RoslynSentinel.Common/ToolSignatureCatalogReflection.cs | 100 | ToolSignatureCatalogReflection | RoslynSentinel.Services.Core.Hints | Hints | TOOL-LAYER | namespace Services.Core.Hints |
| RoslynSentinel.Common/IdleRestartOptions.cs | 37 | IdleRestartOptions | ~ | Lifecycle | EASY |  |
| RoslynSentinel.Common/IdleRestartPolicy.cs | 121 | IdleRestartCheckRequest, IdleRestartPolicy | ~ | Lifecycle | EASY |  |
| RoslynSentinel.Common/IdleRestartState.cs | 48 | IdleRestartState | ~ | Lifecycle | EASY |  |
| RoslynSentinel.Common/LatestBuildFile.cs | 67 | LatestBuildRecord, LatestBuildFile | ~ | Lifecycle | EASY |  |
| RoslynSentinel.Common/LaunchBuildMarker.cs | 155 | LaunchBuildResult, LaunchBuildMarker | ~ | Lifecycle | EASY |  |
| RoslynSentinel.Common/ProcessExitScheduler.cs | 30 | ProcessExitScheduler | ~ | Lifecycle | EASY |  |
| RoslynSentinel.Common/ResponseGatedProcessExit.cs | 143 | ResponseGatedProcessExit | ~ | Lifecycle | MEDIUM | uses MCP SDK |
| RoslynSentinel.Common/RuntimeStateRetention.cs | 245 | RuntimeStateRetention | ~ | Lifecycle | MEDIUM |  |
| RoslynSentinel.Common/ServerActivityTracker.cs | 71 | ServerActivityTracker | ~ | Lifecycle | EASY |  |
| RoslynSentinel.Common/ServerBinaryStaleness.cs | 450 | LoadedBinary, StaleAssembly, StaleCommit, ServerBinaryStalenessReport, ServerBinaryStaleness | ~ | Lifecycle | MEDIUM |  |
| RoslynSentinel.Common/ServerInstanceIdentity.cs | 13 | ServerInstanceIdentity | ~ | Lifecycle | EASY |  |
| RoslynSentinel.Common/StoppedByScriptMarker.cs | 10 | StoppedByScriptMarker | ~ | Lifecycle | EASY |  |
| RoslynSentinel.Common/SentinelCallToolResult.cs | 631 | ServerBuildInfo, ToolErrorCode, IFindingsEnvelope, SentinelCallToolResult, SentinelCallToolResult, ResultError, LargeResultInfo, ToolOptionsResult | ~ | Lifecycle / ErrorVocabulary / ResultEnvelope / ResultDelivery | MULTI | ServerBuildInfo->Lifecycle; ToolErrorCode->ErrorVocabulary; IFindingsEnvelope, SentinelCallToolResult (2 decls), ResultError->ResultEnvelope (hub); LargeResultInfo, ToolOptionsResult->ResultDelivery (tool layer) |
| RoslynSentinel.Common/EditorConfigEolReader.cs | 88 | EditorConfigEolReader | ~ | LineEndings | EASY |  |
| RoslynSentinel.Common/EolChangeGuard.cs | 106 | EolCounts, EolChangeGuard | ~ | LineEndings | EASY |  |
| RoslynSentinel.Common/EolFileWriter.cs | 54 | EolFileWriter | ~ | LineEndings | EASY |  |
| RoslynSentinel.Common/EolPolicyOptions.cs | 41 | EolPolicyOptions, EolMode | ~ | LineEndings | EASY |  |
| RoslynSentinel.Common/EolResolver.cs | 92 | EolResolver | ~ | LineEndings | EASY |  |
| RoslynSentinel.Common/EolUtilities.cs | 365 | LineEndingDisplay, EolUtilities | ~ | LineEndings | MEDIUM | ChangeNamespace dry run: 22 files / 110 refs (plan Q6) |
| RoslynSentinel.Common/EolWritePolicy.cs | 37 | EolWritePolicy | ~ | LineEndings | EASY |  |
| RoslynSentinel.Common/FoldComparison.cs | 51 | FoldComparisonOutcome, FoldComparison | ~ | LineEndings | EASY | alt WorkspaceManagement (disk-vs-memory compare) |
| RoslynSentinel.Common/IEolResolver.cs | 8 | IEolResolver | ~ | LineEndings | EASY |  |
| RoslynSentinel.Common/Workspace/EolPrePass.cs | 83 | EolPrePass(i) | ~ | LineEndings | EASY |  |
| RoslynSentinel.Common/Workspace/EolPrePassResult.cs | 8 | EolPrePassResult(i) | ~ | LineEndings | EASY |  |
| RoslynSentinel.Common/WorkspaceMutatorEolExtensions.cs | 22 | WorkspaceMutatorEolExtensions  [EXT: WorkspaceMutatorEolExtensions] | ~ | LineEndings | MEDIUM | EXT: waits for ChangeNamespace fix (D-Q16). |
| RoslynSentinel.Common/ILlmClient.cs | 8 | ILlmClient | ~ | Llm | EASY |  |
| RoslynSentinel.Common/LlmOptions.cs | 190 | LlmOptions | ~ | Llm | EASY |  |
| RoslynSentinel.Common/LmStudioClient.cs | 205 | LmStudioClient | ~ | Llm | EASY |  |
| RoslynSentinel.Common/PromptTokenEstimator.cs | 22 | PromptTokenEstimator | ~ | Llm | EASY |  |
| RoslynSentinel.Common/SubAgentResult.cs | 56 | SubAgentResponseFormat, SubAgentResult | ~ | Llm | EASY |  |
| RoslynSentinel.Common/CrossProcessWriteLock.cs | 165 | CrossProcessWriteLock, WriteLockHolder, CrossProcessWriteLockOptions, WriteLockLease, WriteLockAcquireResult | ~ | Locking | EASY |  |
| RoslynSentinel.Common/FilePathLock.cs | 130 | FilePathLock | ~ | Locking | EASY |  |
| RoslynSentinel.Common/AmbiguousCandidate.cs | 5 | AmbiguousCandidate | ~ | Lookup | MEDIUM |  |
| RoslynSentinel.Common/ISymbolResolver.cs | 13 | ISymbolResolver | ~ | Lookup | MEDIUM |  |
| RoslynSentinel.Common/MissingParameterListResolver.cs | 68 | MissingParameterListResolver | ~ | Lookup | MEDIUM |  |
| RoslynSentinel.Common/NameTargetLookup.cs | 61 | NameTargetLookup | ~ | Lookup | MEDIUM |  |
| RoslynSentinel.Common/NonProjectFile.cs | 111 | NonProjectFileStatus, NonProjectFile | ~ | Lookup | MEDIUM |  |
| RoslynSentinel.Common/ProjectLookup.cs | 31 | ProjectLookup | ~ | Lookup | MEDIUM |  |
| RoslynSentinel.Common/SolutionProjectLocator.cs | 44 | SolutionProjectLocator | ~ | Lookup | MEDIUM |  |
| RoslynSentinel.Common/SymbolHandle.cs | 22 | SymbolHandle | ~ | Lookup | MEDIUM |  |
| RoslynSentinel.Common/SymbolResolution.cs | 20 | SymbolResolution | ~ | Lookup | MEDIUM |  |
| RoslynSentinel.Common/SymbolResolver.cs | 35 | SymbolResolver | ~ | Lookup | MEDIUM |  |
| RoslynSentinel.Common/SymbolValidator.cs | 79 | SymbolValidationResult, SymbolValidator(i) | ~ | Lookup | MEDIUM |  |
| RoslynSentinel.Common/SymbolWireResolver.cs | 230 | SymbolWireResolver | ~ | Lookup | MEDIUM |  |
| RoslynSentinel.Common/AsyncMigrationProgressReport.cs | 23 | AsyncMigrationProgressReport | ~ | Migration | MEDIUM |  |
| RoslynSentinel.Common/BridgeAppliedInfo.cs | 40 | BridgeAppliedInfo | ~ | Migration | MEDIUM |  |
| RoslynSentinel.Common/BridgeBatchResult.cs | 71 | BridgeBatchResult | ~ | Migration | MEDIUM |  |
| RoslynSentinel.Common/BridgeSkippedInfo.cs | 19 | BridgeSkippedInfo | ~ | Migration | MEDIUM |  |
| RoslynSentinel.Common/FlagMigrationCandidateResult.cs | 34 | FlagMigrationCandidateResult | ~ | Migration | MEDIUM |  |
| RoslynSentinel.Common/MigrationCandidateFinding.cs | 38 | MigrationCandidateFinding | ~ | Migration | MEDIUM |  |
| RoslynSentinel.Common/MigrationEnvelope.cs | 81 | MigrationErrorCode, MigrationEnvelope, ClassCandidateSummary, ClassCandidateSummarySlim, TopCandidateSummaryEntry, MigrationScanSummary | ~ | Migration | MEDIUM |  |
| RoslynSentinel.Common/MigrationLedger.cs | 281 | LedgerOperation, LedgerEntry, LedgerSnapshot, LedgerData(i), MigrationLedger | ~ | Migration | MEDIUM | migration-phase ledger (read); not the scoped operation ledger |
| RoslynSentinel.Common/BatchTypes.cs | 709 | BatchTargetInput, BatchTarget, AsyncifyPhaseCount, AsyncifyPhaseBreakdown, BatchResultSummary, AsyncifyLoopResult, FailureDetail, FailureSummary, HandlerExtractTarget, UpliftTarget, RunUpliftInput, FlagCandidateTarget, FlagCandidatesInput, AsyncifyInput, BridgeAsyncMethodsResult, UpliftCallersResult, AsyncMigrateInput, SnippetEdit, ModifierEdit, AttributeEdit, BaseTypeEdit | ~ | Migration / ToolVocabulary | MULTI | Migration (17 types): BatchTargetInput, BatchTarget, AsyncifyPhaseCount, AsyncifyPhaseBreakdown, BatchResultSummary, AsyncifyLoopResult (implements IOperationResult), FailureDetail, FailureSummary, HandlerExtractTarget, UpliftTarget, RunUpliftInput, FlagCandidateTarget, FlagCandidatesInput, AsyncifyInput, BridgeAsyncMethodsResult, UpliftCallersResult, AsyncMigrateInput; ToolVocabulary (tool layer, 4 types): SnippetEdit, ModifierEdit, AttributeEdit, BaseTypeEdit |
| RoslynSentinel.Common/FileNotFoundMessage.cs | 336 | FileNotFoundMessage | ~ | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/MissingTargetKinds.cs | 121 | MissingTargetKinds | ~ | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/NotFoundEvidence.cs | 610 | NotFoundEvidence | ~ | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/NotFoundInventoryOptions.cs | 54 | NotFoundInventoryOptions | ~ | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/NotFoundMemberInventory.cs | 250 | NotFoundMemberInventory(i) | ~ | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/ProjectNotFoundDetail.cs | 53 | ProjectNotFoundDetail | ~ | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/SpeculativeAdvice.cs | 75 | SpeculativeAdvice | ~ | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/SymbolNotFoundDetail.cs | 457 | SymbolCandidate, SymbolNotFoundDetail | ~ | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/EditAttributionFindings.cs | 97 | EditAttributionFindings | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/EditAttributionLedger.cs | 145 | EditAttributionOp, EditAttribution, EditAttributionLedger, IEditAttributionLedgerProvider | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/EditAttributionWording.cs | 66 | EditAttributionWording | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/EditEffect.cs | 75 | EditEffectKind, EditEffect | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/EditEffectEvidence.cs | 576 | EditEffectEvidence | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/EditEffectIndex.cs | 261 | EditEffectIndex, IEditEffectIndexProvider | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/EditEffectNames.cs | 87 | EditEffectNames | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/EditEffectSeeder.cs | 161 | EditEffectSeeder | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/IObservedContentLedger.cs | 17 | IObservedContentLedger | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/IScopedOperationLedger.cs | 21 | IScopedOperationLedger | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/LedgerEntryBase.cs | 63 | LedgerEntryBase, CallSiteStatus, CallSiteLedgerEntry | ~ | OperationLedger | HUB-deferred | scoped-operation call-site ledger base (read) |
| RoslynSentinel.Common/LedgerMessages.cs | 23 | LedgerMessages | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/ObservedContentExtensions.cs | 32 | ObservedContentExtensions  [EXT: ObservedContentExtensions] | ~ | OperationLedger | HUB-deferred | EXT: waits for ChangeNamespace fix (D-Q16). |
| RoslynSentinel.Common/OperationBlobHelper.cs | 57 | OperationBlobHelper | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationBlobWriter.cs | 367 | BlobWriteResult, OperationBlobWriter | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationDetailResult.cs | 31 | OperationDetailResult | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationItemRecord.cs | 90 | OperationItemRecord | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationOutcome.cs | 38 | ItemRecordOutcome, ItemOutcome, OperationOutcome | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationSummary.cs | 177 | OperationSummary | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/ScopedOperationLedgerEngine.cs | 182 | ScopedOperationLedgerEngine | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/Workspace/ObservedHashLedger.cs | 53 | ObservedHashLedger(i) | ~ | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/DocPathGuard.cs | 110 | DocPathGuard | ~ | Paths | EASY |  |
| RoslynSentinel.Common/FileIoHelper.cs | 72 | FileIoHelper | ~ | Paths | EASY |  |
| RoslynSentinel.Common/FilePathWrapper.cs | 219 | FilePathFailureReason, FilePathWrapper, FilePathJsonConverter | ~ | Paths | MEDIUM | widest consumer set (roadmap: 61 Common files use lookup/path identity) |
| RoslynSentinel.Common/RepoRootLocator.cs | 95 | RepoRootLocator | ~ | Paths | EASY |  |
| RoslynSentinel.Common/ScratchRoot.cs | 78 | ScratchRoot | ~ | Paths | EASY |  |
| RoslynSentinel.Common/ServerInstancePaths.cs | 80 | ServerInstancePaths | ~ | Paths | EASY |  |
| RoslynSentinel.Common/Workspace/SolutionPathResolver.cs | 95 | SolutionPathResolver(i) | ~ | Paths | EASY |  |
| RoslynSentinel.Common/DocumentLookup.cs | 560 | PathComparison, DocumentLookupStatus, DocumentLookupResult, DocumentScopeKind, DocumentScope, FileCandidate, DocumentLookup | ~ | Paths / Lookup | MULTI | PathComparison->Paths; DocumentLookupStatus, DocumentLookupResult, DocumentScopeKind, DocumentScope, FileCandidate, DocumentLookup->Lookup |
| RoslynSentinel.Common/RepoQuery.cs | 61 | WorkingTreeChange(i), ChangedCommit(i), IRepoQuery(i), RepoQueryProvider(i), IRepoProbe | ~ | RepoQuery | EASY | IRepoProbe public; other 3 internal |
| RoslynSentinel.Common/DetachedPayloads.cs | 72 | IDetachedPayloadSource(i), DetachedPayloads(i) | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/InlineBudgetClass.cs | 15 | InlineBudgetClass | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/InlineBudgetOptions.cs | 30 | InlineBudgetOptions | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/InlineBudgetSignal.cs | 52 | InlineBudgetSignal | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/IToolResultMarshaller.cs | 35 | IToolResultMarshaller | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/LargeResultHelper.cs | 236 | LargeResultHelper, ResultWrapper, ResultWrapperType | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/LargeResultHints.cs | 36 | LargeResultHints | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/McpProgressAdapter.cs | 21 | McpProgressAdapter, McpProgressExtensions  [EXT: McpProgressExtensions] | ~ | ResultDelivery | TOOL-LAYER | EXT: waits for ChangeNamespace fix (D-Q16). uses MCP SDK |
| RoslynSentinel.Common/OffloadPointerResult.cs | 47 | OffloadPointerResult | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/OversizeUnitSignal.cs | 53 | OversizeUnitSignal | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/PagingHints.cs | 49 | PagingOrder, PagingHints | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/ResultMarshallerOptions.cs | 43 | ResultMarshallerMode, ResultMarshallerOptions | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/ResultPager.cs | 525 | ResultPager | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/SentinelToolFactory.cs | 352 | SentinelToolFactory | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/SequenceMessages.cs | 85 | SequenceMessages | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/SequencePager.cs | 561 | SequencePager, SequenceKind, SequenceDescriptor, SequencePage | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolGuidanceCollector.cs | 114 | ToolGuidanceCollector | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolResultMarshaller.cs | 628 | ToolResultMarshaller | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/WirePathOptions.cs | 23 | WirePathOptions | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/WirePathRewriter.cs | 310 | WirePathRewriter | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/Finding.cs | 9 | Finding, FindingSeverity | ~ | ResultEnvelope | HUB-deferred |  |
| RoslynSentinel.Common/IOperationError.cs | 33 | IOperationError | ~ | ResultEnvelope | HUB-deferred |  |
| RoslynSentinel.Common/IOperationResult.cs | 26 | IOperationResult | ~ | ResultEnvelope | HUB-deferred |  |
| RoslynSentinel.Common/IResultStatus.cs | 94 | ResultStatus, ResultStatusExtensions  [EXT: ResultStatusExtensions] | ~ | ResultEnvelope | HUB-deferred | EXT: waits for ChangeNamespace fix (D-Q16). |
| RoslynSentinel.Common/OmittedPart.cs | 13 | OmittedPart | ~ | ResultEnvelope | HUB-deferred |  |
| RoslynSentinel.Common/ReadEnvelope.cs | 113 | ReadEnvelope, ReadEnvelopeThresholds, ReadEnvelopeBuilder | ~ | ResultEnvelope | HUB-deferred |  |
| RoslynSentinel.Common/SummarizeListResult.cs | 80 | SummarizeListResult, FileHitCount, ProjectHitCount, ListSummary | ~ | ResultEnvelope | HUB-deferred |  |
| RoslynSentinel.Common/ToolErrorDetail.cs | 19 | ToolErrorDetail | ~ | ResultEnvelope | HUB-deferred |  |
| RoslynSentinel.Common/BatchFailureMessage.cs | 101 | BatchFailureMessage | ~ | Snippets | EASY | text rule for failed multi-edit batches; alt ErrorVocabulary |
| RoslynSentinel.Common/BatchSnippetMiss.cs | 33 | SnippetWindowScore, BatchSnippetMiss | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/CandidateScoreAnalyzer.cs | 62 | CandidateScoreAnalyzer | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/DiffEngine.cs | 504 | DiffEngine, DiffApplyResult | ~ | Snippets | MEDIUM | alternative: EditApplication hub (unified-diff apply) |
| RoslynSentinel.Common/DiffHunkAnalyzer.cs | 165 | DiffHunkAnalyzer | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/DiffHunkFailure.cs | 9 | DiffHunkFailure | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/LineBlockAligner.cs | 79 | LineBlockAligner(i), Alignment(i) | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/NameCandidates.cs | 103 | NameCandidates | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/NearMissCorrection.cs | 50 | NearMissCorrection | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/NearMissOptions.cs | 78 | NearMissOptions, NearMissNameDisplay | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/NearMissRecorder.cs | 103 | NearMissRecorder | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/NearMissSubstitution.cs | 26 | NearMissSubstitution | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/ReplaceSnippetOptions.cs | 36 | ReplaceSnippetOptions | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/ReplaceSnippetResult.cs | 17 | ReplaceSnippetResult | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/SnippetClosestWindow.cs | 13 | SnippetClosestWindow | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/SnippetFailureDetail.cs | 26 | SnippetFailureDetail | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/SnippetFilterStep.cs | 11 | SnippetFilterStep | ~ | Snippets | EASY |  |
| RoslynSentinel.Common/ToolTelemetry.cs | 434 | ToolTelemetry | ~ | Telemetry | EASY |  |
| RoslynSentinel.Common/ToolTelemetryFlusher.cs | 163 | ToolTelemetryFlusher | ~ | Telemetry | EASY |  |
| RoslynSentinel.Common/ToolTelemetrySnapshot.cs | 40 | ToolTelemetrySnapshot, ToolCallStats | ~ | Telemetry | EASY |  |
| RoslynSentinel.Common/BatchItemFieldAttribute.cs | 18 | BatchItemFieldAttribute | ~ | ToolMetadata | TOOL-LAYER |  |
| RoslynSentinel.Common/ConsumesAttribute.cs | 22 | ConsumesAttribute | ~ | ToolMetadata | TOOL-LAYER |  |
| RoslynSentinel.Common/ExternalInputRequiredAttribute.cs | 22 | ExternalInputRequiredAttribute | ~ | ToolMetadata | TOOL-LAYER |  |
| RoslynSentinel.Common/InlineBudgetAttribute.cs | 14 | InlineBudgetAttribute | ~ | ToolMetadata | TOOL-LAYER |  |
| RoslynSentinel.Common/ProducesAttribute.cs | 30 | ProducesAttribute | ~ | ToolMetadata | TOOL-LAYER |  |
| RoslynSentinel.Common/ResultRecordsAttribute.cs | 13 | ResultRecordsAttribute | ~ | ToolMetadata | TOOL-LAYER |  |
| RoslynSentinel.Common/SupportsBatchingAttribute.cs | 27 | SupportsBatchingAttribute | ~ | ToolMetadata | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolOptionAttribute.cs | 58 | ToolOptionAttribute, ToolOptionTag | ~ | ToolMetadata | TOOL-LAYER |  |
| RoslynSentinel.Common/ActiveToolSurface.cs | 139 | ActiveToolSurface | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/IKnownToolClassNames.cs | 8 | IKnownToolClassNames | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/McpToolSchemaPatcher.cs | 769 | McpToolSchemaPatcher | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/SchemaOptions.cs | 154 | SchemaOptions, SchemaProfile | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/TabToolsetState.cs | 189 | TabToolsetState, TabToolsetStateStore | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolAllowList.cs | 24 | ToolAllowList | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolsetCatalog.cs | 131 | ToolSetName, ToolsetCatalog | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolsetService.cs | 288 | ToolsetChange, ToolsetService | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/DefaultToolSchemaPatches.cs | 86 | DefaultToolSchemaPatches, ConsumesTagsPatch(i), BatchItemFieldsPatch(i), ReplaceSnippetLimitsPatch(i), HiddenParametersPatch(i) | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/IToolSchemaPatch.cs | 32 | IToolSchemaPatch | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/ParameterRules.cs | 101 | ParameterRuleSource, ParameterVisibility, ParameterVisibilityRule, HiddenParameterGroup, ToolParameterSurfaceOptions | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/ParameterSurface.cs | 163 | ParameterSurface, StrippedToolParameters | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/TextRewriteToolSchemaPatch.cs | 34 | TextRewriteToolSchemaPatch | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/ToolRegistry.cs | 58 | ToolRegistry | ~.ToolSurface | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/ToolsetFileLoader.cs | 111 | ToolsetFileLoader | ~.ToolSurface | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/ToolsetModels.cs | 108 | ToolsetDefinition, ToolSurfaceSource, ToolsetProblemKind, ToolsetProblem, ToolsetResolveResult, ToolSurfaceChange, IDeclaredToolCatalog, ToolsetValidationException, ToolSurfaceNames | ~.ToolSurface | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/ToolsetResolver.cs | 178 | ToolsetResolver | ~.ToolSurface | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/ToolSurfaceController.cs | 496 | ToolSurfaceController | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/ToolSurfaceFilter.cs | 81 | ToolSurfaceFilter | ~.ToolSurface | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/ToolSurfaceSnapshot.cs | 62 | ToolSurfaceOrigin, ToolSurfaceTool, ToolSurfaceSnapshot | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/ToolSurfaceStartupPopulation.cs | 46 | ToolSurfaceStartupPopulation | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolSurface/ToolSurfaceStartupRequest.cs | 8 | ToolSurfaceStartupRequest | ~ | ToolSurface | TOOL-LAYER |  |
| RoslynSentinel.Common/CodeTransformCatalogues.cs | 184 | CodeTransformCatalogues | ~ | ToolVocabulary | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolEnums.cs | 500 | GitOperation, GitRemoteOperation, MoveMemberOldMember, ChangeSignatureOldSignature, WrapRangeWrapper, GitStageScope, ToolScope, AnalyzerRulesAction, SolutionItemsKind, ProposedChangeAction, ChangesetFormat, WriteFileOperation, MoveFileNamespaceHandling, MatchKind, NewTypeKind, SymbolKindFilter, InspectSymbolAspect, FindUsagesSearchKind, FindReferencesKind, TypeInfoInclude, ListAllKind, AddRemoveAction, AccessibilityLevel, DeclarationOperation, ParameterEditOperation, DeclarationAction, AttributeModifyAction, NonAccessibilityModifier, TypedMemberKind, AddRemoveViewAction, PreferredTarget, MemberAction, ExtractAsType, IntroduceAsType, DocAction, DocType, AsyncMigrationPattern, BuildVerifyLevel, TestOutcome, TestResultsFilter, TestSuite, ContentHashPurpose, InsertionMemberKind, SyncInterfaceAction, InlineKind, CodeTransformKind, GitResetMode, GitAction, SearchMode, SemanticReplaceOperation, SemanticReplaceMode, NamedArgumentsScope | ~ | ToolVocabulary | TOOL-LAYER | deferred (D-Q5) |
| RoslynSentinel.Common/ToolParams.cs | 200 | ToolParams | ~ | ToolVocabulary | TOOL-LAYER |  |
| RoslynSentinel.Common/DelimitedListParser.cs | 50 | DelimitedListParser | ~ | Utilities | EASY |  |
| RoslynSentinel.Common/SharedJsonOptions.cs | 48 | SharedJsonOptions | ~ | Utilities | EASY |  |
| RoslynSentinel.Common/CompilationWarmupModels.cs | 63 | CompilationWarmupDepth, CompilationWarmupTrigger, CompilationWarmupState, CompilationWarmupResult, CompilationWarmupSnapshot | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/CompilationWarmupOptions.cs | 35 | CompilationWarmupOptions | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/DriftMessages.cs | 123 | DriftMessages | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/EdgeGateLease.cs | 295 | IEdgeGateLeaseSource, EdgeGateWaitResult, EdgeGateLease | ~ | WorkspaceManagement | HUB-deferred | implemented by PersistentWorkspaceManager only |
| RoslynSentinel.Common/HealthReport.cs | 23 | HealthComponents, WorkspaceStatus | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/IBackgroundReloadSource.cs | 14 | IBackgroundReloadSource | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/ISolutionProvider.cs | 59 | ISolutionProvider | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/IWorkspaceHealthReporter.cs | 32 | IWorkspaceHealthReporter | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/IWorkspaceManager.cs | 34 | IWorkspaceManager | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/IWorkspaceMutator.cs | 57 | StaleReadPolicy, IWorkspaceMutator | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/IWorkspaceReader.cs | 75 | ReadSource, IWorkspaceReader | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/IWorkspaceWarmup.cs | 30 | IWorkspaceWarmup | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/PersistentWorkspaceManager.cs | 3556 | PersistentWorkspaceManager | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/Workspace/ReloadTriggerClassifier.cs | 60 | ReloadTriggerClassifier(i) | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/Workspace/SolutionFolderItemReader.cs | 82 | SolutionFolderItemReader(i) | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/Workspace/WatcherPathFilters.cs | 42 | WatcherPathFilters(i) | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/Workspace/WorkspaceFileContent.cs | 53 | WorkspaceFileContent(i) | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/Workspace/WorkspaceStatusBuilder.cs | 38 | WorkspaceStatusBuilder(i) | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceHealthReport.cs | 21 | WorkspaceHealthReport | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceReloadFailure.cs | 211 | WorkspaceReloadTriggerKind, WorkspaceReloadFailure, WorkspaceReloadCause, WorkspaceStaleText, IWorkspaceReloadFailureProvider, ProjectLoadFailedException(i), ProjectLoadFailureCollector(i) | ~ | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/SolutionLoadState.cs | 170 | SolutionLoadStatus, SolutionLoadWait, SolutionLoadState, SolutionNotLoadedMessage | ~ | WorkspaceManagement / NotFound | MULTI | SolutionLoadStatus, SolutionLoadWait, SolutionLoadState->WorkspaceManagement (hub); SolutionNotLoadedMessage->NotFound (hub; hypothesis from name) |

Namespace column: ~ = RoslynSentinel.Common.


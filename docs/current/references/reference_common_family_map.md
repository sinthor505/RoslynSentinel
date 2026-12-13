# Reference: Common family map (which family each RoslynSentinel.Common file belongs to)

**Status:** CURRENT 2026-12-01, updated 2026-12-13. Per-file family assignment for the namespace sweeps ([plan_common_family_namespace_sweep.md](../plans/closed/plan_common_family_namespace_sweep.md) and the hub family sweep that followed, roadmap Phase 4.0b). Paths and namespaces are current as of 2026-12-13; line counts, type lists, tiers and totals are the 2026-12-01 snapshot unless a row says otherwise.

## Purpose

One row per `Common` file: family, tier and top-level types. A family `X` becomes folder `RoslynSentinel.Common/X/` and namespace `RoslynSentinel.Common.X`. Tiers decided which plan sweeps it: EASY and MEDIUM first, HUB-deferred in the hub plan, TOOL-LAYER in Phase 6 (they move to `Services.*`), MULTI files split across families.

## How it works

Generated 2026-12-01 from the loaded solution (read-only). Project then: RoslynSentinel.Common, **324 .cs files, 37,726 lines** (obj/bin excluded; roadmap Appendix B said 308 / 39,583 on 2026-11-27, so the tree moved).
Method: line count = highest line number reported by a per-line text search (matches GetFileOutline totalLinesInFile on 2 spot checks); namespaces and top-level types from text searches of column-0 declarations (nested types are not listed; types not marked (i) are public, (i) = internal/other). Family assignment is from type names and, for 9 files, a header read; the rest is NOT body-verified (hypotheses where noted).
Tiers: EASY = leaf, few inbound; MEDIUM = single family but wide consumers / EXT / many types; HUB-deferred = the 5 hubs named in plan Decision Q3; TOOL-LAYER = Phase 6 moves it to Services; MULTI = types split across families.
Family names added beyond the preferred list (all valid identifiers, no System.*/Microsoft.* collision): Locking, ErrorPolicy, CallContext, CallGuards, ContentHash, AnalyzerRules, RepoQuery, Utilities; hubs WorkspaceManagement, ResultEnvelope, EditApplication, OperationLedger, NotFound; tool layer ToolSurface, Hints, ToolMetadata, ToolVocabulary, ResultDelivery. Not used: Process, Workspace, Text (shadows System.Text).

Files added to `Common` after the snapshot are not all listed (for example `Paging/`, `Resolution/`, `ToolSurface/CallArgs/`, `LinkedDocuments.cs`).

## (d) Per-family totals (2026-12-01 snapshot)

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
| Lookup | MEDIUM | 11 | 658 |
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
| **Total** | | **323** | **37665** |

Added after the 2026-12-01 snapshot (Phase 4.1, owner exception D16): family `EngineHints`, tier EASY (new kind: engine-to-service contract; moves with the result envelope in Phase 6), `RoslynSentinel.Common/EngineHints/IEngineHint.cs` and `IHasFacts.cs`, namespace `RoslynSentinel.Common.EngineHints`. The totals above exclude it.

By tier (snapshot):
- EASY: 143 files, 8894 lines
- HUB-deferred: 80 files, 13908 lines
- MEDIUM: 31 files, 3881 lines
- MULTI: 4 files, 2070 lines
- TOOL-LAYER: 65 files, 8912 lines

## (a) Static classes with extension methods (EXT)

- RoslynSentinel.Common/EditApplication/ContextHelper.cs: ContextHelper -> EditApplication
- RoslynSentinel.Common/BuildModel/DiagnosticReport.cs: DiagnosticReportExtensions, DiagnosticExtensions -> BuildModel
- RoslynSentinel.Common/EditApplication/EditOutcomeExtensions.cs: EditOutcomeExtensions -> EditApplication
- RoslynSentinel.Common/IResultStatus.cs: ResultStatusExtensions -> ResultEnvelope (still at root)
- RoslynSentinel.Common/McpProgressAdapter.cs: McpProgressExtensions -> ResultDelivery (TOOL-LAYER, still at root)
- RoslynSentinel.Common/OperationLedger/ObservedContentExtensions.cs: ObservedContentExtensions -> OperationLedger
- RoslynSentinel.Common/LineEndings/WorkspaceMutatorEolExtensions.cs: WorkspaceMutatorEolExtensions -> LineEndings

## (b) Files whose namespace does not follow `RoslynSentinel.Common[.<folder>]`

- RoslynSentinel.Common/AgentLoop/ErrorPolicyDocument.cs: `RoslynSentinel.Common.AgentLoop` -> ErrorPolicy
- RoslynSentinel.Common/LinkedDocuments.cs: `RoslynSentinel.Engines.Core`
- RoslynSentinel.Common/ToolCallHint.cs, ToolParameterSpec.cs, ToolSignatureCatalog.cs, ToolSignatureCatalogReflection.cs: `RoslynSentinel.Services.Core.Hints` -> Hints
- RoslynSentinel.Common/ToolSurface/CallArgs/CallArg.cs, IToolCallArgs.cs: `RoslynSentinel.Tools.Core.CallArgs`
- RoslynSentinel.Common/ToolSurface/: ToolRegistry, ToolsetFileLoader, ToolsetModels, ToolsetResolver and ToolSurfaceFilter declare `RoslynSentinel.Common.ToolSurface`; the others declare plain `RoslynSentinel.Common`.

## (c) Existing subfolders

The swept families each have a folder of the same name. `ToolSurface/` and `AgentLoop/` predate the sweeps and do not follow the family rule. The old `Workspace/` folder is empty.

## MULTI rows

- RoslynSentinel.Common/SentinelCallToolResult.cs: ServerBuildInfo->Lifecycle; ToolErrorCode->ErrorVocabulary; IErrorItemsEnvelope, SentinelCallToolResult (2 decls), ResultError->ResultEnvelope (hub); LargeResultInfo, ToolOptionsResult->ResultDelivery (tool layer). Not split.
- The other three were split in 75dbe876: `BatchTypes.cs` -> `Migration/BatchTypes.cs` plus four files in `ToolVocabulary/`; `DocumentLookup.cs` -> `Lookup/DocumentLookup.cs` plus `Paths/PathComparison.cs`; `SolutionLoadState.cs` -> `WorkspaceManagement/SolutionLoadState.cs` plus `NotFound/SolutionNotLoadedMessage.cs`.

## Full table (one row per file still in Common)

| File | Lines | Top-level types | Namespace | Family | Tier | Note |
| --- | ---: | --- | --- | --- | --- | --- |
| RoslynSentinel.Common/AnalyzerRules/AnalyzerRuleCatalog.cs | 64 | AnalyzerRuleCategory, AnalyzerRule, AnalyzerRuleCatalog | ~.AnalyzerRules | AnalyzerRules | EASY |  |
| RoslynSentinel.Common/AnalyzerRules/AnalyzerRuleStatus.cs | 5 | AnalyzerRuleStatus | ~.AnalyzerRules | AnalyzerRules | EASY |  |
| RoslynSentinel.Common/AnalyzerRules/AnalyzerRuleStore.cs | 83 | AnalyzerRuleStore | ~.AnalyzerRules | AnalyzerRules | EASY |  |
| RoslynSentinel.Common/BuildModel/BuildResult.cs | 55 | BuildOutcome, BuildResult, BuildFailureBreakdown, BuildProjectErrorCount, BuildFileErrorCount | ~.BuildModel | BuildModel | EASY |  |
| RoslynSentinel.Common/BuildModel/DiagnosticReport.cs | 137 | DiagnosticReport, DiagnosticReportExtensions, DiagnosticInfo, DiagnosticExtensions, DiagnosticGroupSummary, DiagnosticsSummaryResult  [EXT: DiagnosticReportExtensions, DiagnosticExtensions] | ~.BuildModel | BuildModel | EASY |  |
| RoslynSentinel.Common/CallContext/ToolCallContext.cs | 276 | ToolCallContext | ~.CallContext | CallContext | MEDIUM |  |
| RoslynSentinel.Common/CallContext/ToolCallEchoOptions.cs | 36 | ToolCallEchoOptions | ~.CallContext | CallContext | MEDIUM |  |
| RoslynSentinel.Common/CallContext/ToolCallReason.cs | 53 | ToolCallReason, ToolCallReasonJsonConverter | ~.CallContext | CallContext | MEDIUM |  |
| RoslynSentinel.Common/CallContext/ToolCallTranscript.cs | 190 | ToolCallTranscript | ~.CallContext | CallContext | MEDIUM |  |
| RoslynSentinel.Common/CallGuards/BreakerStatusReport.cs | 20 | BreakerStatusReport | ~.CallGuards | CallGuards | EASY |  |
| RoslynSentinel.Common/CallGuards/HaltInfo.cs | 88 | HaltInfo | ~.CallGuards | CallGuards | EASY |  |
| RoslynSentinel.Common/CallGuards/ICircuitBreaker.cs | 102 | ICircuitBreaker, IManualCircuitBreaker, IAutomaticCircuitBreaker, IUnrecoverableBreaker | ~.CallGuards | CallGuards | EASY |  |
| RoslynSentinel.Common/CallGuards/IRateLimiter.cs | 9 | IRateLimiter | ~.CallGuards | CallGuards | EASY |  |
| RoslynSentinel.Common/CallGuards/LoopLatchOptions.cs | 32 | LoopLatchOptions | ~.CallGuards | CallGuards | EASY |  |
| RoslynSentinel.Common/CallGuards/MutationCircuitBreaker.cs | 227 | MutationCircuitBreaker | ~.CallGuards | CallGuards | EASY |  |
| RoslynSentinel.Common/CallGuards/OrientationBreakerOptions.cs | 16 | OrientationBreakerOptions | ~.CallGuards | CallGuards | EASY |  |
| RoslynSentinel.Common/CallGuards/OrientationCircuitBreaker.cs | 124 | OrientationCircuitBreaker | ~.CallGuards | CallGuards | EASY |  |
| RoslynSentinel.Common/CallGuards/ToolCallRateLimiter.cs | 100 | ToolCallRateLimiter | ~.CallGuards | CallGuards | EASY |  |
| RoslynSentinel.Common/CallGuards/ToolLoopLatch.cs | 225 | LoopLatchAgentState, ToolLoopLatch | ~.CallGuards | CallGuards | EASY |  |
| RoslynSentinel.Common/CallGuards/UnrecoverableBreakerAttribute.cs | 133 | UnrecoverableBreakerAccess, UnrecoverableBreakerAttribute, UnrecoverableBreakerPolicy | ~.CallGuards | CallGuards | MEDIUM | uses MCP SDK |
| RoslynSentinel.Common/CallGuards/UnrecoverableCircuitBreaker.cs | 81 | UnrecoverableCircuitBreaker | ~.CallGuards | CallGuards | EASY |  |
| RoslynSentinel.Common/ChildProcess/ChildProcessCapture.cs | 364 | ChildProcessCaptureResult, ChildProcessCapture | ~.ChildProcess | ChildProcess | EASY |  |
| RoslynSentinel.Common/ChildProcess/ChildProcessRequest.cs | 49 | ChildProcessRequest | ~.ChildProcess | ChildProcess | EASY |  |
| RoslynSentinel.Common/Configuration/AgentOperatingModeOptions.cs | 108 | AgentOperatingMode, AgentOperatingModeOptions | ~.Configuration | Configuration | EASY |  |
| RoslynSentinel.Common/Configuration/ChangedContentOptions.cs | 13 | ChangedContentOptions | ~.Configuration | Configuration | EASY |  |
| RoslynSentinel.Common/Configuration/ExternalEnvironmentSettings.cs | 14 | ExternalEnvironmentSettings | ~.Configuration | Configuration | EASY |  |
| RoslynSentinel.Common/Configuration/StartupSetting.cs | 445 | SettingScope, SettingSource, SettingKind, ConfigurationProblemKind, StartupSettingGroupAttribute, TryParseSetting, StartupArgs, SettingRead, StartupSetting, StartupSetting | ~.Configuration | Configuration | EASY |  |
| RoslynSentinel.Common/Configuration/StartupSettings.cs | 474 | ConfigurationProblem, ConfigurationReport, ConfigurationInvalidException, StartupSettingDeclarationException, StartupSettings | ~.Configuration | Configuration | EASY |  |
| RoslynSentinel.Common/Configuration/LiftRenamesOptions.cs | 42 | LiftRenamesOptions | ~.Configuration | Configuration | EASY |  |
| RoslynSentinel.Common/Configuration/SentinelConfiguration.cs | 112 | SentinelConfiguration | ~.Configuration | Configuration | EASY |  |
| RoslynSentinel.Common/Configuration/SentinelHostOptions.cs | 73 | OperatingMode, SentinelHostOptions, HostTransport, RespawnPolicy, HttpBindScope | ~.Configuration | Configuration | EASY | also holds OperatingMode, RespawnPolicy, HttpBindScope |
| RoslynSentinel.Common/ContentHash/ContentFingerprint.cs | 21 | ContentFingerprint | ~.ContentHash | ContentHash | EASY |  |
| RoslynSentinel.Common/ContentHash/ContentHashAttributeGenerator.cs | 63 | ContentHashAttributeSource, ContentHashAttribute(i) | ~.ContentHash | ContentHash | EASY |  |
| RoslynSentinel.Common/ContentHash/ContentHasher.cs | 20 | ContentHasher | ~.ContentHash | ContentHash | EASY |  |
| RoslynSentinel.Common/Data/ChangedFile.cs | 12 | ChangedFile | ~.Data | Data | EASY |  |
| RoslynSentinel.Common/Data/CommentingResult.cs | 48 | CommentingResult | ~.Data | Data | EASY |  |
| RoslynSentinel.Common/Data/DirectiveKind.cs | 8 | DirectiveKind | ~.Data | Data | EASY |  |
| RoslynSentinel.Common/Data/EngineProgress.cs | 8 | EngineProgress | ~.Data | Data | EASY |  |
| RoslynSentinel.Common/Data/ReplaceNodesResult.cs | 19 | ReplaceNodesResult | ~.Data | Data | EASY | leaves Common once its users move |
| RoslynSentinel.Common/Data/SolutionFolderItem.cs | 5 | SolutionFolderItem | ~.Data | Data | EASY |  |
| RoslynSentinel.Common/EditApplication/AppliedChangeSummary.cs | 206 | AppliedChangeSummary | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/AppliedEditSpan.cs | 40 | AppliedEditSpan | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/ApplyCancellationTokenToFileResult.cs | 28 | ApplyCancellationTokenToFileResult | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/ApplyChangesResult.cs | 71 | ApplyChangesResult | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/ApplyOutcome.cs | 50 | ApplyOutcome | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/CollateralChangeGuard.cs | 154 | CollateralChangeKind, CollateralChangeViolation, CollateralChangeGuard | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/ContextHelper.cs | 543 | ContextHelper  [EXT: ContextHelper] | ~.EditApplication | EditApplication | HUB-deferred | EXT |
| RoslynSentinel.Common/EditApplication/DocumentChangeSet.cs | 48 | DocumentChangeSet | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/DocumentEditResult.cs | 111 | EditOutcome, DocumentEditResult | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/EditOutcomeExtensions.cs | 32 | EditOutcomeExtensions  [EXT: EditOutcomeExtensions] | ~.EditApplication | EditApplication | HUB-deferred | EXT |
| RoslynSentinel.Common/EditApplication/FileLineChange.cs | 150 | FileLineChange | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/FileMoveMemory.cs | 102 | FileMoveMemory | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/ProjectEditResult.cs | 49 | ProjectEditResult | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/RoslynFormattingHelper.cs | 585 | RoslynFormattingHelper | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/UndoLastOnlyGuard.cs | 190 | UndoLastOnlyGuard | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/ValidateAndApplyHelper.cs | 227 | ValidateAndApplyHelper | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/ValidateAndApplyService.cs | 339 | ValidateAndApplyService | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/ValidationEngine.cs | 324 | ValidationEngine, ValidationCandidateResult | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/WriteRefusal.cs | 105 | WriteRefusal | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/EditApplication/WriteToolAdviceHelper.cs | 245 | WriteEscapeRoute, RejectedContentShape, WriteAdvice, WriteToolAdviceHelper | ~.EditApplication | EditApplication | HUB-deferred |  |
| RoslynSentinel.Common/AgentLoop/ErrorPolicyDocument.cs | 160 | ErrorPolicyDocument | ~.AgentLoop | ErrorPolicy | EASY | shared with server (Phase 6) |
| RoslynSentinel.Common/ErrorPolicy/ErrorPolicyClassifier.cs | 104 | ErrorPolicyTargetKind, ErrorPolicyClassifier | ~.ErrorPolicy | ErrorPolicy | EASY |  |
| RoslynSentinel.Common/ErrorPolicy/ErrorPolicyIntentTable.cs | 258 | ErrorPolicyIntent, ErrorPolicyIntentTable | ~.ErrorPolicy | ErrorPolicy | EASY |  |
| RoslynSentinel.Common/ErrorPolicy/ErrorPolicyOptions.cs | 194 | ErrorPolicyOptions, ErrorPolicyMode, ErrorPolicyKey, ErrorPolicyKeys | ~.ErrorPolicy | ErrorPolicy | EASY |  |
| RoslynSentinel.Common/ErrorVocabulary/EngineError.cs | 58 | EngineErrorCode, EngineError | ~.ErrorVocabulary | ErrorVocabulary | HUB-deferred |  |
| RoslynSentinel.Common/ErrorVocabulary/ToolException.cs | 366 | ToolException, SolutionNotLoadedException, SolutionLoadTimeoutException, ToolNotFoundException, ToolInvalidArgumentException, ToolTimedOutException, NoProjectsException, ToolAmbiguousMatchException, ToolTargetIneligibleException, ToolPreconditionException, DiffApplyException, ToolNotImplementedException, SessionHaltedException, GlobSyntaxException, MutationBreakerOpenException, BatchEditFailure, ToolBatchEditException | ~.ErrorVocabulary | ErrorVocabulary | HUB-deferred | BatchEditFailure/ToolBatchEditException may belong to EditApplication (unverified); type list checked 2026-12-13 |
| RoslynSentinel.Common/DataTag.cs | 72 | DataTag | ~ | Hints | TOOL-LAYER |  |
| RoslynSentinel.Common/FailureRouter.cs | 213 | FailureRouter | ~ | Hints | TOOL-LAYER |  |
| RoslynSentinel.Common/ItemFailure.cs | 63 | FailureReason, ToolHint, ItemFailure, ItemContext | ~ | Hints | TOOL-LAYER |  |
| RoslynSentinel.Common/NextStepText.cs | 24 | NextStepText | ~ | Hints | TOOL-LAYER |  |
| RoslynSentinel.Common/ResponseHint.cs | 20 | ResponseHintKind, ResponseHint | ~ | Hints | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolCallHint.cs | 321 | ToolCallHint | RoslynSentinel.Services.Core.Hints | Hints | TOOL-LAYER | namespace Services.Core.Hints |
| RoslynSentinel.Common/ToolGraph.cs | 126 | ToolDescriptor, ToolGraph, ToolHints | ~ | Hints | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolParameterSpec.cs | 7 | ToolParameterSpec | RoslynSentinel.Services.Core.Hints | Hints | TOOL-LAYER | namespace Services.Core.Hints |
| RoslynSentinel.Common/ToolSignatureCatalog.cs | 233 | ToolSignatureCatalog | RoslynSentinel.Services.Core.Hints | Hints | TOOL-LAYER | namespace Services.Core.Hints |
| RoslynSentinel.Common/ToolSignatureCatalogReflection.cs | 100 | ToolSignatureCatalogReflection | RoslynSentinel.Services.Core.Hints | Hints | TOOL-LAYER | namespace Services.Core.Hints |
| RoslynSentinel.Common/Lifecycle/IdleRestartOptions.cs | 37 | IdleRestartOptions | ~.Lifecycle | Lifecycle | EASY |  |
| RoslynSentinel.Common/Lifecycle/IdleRestartPolicy.cs | 121 | IdleRestartCheckRequest, IdleRestartPolicy | ~.Lifecycle | Lifecycle | EASY |  |
| RoslynSentinel.Common/Lifecycle/IdleRestartState.cs | 48 | IdleRestartState | ~.Lifecycle | Lifecycle | EASY |  |
| RoslynSentinel.Common/Lifecycle/LatestBuildFile.cs | 67 | LatestBuildRecord, LatestBuildFile | ~.Lifecycle | Lifecycle | EASY |  |
| RoslynSentinel.Common/Lifecycle/LaunchBuildMarker.cs | 155 | LaunchBuildResult, LaunchBuildMarker | ~.Lifecycle | Lifecycle | EASY |  |
| RoslynSentinel.Common/Lifecycle/ProcessExitScheduler.cs | 30 | ProcessExitScheduler | ~.Lifecycle | Lifecycle | EASY |  |
| RoslynSentinel.Common/Lifecycle/ResponseGatedProcessExit.cs | 143 | ResponseGatedProcessExit | ~.Lifecycle | Lifecycle | MEDIUM | uses MCP SDK |
| RoslynSentinel.Common/Lifecycle/RuntimeStateRetention.cs | 245 | RuntimeStateRetention | ~.Lifecycle | Lifecycle | MEDIUM |  |
| RoslynSentinel.Common/Lifecycle/ServerActivityTracker.cs | 71 | ServerActivityTracker | ~.Lifecycle | Lifecycle | EASY |  |
| RoslynSentinel.Common/Lifecycle/ServerBinaryStaleness.cs | 450 | LoadedBinary, StaleAssembly, StaleCommit, ServerBinaryStalenessReport, ServerBinaryStaleness | ~.Lifecycle | Lifecycle | MEDIUM |  |
| RoslynSentinel.Common/Lifecycle/ServerInstanceIdentity.cs | 13 | ServerInstanceIdentity | ~.Lifecycle | Lifecycle | EASY |  |
| RoslynSentinel.Common/Lifecycle/StoppedByScriptMarker.cs | 10 | StoppedByScriptMarker | ~.Lifecycle | Lifecycle | EASY |  |
| RoslynSentinel.Common/SentinelCallToolResult.cs | 631 | ServerBuildInfo, ToolErrorCode, IErrorItemsEnvelope, SentinelCallToolResult, SentinelCallToolResult, ResultError, LargeResultInfo, ToolOptionsResult | ~ | Lifecycle / ErrorVocabulary / ResultEnvelope / ResultDelivery | MULTI | see MULTI rows above |
| RoslynSentinel.Common/LineEndings/EditorConfigEolReader.cs | 88 | EditorConfigEolReader | ~.LineEndings | LineEndings | EASY |  |
| RoslynSentinel.Common/LineEndings/EolChangeGuard.cs | 106 | EolCounts, EolChangeGuard | ~.LineEndings | LineEndings | EASY |  |
| RoslynSentinel.Common/LineEndings/EolFileWriter.cs | 54 | EolFileWriter | ~.LineEndings | LineEndings | EASY |  |
| RoslynSentinel.Common/LineEndings/EolPolicyOptions.cs | 41 | EolPolicyOptions, EolMode | ~.LineEndings | LineEndings | EASY |  |
| RoslynSentinel.Common/LineEndings/EolResolver.cs | 92 | EolResolver | ~.LineEndings | LineEndings | EASY |  |
| RoslynSentinel.Common/LineEndings/EolUtilities.cs | 365 | LineEndingDisplay, EolUtilities | ~.LineEndings | LineEndings | MEDIUM |  |
| RoslynSentinel.Common/LineEndings/EolWritePolicy.cs | 37 | EolWritePolicy | ~.LineEndings | LineEndings | EASY |  |
| RoslynSentinel.Common/LineEndings/FoldComparison.cs | 51 | FoldComparisonOutcome, FoldComparison | ~.LineEndings | LineEndings | EASY | alt WorkspaceManagement (disk-vs-memory compare) |
| RoslynSentinel.Common/LineEndings/IEolResolver.cs | 8 | IEolResolver | ~.LineEndings | LineEndings | EASY |  |
| RoslynSentinel.Common/LineEndings/EolPrePass.cs | 83 | EolPrePass(i) | ~.LineEndings | LineEndings | EASY |  |
| RoslynSentinel.Common/LineEndings/EolPrePassResult.cs | 8 | EolPrePassResult(i) | ~.LineEndings | LineEndings | EASY |  |
| RoslynSentinel.Common/LineEndings/WorkspaceMutatorEolExtensions.cs | 22 | WorkspaceMutatorEolExtensions  [EXT: WorkspaceMutatorEolExtensions] | ~.LineEndings | LineEndings | MEDIUM | EXT |
| RoslynSentinel.Common/Llm/ILlmClient.cs | 8 | ILlmClient | ~.Llm | Llm | EASY |  |
| RoslynSentinel.Common/Llm/LlmOptions.cs | 190 | LlmOptions | ~.Llm | Llm | EASY |  |
| RoslynSentinel.Common/Llm/LmStudioClient.cs | 205 | LmStudioClient | ~.Llm | Llm | EASY |  |
| RoslynSentinel.Common/Llm/PromptTokenEstimator.cs | 22 | PromptTokenEstimator | ~.Llm | Llm | EASY |  |
| RoslynSentinel.Common/Llm/SubAgentResult.cs | 56 | SubAgentResponseFormat, SubAgentResult | ~.Llm | Llm | EASY |  |
| RoslynSentinel.Common/Locking/CrossProcessWriteLock.cs | 165 | CrossProcessWriteLock, WriteLockHolder, CrossProcessWriteLockOptions, WriteLockLease, WriteLockAcquireResult | ~.Locking | Locking | EASY |  |
| RoslynSentinel.Common/Locking/FilePathLock.cs | 130 | FilePathLock | ~.Locking | Locking | EASY |  |
| RoslynSentinel.Common/Lookup/AmbiguousCandidate.cs | 5 | AmbiguousCandidate | ~.Lookup | Lookup | MEDIUM |  |
| RoslynSentinel.Common/Lookup/DocumentLookup.cs | - | DocumentLookupStatus, DocumentLookupResult, DocumentScopeKind, DocumentScope, FileCandidate, DocumentLookup | ~.Lookup | Lookup | MEDIUM | split from the old root file in 75dbe876 |
| RoslynSentinel.Common/Lookup/ISymbolResolver.cs | 13 | ISymbolResolver | ~.Lookup | Lookup | MEDIUM |  |
| RoslynSentinel.Common/Lookup/MissingParameterListResolver.cs | 68 | MissingParameterListResolver | ~.Lookup | Lookup | MEDIUM |  |
| RoslynSentinel.Common/Lookup/NonProjectFile.cs | 111 | NonProjectFileStatus, NonProjectFile | ~.Lookup | Lookup | MEDIUM |  |
| RoslynSentinel.Common/Lookup/ProjectLookup.cs | 31 | ProjectLookup | ~.Lookup | Lookup | MEDIUM |  |
| RoslynSentinel.Common/Lookup/SolutionProjectLocator.cs | 44 | SolutionProjectLocator | ~.Lookup | Lookup | MEDIUM |  |
| RoslynSentinel.Common/Lookup/SymbolHandle.cs | 22 | SymbolHandle | ~.Lookup | Lookup | MEDIUM |  |
| RoslynSentinel.Common/Lookup/SymbolResolution.cs | 20 | SymbolResolution | ~.Lookup | Lookup | MEDIUM |  |
| RoslynSentinel.Common/Lookup/SymbolResolver.cs | 35 | SymbolResolver | ~.Lookup | Lookup | MEDIUM |  |
| RoslynSentinel.Common/Lookup/SymbolValidator.cs | 79 | SymbolValidationResult, SymbolValidator(i) | ~.Lookup | Lookup | MEDIUM |  |
| RoslynSentinel.Common/Lookup/SymbolWireResolver.cs | 230 | SymbolWireResolver | ~.Lookup | Lookup | MEDIUM |  |
| RoslynSentinel.Common/Migration/FlagMigrationCandidateResult.cs | 34 | FlagMigrationCandidateResult | ~.Migration | Migration | MEDIUM |  |
| RoslynSentinel.Common/Migration/MigrationEnvelope.cs | 81 | MigrationErrorCode, MigrationEnvelope, ClassCandidateSummary, ClassCandidateSummarySlim, TopCandidateSummaryEntry, MigrationScanSummary | ~.Migration | Migration | MEDIUM |  |
| RoslynSentinel.Common/Migration/BatchTypes.cs | - | BatchTargetInput, BatchTarget, AsyncifyPhaseCount, AsyncifyPhaseBreakdown, BatchResultSummary, AsyncifyLoopResult, FailureDetail, FailureSummary, HandlerExtractTarget, UpliftTarget, RunUpliftInput, FlagCandidateTarget, FlagCandidatesInput, AsyncifyInput, BridgeAsyncMethodsResult, UpliftCallersResult, AsyncMigrateInput | ~.Migration | Migration | MEDIUM | the four edit types left for ToolVocabulary in 75dbe876 |
| RoslynSentinel.Common/NotFound/FileNotFoundMessage.cs | 336 | FileNotFoundMessage | ~.NotFound | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/NotFound/MissingTargetKinds.cs | 121 | MissingTargetKinds | ~.NotFound | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/NotFound/NotFoundEvidence.cs | 610 | NotFoundEvidence | ~.NotFound | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/NotFound/NotFoundInventoryOptions.cs | 54 | NotFoundInventoryOptions | ~.NotFound | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/NotFound/NotFoundMemberInventory.cs | 250 | NotFoundMemberInventory(i) | ~.NotFound | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/NotFound/ProjectNotFoundDetail.cs | 53 | ProjectNotFoundDetail | ~.NotFound | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/NotFound/SolutionNotLoadedMessage.cs | - | SolutionNotLoadedMessage | ~.NotFound | NotFound | HUB-deferred | split from SolutionLoadState.cs in 75dbe876 |
| RoslynSentinel.Common/NotFound/SpeculativeAdvice.cs | 75 | SpeculativeAdvice | ~.NotFound | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/NotFound/SymbolNotFoundDetail.cs | 457 | SymbolCandidate, SymbolNotFoundDetail | ~.NotFound | NotFound | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/EditAttributionFindings.cs | 97 | EditAttributionFindings | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/EditAttributionLedger.cs | 145 | EditAttributionOp, EditAttribution, EditAttributionLedger, IEditAttributionLedgerProvider | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/EditAttributionWording.cs | 66 | EditAttributionWording | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/EditEffect.cs | 75 | EditEffectKind, EditEffect | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/EditEffectEvidence.cs | 576 | EditEffectEvidence | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/EditEffectIndex.cs | 261 | EditEffectIndex, IEditEffectIndexProvider | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/EditEffectNames.cs | 87 | EditEffectNames | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/EditEffectSeeder.cs | 161 | EditEffectSeeder | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/IObservedContentLedger.cs | 17 | IObservedContentLedger | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/IScopedOperationLedger.cs | 21 | IScopedOperationLedger | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/LedgerEntryBase.cs | 63 | LedgerEntryBase, CallSiteStatus, CallSiteLedgerEntry | ~.OperationLedger | OperationLedger | HUB-deferred | scoped-operation call-site ledger base (read) |
| RoslynSentinel.Common/OperationLedger/LedgerMessages.cs | 23 | LedgerMessages | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/ObservedContentExtensions.cs | 32 | ObservedContentExtensions  [EXT: ObservedContentExtensions] | ~.OperationLedger | OperationLedger | HUB-deferred | EXT |
| RoslynSentinel.Common/OperationLedger/OperationBlobHelper.cs | 57 | OperationBlobHelper | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/OperationBlobWriter.cs | 367 | BlobWriteResult, OperationBlobWriter | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/OperationDetailResult.cs | 31 | OperationDetailResult | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/OperationItemRecord.cs | 90 | OperationItemRecord | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/OperationOutcome.cs | 38 | ItemRecordOutcome, ItemOutcome, OperationOutcome | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/OperationSummary.cs | 177 | OperationSummary | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/ScopedOperationLedgerEngine.cs | 182 | ScopedOperationLedgerEngine | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/OperationLedger/ObservedHashLedger.cs | 53 | ObservedHashLedger(i) | ~.OperationLedger | OperationLedger | HUB-deferred |  |
| RoslynSentinel.Common/Paths/DocPathGuard.cs | 110 | DocPathGuard | ~.Paths | Paths | EASY |  |
| RoslynSentinel.Common/Paths/FileIoHelper.cs | 72 | FileIoHelper | ~.Paths | Paths | EASY |  |
| RoslynSentinel.Common/Paths/FilePathWrapper.cs | 219 | FilePathFailureReason, FilePathWrapper, FilePathJsonConverter | ~.Paths | Paths | MEDIUM | widest consumer set (roadmap: 61 Common files use lookup/path identity) |
| RoslynSentinel.Common/Paths/PathComparison.cs | - | PathComparison | ~.Paths | Paths | MEDIUM | split from DocumentLookup.cs in 75dbe876 |
| RoslynSentinel.Common/Paths/RepoRootLocator.cs | 95 | RepoRootLocator | ~.Paths | Paths | EASY |  |
| RoslynSentinel.Common/Paths/ScratchRoot.cs | 78 | ScratchRoot | ~.Paths | Paths | EASY |  |
| RoslynSentinel.Common/Paths/ServerInstancePaths.cs | 80 | ServerInstancePaths | ~.Paths | Paths | EASY |  |
| RoslynSentinel.Common/Paths/SolutionPathResolver.cs | 95 | SolutionPathResolver(i) | ~.Paths | Paths | EASY |  |
| RoslynSentinel.Common/RepoQuery/RepoQuery.cs | 61 | WorkingTreeChange(i), ChangedCommit(i), IRepoQuery(i), RepoQueryProvider(i), IRepoProbe | ~.RepoQuery | RepoQuery | EASY | IRepoProbe public; other 3 internal |
| RoslynSentinel.Common/DetachedPayloads.cs | 72 | IDetachedPayloadSource(i), DetachedPayloads(i) | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/InlineBudgetClass.cs | 15 | InlineBudgetClass | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/InlineBudgetOptions.cs | 30 | InlineBudgetOptions | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/InlineBudgetSignal.cs | 52 | InlineBudgetSignal | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/IToolResultMarshaller.cs | 35 | IToolResultMarshaller | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/LargeResultHelper.cs | 236 | LargeResultHelper, ResultWrapper, ResultWrapperType | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/LargeResultHints.cs | 36 | LargeResultHints | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/McpProgressAdapter.cs | 21 | McpProgressAdapter, McpProgressExtensions  [EXT: McpProgressExtensions] | ~ | ResultDelivery | TOOL-LAYER | EXT; uses MCP SDK |
| RoslynSentinel.Common/OffloadPointerResult.cs | 47 | OffloadPointerResult | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/OversizeUnitSignal.cs | 53 | OversizeUnitSignal | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/PagingHints.cs | 41 | PagingOrder, PagingHints | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/ResultMarshallerOptions.cs | 43 | ResultMarshallerMode, ResultMarshallerOptions | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/ResultPager.cs | 525 | ResultPager | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/SentinelToolFactory.cs | 352 | SentinelToolFactory | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/SequenceMessages.cs | 85 | SequenceMessages | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/SequencePager.cs | 561 | SequencePager, SequenceKind, SequenceDescriptor, SequencePage | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolGuidanceCollector.cs | 114 | ToolGuidanceCollector | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/ToolResultMarshaller.cs | 628 | ToolResultMarshaller | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/WirePathOptions.cs | 23 | WirePathOptions | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/WirePathRewriter.cs | 310 | WirePathRewriter | ~ | ResultDelivery | TOOL-LAYER |  |
| RoslynSentinel.Common/IOperationError.cs | 33 | IOperationError | ~ | ResultEnvelope | HUB-deferred |  |
| RoslynSentinel.Common/IOperationResult.cs | 26 | IOperationResult | ~ | ResultEnvelope | HUB-deferred |  |
| RoslynSentinel.Common/IResultStatus.cs | 94 | ResultStatus, ResultStatusExtensions  [EXT: ResultStatusExtensions] | ~ | ResultEnvelope | HUB-deferred | EXT |
| RoslynSentinel.Common/OmittedPart.cs | 13 | OmittedPart | ~ | ResultEnvelope | HUB-deferred |  |
| RoslynSentinel.Common/OtherDataItem.cs | - | OtherDataItem, IOtherDataResult, FindingSeverity | ~ | ResultEnvelope | HUB-deferred | replaces the former Finding.cs |
| RoslynSentinel.Common/ReadEnvelope.cs | 113 | ReadEnvelope, ReadEnvelopeThresholds, ReadEnvelopeBuilder | ~ | ResultEnvelope | HUB-deferred |  |
| RoslynSentinel.Common/SummarizeListResult.cs | 80 | SummarizeListResult, FileHitCount, ProjectHitCount, ListSummary | ~ | ResultEnvelope | HUB-deferred |  |
| RoslynSentinel.Common/ToolErrorDetail.cs | 19 | ToolErrorDetail | ~ | ResultEnvelope | HUB-deferred |  |
| RoslynSentinel.Common/Snippets/BatchFailureMessage.cs | 101 | BatchFailureMessage | ~.Snippets | Snippets | EASY | text rule for failed multi-edit batches; alt ErrorVocabulary |
| RoslynSentinel.Common/Snippets/BatchSnippetMiss.cs | 33 | SnippetWindowScore, BatchSnippetMiss | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/CandidateScoreAnalyzer.cs | 62 | CandidateScoreAnalyzer | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/DiffEngine.cs | 504 | DiffEngine, DiffApplyResult | ~.Snippets | Snippets | MEDIUM | alternative: EditApplication hub (unified-diff apply) |
| RoslynSentinel.Common/Snippets/DiffHunkAnalyzer.cs | 165 | DiffHunkAnalyzer | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/DiffHunkFailure.cs | 9 | DiffHunkFailure | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/LineBlockAligner.cs | 79 | LineBlockAligner(i), Alignment(i) | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/NameCandidates.cs | 103 | NameCandidates | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/NearMissCorrection.cs | 50 | NearMissCorrection | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/NearMissOptions.cs | 78 | NearMissOptions, NearMissNameDisplay | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/NearMissRecorder.cs | 103 | NearMissRecorder | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/NearMissSubstitution.cs | 26 | NearMissSubstitution | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/ReplaceSnippetOptions.cs | 36 | ReplaceSnippetOptions | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/ReplaceSnippetResult.cs | 17 | ReplaceSnippetResult | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/SnippetClosestWindow.cs | 13 | SnippetClosestWindow | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/SnippetFailureDetail.cs | 26 | SnippetFailureDetail | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Snippets/SnippetFilterStep.cs | 11 | SnippetFilterStep | ~.Snippets | Snippets | EASY |  |
| RoslynSentinel.Common/Telemetry/ToolTelemetry.cs | 434 | ToolTelemetry | ~.Telemetry | Telemetry | EASY |  |
| RoslynSentinel.Common/Telemetry/ToolTelemetryFlusher.cs | 163 | ToolTelemetryFlusher | ~.Telemetry | Telemetry | EASY |  |
| RoslynSentinel.Common/Telemetry/ToolTelemetrySnapshot.cs | 40 | ToolTelemetrySnapshot, ToolCallStats | ~.Telemetry | Telemetry | EASY |  |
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
| RoslynSentinel.Common/ToolEnums.cs | 500 | GitOperation, GitRemoteOperation, MoveMemberOldMember, ChangeSignatureOldSignature, WrapRangeWrapper, GitStageScope, ToolScope, AnalyzerRulesAction, SolutionItemsKind, ProposedChangeAction, ChangesetFormat, WriteFileOperation, MoveFileNamespaceHandling, MatchKind, NewTypeKind, SymbolKindFilter, InspectSymbolAspect, FindUsagesSearchKind, FindReferencesKind, TypeInfoInclude, ListAllKind, AddRemoveAction, AccessibilityLevel, DeclarationOperation, ParameterEditOperation, DeclarationAction, AttributeModifyAction, NonAccessibilityModifier, TypedMemberKind, AddRemoveViewAction, PreferredTarget, MemberAction, ExtractAsType, IntroduceAsType, DocAction, DocType, AsyncMigrationPattern, BuildVerifyLevel, ContentHashPurpose, InsertionMemberKind, SyncInterfaceAction, InlineKind, CodeTransformKind, GitResetMode, GitAction, SearchMode, SemanticReplaceOperation, SemanticReplaceMode, NamedArgumentsScope | ~ | ToolVocabulary | TOOL-LAYER | deferred (D-Q5); TestOutcome, TestResultsFilter and TestSuite split out in b4a24724 |
| RoslynSentinel.Common/ToolVocabulary/AttributeEdit.cs | - | AttributeEdit | ~.ToolVocabulary | ToolVocabulary | TOOL-LAYER | split from BatchTypes.cs in 75dbe876 |
| RoslynSentinel.Common/ToolVocabulary/BaseTypeEdit.cs | - | BaseTypeEdit | ~.ToolVocabulary | ToolVocabulary | TOOL-LAYER | split from BatchTypes.cs in 75dbe876 |
| RoslynSentinel.Common/ToolVocabulary/ModifierEdit.cs | - | ModifierEdit | ~.ToolVocabulary | ToolVocabulary | TOOL-LAYER | split from BatchTypes.cs in 75dbe876 |
| RoslynSentinel.Common/ToolVocabulary/SnippetEdit.cs | - | SnippetEdit | ~.ToolVocabulary | ToolVocabulary | TOOL-LAYER | split from BatchTypes.cs in 75dbe876 |
| RoslynSentinel.Common/Utilities/DelimitedListParser.cs | 50 | DelimitedListParser | ~.Utilities | Utilities | EASY |  |
| RoslynSentinel.Common/Utilities/SharedJsonOptions.cs | 48 | SharedJsonOptions | ~.Utilities | Utilities | EASY |  |
| RoslynSentinel.Common/WorkspaceManagement/CompilationWarmupModels.cs | 63 | CompilationWarmupDepth, CompilationWarmupTrigger, CompilationWarmupState, CompilationWarmupResult, CompilationWarmupSnapshot | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/CompilationWarmupOptions.cs | 35 | CompilationWarmupOptions | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/DriftMessages.cs | 123 | DriftMessages | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/EdgeGateLease.cs | 295 | IEdgeGateLeaseSource, EdgeGateWaitResult, EdgeGateLease | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred | implemented by PersistentWorkspaceManager only |
| RoslynSentinel.Common/WorkspaceManagement/HealthReport.cs | 23 | HealthComponents, WorkspaceStatus | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/IBackgroundReloadSource.cs | 14 | IBackgroundReloadSource | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/ISolutionProvider.cs | 59 | ISolutionProvider | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/IWorkspaceHealthReporter.cs | 32 | IWorkspaceHealthReporter | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/IWorkspaceManager.cs | 34 | IWorkspaceManager | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/IWorkspaceMutator.cs | 57 | StaleReadPolicy, IWorkspaceMutator | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/IWorkspaceReader.cs | 75 | ReadSource, IWorkspaceReader | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/IWorkspaceWarmup.cs | 30 | IWorkspaceWarmup | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/PersistentWorkspaceManager.cs | 3556 | PersistentWorkspaceManager | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/ReloadTriggerClassifier.cs | 60 | ReloadTriggerClassifier(i) | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/SolutionFolderItemReader.cs | 82 | SolutionFolderItemReader(i) | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/SolutionLoadState.cs | - | SolutionLoadStatus, SolutionLoadWait, SolutionLoadState | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred | SolutionNotLoadedMessage split out in 75dbe876 |
| RoslynSentinel.Common/WorkspaceManagement/WatcherPathFilters.cs | 42 | WatcherPathFilters(i) | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/WorkspaceFileContent.cs | 53 | WorkspaceFileContent(i) | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/WorkspaceStatusBuilder.cs | 38 | WorkspaceStatusBuilder(i) | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/WorkspaceHealthReport.cs | 21 | WorkspaceHealthReport | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |
| RoslynSentinel.Common/WorkspaceManagement/WorkspaceReloadFailure.cs | 211 | WorkspaceReloadTriggerKind, WorkspaceReloadFailure, WorkspaceReloadCause, WorkspaceStaleText, IWorkspaceReloadFailureProvider, ProjectLoadFailedException(i), ProjectLoadFailureCollector(i) | ~.WorkspaceManagement | WorkspaceManagement | HUB-deferred |  |

Namespace column: ~ = RoslynSentinel.Common, ~.X = RoslynSentinel.Common.X.

## Files from the snapshot that left Common or were deleted

| New location (folder) | Namespace | Former family | Files (.cs) |
| --- | --- | --- | --- |
| RoslynSentinel.Engines.Basic/Data/ | RoslynSentinel.Engines.Basic.Data | Data | BestInsertionResult, CallGraphNode, CircularDependencyChain, CodeInventoryReport, GroupedCountSummary, ImpactReport, NamespacePathMismatch, NamespacePathMismatchReport, OutlineItem, OutlineTypeItem, ProjectDependencyReport, ReferenceInfo, ReverseCallGraphNode, TypeHierarchyEntry, TypeHierarchyReport, VariableAccess, VariableLifetimeReport |
| RoslynSentinel.Services.Basic/Data/ | RoslynSentinel.Services.Basic.Data | Data | FileOutlineResult, ProjectFilesAndDependencies, ProjectInfoEntry, SolutionItemFile, SolutionItemsAllResult, SolutionSymbolEntry, TextSearchMatch, TextSearchResult |
| RoslynSentinel.Engines.Advanced/Data/ | RoslynSentinel.Engines.Advanced.Data | Data | AntiPatternFinding, AsyncSafetyReport, ComprehensiveHealthReport, DeadCodeReport, DependencyReport, GenerateToStringResult, InterfaceCandidateReport, IssueCategoryCount, LargeMethodReport, LargeTypeReport, PathCoverageReport, PathDrivenTestCase, PathDrivenTestReport, PathInputConstraint, PerformanceIssueReport, ProjectHealthSummary, SecurityIssueReport, StackOverflowFinding, StackOverflowReport, StackOverflowRisk, TestComplexityReport, TestSkeletonReport |
| RoslynSentinel.Engines.Advanced/Migration/ | RoslynSentinel.Engines.Advanced.Migration | Migration | AsyncMigrationProgressReport, BridgeAppliedInfo, BridgeBatchResult, BridgeSkippedInfo, MigrationCandidateFinding, MigrationLedger (migration-phase ledger; not the scoped operation ledger) |
| RoslynSentinel.Tools.Core/ | RoslynSentinel.Tools.Core | ToolVocabulary, Data | CodeTransformCatalogues, ToolParams, SourceTransformResult |
| RoslynSentinel.Engines.BuildTest/ | RoslynSentinel.Engines.BuildTest | BuildModel | BuildResultProjector |
| RoslynSentinel.Services.Core/ | RoslynSentinel.Services.Core | ErrorVocabulary | ToolErrorMapper |
| deleted | - | Hints, EditApplication, ResultEnvelope, EngineHints | GuidanceHint, MultiDocumentEditResult, Finding (FindingSeverity now in OtherDataItem.cs), HintRenderingGuard |

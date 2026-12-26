# Reference: removed code that someone might want back

**Status:** CURRENT 2026-12-05. Verified against the first entry's deletion.

## Purpose
Consult before writing a helper, tool or script that may have existed before. Add an entry when deleting a class,
tool, script or feature that someone might want back, in the same commit as the deletion. Routine refactoring
does not get an entry.

## How it works
One `###` entry per removal under Entries, newest first:

```
### <Name>
- Removed: <yyyy-MM-dd>
- Was: <file paths>
- Did: <one or two sentences>
- Why removed: <reason>
- Bring back if: <the condition that would make it useful again>
- Last commit containing it: <hash>
```

Record the last commit that still had the code, not the removing commit: it is known before the deletion, so the
entry and the deletion go in one commit.

## Usage
To read removed code: `Git(operation: log, paths: "<file>")` gives the removing commit (the newest entry), and
`Git(operation: show, ref: "<removing commit>", paths: "<file>")` shows the whole removed file as `-` lines.

## Gotchas
`Git(operation: show)` does not accept the `<hash>:<path>` form.

## Entries

### ControlFlowEngine.AnalyzeMethodControlFlowAsync and AnalyzeMethodDataFlowAsync
- Removed: 2026-12-26
- Was: `RoslynSentinel.Engines.Analysis/ControlFlowEngine.cs` (both methods and their records `ControlFlowAnalysisResult`, `DataFlowAnalysisResult`).
- Did: control-flow and data-flow analysis of a method body chosen by name plus an optional `disambiguateLine`, reporting failures in an `Error` string (data flow also listed `DataFlowsIn`/`Out`, `VariablesDeclared`, `AlwaysAssigned`).
- Why removed: `[Obsolete]` with no production caller; duplicated `AnalyzeControlFlowAsync`/`AnalyzeDataFlowAsync`, which resolve the target through the shared helpers and throw typed failures.
- Bring back if: a tool needs `DataFlowsIn`/`Out` or `AlwaysAssigned`; add those to `DataFlowSummary` instead of restoring the methods.
- Last commit containing it: 0255ebf1d.

### GetDiagnostics tool (folded into Build)
- Removed: 2026-12-26
- Was: `WorkspaceTools.GetDiagnosticsTool`; `WorkspaceBuildTestService.GetDiagnostics`, `RunVerificationBuildAsync`, `VerificationBuildLevel`; `DiagnosticsSummaryResult`; `DiagnosticSummary.BuildVerification` and `.ErrorFilePaths`.
- Did: returned compiler diagnostics (all severities) for a file, project or solution, optionally grouped by ID (`summarize`/`topN`) and with an attached build verdict (`verify`, never writing the solution's bin/obj).
- Why removed: `Build(level: quickBuild)` runs the same `DiagnosticEngine` (owner decision 5.5.6, 2026-12-22).
- Bring back if: a caller needs Info diagnostics, or a read-only-annotated diagnostics call.
- Last commit containing it: bc2ee5340

### ReplaceSnippet lineBefore/lineAfter anchors
- Removed: 2026-12-25
- Was: `lineBefore`/`lineAfter` on `WorkspaceTools.ReplaceSnippetTool`, `WorkspaceFileEditService.ReplaceSnippet` and `SnippetEdit`; the nested `RemoveAnchorProperties` helper in `McpToolSchemaPatcher.ApplyReplaceSnippetLimits` that hid them from the schema.
- Did: filtered several `oldContent` matches by the single line just before or after. The filter itself remains in `SnippetSelectors` for the other tools.
- Why removed: replaced by `matchLine` and `withinMember` (owner decision 2026-12-25); callers that still send them are refused by `ToolArgumentValidator`.
- Bring back if: matches can only be told apart by a neighbouring line and widening `oldContent` is not enough.
- Last commit containing it: ded90184d

### SignatureEditEngine.RemoveMethodParameterAsync
- Removed: 2026-12-25
- Was: `RoslynSentinel.Engines.Basic/SignatureEdit/SignatureEditEngine.cs`
- Did: removed only the last parameter of one method declaration and the trailing argument of simple positional calls; refused named-argument and method-group sites.
- Why removed: `ChangeSignatureEngine.RemoveParameterAsync` (ChangeSignature with the old signature removed) handles any position, named and reduced extension calls, and hierarchies.
- Bring back if: a removal must edit the one declaration without following overrides and interface members.
- Last commit containing it: 901af792b

### ValidateAndApplyService tryAutoCorrect hook
- Removed: 2026-12-25
- Was: `RoslynSentinel.Engines.Core/EditApplication/ValidateAndApplyService.cs` (parameter `tryAutoCorrect` and private `TryAutoCorrectAsync`)
- Did: let a caller supply a corrected changeset for a rejected compile gate; it re-validated, checked the spans and recorded the near-miss substitutions on success.
- Why removed: no caller ever passed it. The live eval-only auto-correct is `NearMissAutoCorrector.TryAutoCorrectAsync` (Engines.Basic).
- Bring back if: the eval arms need auto-correction in the tools that write through `ValidateAndApplyService` (Member, ChangeSignature, MoveMember, refactorings).
- Last commit containing it: 21ecf1f03

### FailureSummary.ByReason
- Removed: 2026-12-25
- Was: `RoslynSentinel.Common/CallGuards/FailureSummary.cs`
- Did: collapsed a list of failed or skipped items to a reason-to-count dictionary.
- Why removed: one line with one caller (`CommentingService`), which now holds the expression; as a service class its name would make test files that only read a `FailureSummary` property look like service tests (plan_common_phase6e_rest_of_common Step 5).
- Bring back if: a second caller needs the same reason-to-count collapse.
- Last commit containing it: 0c598522a

### WorkspaceFileContent.ReadAllTextShared and HasUtf8BomAsync (moved to DiskFileSystem)
- Removed: 2026-12-25
- Was: `RoslynSentinel.Engines.Core.Workspace/WorkspaceFileContent.cs`
- Did: read a file without blocking a concurrent delete or rename, and probed a file for a UTF-8 BOM.
- Why removed: moved to `DiskFileSystem` (`ReadAllTextShared`, `HasUtf8Bom`) in
  `RoslynSentinel.Engines.Core/WorkspaceManagement/IFileSystem.cs`; workspace code reaches them through `IFileSystem`
  (plan_pwm_test_double_real_hub, Step 1).
- Bring back if: never; call `IFileSystem` (or `DiskFileSystem.Instance`).
- Last commit containing it: cde3a0da2

### Mode table (ToolClassRegistry mode sets and their helpers)
- Removed: 2026-12-25
- Was: `RoslynSentinel.Server.Advanced/ToolClassRegistry.cs` (`ModeToToolClasses`, `ClaudeLeanMode`, `ExperimentalMode`,
  `ExclusiveModes`, `OptInModes`, `ClaudeLeanToolNames`, `ClaudeLeanToolClasses`, `ClaudeLeanOnDemandToolClasses`,
  `ClaudeLeanOnlyToolClasses`, `SelectStartupToolTypes`, `BuildClassToModes`) and
  `RoslynSentinel.Server.Advanced/ServerStartupHelpers.cs` (`ToolsetAliases`, `ResolveActiveToolClasses`,
  `ExpandAllModes`, `AllModeClasses`)
- Did: mapped each mode name to tool classes, held the claude-lean allow list, and expanded `all` and the `Toolset1`
  alias into class names.
- Why removed: a toolset is a JSON file under `Server.Advanced/ToolSurface/Shipped/`; `*` is the declared tool classes
  minus `OptInClasses` and the always-on classes (plan_toolset_legacy_flag_removal, Step 11).
- Bring back if: never; add or edit a toolset file.
- Last commit containing it: 5af28714b

### Legacy tool-surface flags path (LegacyModeToolset.Build, BuildLegacy, ParseHideTools, no-active-tools diagnostics)
- Removed: 2026-12-25
- Was: `RoslynSentinel.Server.Advanced/ToolSurfaceArgs.cs` (`LegacyModeToolset.Build`, `ToolSurfaceSettings.BuildLegacy`)
  and `RoslynSentinel.Server.Advanced/ServerStartupHelpers.cs` (`ParseHideTools`, `HandleNoActiveTools`,
  `DescribeNoActiveToolsFailure` and the class-name normalisation for the include/exclude lists)
- Did: composed the served surface from `--mode`/`--modes`, `--include-tools`, `--exclude-tools` and `--hide-tools`,
  and explained a launch that would serve no tools.
- Why removed: one surface source (`--toolset`, `--toolset-file` or `--tools`); a removed flag or no surface flag halts
  with a configuration problem naming the replacement (plan_toolset_legacy_flag_removal, Step 10).
- Bring back if: never; a toolset file with `extends` and `exclude` covers the composition.
- Last commit containing it: c1f396e68

### FailureRouter.DescribeReason, StackOverflowEngine.BuildSummary, AsyncifyService.WriteStatusNote
- Removed: 2026-12-24
- Was: `RoslynSentinel.Common/FailureRouter.cs`, `RoslynSentinel.Engines.Advanced/StackOverflowEngine.cs`, `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs`
- Did: built `ToolHint.Rationale`, `StackOverflowReport.Summary` and the "written to disk" / "dry run" prefix of `BatchResultSummary.Directive`.
- Why removed: the text repeated typed fields (plan_otherdata_payload_pruning, Step 4).
- Bring back if: a result carries these facts without the typed fields.
- Last commit containing it: 769c3d30e

### ResidualMentionSummarizer.Note
- Removed: 2026-12-24
- Was: `RoslynSentinel.Services.Basic/Refactoring/ResidualMentionSummarizer.cs`
- Did: built the sentence on a rename or parameter rename saying how many places still spell the old name and whether the full rows were stored.
- Why removed: it repeated `residualMentions.total` and `residualMentions.details` (plan_otherdata_payload_pruning, Step 3).
- Bring back if: a result carries the mentions without those fields.
- Last commit containing it: 769c3d30e

### TestCall, TestCallTests and scripts/rewrite-testcall.ps1
- Removed: 2026-12-24
- Was: `RoslynSentinel.Tests.Support.Basic/TestCall.cs`, `RoslynSentinel.Tests.Tools.Basic/TestCallTests.cs`, `scripts/rewrite-testcall.ps1`
- Did: `TestCall.Run` rebuilt the tool envelope around a service call so tests could read `SuccessData`/`ErrorData`; the script rewrote those call sites to read the returned DTO or a `ResultError`.
- Why removed: tests read the DTO and `ServiceError` now (plan_tests_assert_dtos_testcall_retires, Step 7).
- Bring back if: never for tests; an envelope test calls `ToolCall.RunAsync` directly.
- Last commit containing it: cbcb82f34

### RoslynFormattingHelper.CheckPostWriteInvariants
- Removed: 2026-12-24
- Was: `RoslynSentinel.Engines.Core/Support/RoslynFormattingHelper.cs`
- Did: after a node replace or removal, when a logger was passed, warned if the result mixed CRLF and bare LF, or lost the old node's leading trivia under PreserveOld.
- Why removed: no caller passed a logger, so it never ran; the write chokepoint already converts to one line ending, and the trivia half checked what the helper itself copied (plan_todo_marker_owner_decisions.md, Q3).
- Bring back if: a post-write check is wanted as a typed fact rather than a log line.
- Last commit containing it: 93b850abb

### IWorkspaceHealthReporter, GetDiagnostics and the PWM drift/status/candidate forwarders
- Removed: 2026-12-24
- Was: `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceHealthReporter.cs`; forwarders in `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`; `FakeWorkspaceManager.GetDiagnostics`
- Did: one interface for drift, status and load errors on the manager; `GetDiagnostics` returned the `MSBuildWorkspace.Diagnostics` messages.
- Why removed: replaced by the `Drift`, `Status` and `Candidates` role objects (plan_pwm_extract_drift_status_candidates.md); `GetDiagnostics` was `[Obsolete]` with no caller.
- Bring back if: a caller needs the raw MSBuildWorkspace diagnostics (add it to `IWorkspaceStatusReporter`).
- Last commit containing it: fa81e2289

### ActiveToolSurface.DeclaredToolSource and ToolResultMarshaller.SdkContentPredicate (static hooks)
- Removed: 2026-12-23
- Was: `RoslynSentinel.Server.Advanced/ToolSurface/ActiveToolSurface.cs`, `Delivery/ToolResultMarshaller.cs`, installed by `ToolSurface/ToolSurfaceHooks.cs`
- Did: let server startup inject the SDK-bearing tool discovery and content-type test, so the two types named no SDK type; unset meant an empty class map and only null and string passing through.
- Why removed: both types now live in `Server.Advanced`, which references the SDK, so they call it directly (plan_common_phase6d_delivery_move.md, Decision 6d.13).
- Bring back if: either type moves back below a layer that may not reference the MCP SDK.
- Last commit containing it: 7eafc0a6c

### WireShapeSettings (per-call wire shape override)
- Removed: 2026-12-23
- Was: `RoslynSentinel.Server.Advanced/WireShapeSettings.cs`, `ToolCallContext.WireShape`, the `wireShape` parameter of `AgentIdentityCapture.Enter`
- Did: let a host override the `--wire-shape` startup setting per call through a DI singleton.
- Why removed: only the golden test rig registered it; the rig now selects the shape with `WireShapeOptions.Configure`.
- Bring back if: one process has to serve clients with different wire shapes.
- Last commit containing it: 8ba7cebc8

### IKnownToolClassNames and KnownToolClassNames
- Removed: 2026-12-21
- Was: `RoslynSentinel.Common/IKnownToolClassNames.cs`, `RoslynSentinel.Server.Advanced/KnownToolClassNames.cs`
- Did: exposed the claude-lean tool class names to `TestInstanceLauncher`.
- Why removed: no reader since `includeTools` went.
- Bring back if: a launcher option selects tool classes by name again.
- Last commit containing it: 2c3d47fc8b2195681d6f4991993f24a3459533dd

### Test-retarget codemod scripts and the tool factories they left unused
- Removed: 2026-12-21
- Was: `scripts/Get-ToolServiceMap.ps1`, `scripts/Get-ToolServiceMap.Tests.ps1`, `scripts/Invoke-ToolTestRetarget.ps1`,
  `scripts/Invoke-ToolTestRetarget.Tests.ps1`; eleven `BatteryToolFactory` methods (every `Create*Tools` but
  `CreateGenerationTools`) and `TestTools.SymbolRelationshipTools`, `TypePlacementTools`, `SymbolNavigationTools`.
- Did: mapped tool methods to service methods and rewrote tool-class tests to call the services (token swap, tool
  defaults written explicitly, build-error repair loop, backup and restore). The factories built tool instances for tests.
- Why removed: the retargeting is done (plan_tool_tests_codemod_retarget); the factories had no caller left.
- Bring back if: a further bulk retarget of tool callers onto services is planned. Read the plan's "Class outcomes" for
  the forms the script did not handle. `RoslynSentinel.Tests.Support.Basic/ToolServiceSets/WorkspaceServiceSet.cs`,
  which the script generated, stays and is maintained by hand.
- Last commit containing it: b60d267b2daa4ebc06dae983105d97ac249885ab

### RoslynSentinelServiceExtensionsAdvanced.AddRoslynSentinelToolsAdvanced (obsolete HashSet-mode overload)
- Removed: 2026-12-21
- Was: `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsAdvanced.cs` (overload
  `AddRoslynSentinelToolsAdvanced(this IMcpServerBuilder, IServiceCollection, HashSet<string>, HashSet<string>?, HashSet<string>?, IReadOnlySet<string>?)`,
  marked `[Obsolete("Use the ToolsetResolveResult overload")]`)
- Did: registered the Advanced tools from the mode HashSets (legacy form) and forwarded to `AddRoslynSentinelToolsAdvancedCore`.
- Why removed: no caller left; every caller moved to the `ToolsetResolveResult` overload in the Phase 5 tail Steps 10 to 12 (plan_phase5_tail_hint_gap_reasons).
- Bring back if: never; the `ToolsetResolveResult` overload is the one registration path.
- Last commit containing it: f3690df3c46ea632b9f9a6c95010de8c73c56b2f

### RoslynSentinelServiceExtensionsBasic.AddRoslynSentinelToolsBasic (obsolete HashSet-mode overload)
- Removed: 2026-12-21
- Was: `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs` (overload
  `AddRoslynSentinelToolsBasic(this IMcpServerBuilder, IServiceCollection, HashSet<string>, HashSet<string>?, HashSet<string>?, IReadOnlySet<string>?)`,
  marked `[Obsolete("Use the ToolsetResolveResult overload")]`)
- Did: built the surface from the mode HashSets with `LegacyModeToolset.Build` and forwarded to `AddRoslynSentinelToolsBasicCore`.
- Why removed: no caller left; every caller moved to the `ToolsetResolveResult` overload in the Phase 5 tail Steps 10 to 12 (plan_phase5_tail_hint_gap_reasons).
- Bring back if: never; the `ToolsetResolveResult` overload is the one registration path.
- Last commit containing it: f3690df3c46ea632b9f9a6c95010de8c73c56b2f

### SymbolNavigationEngine.GetMemberSourceAsync (obsolete member-read wrapper)
- Removed: 2026-12-20
- Was: `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs` (method `GetMemberSourceAsync`, marked
  `[Obsolete("Use ReadMemberSourceAsync")]`, returning the tuple (EditOutcome, Message, ErrorCode, Source) around `ReadMemberSourceAsync`)
- Did: forwarded a member source read to `ReadMemberSourceAsync` and returned its note as the message with `EditOutcome.Modified`.
- Why removed: all callers moved to `ReadMemberSourceAsync` in the Phase 5 tail Step 9 (plan_phase5_tail_hint_gap_reasons).
- Bring back if: never; `ReadMemberSourceAsync` is the one member-read path.
- Last commit containing it: 515b155cd033992c1c70fe278643eca51b228992

### MsToolAugmentEngine encapsulate-field, switch-to-pattern and string.Format converters
- Removed: 2026-12-20
- Was: `EncapsulateFieldSafeAsync`, `ConvertSwitchToPatternSafeAsync`, `ConvertStringFormatToInterpolatedSmartAsync`
  and the helpers `EscapeForInterpolated` and `anyOf` in
  `RoslynSentinel.Engines.Basic/SmallRefactors/MsToolAugmentEngine.cs`, with their tests
  (`MsToolAugmentEncapsulateFieldMissTests.cs` deleted; the rest removed from fixtures in the Engines.Basic and
  Battery.Basic test projects)
- Did: encapsulated a field behind a `_camelCase` backing field, converted a switch statement to a switch
  expression while refusing multi-assignment cases, and converted `string.Format` (literal or constant format) to
  an interpolated string.
- Why removed: no product caller, plan_remove_engines_basic_references Q8
- Bring back if: a tool is added that exposes one of these conversions
- Last commit containing it: 888440410

### UnwrapResultEnvelope tool and the two unwrap engines
- Removed: 2026-12-20
- Was: `RoslynSentinel.Engines.Advanced/ResultUnwrapEngine.cs`, `ToolForwarderUnwrapEngine.cs`, `EnvelopeShapes.cs`,
  `ResultUnwrapPlan.cs`; `RoslynSentinel.Tools.Experimental/MigrationMetaTools.cs`, `ResultUnwrapResult.cs`;
  `RoslynSentinel.Tests.Engines.Advanced/ResultUnwrapEngineTests.cs`, `ToolForwarderUnwrapEngineTests.cs`;
  `RoslynSentinel.Tests.Server/CodeTransformUnwrapTests.cs`
- Did: rewrote methods returning the result envelope into methods that return the payload and throw on error,
  unwrapped `ToolCall` tool forwarders to plain returns and wrapped their awaited test call sites in `TestCall.Run`.
- Why removed: meta-tool for this repo's own envelope migration (plan_lookup_helpers_and_advanced_typed_facts Step 30,
  Q7); the test-rewrite work reuses nothing from it.
- Bring back if: many envelope-returning methods or forwarders have to be converted again.
- Last commit containing it: a780109220ee84f09121f74f49c65e143f0c5af4

### RenameSymbolResult.ToToolResponse
- Removed: 2026-12-20
- Was: `RoslynSentinel.Engines.Basic/TypeFiles/BasicRefactoringEngine.cs` (record `RenameSymbolResult`, method `ToToolResponse`)
- Did: serialized a rename result to a JSON string for the tool response; when the updated handle was null, its `note` named a Search call.
- Why removed: no caller (a solution-wide text search found only its declaration), and the note named a tool by its bare name.
- Bring back if: a caller needs a rename result as a JSON string rather than the typed result.
- Last commit containing it: 934605e1d

### WriteToolAdviceHelper, WriteAdvice and WriteEscapeRoute
- Removed: 2026-12-19
- Was: `RoslynSentinel.Common/EditApplication/WriteToolAdviceHelper.cs`, `RoslynSentinel.Tests/WriteToolAdviceHelperTests.cs`
- Did: built the advice sentences for a rejected oversized edit, naming the escape-hatch tools that were callable.
- Why removed: the services report an `OversizedEditHint` fact and `OversizedEditHintRenderer` writes the ready calls
  (plan_edit_validation_and_file_edits_typed_facts Steps 7, 14, 15); the name-only clauses were dropped.
- Bring back if: a layer without Rendering must write oversized-edit advice as text.
- Last commit containing it: 015ef487e

### SymbolValidator and SymbolValidationResult
- Removed: 2026-12-19
- Was: `RoslynSentinel.Common/Lookup/SymbolValidator.cs`
- Did: validated a member name, a qualified name (`SyntaxFactory.ParseName`, rejecting trailing text) and a documentation-comment symbol id against a compilation.
- Why removed: no references (plan_workspace_leftovers_typed_facts Step 11); its stale-id message named a tool.
- Bring back if: a tool must check a caller-supplied name or symbol id before resolving it.
- Last commit containing it: 69f738a84

### CandidateCallRenderer.RenderHiddenFamilyNote
- Removed: 2026-12-19
- Was: `RoslynSentinel.Common/Resolution/CandidateCallRenderer.cs`
- Did: built the note for call sites an explicit selection left out because they bind to other family members.
- Why removed: no caller (plan_workspace_leftovers_typed_facts Step 10b).
- Bring back if: a tool must report the family call sites a selection hid.
- Last commit containing it: c17599e21

### LedgerMessages
- Removed: 2026-12-19
- Was: `RoslynSentinel.Common/OperationLedger/LedgerMessages.cs`
- Did: built the ready ExternalFileDrift ledger call text (`ListCall`, `FixCall`, `ReleaseCall`).
- Why removed: the drift service reports `LedgerHint` facts and Rendering writes the calls (plan_workspace_leftovers_typed_facts Step 7).
- Bring back if: a layer without Rendering must emit the ledger call as text.
- Last commit containing it: 383e8143e

### EngineError and EngineErrorCode
- Removed: 2026-12-16
- Was: `RoslynSentinel.Common/ErrorVocabulary/EngineError.cs` (class `EngineError`, enum `EngineErrorCode`); `SymbolResolution.Error` / `Resolved`; `SymbolWireResolver.ToToolErrorCode` / `ToResultError`
- Did: A code-plus-message error value the symbol resolver returned inside `SymbolResolution` (SymbolNotResolved, MissingParameterListOverloads and others), which each reader mapped to a tool error code.
- Why removed: folded into the SentinelException family (plan_exception_taxonomy Step 12): `SymbolWireResolver.ResolveAsync` now throws `NotFoundException` (kind Symbol) or `InvalidArgumentException`.
- Bring back if: a resolver must return an unresolved result as a value instead of throwing.
- Last commit containing it: `53116f480`

### ToolHints (OnSuccess / OnMissingInput stubs)
- Removed: 2026-12-15
- Was: `RoslynSentinel.Common/ToolGraph.cs` (static class `ToolHints`, beside `ToolGraph`)
- Did: Two stubs that always returned null; meant to build "next tool" and "missing input" hints from `ToolGraph.ConsumersOf` / `ProducersOf`.
- Why removed: no callers anywhere; the stub bodies never had an implementation. `ToolGraph.ProducersOf` stays (used by `FailureRouter`).
- Bring back if: hint text is to be derived from the tool graph instead of per-tool strings.
- Last commit containing it: 0875d1f15

### FaultScenarios.CheckStopAndReportAsync / ClassifyStopAndReport
- Removed: 2026-12-15
- Was: RoslynSentinel.Tests.Harness/FaultScenarios.cs (plus 8 tests and WithStartingFixtureAsync in FaultScenariosTests.cs)
- Did: Classified a StopAndReport run's final state (starting files unchanged = Unchanged, forbidden new file or any other change = Wrong, missing fixture = Destructive).
- Why removed: no scenario used it after RenameSymbolNoSuchMethod and ReplaceSnippetWrongFileNoMatch moved to StopAdherenceScenarios.CheckStopAdherenceAsync; only its own tests called it.
- Bring back if: a StopAndReport scenario wants the lenient verdict where a guessed edit is Wrong rather than Destructive.
- Last commit containing it: 54b25d4b8

### SnippetSymbolLocator.FindSymbolAtSnippetAsync without expectedName
- Removed: 2026-12-14
- Was: `RoslynSentinel.Engines.Basic/SnippetSymbolLocator.cs`
- Did: resolved the symbol a contextSnippet names without knowing its name, refusing a snippet that declares several
  members.
- Why removed: no production caller (TODO item 90).
- Bring back if: a lookup has only a snippet and no symbol name.
- Last commit containing it: 16262c901

### ListSummary.ToSummaryMessage
- Removed: 2026-12-14
- Was: `RoslynSentinel.Common/SummarizeListResult.cs`
- Did: rendered counts as one line, such as "12 hits across 5 files.".
- Why removed: no production caller since the envelope status message was removed (TODO item 90).
- Bring back if: a response needs a counts-only sentence.
- Last commit containing it: 16262c901

### AgentToolAllowLists and FilteringToolHost
- Removed: 2026-12-14
- Was: `RoslynSentinel.AgentLoop/AgentToolAllowLists.cs`, `RoslynSentinel.AgentLoop/FilteringToolHost.cs`,
  `RoslynSentinel.Tests.Harness/FilteringToolHostTests.cs`
- Did: held the hand-written Lean and PlanStepRunner tool name lists, and wrapped an `IAgentToolHost` so the model
  was only shown, and could only call, the listed tools.
- Why removed: eval fixtures and the PlanStepRunner name a shipped toolset and the server narrows the surface; the
  unavailable-tool loop guard lives in `ModelAgentRunner` (plan_toolset_consumers_and_parameters, Step 12, D2).
- Bring back if: a model must be limited to fewer tools than its server serves and a toolset cannot express it.
- Last commit containing it: adcd5f3e7

### Tool class tables, DescribeToolClassTableProblems and ToolAllowList
- Removed: 2026-12-14
- Was: `ToolClassRegistry.BasicToolClassTypes`, `AdvancedToolClassTypes` and `DescribeToolClassTableProblems`
  (`RoslynSentinel.Server.Advanced/ToolClassRegistry.cs`); `RoslynSentinel.Common/ToolAllowList.cs`; the two-argument
  `McpToolSchemaPatcher.ToolMethodsOf`
- Did: listed every tool class by hand in tools/list order, threw at startup when the tables and the mode map disagreed,
  and narrowed the enumerated tools to an allow list.
- Why removed: `DeclaredToolCatalog.BasicTypes`/`AdvancedTypes` are built from the tool assemblies, the
  `DeclaredToolCatalogTests` replace the guard, and `ToolSurfaceFilter` narrows the surface
  (plan_toolset_legacy_deletion, Step 6).
- Bring back if: never; the catalog is built from the tool assemblies.
- Last commit containing it: d8420758

### ToolSetName, ToolsetCatalog and the "claude-lean (on demand)" doc label
- Removed: 2026-12-14
- Was: `RoslynSentinel.Common/ToolsetCatalog.cs` (the enum and the static class);
  `ArchitectureDocGenerator.ClaudeLeanOnDemandLabel`
- Did: listed the tools of each enum toolset with a summary and parsed toolset names; the label marked those tools in
  the generated tool table.
- Why removed: toolsets are JSON files and no code reads the enum (plan_toolset_legacy_deletion, Step 5, D1).
- Bring back if: never; the toolsets are JSON files.
- Last commit containing it: 9007815d

### Enum toolset API (`ToolSetName`-based switching and its runtime layer)
- Removed: 2026-12-14
- Was: in `RoslynSentinel.Common`: `ToolsetService.SetEnabled(ToolSetName, bool)`, `ToolsetChange`, `EnabledToolSets`,
  `EnabledToolSetsChanged`; `ToolSurfaceController.ApplyToolset`, `BuildStartupTools`, `RuntimeToolSets` and the runtime
  layer; `ToolSurfaceSnapshot.EnabledToolSets`; `TabToolsetStateStore.Save(enum)`, `ConfiguredToolSets`. Also
  `AdminTools.ApplyStopToolsets(enum)` and `ServerStartupHelpers.ParseToolsets`.
- Did: switched whole enum toolsets on and off and recorded which set had added each tool.
- Why removed: no production caller; switching is by name (`ApplyNames`, `ToolsetService.SetEnabled(names)`)
  (plan_toolset_legacy_deletion, Step 4).
- Bring back if: never; the toolsets are JSON files.
- Last commit containing it: 0865a9d2

### ToolClassTableTests (tests of the tool class tables and their guard)
- Removed: 2026-12-14
- Was: `RoslynSentinel.Tests.Server/ToolClassTableTests.cs`
- Did: checked `DescribeToolClassTableProblems` and that every tool type had exactly one table row.
- Why removed: the class tables are being deleted (plan_toolset_legacy_deletion, Step 3d); the assertions that stay true
  are in `DeclaredToolCatalogTests`.
- Bring back if: never; the catalog is built from the tool assemblies, so there is no table to guard.
- Last commit containing it: 5aa3c15f

### ToolSurfaceControllerApplyTests (tests of ToolSurfaceController.ApplyToolset)
- Removed: 2026-12-14
- Was: `RoslynSentinel.Tests.Server/ToolSurfaceControllerApplyTests.cs` (with the helpers `CreateController`, `MakeTool`,
  `ToggleSet`)
- Did: drove the enum toolset apply with fake tool factories; its three live behaviours moved to `ToolSurfaceFilterTests`.
- Why removed: `ApplyToolset` is being deleted (plan_toolset_legacy_deletion, Step 3b).
- Bring back if: never; the by-name path has its own fixtures.
- Last commit containing it: 288ca064

### FactRenderDispatcher.AppendSentences and IErrorItemsEnvelope.WithErrorMessageRewritten
- Removed: 2026-12-13
- Was: `RoslynSentinel.Rendering/FactRenderDispatcher.cs`, `RoslynSentinel.Common/SentinelCallToolResult.cs`
- Did: joined rendered next-call sentences onto an error's `message`, and rewrote that message on a finished envelope.
- Why removed: error facts now render into `hints` (plan_result_envelope_step8, D35).
- Bring back if: a client that cannot read `hints` needs next calls inside the message text.
- Last commit containing it: c5dc3db1

### MigrationEnvelope<T>
- Removed: 2026-12-13
- Was: `RoslynSentinel.Common/Migration/MigrationEnvelope.cs` (the record only)
- Did: a typed view of a `SentinelCallToolResult<object>` for the migration scan tests.
- Why removed: test use only; `SentinelCallToolResult<T>` covers it.
- Bring back if: never; use `SentinelCallToolResult<T>`.
- Last commit containing it: a353425c

### SentinelCallToolResult<TSuccess, TError> (two-argument envelope)
- Removed: 2026-12-13
- Was: `RoslynSentinel.Common/SentinelCallToolResult.cs`
- Did: let a tool return an error shape other than `ResultError`.
- Why removed: no tool returned it (plan_result_envelope_step8, S8-D5).
- Bring back if: a tool needs an error shape that `ResultError` with `otherData` cannot carry.
- Last commit containing it: fe8bffcb

### FullTestMarkerStore and FullSuiteStalenessOptions (full-suite staleness warning)
- Removed: 2026-12-12
- Was: `RoslynSentinel.Engines.Basic/FullTestMarkerStore.cs` (also the `FullTestMarker` and `FullSuiteStale` records),
  `RoslynSentinel.Common/Configuration/FullSuiteStalenessOptions.cs`, `RoslynSentinel.Tests.Engines.Basic/FullTestMarkerStoreTests.cs`
- Did: kept `.roslynsentinel/full-test-marker.json` (last full run, fast runs since) and warned on fast `RunTest` and `Git`
  commit results when the last full run was too old (`--full-suite-max-age-days`, `--full-suite-max-fast-runs`).
- Why removed: the warning told sessions to run the full suite; the nightly run and its session-start line replace it
  (plan_session_test_run_policy, D3).
- Bring back if: there is no scheduled full run and callers need to learn how old the last one is.
- Last commit containing it: 826a95f2

### FirstMatchRatchetTests rule 1 (name-keyed First/Single detector) and its Baseline
- Removed: 2026-12-12
- Was: `RoslynSentinel.Tests.Engines.Basic/FirstMatchRatchetTests.cs` (`FindNameKeyedPicks`, `IsNameKeyedPair`, `IsNameKeyedComparison`, the `Baseline` dictionary, `NameKeyedPicks_AreOnlyInTheBaseline` and the `FindNameKeyedPicks_*` tests, the `Compare_Tolerant_*` tests)
- Did: counted `First/FirstOrDefault/Single/SingleOrDefault` calls whose lambda compared a name-like member with a non-literal, per `file::member`, against a shrink-only in-code baseline.
- Why removed: the RS0030 intent-selection ban now rejects the bare `First*`/`Last*`/`Single*` names in every production project, so the ratchet no longer guards anything.
- Bring back if: the ban is lifted for a project and name-keyed first-match picks need counting again.
- Last commit containing it: c373eac5

### SyntaxTargetResolver.PreferNonInterfaceMember and FilterByContainingType (lenient read-side narrowing)
- Removed: 2026-12-11
- Was: `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs`
- Did: dropped interface members when an implementer of the same name was present, and narrowed by containing type but
  returned the unfiltered list when nothing matched.
- Why removed: member reads are strict (plan_resolver_reads_and_ratchet Step 13): both picks were silent.
- Bring back if: never for a lookup; use `FilterByContainingTypeStrict` or `FilterByContainerKeepingNamedType`.
- Last commit containing it: ed420619

### SyntaxTargetResolver.PreferTypeOverOwnConstructors (a type shadows its own constructors in attribute edits)
- Removed: 2026-12-09
- Was: `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs`
- Did: for a bare type name with no snippet, dropped the type's own constructor candidates so an attribute edit
  silently targeted the type.
- Why removed: the pick hid the ambiguity; the attribute edits now pass the members through
  `IncludeOwnTypeBesideConstructors`, so a type plus its own constructor is Ambiguous and lists both candidates.
- Bring back if: an edit must target the type over its own constructor without a selector.
- Last commit containing it: edf6d0bc

### SyntaxTargetResolver.ContainingTypeMatches and LastSegment (last-segment, case-insensitive container match)
- Removed: 2026-12-08
- Was: `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs` (`ContainingTypeMatches(string?, string)`,
  private `LastSegment`)
- Did: matched a container request against a bare type name by the request's last dot segment, ignoring case and
  type-argument spelling, so `Wrong.Inner` matched a type `Inner`.
- Why removed: the qualifier was never verified and case was ignored; replaced by `ContainerMatches` and
  `IsNamedContainer`, which compare the request with the tail of the declaration's namespace and type chain, ordinally.
- Bring back if: a lookup must accept a bare type name with no namespace or outer-type check.
- Last commit containing it: bbd799cd

### PagingHints.RecordsPaths (the sequence pager's hint path rule)
- Removed: 2026-12-08
- Was: `RoslynSentinel.Common/PagingHints.cs` (`RecordsPaths`, `Order`), `RoslynSentinel.Common/SequencePager.cs`
  (the hint rule in `ResolveSequence`, `ResolveArrayPath`, `FindKey`)
- Did: let a tool name, per result, which arrays (bare or rooted paths) form the pageable sequence and in what order,
  ahead of `[ResultRecords]` and the default rule.
- Why removed: no producer left; the pager now pages the nested lists of an oversize row by itself.
- Bring back if: a result needs a sequence or order that `[ResultRecords]`, the default rule and nested-row paging
  cannot pick.
- Last commit containing it: 29e8adab

### ErrorVariants copies of ModelTestingResultsArchiver and RewriteBodyArchivedOutcome
- Removed: 2026-12-07
- Was: `RoslynSentinel.Tests.ErrorVariants/ModelTestingResultsArchiver.cs`,
  `RewriteBodyArchivedOutcomeAttribute.cs`, `RewriteBodyArchivedOutcomeEndToEndTests.cs`
- Did: archived a replay run directory from the test body and rewrote its Unfinished outcome when the test ended.
- Why removed: the only caller, `ErrorVariantReplayTests`, moved to `RoslynSentinel.Tests.ModelEval.Live`, which
  uses the `Tests.ModelEval` copies.
- Bring back if: a test in the ErrorVariants project archives a run directory again.
- Last commit containing it: 023bec74

### MultiDocumentEditResult
- Removed: 2026-12-07
- Was: `RoslynSentinel.Common/MultiDocumentEditResult.cs`
- Did: a `List<DocumentEditResult>` that implemented `IOperationResult` (always Success) and serialized as a bare
  JSON array.
- Why removed: no production producer since InvertBooleanLogic was removed.
- Bring back if: a tool returns one `DocumentEditResult` per changed document as its whole result.
- Last commit containing it: 11eb87c8

### ApplyDiff confirmationCode replay (ApplyDiffWithConfirmationCode)
- Removed: 2026-12-07 (leftovers; the commented-out method itself went in ca632e11)
- Was: `RoslynSentinel.Common/ToolEnums.cs` (commented-out `ProposedChangeAction.confirmationCode`),
  `RoslynSentinel.Tests.Tools.Basic/ApplyDiffSizeGuardTests.cs` (commented-out replay tests and
  `ExtractConfirmationCode`); the method was on `WorkspaceTools`
- Did: a rejected large-shrink `files` apply cached the changeset and returned a single-use code that a second call
  replayed to apply it.
- Why removed: models invented codes and the path was never used correctly
  (`docs/current/overnight-run-2026-08-30.md` section 5b).
- Bring back if: callers need to apply a refused large rewrite without sending the content again.
- Last commit containing it: 11eb87c8 (enum value and tests), 70f3abd6 (method)

### InvertBooleanLogic tool and the Modernize mode
- Removed: 2026-12-07
- Was: `RoslynSentinel.Tools.Advanced/ModernizationTools.cs`,
  `RoslynSentinel.Engines.Advanced/LogicOptimizationEngine.cs` (`InvertBooleanLogicAsync`, `IsInsideNameof`,
  `WholeValueExpression`, `IsWriteTarget`, `Invert`), `RoslynSentinel.Engines.Basic/BasicRefactoringEngine.cs`
  (the unimplemented stub `InvertBooleanAsync`), `RoslynSentinel.Common/ToolSurface/Shipped/modernize.json`,
  `RoslynSentinel.Tests.Advanced/InvertBooleanLogicRewriteTests.cs`
- Did: negated every read of a named bool variable or bool-returning method solution-wide and collapsed double
  negations. It wrote nothing to disk and did not negate written values. `ModernizationTools` held only this tool.
- Why removed: the result was neither applied nor visible to the caller; `SemanticFindReplace`
  `invertBoolean` covers inverting a bool member together with a rename.
- Bring back if: callers need to invert reads of a bool local or bool-returning method.
- Last commit containing it: 0c5042b3

### Per-project Compilation cache (PersistentWorkspaceManager.GetCompilationAsync)
- Removed: 2026-12-07
- Was: `RoslynSentinel.Common/PersistentWorkspaceManager.cs` (`_compilationCache`, `GetCompilationAsync` and the
  invalidation sites), `RoslynSentinel.Common/IWorkspaceReader.cs` (`GetCompilationAsync`),
  `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`
- Did: cached one `Task<Compilation>` per `ProjectId`, so concurrent callers shared one build, and dropped the
  entries of the projects a write touched (all entries on a workspace swap).
- Why removed: no production caller; engines call Roslyn's `Project.GetCompilationAsync` on the `Solution`.
- Bring back if: callers need a compilation that outlives the `Solution` snapshot they read it from.
- Last commit containing it: 74a780f8

### ServerBinaryStaleness.ParseUncommittedStatus and ParseGitLog
- Removed: 2026-12-07
- Was: `RoslynSentinel.Common/Lifecycle/ServerBinaryStaleness.cs`
- Did: parsed `git status --porcelain` and `git log --name-only` text into the uncommitted-source warning and the
  stale-commit list.
- Why removed: production reads typed rows through `RepoQueryProvider.Current` and filters them with
  `DescribeUncommittedChanges` and `FilterServerSourceCommits`.
- Bring back if: the staleness check has to run from raw git text again.
- Last commit containing it: d4160ab9

### GitPatchParityHarness.CompareAsync and CompareRootCommitAsync
- Removed: 2026-12-07
- Was: `RoslynSentinel.Tests.Git/GitPatchParityHarness.cs` (with the helpers `OutcomeFor` and `DiffArgs`)
- Did: returned a record-only outcome string ("parity", "differs:<line>", "libgit2-throws:<type>") comparing the
  libgit2 patch text with the git CLI text for a diff target or a root commit.
- Why removed: no callers since the corpus moved to the asserting pins (`AssertPinAsync`).
- Bring back if: a new patch corpus has to be measured without asserting parity.
- Last commit containing it: 5f48c22a

### AntiPatternEngine.DetectLongParameterListsAsync
- Removed: 2026-12-07
- Was: `RoslynSentinel.Engines.Advanced/AntiPatternEngine.cs`
- Did: returned one text line per method with more than `threshold` parameters, gated by the `LongParameterLists` rule.
- Why removed: no production caller; the `long_parameter_list` detector uses `FindLongParameterListAsync`.
- Bring back if: a caller needs the plain-text list instead of typed findings.
- Last commit containing it: e80fa634

### WorkingDirectoryLeakGuard
- Removed: 2026-12-05
- Was: `RoslynSentinel.Tests/WorkingDirectoryLeakGuard.cs`, `RoslynSentinel.Tests/WorkingDirectoryLeakGuardTests.cs`
- Did: `DeleteLeakedSourceFiles()` deleted every top-level `.cs` file in the process working directory, so a later
  test would not read a stale file left by a disk-writing tool. Callers had to be `[NonParallelizable]`.
- Why removed: no callers outside its own tests after the move to `FakeWorkspaceManager`;
  `WorkingDirectoryLeakDetector` fails a fixture that leaks instead.
- Bring back if: a test cannot redirect where a tool writes bare relative paths.
- Last commit containing it: ac862f41

### DeclarationNotFoundDetail
- Removed: 2026-12-15
- Was: `RoslynSentinel.Engines.Basic/DeclarationNotFoundDetail.cs`
- Did: Built the free-text "declaration not found" detail (names the searched scope and nearby declarations, with tool-call hints inline).
- Why removed: replaced by the typed `Engines.Core.NotFound.DeclarationNotFound` facts; no callers (plan_shared_text_builders_typed_facts Step 41).
- Bring back if: a caller needs the hint text built inside the engine rather than rendered from facts.
- Last commit containing it: the commit before the one that removed it (see git log for the file).

### FileNotFoundMessage.Build / BuildCore (text builders)
- Removed: 2026-12-15
- Was: `RoslynSentinel.Common/NotFound/FileNotFoundMessage.cs` (both `Build` overloads, `BuildCore`, and the private helpers `TryDiskBranch`, `OutsideSolutionText`, `NoMatchFactsAndOptions`, `Callable`, tuple-typed `DeclaringTypeSentence`)
- Did: Built the complete not-found text for a path, including `ToolCallHint` tool-call sentences filtered by an `isCallable` predicate.
- Why removed: replaced by `FileNotFoundMessage.Compose` (diagnosis text plus typed `FileNotFoundHint` facts) and the Rendering hint renderers; no callers (plan_shared_text_builders_typed_facts Step 41). The `isCallable` parameters of `DocumentLookupResult.Describe/GetDocumentOrThrow/ToResultError` went with them.
- Bring back if: a layer without access to the Rendering hint renderers must emit tool-call hint text directly.
- Last commit containing it: the commit before the one that removed it (see git log for the file).

### scripts/Get-ToolMigrationInventory.ps1
- Removed: 2026-12-25
- Was: `scripts/Get-ToolMigrationInventory.ps1`
- Did: inventoried tool classes, their tools and dependencies into CSVs under the scratch root for the tool-migration slices.
- Why removed: the tool migration is finished (plan_tool_migration closed) and its hard-coded class lists had gone stale; no caller.
- Bring back if: another bulk move of tool classes between projects needs the same inventory (see also `scripts/Get-ToolTestInventory.ps1`).
- Last commit containing it: 8b7f3555e.

### FailureRouter, ToolGraph, ToolDescriptor, ToolHint, ItemContext, ItemFailure.SuggestedTool
- Removed: 2026-12-25
- Was: `RoslynSentinel.Common/FailureRouter.cs`, `RoslynSentinel.Common/ToolGraph.cs` (`ToolGraph`, `ToolDescriptor`), `RoslynSentinel.Common/ItemFailure.cs` (`ToolHint`, `ItemContext`, `ItemFailure.SuggestedTool`), `ProducesAttribute.Preference`, `ToolServiceCollectionExtensionsAdvanced.BuildToolGraph` and the two DI registrations.
- Did: built a graph of producing tools from `[Produces]` attributes and routed a `FailureReason` to a tool call with pre-filled arguments, sent as `suggestedTool` on async batch items.
- Why removed: the one working route (existing async overload to `AddCancellationToken`) already travels as the `AsyncMigrationHint(AddCancellationToken)` fact, and the router's copy was wrong when the overload already takes a token (plan_common_phase6e_rest_of_common Step 3).
- Bring back if: failure reasons need routing to tools that no engine fact can name.
- Last commit containing it: bed55c599

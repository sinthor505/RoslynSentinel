# Plan: Replace the `Features` flag tool with `AnalyzerRules` (finding-producing rules only, validated, persisted, visible when skipped)

**Status:** IMPLEMENTED 2026-11-29. Steps 1-12 plus extra slice D2 done; see each Done line for hashes. Final full run at cf08fe22: 2 failures, `LongMessagePins_NeverExceedTheBaseline` (another session, 310126b6) and the factory-naming guard (ours, fixed in 86502d5e, verified by a filtered run). Follow-ups left open are listed under Risks.

## Problem

`Features` ([WorkspaceTools.cs:77](../../../../RoslynSentinel.Tools.Basic/WorkspaceTools.cs) tool `McpServerFeaturesTool`, impl
`WorkspaceHealthMiscImpl.Features` at `WorkspaceHealthMiscImpl.cs:61`) edits ~111 boolean flags in
`SentinelConfiguration` (`Common/SentinelConfiguration.cs`, defaults `InitializeDefaults` :16-128). Measured
2026-11-29 (explore-agent audit, source-verified at the lines cited):

- **Zero use.** 0 of 113,666 journal call rows are `Features` calls; the tool sits in the `projectAdmin` toolset, off by default.
- **Original intent was noise suppression.** The upstream README describes ~65 "rules" so a user can "silence noisy analysis rules".
  Here the flags also gate refactoring operations (`Rename`, `MoveTypeToFile`, `DeleteUnusedSymbol`, ...) and code-fix
  transforms (`ClassToRecord`, `LockModernization`, ...), where a switch that makes an explicit tool call throw
  `FeatureDisabled` serves no purpose. About 12 sites gate refactoring operations and about 20 gate transforms.
- **51 of ~111 flags are dead** (no gate site): 36 refactoring flags, `PrimaryConstructors`, `ThrowExpressions`,
  `UnusedReferences`, `InconsistentSql`, `IDE0005/0016/0028/0032/0035/0044/0051`, `EPC14/15/27/35`.
- **Unknown names are silently accepted.** `IsFeatureEnabled` returns false for an unknown name (`SentinelConfiguration.cs:130-133`) and
  `Features update` reports "Updated N features." for any name (`WorkspaceHealthMiscImpl.cs:54-58`). A typo at a gate site disables
  that feature permanently.
- **A skipped rule is invisible.** Neither the health report nor the scan tool says a rule was skipped, so "disabled" reads as "no findings".
  `DescribeScanDetectorsTool` (`ScanTools.cs:786`) does not consult the config.
- **Gaps in the analysis gates:** `LongParameterLists` gates `DetectLongParameterListsAsync` (`AntiPatternEngine.cs:2713`), which has no
  production caller, while the `long_parameter_list` detector calls the ungated `FindLongParameterListAsync` (`ScanTools.cs:718`).
  `AsyncVoidUsage` is gated only in the health report (`HealthOrchestrationEngine.cs:116`), not in `CountAsyncVoidMethodsAsync`
  (`AntiPatternEngine.cs:3373`). `[VERBOSITY]` empty-array and null-check smells in `ProjectStructureEngine` have no gate.
  `UnusedInterfaces` also gates `FindInterfaceExtractionCandidatesAsync` (`AntiPatternEngine.cs:2689`), a different detector.
- **Not persisted.** `SentinelConfiguration` is in memory only, so a "silence this rule" preference is lost on every restart.

Related: `docs/current/findings/finding_tool_surface_usage_review.md` (owner ruling to keep `Features` in main, line ~326; this plan
supersedes it for the tool shape, not for keeping the capability).

## Decision

Rename `Features` to **`AnalyzerRules`** and narrow it to rules that **produce findings** (smell, anti-pattern, dead-code, performance,
safety, structure detectors). Specifically:

1. A static `AnalyzerRuleCatalog` is the single list of valid rule names (category + one-line description). No flag exists outside it.
2. Unknown names are errors, in the gate API and in `AnalyzerRules update`/`get`.
3. Refactoring-operation gates are removed (operations are always on). Code-fix transform gates are removed too (O1, recommended).
4. Scan and health results state which rules were skipped.
5. Gate gaps listed in Problem are closed.
6. Disabled rules persist across restarts (O2).

Layering: the catalog sits beside `SentinelConfiguration` in `Common` (existing data type, same precedent as `ToolsetCatalog`); it
holds names only, no logic.

## Execution rules

- Build (0 errors) after every step; `docs/known-build-warnings.*.txt` comparison per CLAUDE.md. One `Build`/`RunTest` at a time.
- Migration-first where blast radius is large; Steps 4-5 use `RenameSymbol`/`ChangeSignature` (call-site-updating) rather than text edits.
- Renaming the tool changes the emitted schema: after Step 6 the live server needs a restart and a fresh chat session.
- Text-neutral steps (2, 4, 5) run first; behaviour-changing steps (3, 6, 7, 8, 9) after.
- Lane limits per `.claude/implementer-tiers.json` as of 2026-11-29: depth tier 1 (3 files, 15 edits), sweep tier 0 (1 operation, 8 files, 25 call sites).

## Steps

### Step 1 - Pin the rule list and classification
- Files: this plan (table below), no code.
- Depends on: none
- Effect: text-neutral
- Change: re-verify the dispositions below against source (the audit classified by flag name; `ResourceDisposal` gates
  `OptimizeResourceDisposalAsync` at `PerformanceEngine.cs:887`, which sounds like a transform, and `NullConditionalAssignment` gates a rewriter
  branch inside `SimplifyVerbosity` at `CodeStyleEngine.cs:408`). Amend the table for any that differ. Owner confirms O1 first.
- Done when: every one of the ~111 flags has a disposition (KEEP rule, REMOVE gate, DROP dead) in the table.
- Done 2026-11-29 (read-only, no commit): `ResourceDisposal` gates `OptimizeResourceDisposalAsync` (`PerformanceEngine.cs:884`), which only returns
  `MissingDisposal` findings and is called by the `RunScanDetectorTool` detector (`ScanTools.cs:407`): KEEP confirmed. `NullConditionalAssignment` gates a
  `VerbosityRewriter.VisitIfStatement` rewrite (`CodeStyleEngine.cs:407`): transform, REMOVE confirmed.
- Effort: S. Lane: main session / `explore-tier1`.

| Disposition | Flags |
| --- | --- |
| KEEP as rule (gated, produces findings; 25) | LargeTypes, LargeMethods, DuplicateMethods, UnusedInterfaces, LongParameterLists, SemaphoreLeaks, MismatchedAwait, EmptyCatchBlocks, LargeSwitchStatements, RedundantCasts, ReflectionUsage, Deadlocks, UninstantiatedTypes, ResourceDisposal, InefficientStringComparison, BoxingAllocation, AsyncVoidUsage, MemoryLeaks, MultiTypeFile, NameMismatch, RedundantTypeSpecification, ThreadSafety, TimeAbstraction, UnboundNameof (smell side), ModernGuardClauses (smell side) |
| ADD as rule | InterfaceExtractionCandidates (split from UnusedInterfaces), VerbositySmells (the ungated `[VERBOSITY]` findings) |
| REMOVE gate (refactoring op) | MoveTypeToFile (4 sites), ExtractInterface, ConvertIndexerToMethod, ExtractConstant, ExtractLocalVariable, Rename, ConvertPropertyToMethod, ConvertExpressionBody, AddRemoveParams, DeleteUnusedSymbol (2 sites) |
| REMOVE gate (transform, O1) | LockModernization, SimplifyVerbosity, CollectionExpressions, TimeProviderInjection, LengthMinusOneToIndex, IDE0001, NullConditionalAssignment, ModernGuardClauses (transform side), PatternMatching, UnboundNameof (transform side), IfToSwitch, ImplicitSpanCleanup, FieldBackedProperties, IDE0011, ClassToRecord, RecordToClass, EPC33 |
| DROP (dead, no gate site) | the 51 listed in Problem |

### Step 2 - `AnalyzerRuleCatalog` (new, data only)
- Done: c7966787 (the row type is named AnalyzerRule, not AnalyzerRuleInfo: dto-conventions forbids new *Info types; Steps 5 and 10 use AnalyzerRule).
- Files: `RoslynSentinel.Common/AnalyzerRuleCatalog.cs` (new)
- Depends on: 1
- Effect: text-neutral (no callers yet)
- Change: static class with `AnalyzerRuleInfo` rows (Name, Category, Description) and `IsKnown(string)`. Categories: Structure, AntiPattern,
  DeadCode, Performance, Safety. Follow the `dto-conventions` skill: the row type needs a NEW-DTO justification (the only existing shape,
  `KeyValuePair<string,bool>`, cannot carry category/description) or reuse an existing record if the skill finds one.
- Done when: `Build` 0 errors; `Search(mode: text, query: "AnalyzerRuleCatalog")` shows the new file only.
- Effort: S. Lane: `implementer`.

### Step 3a - Remove refactoring-op gates in `BasicRefactoringEngine`
- Done: 71c9c328
- Files: `RoslynSentinel.Engines.Basic/BasicRefactoringEngine.cs` (9 sites: :255, :518, :532, :554, :575, :695, :826, :869, :940) plus the tests that assert `FeatureDisabled` for them
- Depends on: 1 (O1 answered)
- Effect: behaviour-changing: `Rename`, `MoveTypeToFile`/`MoveAllTypesToFiles*`, `ExtractInterface`, `ConvertIndexerToMethod`, `ExtractConstant`, `ExtractLocalVariable` can no longer be switched off.
- Change: delete each `if (!_config.IsFeatureEnabled(...))` block; fix the stale comment at `ValidateAndApplyHelper.cs:289`.
- Done when: `Build` 0 errors; `Search(mode: text, query: "IsFeatureEnabled", fileGlob: "**/BasicRefactoringEngine.cs")` empty.
- Effort: S. Lane: `implementer` (2-3 files, under 15 edits). Pairs with: 3b.

### Step 3b - Remove other refactoring-op gates
- Done: dcde7561 (3b-ii; the CodeStyleEngine :87 gate went with 3c-i, ebb1b490)
- Files: `CodeStyleEngine.cs:87`, `AdvancedStructuralEngine.cs:1691`, `SignatureEditEngine.cs:777`, `StructuralRefinementEngine.cs:111,346`, tests
- Depends on: 1
- Effect: behaviour-changing: `DeleteUnusedSymbol` and `Member(remove)` on types are no longer flag-gated (`MemberEditEngine.cs:778`).
- Change: as 3a. Over 3 files, so split: 3b-i `CodeStyleEngine` (line 87 only, done together with 3c-i), 3b-ii the other three engines.
- Done when: `Build` 0 errors.
- Effort: S. Lane: `implementer`. Pairs with: 3a (disjoint files, different projects).

### Step 3c - Remove transform gates (O1)
- Done: ebb1b490 (CodeStyleEngine, CodeHealingEngine, ModernizationEngine), d2954406 (SyntaxUpgradeEngine)
- Files: `CodeStyleEngine.cs` (:23, :138, :164, :190, :235, :261, :408), `CodeHealingEngine.cs:21`, `ModernizationEngine.cs:21,109`; then `SyntaxUpgradeEngine.cs` (:24, :57, :83, :109, :144, :203, :229) as its own slice
- Depends on: 3b (CodeStyleEngine edits share a file)
- Effect: behaviour-changing: the modernization transforms always run when called; `SimplifyVerbosity` always applies the null-conditional rewrite.
- Change: delete the `IsFeatureEnabled` blocks. Keep the smell-side gates in `ProjectStructureEngine.cs:190,214` (`UnboundNameof`, `ModernGuardClauses`). Tests: `BatteryThirtyTests.UseFieldBackedPropertiesEngine_WhenFeatureDisabled_ThrowsFeatureDisabled` is deleted.
- Done when: `Build` 0 errors; the only `IsFeatureEnabled` hits left are the 25 KEEP rules plus health-orchestrator sites.
- Effort: M (two slices). Lane: `implementer` x2.

### Step 4 - Rename the gate API (call-site-updating)
- Done: e22fde5e (four RenameSymbol calls, 10 files, Build 0 errors, 15 warnings unchanged)
- Files: `Common/SentinelConfiguration.cs` plus callers (about 30 production sites in 9 files after Step 3, plus ~16 test sites)
- Depends on: 3a-3c
- Effect: text-neutral
- Change: `RenameSymbol` `IsFeatureEnabled` -> `IsRuleEnabled`; then `SetFeatureStatus` -> `SetRuleStatus`, `BatchUpdateFeatureStatus` -> `BatchUpdateRuleStatus`, `GetFeatureStatuses` -> `GetRuleStatuses`. Measure `Search(mode: references)` first and put the count here; if over 50 sites, dispatch `implementer-senior` (sweep tier 0 caps at 25 sites, one operation).
- Done when: `Build` 0 errors; `Search(mode: text, query: "IsFeatureEnabled|SetFeatureStatus|BatchUpdateFeatureStatus|GetFeatureStatuses")` has no hits.
- Effort: S. Lane: main session for the single `RenameSymbol` call, `implementer` for the other three.

### Step 5 - Config backed by the catalog; unknown names are errors
- Done: d9402d36 (new DTO AnalyzerRuleStatus in Common; unused 
ew SentinelConfiguration() field removed from AdvancedStructuralEngine)
- Files: `Common/SentinelConfiguration.cs`, `Common/AnalyzerRuleCatalog.cs`
- Depends on: 2, 4
- Effect: behaviour-changing: the 51 dead flags and the removed gate flags disappear from `list`; an unknown name throws (`IsRuleEnabled`) or is reported (`SetRuleStatus`/`BatchUpdateRuleStatus`).
- Change: `InitializeDefaults` builds from the catalog; `GetRuleStatuses` returns catalog order with category; unknown names rejected. The `?.`/`?? true` null-config fallbacks in `PerformanceEngine.cs:887,937,979` and the fresh `new()` fallback in `SignatureEditEngine` keep working or are removed (all engines take the shared singleton, `EngineServiceCollectionExtensionsBasic.cs:29`).
- Done when: `Build` 0 errors; `FeatureToggleTests` (renamed `AnalyzerRulesTests` in Step 10) passes.
- Effort: S. Lane: `implementer`.

### Step 6a - Rename the tool and impl
- Done: 96de1116, 85aed755 (unknown-name error hint via ToolCallHint; untyped-return baseline renamed)
- Files: `Tools.Basic/WorkspaceTools.cs` (:77 `McpServerFeaturesTool`, `Name = "Features"`, description), `Tools.Basic/WorkspaceHealthMiscImpl.cs` (`Features` :61), `Common/ToolEnums.cs:106` (`FeaturesAction`)
- Depends on: 5
- Effect: behaviour-changing: tool name `Features` -> `AnalyzerRules`; `FeaturesAction` -> `AnalyzerRulesAction`; description says "Queries or updates analyzer rules that produce findings". `update` returns the applied and the unknown names instead of "Updated N features."
- Change: `RenameSymbol` for the method and enum, then edit the attribute and description with `ReplaceSnippet`; update the `ToolErrorMapper` string `"Features"`.
- Done when: `Build` 0 errors; `McpServerStatus(toolListing: all, toolNameFilter: "AnalyzerRules")` after restart lists it.
- Effort: S. Lane: `implementer`.

### Step 6b - Registry-style entries
- Done: 232d683e
- Files: `Common/ToolsetCatalog.cs:54` (stays in `projectAdmin`), `ErrorPolicyIntentTable.cs:71`, `TaskEnabledToolsHelper.cs:18`
- Depends on: 6a
- Effect: behaviour-changing (tool name in toolset and error-policy tables)
- Done when: `Build` 0 errors; `ClaudeLeanModeTests` and the tool-surface tests pass.
- Effort: S. Lane: `implementer`.

### Step 6c - Tests and golden files that name the tool
- Done: a29b16fd (tests), 41e99a67 (19 goldens + architecture_tools.md regenerated with ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1 and ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1)
- Files: `ChainEvalToolSurface.cs`, `ChainEvalToolSurfaceLeanTests.cs`, `ClaudeLeanModeTests.cs`, `McpTasksHarnessTests.cs`, ~19 `ToolSurfaceGolden` files (Tests.Harness 10 `.txt` + `_catalog.json`, Tests.ModelEval 7 `.txt` + `_catalog.json`)
- Depends on: 6b
- Effect: text-neutral to production
- Change: update names; regenerate goldens through the repo's own mechanism (look it up via `Search` for the golden writer before starting; not yet located, see Risks).
- Done when: `RunTest` on the ToolSurface/ClaudeLean/McpTasks harness classes passes.
- Effort: M. Lane: `test-writer` (or `implementer-sweep` for the 4 test files, goldens by script).

### Step 7 - Say which rules were skipped (health report; the scan path is Step 12)
- Done: c6759789 (SkippedRules is the last record parameter; no golden change)
- Files: `Engines.Advanced/HealthOrchestrationEngine.cs`, `ComprehensiveHealthReport` (DTO; locate file)
- Depends on: 5, 8 (same file `HealthOrchestrationEngine.cs`)
- Effect: behaviour-changing: `ComprehensiveHealthReport` gains `SkippedRules`, the catalog rules that are disabled when the report is generated, in catalog order (empty list when none).
- Change: additive field; regenerate tool-surface goldens and `architecture_tools.md` if they change, as in Step 6c.
- Done when: `Build` 0 errors; Step 10 health-report test passes.
- Effort: S. Lane: `implementer`.

### Step 8 - Close the gate gaps
- Done: d817bf8f, 81a19f34, fcd61e97 (DetectLongParameterListsAsync kept, // TODO no production caller; a test for the RedundantTypeSpecification finding was removed because that finding cannot fire, // TODO at ProjectStructureEngine.cs:~265)
- Files: `AntiPatternEngine.cs` (:1785 `FindLongParameterListAsync`, :2713 `DetectLongParameterListsAsync`, :2689, :3373 `CountAsyncVoidMethodsAsync`), `ProjectStructureEngine.cs` (~:249-258 `[VERBOSITY]` smells), `HealthOrchestrationEngine.cs:116`
- Depends on: 5
- Effect: behaviour-changing: disabling `LongParameterLists`, `AsyncVoidUsage`, `InterfaceExtractionCandidates`, `VerbositySmells` now has an effect where it had none or the wrong one.
- Change: move the `LongParameterLists` gate into `FindLongParameterListAsync` (check `DetectLongParameterListsAsync` for remaining callers first; delete it with `// TODO` if none); gate `CountAsyncVoidMethodsAsync` and drop the duplicate orchestrator gate; give `FindInterfaceExtractionCandidatesAsync` its own rule; gate the ungated smells with `VerbositySmells`. Catalog rows added in Step 2 already exist.
- Done when: `Build` 0 errors; Step 10 tests pass.
- Effort: S. Lane: `implementer`.

### Step 9 - Persist disabled rules (O2)
- Done: d4ccd3ae, 5a7fe539, 912cd82e (AnalyzerRuleStore in Common; SentinelConfiguration.AttachStore; PersistentWorkspaceManager attaches after a successful solution load via an optional last constructor parameter; AnalyzerRuleStore.Save has a BareFileWrite allowlist entry like MigrationLedger)
- Files: `Common/SentinelConfiguration.cs`, a small store type beside it (new), and the DI/startup site that constructs the singleton (`EngineServiceCollectionExtensionsBasic.cs:29`)
- Depends on: 5
- Effect: behaviour-changing: disabled rules survive restarts.
- Change: per O2: load `.roslynsentinel/analyzer-rules.json` (disabled rule names only) when the configuration is built; `SetRuleStatus`/`BatchUpdateRuleStatus` write it. Unknown names in the file are ignored with a logged warning (a rule removed in a later release must not break startup). Confirm `.roslynsentinel/` is in `.gitignore`.
- Done when: `Build` 0 errors; a test sets a rule off, rebuilds the configuration from the store and sees it still off.
- Effort: M. Lane: `implementer-senior`.

### Step 10 - Tests (per-slice test files)
- Done: b5b32d97 (health report, scan detector, rules list, unknown-name update; TestEnginesAdvanced.CreateProvider made public for shared configuration)
- Files: `AnalyzerRulesTests.cs` (rename/extend `FeatureToggleTests`), new `AnalyzerRulesToolLevelTests.cs`
- Depends on: 7, 8, 9 (each test pairs with the slice it covers)
- Effect: text-neutral
- Change: outcome classes reported per test: **honoured** (rule off, finding absent, rule listed in skipped output), **ignored** (rule off but finding present: defect), **rejected** (unknown name: error, not success). Cover: every catalog rule is listed by `list`; `update` with an unknown name errors; health report and scan tool honour a disabled rule at the tool level (the existing tests only cover engine methods); persistence round trip. Await async asserts (NUnit 5).
- Done when: `RunTest` green on the named classes; full run at baseline 0 failures.
- Effort: M. Lane: `test-writer`.

### Step 11 - Cleanup
- Done: 6e46d156 (ToolFeatureDisabledException marked [Obsolete] with a // TODO: deleting it also removes ToolErrorCode.FeatureDisabled and ResultStatus.FeatureDisabled, 5 production files and a wire value; stale comments and the doc tool name fixed)
- Files: `ToolException.cs:282-296` (`ToolFeatureDisabledException`), `IResultStatus.cs:29/62`, `EditOutcomeExtensions.cs:28`, `MigrationEnvelope.cs:7`, `SentinelCallToolResult.cs:79` (`ToolErrorCode.FeatureDisabled`), `docs/generated/architecture_tools.md`, `docs/current/references/reference_tool_terminology_refinement.md:94-106`
- Depends on: 3a-3c, 6c
- Effect: text-neutral if no throw site remains
- Change: after Step 3, no engine throws `FeatureDisabled`; measure remaining users with `Search(mode: references)`, mark `[Obsolete("Use X")]` then remove in a later slice if there are any outside tests. Regenerate the tools doc.
- Done when: `Build` 0 errors; `Search(mode: text, query: "FeatureDisabled")` returns only intentional uses.
- Effort: S. Lane: `implementer`.

### Step 12 - Say which rules were skipped (scan path, O3)
- Done: 9786a308, 38974b34 (RunScanDetectorTool has 94 return sites, so the switch body moved unchanged into a private RunScanDetectorCoreAsync and the note is applied once in the public method; ScanDetectorRuleMap covers 19 detectors, structural_smells maps to 8 rules; DescribeScanDetectors rows gain an optional Rules list; no golden change). Extra slice D2 (not in the original plan): 1c30fec9, 090cfef3 - AttachStore resets every rule to enabled before applying the store, so the current solution root's file is the only source after a load, plus an integration test that PersistentWorkspaceManager attaches the store after a solution load.
- Files: `Tools.Advanced/ScanTools.cs` (`RunScanDetectorTool` :62-704, `DescribeScanDetectorsTool` :786), a new detector-to-rule map type beside it, tests
- Depends on: 5 (7 and 8 are not required)
- Effect: behaviour-changing: a scan detector whose rule is disabled returns an empty result with a note naming the rule; `DescribeScanDetectors` lists each detector's rule and its current state.
- Change: (1) static map from detector name to catalog rule name, with a test that every mapped rule exists in `AnalyzerRuleCatalog` and that every gated detector has an entry; (2) `RunScanDetectorTool` checks the mapped rule before invoking the detector and, if disabled, skips it and returns success with an empty result plus the note in the envelope's existing `WarningDetails` (settable `init`, `SentinelCallToolResult.cs:~443`, documented as a non-fatal hint on a successful result) or `StatusMessage` (`:~460`): no new DTO; the note states the rule name and that `AnalyzerRules(action: update)` re-enables it (facts and options only); (3) `DescribeScanDetectorsTool` adds each detector's rule and state. Detectors with no gate (no mapped rule) are unchanged.
- Done when: `Build` 0 errors; tests: disabled rule => empty result with the note naming the rule (outcome class `honoured`); enabled rule => normal result with no note; `DescribeScanDetectors` shows rule and state; regenerate goldens if the tool surface changes.
- Effort: S-M. Lane: `implementer` (map and tests), then `implementer` for the tool edits; `ScanTools.cs` is large, so a measured call-site count goes in the brief.

## Out of scope

- Whether `projectAdmin`/toolsets themselves stay (`McpToolsetControl`): separate decision.
- File-scoped-only performance checks in the health report (`HealthOrchestrationEngine.cs:94,103`): flagged, not changed.
- Wiring the dead IDE/EPC flags to real analysis rules (O1 covers dropping them).

## Risks and open decisions

- **O1 (DECIDED 2026-11-29): remove the transform gates and the dead flags.** Rules = finding producers only. The owner had suggested keeping
  Modernization, IDE diagnostics and EPC async, but those flags gate code-fix transforms (`IDE0001/IDE0011/EPC33` only transforms) or are dead;
  a toggle that makes a requested fix throw has no user. Alternative not taken: keep transform gates under a second name.
- **O2 (DECIDED 2026-11-29): JSON file under `.roslynsentinel/`, written by `AnalyzerRules update`.** Survives restarts without a relaunch.
  Step 9 verifies that `.roslynsentinel/` is gitignored (`.roslynsentinel/largeresults` already lives there) and that the file is per solution
  root. Alternative not taken: startup arg or env var `--disabled-rules`.
- **O3 (DECIDED 2026-11-29): scan path uses a detector-to-rule map checked before the detector runs, with the note in the envelope's existing
  `WarningDetails`/`StatusMessage` (verified settable); `DescribeScanDetectors` shows rule and state.** The health report uses `SkippedRules` (Step 7).
  Alternative not taken: a note only in `DescribeScanDetectors` (cheaper, but a disabled rule still reads as "no findings" to a caller that never describes).
- **Golden-file regeneration** mechanism not located (Step 6c). If none exists, the update is by hand for ~19 files.
- **Unverified classification:** `ResourceDisposal` and `NullConditionalAssignment` (Step 1).
- **DI:** the explore audit did not confirm constructor selection for every engine. `AdvancedStructuralEngine.cs:1688` builds its own
  `new SentinelConfiguration()`, which would ignore runtime updates; Step 3b removes that gate, but check for other `new SentinelConfiguration()` uses in Step 5.
- **Cross-plan:** the tool-surface goldens are shared pinned assertions (Step 6c); coordinate with any plan that changes them or has an A/B baseline running.

- **Follow-ups left open (2026-11-29, not part of this plan):**
  - Delete ToolFeatureDisabledException (now [Obsolete]) with ToolErrorCode.FeatureDisabled and ResultStatus.FeatureDisabled: 5 production files and a wire value (Step 11).
  - One sentence about the new ules field in the DescribeScanDetectors description (needs a golden regeneration).
  - DetectLongParameterListsAsync has no production caller (// TODO in AntiPatternEngine); the RedundantTypeSpecification finding cannot fire (// TODO at ProjectStructureEngine.cs:~265).
  - 
ew SentinelConfiguration() outside DI remains in AdvancedRefactoringEngine (2), BasicRefactoringEngine:~115, StructuralRefinementEngine:~21, AdvancedRefactoringTools:~43 and the WorkspaceHealthMiscImpl fallback constructor; those engines no longer read rule flags, but any analysis engine built that way would ignore runtime rule updates.
  - Golden regeneration mechanism: ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1 and ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1 in a worktree via scripts/Invoke-WorktreeTests.ps1 -KeepWorktree -Filter ...; the 'regenerated' pseudo-failures are by design.

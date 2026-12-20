# Plan: Shared lookup helpers and Advanced engines report typed facts (roadmap area plans 6 and 7)

**Status:** IMPLEMENTED 2026-12-20. Steps 1-42 done; Step 42 is the close commit (ae5d6c68c, a9892bb59, da5c1aff1, 023a5d12c, b641128e4, 913cc6830, da6c67184, 1c07181a0, 807528bb8, 9c181047a, dfac2ce94, 117be19f5, 503a24019, 3f341a762, 7a4351c0d, 1d3affe7c, 26509399c, ff2492276, 069d23a5c, 2e2d3f4b5, 39f27ee16, 941def818, 92b5f6f61, a543dff37, 3f92036a9, bae29c6ea, 5bcc6d25f, 756fcefec, 074f4ec00, 25a8756b8, 1f442bc2b, d6dbcf195, 373ed000e, d97f88307, e444ccae0, 607702ab6, b5f9d74fe, 911ac0e0d).

**Part of:** [the roadmap](../plan_roadmap_layering_and_project_splits.md), Phase 5, area plans 6 and 7.

## Problem
The shared lookup helpers and the Advanced engines and services still name tools and throw `ResultErrorException`, and
many named lookups return nothing for a target that does not exist.

## Original intent
- **Goal:** facts instead of tool names; typed exceptions instead of `ResultErrorException`; a named target that does
  not exist throws.
- **Non-goals:** moving projects (area plan 8).
- **Parent target state:** roadmap "Target state".

## Decision
- 2026-12-20, scope (owner): in the overnight run.
- 2026-12-20, Q5 (owner): B. Consolidate the hand-written pick-and-throw sites into shared helpers, as the last step of
  area plan 7. Replaces the earlier A, reopened for the census. Why: cleaner, one-shared-resolver rule.
- 2026-12-20, Q7 (owner): A. Delete `UnwrapResultEnvelope` and both unwrap engines; keep what the test-rewrite tool
  reuses; log in `reference_removed_code.md`. The test-rewrite tool now extends `RetargetForwarderCallers`, so it
  reuses nothing from them.
- 2026-12-20, Q10 (owner): A. No new ratchet for hand-written picks, unlike the roadmap's area-plan contract. Why: a
  text scan would guess, and `FirstMatchRatchetTests` holds the first-match ones.

- 2026-12-20, Readiness (plan-design): independent review clean at 6376e87bb (three rounds).

## Design review (2026-12-20, checklist items 1-7, 14, 15)
All pass after one change: CallArgs placement (item 4, see Defaults). Simplest version: remove only the tool names and
`ResultErrorException` and leave the pick sites; rejected by Q5.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `NameTargetLookup` | exists; public |
| type | `DeclarationNotFound` | exists; public |
| type | `MemberRefactoringNotFound` | exists; public |
| type | `DocumentLookup` | exists; public |
| type | `ProjectLookup` | exists; public |
| type | `RefactoringToolHelpers` | exists; public |
| type | `WriteRefusal` | exists; public |
| type | `ForwarderRetargetEngine` | exists; public |
| path | `RoslynSentinel.Engines.Core/Resolution/MultiVariableFieldGuard.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/Refactoring/AdvancedRefactoringService.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs` | exists |
| path | `RoslynSentinel.Tools.Advanced/MoveTypeCallArgs.cs` | absent |
| tool | `ReplaceSnippet.matchLine` | has parameter |
| snippet | `RoslynSentinel.Tools.Experimental/EngineResultGuards.cs`: `catch (ResultErrorException ex)` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/ToolClassRegistry.cs`: `[ExperimentalMode] = ["CodeTransformTools", "MigrationMetaTools"],` | 1 match |
| number | `(Select-String -Path RoslynSentinel.Services.Advanced/Refactoring/AdvancedRefactoringService.cs -Pattern 'new ResultErrorException').Count` | 27 |
| number | `(Select-String -Path RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs -Pattern 'new ResultErrorException').Count` | 14 |
| slice | Step 3: 3 files, 7 edits | within tier D1 |

## Execution rules
Run mode: Batched (orchestrator per batch) - about 40 slices.

- **Precondition:** `plan_move_signature_rename_typed_facts` is closed (all steps committed). If not, stop.
- **Order:** this plan, then `plan_remove_engines_basic_references`, then `plan_tool_tests_to_services`.
- **Build:** 0 errors before every commit; one `Build`/`RunTest` at a time. The dispatcher runs the test projects of
  the touched files after each step.
- **Baselines:** a step that lowers a `docs/known-*.txt` entry removes that line and fixes the total in the same commit.
  A ratchet test names any other change it wants.
- **Old assertions:** a step's behaviour change and the tests asserting the old behaviour are one commit. Where they
  do not fit one implementer, pair the step with `test-writer`.
- **Exception mapping:** target not found -> `NotFoundException` (`MemberRefactoringNotFound`, `DeclarationNotFound`,
  `DocumentLookup.RequireDocument`, `ProjectLookup.RequireProject`); several targets -> `AmbiguousTargetException`
  (through `NameTargetLookup`); bad argument -> `InvalidArgumentException`; target cannot take the change ->
  `TargetIneligibleException`; missing precondition -> `PreconditionNotMetException`; an error another call returned
  -> `throw WriteRefusal.ToException(apply.Error)`, and a code built at runtime goes through the same method as
  `new ResultError(code, message)`.
- **Same file:** steps that touch one file never run at the same time; they run in step order.
- **Misses:** a missing file or project belongs to Steps 9 to 20; a missing declaration name belongs to Steps 32 to 41.
- **Advice carriers:** advice on a success result goes in `BatchResultSummary.Facts` (the Asyncify summaries) or
  `OtherDataItem.Fact` (`ScanService`). Where advice sits in a `DocumentEditResult` message, which has no facts, the
  member throws a typed exception carrying the fact.
- **Tool names:** engines and services report a fact; `Rendering` turns it into a sentence with a `CallArgs`.
- **Defaults for every step:** the lower-risk option on a tie; behaviour the step does not specify is a RESCOPE; a
  rare case the step does not cover refuses with a fact naming the cause and gets a `// TODO:`.

Project short names: EC/EB/EA = `Engines.Core`/`Basic`/`Advanced`, SA = `Services.Advanced`, TA = `Tools.Advanced`,
TX = `Tools.Experimental`. "D1" is the current implementer limit: 3 files, 15 edits.

## Steps

### Step 1 - Multi-variable field split reports a fact
- Files: EC `Resolution/MultiVariableFieldGuard.cs`; a new fact in `Common/EngineHints`; a new renderer in `Rendering`
- Depends on: none
- Effect: behaviour-changing: the hint is rendered at the top layer.
- Change: `RequireSiblingsKept` puts a field-split fact on its exception instead of building a `ToolCallHint`.
- Done when: Build 0 errors; `MemberAddReplaceViewTests`,
  `BugFixTests.InlineField_MultiVariableDeclaration_ThrowsTargetIneligible` and `Tests.Server` pass.
  `Member_Remove_OnMultiVariableField_IsRefusedAndReadyReplaceSnippetCallSplitsItAsync` parses the call from the
  message on the tool route: it asserts the fact's fields instead, and a new `Tests.Server` test asserts the rendered
  call.
- Defaults: the 5 callers stay unchanged; the fact carries the arguments of the `ReplaceSnippet` call. Lane:
  implementer and test-writer.
- Effort: S
- Done: ae5d6c68c (one commit with Step 3: both lower the engine tool-name baseline). Run note: `FieldSplitHint` needed a
  `subagent` line in `known-hint-surface-gaps.txt` (that toolset has neither `Member` nor `ReplaceSnippet`); expect the
  same for Step 8 facts.

### Step 2 - Engine refusals become typed
- Files: EB `RefactoringToolHelpers.cs` (`CheckUpdatedText`, `CheckNothingToDo`, `EngineFailure`); TX
  `EngineResultGuards.cs` (`GuardEngineResult` drops its `try`/`catch`, so the server's failure filter maps the
  exception); `RefactoringToolHelpersTests`, `ErrorPolicyGuardRouteTests`
- Depends on: none
- Effect: behaviour-changing: error code and text of three refusals.
- Change: the three throws become `throw WriteRefusal.ToException(error)`; drop the `operationName` message prefix,
  keep the parameter. Error codes do not change. `CheckUpdatedText` also gains an optional `IEngineHint? fact` that
  goes onto the exception (Step 26 needs it).
- Done when: Build 0 errors; both test classes pass.
- Defaults: the two source files and the two test files are one commit. Lane: implementer and test-writer.
- Effort: S
- Done: a9892bb59

### Step 3 - Dead `next` and `retryCall` parameters
- Files: EC `Resolution/NameTargetLookup.cs`; EA `ModernizationEngine.cs` (`RecordToClassAsync`); EA
  `ParameterObjectEngine.cs` (`ResolveMethodAsync`)
- Depends on: none
- Effect: text-neutral apart from two hints.
- Change: delete the unused `next` string and the `retryCall` parameter of the four `RequireSingle*` methods with its
  two users.
- Done when: Build 0 errors; `known-engine-tool-names.txt` lowered by 2.
- Defaults: if a third `retryCall` user exists, convert it the same way. Lane: implementer.
- Effort: S
- Done: ae5d6c68c

### Step 4 - Declaration misses report candidates as facts
- Files: EC `NotFound/DeclarationNotFound.cs` (`Describe`)
- Depends on: none
- Effect: behaviour-changing: every file-wide declaration miss gains a rendered retry.
- Change: `Describe` adds one `RetryTargetHint` per similar name
  (`new RetryTargetHint(new CandidateSelection { Name = x }, FailedValue: wanted, CorrectedValue: x)`, as
  `SyntaxTargetMessages` does), keeps "Did you mean" and drops the prose "Retry with" sentence. The member view gets
  the same facts through `detail.Facts`.
- Done when: Build 0 errors.
- Defaults: the 8 callers of `Describe` stay unchanged; commit together with Step 5. Lane: implementer.
- Effort: S
- Done: da5c1aff1. Run notes: `BatchDetail` was built on `Describe`'s sentence, so it now writes its own from the facts;
  the `extractEntireBody` batch route (message only) does the same. `Describe`'s `paramName` is now unused (INBOX line).

### Step 5 - Tests for Step 4
- Files: the seven batches of Appendix B, one `test-writer` slice each (5a to 5g)
- Depends on: 4
- Effect: tests only.
- Change: assert the facts (engine and service level) or the rendered retry (server level), not the "Retry with"
  sentence.
- Done when: the test projects holding those classes pass; Steps 4 and 5 are one commit.
- Defaults: an engine test asserts the fact, never rendered text. Shared assert helpers that also serve the
  `ScopedMessage` near-miss tests are split, those tests stay. `BatchDetail` keeps its own retry sentence and empty
  facts (`batchEdits[i]` cannot be expressed as a fact). Lane: test-writer.
- Effort: M
- Done: da5c1aff1

### Step 6 - Shared file and project scope helper
- Files: EC new file under `Resolution/`, one new test file in `Tests.Engines.Core`
- Depends on: none
- Effect: text-neutral (no callers).
- Change: `public enum ProjectNameMatch { Exact, Contains }` and
  `IReadOnlyList<Document> RequireDocuments(Solution solution, FilePathWrapper filePath, string? projectName,
  ProjectNameMatch match, string paramName = "projectName")`. File: `DocumentLookup.RequireDocument`, then every id
  from `GetDocumentIdsWithFilePath`. Project: `Exact` through `ProjectLookup.RequireProjects`; `Contains` throws the
  same detail when nothing matches. Both given: the filters intersect (empty returns empty). Neither: all documents.
- Done when: Build 0 errors; its tests pass.
- Defaults: each caller keeps its own project match (Appendix D); a caller where the file wins passes
  `projectName: null` when it has a file; suffix or exact-path file matching becomes the helper's. Lane: implementer
  and test-writer.
- Effort: S
- Done: 023a5d12c. Run note: the helper is `ScopedDocumentLookup` in EC `Resolution/`.

### Step 7 - Move `MoveTypeCallArgs` beside its tool
- Files: delete `Tools.Basic/MoveTypeCallArgs.cs`; add `Tools.Advanced/MoveTypeCallArgs.cs`; `Rendering.csproj` (add
  the `Tools.Advanced` reference); `TypeMoveHintRenderer`
- Depends on: none
- Effect: text-neutral.
- Change: move the class, drop the "lives here because" comment. No layering ratchet forbids the reference.
- Done when: Build 0 errors; `CallArgsCatalogTests` and `Tests.Server` pass.
- Defaults: if a ratchet fails on the reference, revert and keep all CallArgs in `Tools.Basic`. Lane:
  implementer-senior.
- Effort: S
- Done: b641128e4. Run note: `docs/generated/architecture_projects.md` regenerated for the new reference.

### Step 8 - Facts, renderers and CallArgs for Advanced hints
- Files: new facts in `Common/EngineHints` (`SourceOutlineHint(FilePath, Purpose {CheckParses, LocateLines,
  LocateMember})`, `CompileCheckHint(FilePath)`, `AsyncMigrationHint(Key, ChangeId?, MinScore?)`,
  `ExtractMembersAlternativeHint(Key {Superclass, Class})`, `AnalyzerRulesHint(Rules)`, `DetectorListHint`), each with
  a same-named `...Renderer` in `Rendering` and its registration; new CallArgs beside their tools (`ModifyBaseType`,
  `MoveMember`, `AddCancellationToken`, scan with `forceRescan`, `Asyncify`, `ExtractEventHandlers`,
  `DescribeScanDetectors`, `AnalyzerRules`; bridge and uplift only if a sentence names them); a `Filter` member on the
  `GetOperationDetail` CallArgs. Renderers are found by reflection (`RenderingServiceCollectionExtensions.AddRendering`),
  so there is no registration to edit.
- Depends on: 7
- Effect: text-neutral (no producers yet).
- Change: add the facts Appendix C names; it reuses `NameSearchHint`, `RetryInputsHint` and `ReadTargetHint`. The
  `Key` enum of `AsyncMigrationHint` starts with `AddCancellationToken`; Steps 22 and 27 add one value and its sentence
  (the existing line's wording, tool names taken from CallArgs) for each line they convert, editing the fact and the
  renderer. That is part of those steps, not a RESCOPE. A line that names a tool that does not exist states the fact
  without it, and names an existing tool only when that tool does the job.
- Done when: Build 0 errors; `CallArgsCatalogTests` passes.
- Defaults: a hint that names no tool stays plain text. Lane: implementer-senior (over 3 files).
- Effort: M
- Done: 913cc6830. Run notes: `AsyncMigrationHint` also has optional `FilePath` and `MethodName`, which the
  `AddCancellationToken` call needs (Step 22 fills them). Its renderer, like the other call renderers, returns no hint
  where the tool is not callable, so producers keep the fact itself in their message.

### Steps 9 to 20 - Named lookups that returned nothing now throw
- Depends on: 6
- Effect: behaviour-changing: a file, name or project that does not exist throws `NotFoundException` instead of
  returning an empty result.
- Change: in each listed method, resolve the file with `DocumentLookup.RequireDocument`, the project with the Step 6
  helper or `ProjectLookup.RequireProject`, and a named declaration with `MemberRefactoringNotFound`. An existing
  target with no findings still returns empty. Empty lists from disabled rules stay.
- Done when: Build 0 errors; the touched engine's tests pass; new test per engine: a missing file path throws.
- Defaults: the listed site counts are estimates from a text search; convert every named lookup in the file. Lane:
  implementer, paired with `test-writer` for the new tests.
- Effort: S each

| Step | Files (all EA unless said) | Sites | Tests on old behaviour |
| --- | --- | --- | --- |
| 9 | `AsyncSafetyEngine.cs` (class `AsyncAnalysisEngine`), first 9 `Find*`/`Detect*` | 9 | search |
| 10 | the same file, the rest | 9 | `BatteryThirtySixTests.FindUnawaitedFireAndForget_ProjectNameScope_*` |
| 11 | `AntiPatternEngine` | 13 | `BatteryFourteenTests.DetectAntiPatterns_UnknownFilePath_*` |
| 12 | `PerformanceEngine` | 10 | `BatteryNineTests.AnalyzePerformance_UnknownFile_*` |
| 13 | `SecurityEngine`, `SecurityAndSafetyEngine` | 11 | search |
| 14 | `DeadCodeEngine`, `CloneDetectionEngine`, `DependencyInjectionEngine` | 11 | `BatteryTwentyFiveTests.DetectUnusedLocalVariablesAsync_*`, `BatterySixteenTests.FindDiRegistrations_*`, `NewFeaturesTests.CloneInClass_*` |
| 15 | `CodeStyleEngine`, `CommentingEngine`, `HealthOrchestrationEngine` | 6 | search |
| 16 | `ResourceSafetyEngine`, `StackOverflowEngine`, `PathDrivenTestEngine` | 4 | `BatteryThirtyEightTests.GeneratePathDrivenTests_MethodNotFound_*` |
| 17 | `OutParamRefactoringEngine`, `StructuralRefactoringEngine.ExtractSuperclass` | 2 | search |
| 18 | `AsyncOptimizationEngine`, `AsyncBatchEngine` | 5 | search |
| 19 | `Engines.Analysis`: `ControlFlowEngine`, `MetricsEngine`, `UsageQueryEngine` | 7 | `MetricsEngineTests.AnalyzeTypeCohesion_UnknownFile_*` |
| 20 | EB `ThreadSafetyEngine` (project filters) | 4 | search |

- Done: Step 9 da6c67184, Step 10 1c07181a0, Step 11 807528bb8, Step 12 9c181047a, Step 13 dfac2ce94, Step 14
  117be19f5. Run notes: empty strings mean "no filter" (`FindObsoleteCallers` and `FindDiRegistrations` dropped every
  result on an empty file path before). The three scan detectors that read one file now refuse with the reason when no
  file is given; the health report skips its per-file checks on an empty path. Required-file methods resolve one
  document (a linked file is no longer reported once per project).
- Done: Step 15 503a24019, Step 16 3f341a762, Step 17 7a4351c0d, Step 18 1d3affe7c, Step 19 26509399c, Step 20
  ff2492276, follow-up 069d23a5c. Run notes: the Exception-mapping "file-wide pick" sites of Appendix A were left for
  Steps 32 to 41. Not converted: the two `[Obsolete]` `ControlFlowEngine` analyses and the per-item lookup in
  `CommentFileAsync` and the batch loops. A scan with scope=file and no filePath still scans the whole solution for
  detectors with an optional file (INBOX line).

### Steps 21 to 25 - Engine hints become facts
- Depends on: 8; Step 23 also on 3
- Effect: behaviour-changing: hint text moves to the renderers.
- Change: handle each row of Appendix C for the step number (fact, reword or delete).
- Done when: Build 0 errors; `known-engine-tool-names.txt` lowered; touched engines' tests pass.
- Defaults: a renderer missing for one advice is added in the same step; a tool name in a file that Appendix C does
  not list is handled the same way. Lane: implementer.
- Effort: S each

| Step | Files | Baseline lines |
| --- | --- | --- |
| 21 | `AdvancedRefactoringEngine`, `AntiPatternEngine`, `ApiGenerationEngine` | -5 |
| 22 | `AsyncOptimizationEngine`, `IDEStyleEngine`, `MappingEngine` | -6 |
| 23 | `ModernizationEngine`, `ParameterObjectEngine`, `TestingEngine` | -4 |
| 24 | EA `StructuralRefactoringEngine`, EB `ThreadSafetyEngine`, EB `StaticConversionEngine` | -4 |
| 25 | EB `SemanticRefactoringEngine` | -3 |

- Done: Step 21 2e2d3f4b5, Step 22 39f27ee16 (doc comment follow-up 3f92036a9), Step 23 941def818, Step 24 92b5f6f61,
  Step 25 a543dff37. Run notes: `known-engine-tool-names.txt` 38 -> 16; `known-services-namespace-users.txt` lost 13 lines
  (these engines no longer use a Services namespace). The bridge refusal attaches `AsyncMigrationHint` only when no
  overload of the async name takes a CancellationToken; otherwise the message names removing it. The "anonymous-type
  line" is in `ConvertAnonymousToNamedAsync`.

### Step 26 - `AdvancedRefactoringService` throws typed exceptions
- Files: SA `Refactoring/AdvancedRefactoringService.cs`
- Depends on: 8
- Effect: behaviour-changing: 27 `ResultErrorException` throws and 7 tool names.
- Change: delete the catch-all wrappers; map each remaining throw by the Exception mapping rule. Three slices:
  26a `ConvertAnonymous`, `InlineClass`, `InvertAssignments`, `IntroduceParameterObject`, `IntroduceSymbol`,
  `ExtractMembers`; 26b `SyncInterface`, `InlineSymbol`; 26c `WrapRange` and the tool names.
- Done when: Build 0 errors; `known-result-error-exceptions.txt` -27, `known-service-tool-names.txt` -7;
  `SemanticRefactoringMissAdvancedTests`, `ExtractMembersOverloadRefusalTests`, `SyncInterfaceCasedPathTests`,
  `WrapRange*Tests` pass.
- Defaults: a catch that adds information the caller needs becomes a fact, not a wrapper. Lane: implementer, one slice
  each.
- Effort: M
- Done: bae29c6ea (one commit with Step 27: shared baseline files). Run note: one implementer-senior did all three
  slices; an ambiguous file name on the three file checks now returns `Ambiguous` instead of `NotFound`.

### Step 27 - `AsyncifyService` and `AsyncMigrationDiagnostic`
- Files: SA `Asyncify/AsyncifyService.cs`, `AsyncMigrationDiagnostic`
- Depends on: 8
- Effect: behaviour-changing: 14 throws, 19 tool names.
- Change: typed exceptions; Appendix C rows for Step 27; the FlagPhase summary in `MigrationEnvelope` forwards its
  facts; delete catch-all wrappers.
- Done when: Build 0 errors; result-error -14, service-names -19; `AsyncifyToolsTests`, `StaleReadAsyncifyTests` pass.
- Defaults: the `"Asyncify-bridge:"` source markers stay (code matches on them). Lane: implementer-senior.
- Effort: M
- Done: bae29c6ea, follow-up 5bcc6d25f (a stale `OutOfProcess` test from d2393cd34). Run notes: `AsyncMigrationHint`
  gained `ProjectName` and 12 keys, with 61 `known-hint-surface-gaps.txt` lines (toolsets without the hinted tool);
  the 12 cancellation wrappers are gone, so a direct tool call now propagates the cancellation.

### Step 28 - Intelligence, Generation and Scan services
- Files: SA `IntelligenceService` (`TraceVariableLifetimeTool`, `GetCallGraphTool`), `GenerationService`,
  `ScanService`
- Depends on: 8
- Effect: behaviour-changing: 6 throws, 7 tool names.
- Change: as Step 27. `Tools.Advanced/GenerationTools.cs` rethrows a carried error and keeps its baseline entry.
- Done when: Build 0 errors; result-error -6, service-names -7; `SymbolNavigationMissAdvancedTests`,
  `AmbiguousNameTargetToolTests`, `ScanDetectorRuleMapTests` pass.
- Defaults: as Step 27. Lane: implementer.
- Effort: S
- Done: 756fcefec (one commit with Step 29: shared baseline files). Run note: `RefactoringToolHelpers.CheckEngineResult`
  (EB) gained an optional fact; the unused `ActiveToolSurface` also left `GenerationTools`.

### Step 29 - SubAgent services
- Files: SA `SubAgentService`, `SubAgentEvalService`, `SubAgentModelRun`; the `Tools.Advanced` caller
- Depends on: 8
- Effect: behaviour-changing: 6 throws; the prompt preamble that names tools comes from the Tools layer.
- Change: typed exceptions; the Tools layer passes the preamble down as a parameter.
- Done when: Build 0 errors; result-error -6, service-names -2; `SubAgentModelRunTests` and the `SubAgent*` tests in
  `Tests.Harness` pass.
- Defaults: the preamble text is unchanged, only its home moves. Lane: implementer-senior.
- Effort: M
- Done: 756fcefec. Run note: the catch-all in both sub-agent services stays, because it is the only carrier of the
  failed run's id and log folder (`// TODO:` and INBOX line: report them as a fact, then delete it).

### Step 30 - Delete the result-unwrap tool and engines
- Files: EA `ResultUnwrapEngine`, `ToolForwarderUnwrapEngine`, `EnvelopeShapes`, `ResultUnwrapPlan`,
  `EngineServiceCollectionExtensionsAdvanced`; TX `MigrationMetaTools`, `ResultUnwrapResult`,
  `ToolServiceCollectionExtensionsExperimental`; `ToolClassRegistry`, `experimental.json`, `ErrorPolicyIntentTable`;
  goldens `_catalog.json`, `mode-Experimental.txt` (in `Tests.Harness`); `docs/known-envelope-returning-tools.txt`;
  scripts `Get-ToolMigrationInventory.ps1`,
  `roslynsentinel-playbook.ps1` (names `MigrationMetaTools` in `--tools`); architecture map, response pipeline
  reference, `reference_removed_code.md`; delete `ResultUnwrapEngineTests`, `ToolForwarderUnwrapEngineTests`,
  `CodeTransformUnwrapTests`; edit `ExperimentalModeTests`
- Depends on: none
- Effect: behaviour-changing: the `UnwrapResultEnvelope` tool is gone.
- Change: delete with `DeleteFile`; remove every registration and mention.
- Done when: Build 0 errors; `Tests.Server`, `Tests.Ratchets` and `Tests.Harness` pass; no `UnwrapResult` hit in
  `.cs`, `.ps1` or `.json` files.
- Defaults: a script that only served this tool is deleted, a shared one is edited. Lane: implementer-senior.
- Effort: M
- Done: 074f4ec00. Run notes: also lowered `known-result-error-exceptions.txt` by 1 and edited
  `docs/generated/architecture_tools.md` and `toolsets/experimental.txt`; `docs/generated/todo_markers.md` still lists
  the deleted files until its next regeneration.

### Step 31 - Declaration pick helpers
- Files: EC `Resolution/NameTargetLookup.cs`, `NotFound/DeclarationNotFound.cs`; a new test file in
  `Tests.Engines.Core`
- Depends on: 3, 4
- Effect: text-neutral (no callers).
- Change: add
  `RequireDeclared<T>(SyntaxNode? root, string name, Func<T, string?> nameOf, string kindLabel, string paramName,
  FilePathWrapper filePath, string missingTargetKind, Func<T, bool>? narrow = null, bool preferInterfacePair = false)`,
  `RequireClass(SyntaxNode? root, string className, FilePathWrapper filePath, string paramName = "className",
  Func<ClassDeclarationSyntax, bool>? narrow = null)` and `RequireMethod(SyntaxNode? scope, string methodName,
  FilePathWrapper filePath, string paramName = "methodName", Func<MethodDeclarationSyntax, bool>? narrow = null,
  bool preferInterfacePair = false)`. Several matches throw through the private `RequireSingleCore` (never
  `RequireSinglePreferringInterfacePair`, which `FirstMatchRatchetTests` counts); none through
  `MemberRefactoringNotFound`. Other bare throws stay; the one after the by-name pick in
  `AsyncOptimizationEngine.OptimizeIndependentAwaits` is converted in Step 37.
- Done when: Build 0 errors; new tests (found, none, several, interface pair) pass.
- Defaults: helpers add no behaviour the call sites do not have. Lane: implementer and test-writer.
- Effort: S
- Done: 25a8756b8

### Steps 32 to 41 - Convert the pick-and-throw sites
- Depends on: 31; Steps 33 and 34 also after the precondition plan
- Effect: behaviour-changing only where a site had a custom lead sentence or a silent miss.
- Change: replace the sites Appendix A lists for the step with the named helper. Every other pick stays (re-finds,
  optional targets, batch skip-or-count, typed Fail results, `[Obsolete]`, custom pre-picks).
- Done when: Build 0 errors; touched engines' tests pass; `docs/known-symbol-picks.txt` shrunk where a counted pick
  is gone.
- Defaults: interface-pair sites pass `preferInterfacePair: true`; custom lead sentences become the standard lead;
  silent misses become throws; partial-type first part and `CodeGenerationEngine`'s `// TODO:` stay. A site that does
  not fit a helper stays, with no new helper. Lane: implementer, one `ReplaceSnippet` batch (at most 15 edits) per
  file.
- Containing type (Step 37 only). `NarrowByContainingType` stays as it is (it returns its input when nothing
  matches). `AddCancellationTokenToMethodAsync` and `FlagMigrationCandidateAsync` instead pass
  `narrow: m => type is null or "" or "<unknown>" || ContainingTypeDisplay(m) == type` to `RequireMethod`, so a type
  that matches no candidate throws. In `RemoveMigrationCandidatesAsync` a given type limits removal to methods of that
  type even when a file has none (no throw). Every other caller (all of `AsyncBatchEngine` included) is unchanged; add a
  `// TODO:` on `NarrowByContainingType` saying a non-matching type is ignored there.
- Effort: S each

| Step | Files | Current pick sites (upper bound) |
| --- | --- | --- |
| 32 | `ThreadSafety`, `StaticConversion`, `BasicRefactoring` engines | 8 |
| 33 | `MemberExtraction`, `ForwarderRetarget`, `MemberEdit` | 6 |
| 34 | `MemberMove`, `Discovery` | 8 |
| 35 | `Engines.Modernization`: `SyntaxUpgradeEngine`, `BackgroundServiceModernizationEngine` | 5 |
| 36 | `StructuralRefactoring` | 15 |
| 37 | `AsyncOptimization` | 11 |
| 38 | `LogicOptimization`, `Modernization`, `Testing` (split if more than 15 convert) | 17 |
| 39 | `CodeGeneration`, `CodeStyle`, `Documentation` | 9 |
| 40 | `ApiGeneration`, `AntiPattern`, `AdvancedRefactoring`, `Instrumentation`, `SemanticRefactoring` | 10 |
| 41 | `CloneDetection`, `DeadCode`, `DependencyInjection` | 4 |

- Done: Step 32 1f442bc2b; Step 33 d6dbcf195; Step 34 373ed000e; Step 35 d97f88307; Steps 36 and 37 e444ccae0 (one
  commit: shared test and baseline files); Steps 38 and 39 607702ab6 (same reason); Step 40 b5f9d74fe; Step 41
  911ac0e0d; comments on the kept picks 32c6ee508.
- Run note, picks that stay because the helper miss would lose a reason or suggest the failed name back:
  `MemberEdit.AddTopLevelType` (the miss lists the declared namespaces), `MemberMove.MoveMember` and
  `.PreviewInstanceMoveCallSites` (they match records too), `CodeGeneration.FluentBuilder`.
- Run note: where a `narrow` can remove every declaration of the name, the call site refuses with its own reason
  (async containing type, guard clauses and stopwatch without a body, nested-type property).

### Step 42 - Close out
- Files: `TODO.md`, the roadmap, `plan_central_engine_throw_and_lookup_helpers.md` (superseded, move to `closed/`),
  `docs/current/INBOX.md` (close the member-view retry line)
- Depends on: all
- Effect: docs only.
- Change: mark area plans 6 and 7 done; record what remains (typed-data gaps other than the member-view retry).
- Done when: ratchet tests pass; `Search` for `new ResultErrorException` in `Services.Advanced` and EA returns 0;
  each entry left in the result-error, engine tool-name and service tool-name baselines is converted or listed in the
  run report with its reason (the roadmap's Phase 5 done-when needs them empty).
- Defaults: leftovers get a TODO line. Lane: implementer.
- Effort: S
- Done: the close commit. Baselines left: result-error 6 (`ServerControlTools` 4 and `LargeResultReader` 1 in the server's
  control tools, `GenerationTools` 1 rethrows a carried write error); engine tool-name 16, all tool-layer code in `Common`
  that Phase 6 moves (`ActiveToolSurface`, `AppliedChangeSummary`, `LargeResultHints`, `LaunchBuildMarker`,
  `ToolLoopLatch`, `ToolSurfaceController`); service tool-name 0.

## Direction check (2026-12-20)
Built as intended: engines and services report facts, none throws `ResultErrorException`, and a named target that does
not exist throws. Differences:
- Four hand-written picks stay: `MemberEdit.AddTopLevelType`, `MemberMove.MoveMember` and
  `.PreviewInstanceMoveCallSites`, `CodeGeneration.FluentBuilder` (run note under Steps 32 to 41).
- `SubAgentService` and `SubAgentEvalService` keep a catch-all, the only carrier of the run id and log folder.
- The two `[Obsolete]` `ControlFlowEngine` analyses and the per-item batch lookups do not throw on a missing target.
- No ratchet for hand-written picks (Q10, owner).

## Appendix A - pick sites to convert (census 2026-12-20, HEAD d052503b1)
RC = `RequireClass`, RM = `RequireMethod`, RD = `RequireDeclared<T>`, P = `preferInterfacePair: true`, (b) = `narrow`
to methods with a body. Tests named assert the current lead sentence; update them in the same step.

| Step | Sites: engine.member (helper) |
| --- | --- |
| 32 | `ThreadSafety.MakeMethodThreadSafe` (RM P); `StaticConversion.MakeMethodStatic` (RM P); `BasicRefactoring.MoveTypeToFile` (RD BaseType; drops "Searched:" text), `.ExtractInterface` (RC), `.UpdateXmlDocs` (RM P) |
| 33 | `MemberExtraction.LocateSourceClass` (RC); `ForwarderRetarget.Retarget` (RC); `MemberEdit.SortMembers` (RD type, param `className`), `.AddTopLevelType` (RD namespace) |
| 34 | `MemberMove.MoveMember` (RD TypeDecl), `.PreviewInstanceMoveCallSites` (RC); `Discovery.FindBestInsertionPoint` (RD TypeDecl, param `containerName`) |
| 35 | `SyntaxUpgrade.ConvertSwitch`, `.UseExceptionExpressions` (RM P), `.UpgradeToPrimaryConstructor` (RC); `BackgroundService` class pick (RC) |
| 36 | `StructuralRefactoring`: `ConvertAbstractClass` (RC, narrow abstract), `ReplaceCtorWithFactory`, `ExtractSuperclass` (silent today), `InlineClass`, `ExtractMembersToPartial` and `...WithSource` (silent today) (all RC); `InlineParameter` (RM P, its parameter RD); `ConvertMethodToIndexer` (RM P; `CodeTransformToolsOutcomeTests`); `MoveTypeToOuterScope` (RD type) |
| 37 | `AsyncOptimization` (all RM P): `OptimizeToValueTask`, `RewriteObsoleteCalls`, `ToAsyncEnumerable`, `PropagateInMethod`, `OptimizeIndependentAwaits` (`CodeTransformToolsOutcomeTests`), `AddCancellationToken`, `FlagMigrationCandidate` (narrow to containing type) |
| 38 | `LogicOptimization.AddGuardClauses` (RM P (b); `BugFixTests`, `CodeTransformToolsOutcomeTests`) and its other 5 method picks (RM P); `Modernization.ClassToRecord` (RC, after moving the "record already exists" check first; `BatteryTwelveTests`), `.UseSpanForParsing` (RM P; `StubImplementationTests`), `.SourceGenLogging` (RC), `.MakeClassImmutable` (RC; `BatteryTwentySixTests`, `BugFixTests`); `Testing.CalculateComplexity` (RM P) and its 3 class picks (RC) |
| 39 | `CodeGeneration`: `GenerateConstructor` (RC; `CodeTransformToolsOutcomeTests`), `RepositoryInterface`, `ImplementInterface` (RC), `FluentBuilder` (RD TypeDecl); `CodeStyle.PropertyToMethods` (RD property P); `Documentation.DocumentPocoFields` (RC) |
| 40 | `ApiGeneration` both class picks (RC); `AntiPattern.Unreachable` (RM P, silent today), `.EqualityOverrides` (RC); `AdvancedRefactoring.SyncInterface` class pick (RC; its interface pick searches several documents and stays as Step 21 leaves it); `Instrumentation.AddStopwatch` (RM P (b)); `SemanticRefactoring.PropertyToMethods` (class RC, property RD) |
| 41 | `CloneDetection`, `DeadCode` (silent today), `DependencyInjection` (2) class picks (RC) |

## Appendix B - test batches for Step 5

| Slice | Classes and methods |
| --- | --- |
| 5a | `Tests.Engines.Core/MemberRefactoringNotFoundTests`: `Class_`, `Enum_`, `Method_`, `Type_`, `Target_`, `Namespace_`, `Declaration_`, `BatchDetail_NearMissName_*` |
| 5b | `Tests.Tools.Basic`: `MemberRefactoringMissClassEnumTests`, `MemberRefactoringMissMethodTypeTests`, `MemberRefactoringMissTargetTests` (the misspelt-name tests) |
| 5c | `Tests.Server/CodeTransformMissFileClassTests`, `CodeTransformMissMethodTypeTests`, `SyntaxUpgradeEngineMissTests` |
| 5d | `Tests.Server/ThreadSafetyEngineMissTests`, `MsToolAugmentGenerateToStringMissTests`; `Tests.Asyncify/MsToolAugmentExtractMethodMissTests` |
| 5e | `BatteryNineTests`; `CodeGenerationTests`; `MsToolAugmentEncapsulateFieldMissTests` |
| 5f | `SemanticRefactoringMissAdvancedTests`; `SymbolNavigationMissAdvancedTests`; `DiscoveryMissTests` |
| 5g | `StructuralRefinementMissAdvancedTests`; `SymbolNavigationMissTests` |

`EnumMember_`, `ConstructorParameter_` and `Attribute_` near-miss tests do not use `Describe` and keep their text.

## Appendix C - tool names per step
Facts marked (new) come from Step 8.

| Step | Member: advice -> fact (CallArgs) |
| --- | --- |
| 21 | `AdvancedRefactoring.SyncInterface` -> `NameSearchHint`; `AntiPattern.CallTree` -> `CompileCheckHint`; `AntiPattern` equality, `ApiGeneration.AddValidation` -> `SourceOutlineHint` |
| 22 | `AsyncOptimization.OptimizeIndependentAwaits` -> `SourceOutlineHint`; its bridge member (names a tool that does not exist) -> `AsyncMigrationHint` (`AddCancellationToken`), keep the phrase "already exists" (`ClassifyUpliftSkipReason` matches it); `IDEStyle` (2), `Mapping.Invert` -> `SourceOutlineHint`; `Mapping.GenerateFile` -> two `NameSearchHint` |
| 23 | `Modernization` log-call advice -> delete (`CodeTransformTools` discards it); retry-with-snippet lines -> removed by Step 3; `ParameterObject.RequireSyntaxRoot` -> `CompileCheckHint`, `.ResolveContract` -> reword; `Testing.Benchmark` -> `SourceOutlineHint` |
| 24 | `StructuralRefactoring.InlineClass` -> `RetryInputsHint`; its anonymous-type line -> reword; `ThreadSafety` (2) -> `SourceOutlineHint`; `StaticConversion` -> `ReadTargetHint` |
| 25 | `SemanticRefactoring`: `InlineVariable` -> `RetryInputsHint`; `WrapInUsing` (2) -> `SourceOutlineHint`; the "WrapRange" line -> reword |
| 26 | `ExtractMembers` -> `ExtractMembersAlternativeHint` (`CreateFile`, `ModifyBaseType`, `MoveMember`); `SyncInterface` -> `NameSearchHint` (through `CheckUpdatedText`'s fact); delete the unused `ActiveToolSurface` field |
| 27 | `AsyncifyService`: clear-flags, scan, previous-targets and summary lines -> `AsyncMigrationHint` (two of them name tools that do not exist); operation-detail lines -> the same with `GetOperationDetail` + `Filter`; handler-extract blob reasons -> reword. `AsyncMigrationDiagnostic`: every line -> `AsyncMigrationHint` |
| 28 | `Intelligence.CallGraph`, `.TraceVariable` -> `SourceOutlineHint`; `GenerationService` -> delete unused `ActiveToolSurface`; `ScanService` disabled-rules note -> `AnalyzerRulesHint`, detector list -> `DetectorListHint` |
| 29 | `SubAgentModelRun` preamble -> parameter from the Tools layer |

## Appendix D - project matching for Step 6 callers (all case-insensitive)

| Match | Callers |
| --- | --- |
| Exact, throws today | `AntiPattern` detect family, `CodeStyle`, `ControlFlow`, `RemoveMigrationCandidates`, `UsageQuery`, `FlagCandidatesInProject` |
| Exact, silent today | `AsyncSafety.FireAndForget`, `Security` (2), `DependencyInjection` (3), `UsageQuery.GetDocuments`, `Commenting`, `AsyncOptimization.FindMigrationCandidates`, `AntiPattern.FindObsoleteCallers` |
| `Contains`, silent today | `Performance.LinqN1`, `ThreadSafety` (4), `CodeStyle`, `HealthOrchestration`, `Metrics`, `AsyncBatch.FindAllBridgeWrappers`, the `GetTargetDocumentsAsync` copies, `DeadCode.FindUnusedInterfaces` |

File wins over project in the `if`/`else if` callers (`AntiPattern`, `AsyncSafety`, `CodeStyle`, `Performance`,
`Security`, `ThreadSafety`, `ControlFlow`, `UsageQuery`, `RemoveMigrationCandidates`); both filter in the rest.

## Tests
New tests; steps also name the existing tests to run or update. All assert exception type and typed facts, not text.

| Step | Test behaviour | Project |
| --- | --- | --- |
| 1 | multi-variable field refusal carries the split fact | the guard's engine tests |
| 6 | `RequireDocuments`: file wins, `Exact` and `Contains` project match, unknown file and project throw | `Tests.Engines.Core` |
| 9-20 | per engine: a missing file path throws `NotFoundException` | the engine's test project |
| 31 | pick helpers: found, none, several, interface pair | `Tests.Engines.Core` |
| 37 | a containing type matching no method throws; removal with such a type removes nothing | `Tests.Asyncify` |

## Out of scope
Moving projects; typed-data gaps in INBOX other than the member-view retry; empty lists from disabled rules; the other
Phase 5 leftovers (ready retry calls for other refusals, the resolution trace, the Phase 5.0 dead-end test). No new
ratchet for hand-written picks: a text ratchet would be a guess, and `FirstMatchRatchetTests` already holds the
first-match ones.

## Risks and open decisions
- Sizes of Steps 9 to 41 are estimates; a step over the tier limit is split by file.
- Not checked: tests asserting engine hint text; a tool name the census search missed is caught by the two tool-name
  ratchets.
- `Tests.Services.Basic` pulls `Tools.Advanced` in transitively after Step 7.

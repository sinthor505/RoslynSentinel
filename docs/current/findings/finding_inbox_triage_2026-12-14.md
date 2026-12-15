# INBOX triage 2026-12-14: evidence by cluster

**Status:** OPEN 2026-12-14. Verbatim INBOX lines behind the TODO.md entries of the 2026-12-14 todo review; liveness checked by one read-only agent, not reproduced unless a line says so.

## W1 MoveType, MoveMember and ExtractClassWithForwarders write defects

- 2026-12-12 22:19 MoveType(ownFile) reformats an unrelated property and adds blank lines in the source file (moving ModifierEdit, AttributeEdit or BaseTypeEdit out of BatchTypes.cs also rewrites SnippetEdit.NewContent) - 2026-12-12 dry runs for plan_common_hub_family_namespace_sweep - no code spot
- 2026-12-12 22:50 MoveMember rewrites a fully qualified call site (Ns.Source.Member) to the bare target type name with no using, so the move is refused (CS0103) and callSiteFixups does not apply to it; adding the using first works - probe for plan_isolate_build_test_area_into_own_project (RoslynSentinel.Tests/TestSolutionFixture.cs, BuildIsolation.RemoveInheritedMsBuildPins) - no code spot (design session, no C# edits)
- 2026-12-13 01:10 MoveType(outerScope) answers NotFound for a nested enum that GetFileOutline lists, and says the file does not declare it - MoveType dry run of ScanTools.DetectorId (RoslynSentinel.Tools.Advanced/ScanTools.cs:941), "Type 'DetectorId' not found" - no code spot
- 2026-12-13 02:36 MoveType(ownFile) creates the new file without the usings the type needs (JsonIgnore, AnalyzerRuleStatus on a positional record), so it refuses its own output; hand move used - plan_extract_advanced_services Step 2 - no code spot
- 2026-12-13 02:52 ExtractClassWithForwarders copies a private nested type (AsyncifyRunState) into the new class and leaves a dead copy in the source with no DuplicatedCompanion warning (28 CS0649) - plan_extract_advanced_services Step 3 - no code spot
- 2026-12-13 22:40 TOOL-GAP: MoveMember refuses a member with a local function as a silent rebind (both names 'Callable(string)'), adds no target using to the source and caller files (CS0103) and does not qualify crefs to members that stay - plan_result_envelope_step8_typed_stages Step 3, OrientationBreakerFallbackText, moved by hand with Member - no code spot

The local-function refusal is also the TODO.md "MoveMember counts calls to a moved member's own local functions" entry:

- 2026-12-13 MoveMember refuses a method that calls its own local functions (false "would bind elsewhere"; see the matching TOOL-GAP line in TODO.md) - RoslynSentinel.Engines.Basic/CallBindingCheck.cs SymbolId - TODO marker in place (plan_services_return_dtos Step 17)

## W2 Git line-range stage takes more than the range

- 2026-12-12 23:30 Git(stage, lineRange) on a replace hunk stages all of its removed lines but only the selected added lines, so staging one new line next to another session's edited lines would delete their lines in the commit - docs/current/TODO.md, caught by Git(diff, ref: staged) - no code spot

## W3 Refusal and report accuracy

- 2026-12-13 04:03 Member(replace) of a one-line type declaration offers no ReplaceRange call (the two anchors would collide); a ReplaceSnippet call could be offered - RoslynSentinel.Engines.Basic/MemberEditEngine.cs TypeReplaceRefusalMessage - TODO marker in place (punchlist #7)
- 2026-12-13 04:18 The multi-variable field split call does not carry comments or directives that sit between the variables - RoslynSentinel.Engines.Core/Resolution/MultiVariableFieldGuard.cs:73 - TODO marker in place (punchlist #6)
- 2026-12-13 04:49 replaceInvocation grouped refusal counts only declared-type result uses and discards as compatible (arguments, var, member access, await, lambdas do not), and a target constraint naming a type parameter counts as unmet - RoslynSentinel.Engines.Basic/InvocationReplacer.cs DescribeResultUse, SatisfiesConstraintType - TODO markers in place
- 2026-12-13 05:58 InvertAssignments dry run answers validated: false while its note says it was validated - live call on build 8ef0137f, ScanTools.cs - no code spot
- 2026-12-13 ResolveRenameTargetBySnippetAsync catch-all turns cancellation into an error result; rethrow as ToolCall does - RoslynSentinel.Services.Basic/Refactoring/RefactoringSignatureService.cs - TODO marker in place (plan_services_return_dtos Step 14)
- 2026-12-13 RenameSymbol to a different name that changes no files is still coded Exception - RoslynSentinel.Services.Basic/Refactoring/RefactoringSignatureService.cs - TODO marker in place (punchlist #17 follow-up)
- 2026-12-13 17:50 ToolGuidanceCollector records the hint's sub-operation from argument "operation" or "action" in FactRenderDispatcher.RecordGuidance, but ToolCallHint.OperationArgument reads "operation" or "mode" - RoslynSentinel.Rendering/FactRenderDispatcher.cs:63, RoslynSentinel.Common ToolCallHint.cs:191 (plan_result_envelope_step8) - TODO marker in place
- 2026-12-13 17:50 Member(remove) refuses a member with usages under two different codes: TargetIneligible for a record (MigrationEnvelope) and InvalidArgument for a method (FactRenderDispatcher.AppendSentences) - dryRun probes for plan_result_envelope_step8 - no code spot

## W4 Script tests, comments and build warnings

- 2026-12-12 21:57 The PowerShell script and hook tests (scripts and .claude/hooks *.Tests.ps1) are run by no C# test, runner script or the nightly, so a break goes unnoticed - grep of scripts/Invoke-*.ps1, Test-Parallel.ps1, build.ps1 and *Tests.cs for Tests.ps1 finds only their own headers - no code spot
- 2026-12-12 23:30 AddRoslynSentinelEnginesBasic has the StoppedByScriptMarker TryAdd comment far above the line it describes - "TryAdd only so a caller that already registered StoppedByScriptMarker" sits above the DiagnosticEngine registration - RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs
- 2026-12-13 CA2016 at StructuralRefinementEngine.cs:79 is not in the known-build-warnings baseline (Solution, 2026-12-07) - plan_services_return_dtos close build - no code TODO yet
- 2026-12-13 SIGNAL-GAP comments in UndoChangeTests, UndoChangeCreatedAndValidationTests and ReadFileTests cite WorkspaceFileEditService.cs line numbers that are probably stale; name the members instead - RoslynSentinel.Tests - no code spot
- 2026-12-14 01:10 stale "runtime layer" wording in a test comment after the enum toolset API was deleted (plan_toolset_legacy_deletion Step 4; also reported at ToolSurfaceControllerWiringTests.cs:1) - RoslynSentinel.Tests.Server/ToolSurfaceControllerTests.cs:66 - no code spot

## Decisions

- 2026-12-14, script tests (W4): add `scripts/Invoke-ScriptTests.ps1`, run it as its own nightly row, no Pester
  conversion (owner). The 32 files (23 under `scripts/`, 9 under `.claude/hooks/`) are plain assert scripts and
  `Invoke-NightlyFullRun.ps1` runs only C# tests; duration and current pass state are unmeasured.
  Acceptance: the runner's file list equals the `*.Tests.ps1` glob, it exits 0 on the current tree and exits 1
  on a deliberately failing copy in the scratch root.

## W5 TypeConsumers latency

- 2026-12-12 23:08 TypeConsumers stays slow on a 40-thread box after the parallel scan (77622e45): 22-23 s warm vs 24.5 s before, about 6-7 cores busy; workstation GC is a hypothesis (no System.GC.Server in the server runtimeconfig) - RoslynSentinel.Engines.Basic/TypeConsumersEngine.cs - no code TODO yet (peer file hold in progress)
- Closing evidence 2026-12-15 (TODO item 103, idle 40-thread box, same Release binary, throwaway HTTP server, TypeConsumers on RoslynSentinel.Common, kinds interface, solution warmup complete before the first call):

  | Arm | Cold (s) | Warm 1 / 2 / 3 (s) | Peak working set (MB) |
  | --- | --- | --- | --- |
  | `DOTNET_gcServer=0` (workstation) | 24.6 | 25.3 / 24.8 / 26.1 | 2408 |
  | `DOTNET_gcServer=1` (server GC) | 8.2 | 5.3 / 5.3 / 5.1 | 1891 |

  The live stdio server measured 24.2 s on its first call (workstation GC), matching arm 0. Server GC is about 5x faster warm, 3x cold, with a lower peak working set. Change: `<ServerGarbageCollection>true</ServerGarbageCollection>` in `RoslynSentinel.Server.Advanced.csproj` (the SDK property is `ServerGarbageCollection`; runtimeconfig now carries `System.GC.Server: true`, verified from a Build). Takes effect after a server restart. Not measured: other tools' latency, and memory with several stdio instances running at once.

## W6 Paging and single-data shape edges

- 2026-12-14 01:29 GetLargeResult(path) returns NotFound for an omitted[] path whose dictionary key holds a dot (successData.contents.File1.cs) - wire golden recording, step 1 of plan_result_envelope_step8_wire_shapes - TODO at RoslynSentinel.Common/ResultPager.cs SelectNode
- 2026-12-14 01:39 under single-data an offload pointer keeps errorData nested (it already has a top-level message) - planned low-likelihood edge of plan_result_envelope_step8_wire_shapes - TODO at RoslynSentinel.Server.Advanced/Response/SingleDataWireShape.cs HoistErrorData

## W7 AgentLoop layering

- 2026-12-13 17:00 AgentLoop is a layering violation (owner): the harness keeps namespace RoslynSentinel.Common.AgentLoop, imports 7 Common sub-namespaces, reads wire keys, and Services.Advanced references it (SubAgent) - reference_architecture_map.md Harness and Services rows; plan_result_envelope_step8 S8-D14 - no code spot

## Folded into existing TODO.md entries

Move service tests into new test projects (roadmap Phase 5.2b):

- 2026-12-13 05:58 Move the Advanced service tests into RoslynSentinel.Tests.Services.Advanced (plan I5, deferred) - plan_move_advanced_services_into_services_advanced - no code spot

Namespace moves do not report stale string-literal type names:

- 2026-12-13 02:20 TOOL-GAP: MoveFile(namespaceHandling: update) leaves namespace-qualified type names in string literals stale, so each slice of the hub sweep hand-fixed them - RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs; option to rewrite or report them - no code spot

UnwrapResultEnvelope refusals:

- 2026-12-13 03:12 UnwrapResultEnvelope does not scan partial-class parts in other files - reported at plan_envelope_unwrap_tool close (c59554ce) - ResultUnwrapEngine.cs TODO
- 2026-12-13 05:35 TOOL-GAP: UnwrapResultEnvelope refuses a method returning SentinelCallToolResult<T>.Fail(...) (or .Ok) as ReturnShapeNotSupported and reports the method's line, not the refusing statement - plan_move_advanced_services_into_services_advanced Step 4 (ScanService) - no code spot

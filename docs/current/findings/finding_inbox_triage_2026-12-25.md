# Finding: INBOX triage 2026-12-25

**Status:** CURRENT 2026-12-25. Original INBOX lines settled by the todo review of session 8ccd1ef2, with their outcome.

## Round 1

- 2026-12-19 16:50 Search miss shape differs by mode: symbol mode returns isError:false with empty matches, references mode returns a NotFound error - observed by the Verify-PlanAnchors subagent - no code spot
  - Outcome: closed: by design, a query that finds nothing is empty, a missing named target throws (design_result_taxonomy.md)
- 2026-12-21 14:04 MoveAllTypesToFiles drops a section comment that stands between two types (four dividers lost splitting BatchTypes.cs in c5c5e736) - Advanced MoveAllTypesToFiles engine - no code spot
  - Outcome: TODO.md: One comment rule for every type and member move
- 2026-12-19 06:55 SymbolHoverInfo.Error/ErrorCode and ImpactReport.Error/ErrorCode are no longer set by InspectSymbol paths, kept because ResultStatusTests pins the shared result shape - RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs SymbolHoverInfo, RoslynSentinel.Engines.Basic/Data/ImpactReport.cs - TODO on both (plan_navigation_typed_facts Step 8)
  - Outcome: closed: both records dropped the fields; ResultStatusTests asserts their absence
- 2026-12-24 11:20 SIGNAL-GAP BridgeSkippedInfo has no outcome or cause field, so a disk failure and a guard refusal look alike - RoslynSentinel.Engines.Advanced/Migration/BridgeSkippedInfo.cs:15 (plan_apply_changes_result_outcome Step 18); suggest a typed cause or refusal code - no code spot
  - Outcome: TODO.md: NOTE comments; no typed field
- 2026-12-24 12:55 SIGNAL-GAP InvalidArgumentException has no field naming the bad parameter, so tests of the three test-category option refusals cannot tell which check fired (suggested: a ParameterName field) - RoslynSentinel.Engines.Basic/TestCategorization/TestCategoryTaggingEngine.cs PlanCoreAsync - no code TODO
  - Outcome: TODO.md: NOTE comments; no typed field (no production consumer)
- 2026-12-19 07:40 docs/known-build-warnings.Solution.txt lists 75 warnings, a solution build has 102 (same before plan_engines_analysis_modernization_projects, so the gap predates it); regenerate with scripts/build.ps1 -UpdateBaseline - no code spot
  - Outcome: closed: baseline regenerated 2026-12-21 with 2 warnings; those two are a TODO.md entry
- 2026-12-24 14:10 a failed envelope drops a carried result that is not its payload type, so the response has no successData - RoslynSentinel.Tools.Core/Envelope/SentinelCallToolResult.cs Fail(error, exception) (plan_operation_success_contract Step 7) - code TODO there
  - Outcome: TODO.md: NOTE comments; no production path reaches it
- 2026-12-19 23:25 Member(remove) precheck: the FindCallersOfDeclarationAsync list for an interface member may include implementers' callers - RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs - code TODO there
  - Outcome: closed: only the listed count can be inflated and those cases are refused; NOTE is at the call
- 2026-12-19 16:50 Search(mode: symbol) does not accept a doc comment ID (T:Ns.Type is read as a container and misses); plan Anchors rows use doc comment IDs, so Verify-PlanAnchors strips the prefix and parameter list - no code spot (Search symbol-mode query parsing)
  - Outcome: closed: b00868027, probed live 2026-12-25
- 2026-12-20 12:00 WrapInRegion builds text with AppendLine and may turn an LF file into CRLF (hypothesis, write path not checked) - RoslynSentinel.Engines.Basic/TypeFiles/BasicRefactoringEngine.cs:1748-1818 - no code spot (plan-design session does not edit C#)
  - Outcome: closed: the write chokepoint converts line endings (EolWritePolicy.cs)
- 2026-12-24 11:20 SIGNAL-GAP CommentingService per-file failures: write refused, compile rejection and disk failure differ only by the SkippedByReason key - RoslynSentinel.Services.Advanced/Refactoring/CommentingService.cs:318-322 (plan_apply_changes_result_outcome Step 18); suggest a typed per-site cause - no code spot
  - Outcome: TODO.md: NOTE comments; no typed field

## Round 2

- 2026-12-23 Search(mode: text) silently matches nothing for some alternatives of a brace fileGlob: '{RoslynSentinel.Engines.Core.Workspace/**,RoslynSentinel.Common/**,RoslynSentinel.Tests/Fakes/**}/*.cs' returned no hit from Tests/Fakes, the single glob 'RoslynSentinel.Tests/Fakes/**/*.cs' found them - includeTests true both times - no code spot (plan-design session does not edit C#)
  - Outcome: TODO.md: Brace `fileGlob` whose alternative ends in `**` skips files directly in that folder
- 2026-12-24 ChangeSignature cannot add `ILogger<Self>` to a constructor: refuses as if the type argument were a new call site (dry run on ThreadSafetyEngine; no code spot, found by plan-design probe).
  - Outcome: TODO.md: `ChangeSignature` refuses a new constructor parameter whose type names the class (`ILogger<Self>`) as a new call site
- 2026-12-19 10:00 CreateProject reports "added to solution" but the next MoveFile refuses OutsideLoadedProject until LoadSolution(forceReload: true); the csproj it writes has no references, EnforceIntentSelection or Configurations - same probe - no code spot
  - Outcome: TODO.md: CreateProject leaves the new project out of the loaded solution
- 2026-12-19 18:38 CreateFile CS0103 hint says a using directive would not resolve TestEngines, but adding using RoslynSentinel.Tests.Support.Basic did - observed by the implementer-senior creating RoslynSentinel.Tests.Engines.Analysis/UsageQueryEngineTests.cs (plan_engines_mixed_test_files_organization Step 4), hint text not captured - no code spot
  - Outcome: TODO.md: CS0103 hint on a new file says a using would not resolve the name when it would
- 2026-12-23 22:13 hypothesis: ReplaceSnippet on a project-owned AdditionalFiles or .editorconfig item refuses NotFound (GetDocument misses it while NonProjectFile.Classify calls it ProjectDocument) - RoslynSentinel.Common/Lookup DocumentLookup.cs:248, untraced, found grounding marker T91 - no code spot
  - Outcome: TODO.md: `ReplaceSnippet`/`ReplaceRange` answer NotFound for `.editorconfig` and AdditionalFiles items
- 2026-12-21 00:30 MoveAllTypesToFiles refuses a repo-relative forward-slash `target` as "not found" while the absolute path works - seen in a private-server rehearsal of plan_common_phase6a_independent_moves.md (at 10ec86d57, no run id); not re-reproduced - no code spot
  - Outcome: TODO.md: MoveAllTypesToFiles refuses a repo-relative file target
- 2026-12-21 18:20 a successful DeleteFile response hints a ReadFile "to read the current content" of the file it just deleted, which cannot work (seen deleting the codemod scripts) - Tools.Basic DeleteFile response hint - no code TODO added
  - Outcome: TODO.md: DeleteFile and MoveFile successes hint a ReadFile of a path just removed
- 2026-12-23 a partly applied write gets no undo blob (Basic paths throw before the blob write), and a failed rollback clears Succeeded/PostImages even for files left changed - WriteChokepoint.RollbackAsync, WholeFileWriteService, WorkspaceFileEditService; agent report, not re-verified - no code TODO (plan-design session does not edit C#)
  - Outcome: TODO.md: Partial-write rollback bookkeeping
- 2026-12-24 22:00 hypothesis: a rollback clears Succeeded before the in-memory sync, so files whose restore failed may stay stale in the workspace (from reading, not reproduced) - RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs RollbackAsync - code TODO there
  - Outcome: TODO.md: Partial-write rollback bookkeeping
- 2026-12-24 hypothesis: the propagate-CT operation record carries no before/after source, so undo has no pre-image - AsyncifyService.PropagateCancellationTokenCore; untraced agent note - no code TODO (plan-design session)
  - Outcome: TODO.md: PropagateCancellationToken cannot be undone
- 2026-12-24 21:50 RetargetForwarderCallers: a static-target retarget still drops an assignment or ++/-- inside a replaced receiver (only calls are refused; low likelihood) - RoslynSentinel.Engines.Basic/ForwarderSiteRetargeter.cs RetargetSiteAsync - code TODO there
  - Outcome: TODO.md: RetargetForwarderCallers drops a write in a replaced receiver and offers fixups that cannot work
- 2026-12-24 21:50 unresolved-site report line lists callSiteFixups keys also for reasons a fixup cannot resolve (MethodGroup, ...; ReceiverContainsCall is handled) - RoslynSentinel.Services.Basic/Refactoring/UnresolvedCallSiteGroup.cs FormatLine - code TODO there
  - Outcome: TODO.md: RetargetForwarderCallers drops a write in a replaced receiver and offers fixups that cannot work
- 2026-12-24 ScanTools run_scan_detector description says filePath is required for scope=file, but detectors using RequireFile(scope, scopeName) refuse a filePath-only call - Tools.Advanced/ScanTools.cs - no code TODO (plan-design session)
  - Outcome: TODO.md: Refusal and hint leftovers, one slice
- 2026-12-24 23:55 Member Type.Member with a prefix that conflicts with containerName ends in the generic NotFound, naming neither the conflict nor a retry - RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs SplitQualifiedMemberName - code TODO there
  - Outcome: TODO.md: Refusal and hint leftovers, one slice
- 2026-12-24 23:59 TagTestCategories dry-run 'next' value in the anonymous result is still next-call text, not a fact in hints - plan_otherdata_payload_pruning Step 7 - code TODO RoslynSentinel.Services.Basic/Refactoring/TestCategoryTaggingService.cs BuildSummary
  - Outcome: TODO.md: Refusal and hint leftovers, one slice
- 2026-12-24 23:59 ListAll container miss drops the hidden-test note and include-tests retry - plan_otherdata_payload_pruning Step 9 - code TODO RoslynSentinel.Services.Core/Navigation/WorkspaceReadNavigationService.cs ListAll
  - Outcome: TODO.md: Refusal and hint leftovers, one slice
- 2026-12-24 23:59 the cut-status sentence on a status returned by stage/unstage/reset/abort names maxEntries, which those calls ignore - plan_otherdata_payload_pruning Step 11 - code TODO RoslynSentinel.Services.Basic/GitOps/GitTruncationWarnings.cs Apply
  - Outcome: TODO.md: Refusal and hint leftovers, one slice
- 2026-12-23 04:40 Server.Advanced/Properties/launchSettings.json has two legacy --tools="WorkspaceTools,..." args without WorkspaceManagementTools; WorkspaceTools has an unused backgroundReloadSource ctor parameter (kept on purpose, remove later); McpToolsetControlTests.cs:818 hand-lists WorkspaceTools - plan_services_core_tools_core_workspace B3 report - no marker yet
  - Outcome: TODO.md: Small server leftovers (unused parameter only); launchSettings.json closed: git-ignored local file; the hand-listed test is intended
- 2026-12-23 21:00 ApplyCancellationTokenToFileResult looks unused: its declaration is the only mention, tests included (text search, not a reference search) - RoslynSentinel.Common/EditApplication/ApplyCancellationTokenToFileResult.cs - no code TODO (plan-design session does not edit C#)
  - Outcome: TODO.md: Small server leftovers
- 2026-12-24 23:25 RunUpliftBatchMultiAsync progress fraction is 0/0 (NaN) while no target has had a caller - RoslynSentinel.Engines.Advanced/AsyncBatchEngine.cs RunUpliftBatchMultiAsync - code TODO there
  - Outcome: TODO.md: Small server leftovers
- 2026-12-25 RoslynSentinel.AgentLoop is linked into the server but is missing from the server-source lists, so its changes do not mark a binary stale (from reading) - code TODO RoslynSentinel.Common/Lifecycle/ServerBinaryStaleness.cs SourcePathPrefixes
  - Outcome: TODO.md: Small server leftovers
- 2026-12-25 ScratchRoot error example "C:\scratch" is shortened to "scratch" by the path sanitiser on sub-agent launch errors - code TODO RoslynSentinel.Common/Paths/ScratchRoot.cs ReadAbsoluteEnvironment
  - Outcome: TODO.md: Small server leftovers
- 2026-12-23 test fixture source strings say `using System.SuccessData;` (13 matches, 3 files), probably `System.Data` hit by an old text replace of `Data` - RoslynSentinel.Tests.Asyncify/ConvertToAsyncBridgeTests.cs, FlagMigrationCandidateTests.cs, RoslynSentinel.Tests.Engines.Advanced/NewImplementationsTests.cs - no code TODO (plan-design session does not edit C#); relevant to plan 5's `SuccessData` rename
  - Outcome: TODO.md: Test hygiene leftovers
- 2026-12-24 18:29 fixture sources say "System.SuccessData" (likely a text rename of System.Data) - RoslynSentinel.Tests.Asyncify/ConvertToAsyncBridgeTests.cs:63 and FlagMigrationCandidateTests.cs - code TODO in FlagMigrationCandidateTests.cs
  - Outcome: TODO.md: Test hygiene leftovers
- 2026-12-24 running the wire golden test with ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS=1 rewrites every file under RoslynSentinel.Tests.Server/Resources/Golden/wire with LF endings, leaving ~62 files modified for line endings only (seen in a trial worktree, agent report) - no code TODO (plan-design session does not edit C#)
  - Outcome: TODO.md: Test hygiene leftovers
- 2026-12-24 test runs leave operation JSON files under %TEMP%\2\RoslynSentinelInMemory\<guid>\.roslynsentinel\operations (OperationBlobWriter writes to disk for in-memory solutions; agent report, baseline behaviour inferred not measured) - no code TODO
  - Outcome: TODO.md: Test hygiene leftovers
- 2026-12-24 ToolHintRatchetTests keeps its own load/compare/rewrite copy instead of RatchetBaselineFile - RoslynSentinel.Tests.Server/ToolHintRatchetTests.cs - TODO at WriteBaseline
  - Outcome: TODO.md: Test hygiene leftovers

## Round 3

- 2026-12-23 04:40 stale names after the workspace slice: comment at RoslynSentinel.Tools.Basic/WorkspaceTools.cs:42 and RoslynSentinel.Tests.Services.Basic/WorkspaceLookupMissTests.cs:6 name the old class; WorkspaceManagementService XML summary still says "project-management tools on WorkspaceTools"; orphan "// current directory, --base-repo-dir ..." comment above LoadSolutionTool in WorkspaceManagementTools - plan_services_core_tools_core_workspace B3 report - no marker yet
  - Outcome: TODO.md: Stale reference docs, comments and script
- 2026-12-24 11:10 SIGNAL-GAP a WriteLockBusy refusal has no typed holder field, the holder name is only in the message - RoslynSentinel.Common/EditApplication/WriteFailureExceptions.cs WriteFailure (plan_apply_changes_result_outcome Step 19) - code TODO in RoslynSentinel.Tests.Common/CrossProcessWriteLockChokepointTests.cs
  - Outcome: TODO.md: Typed writer hint for `ConcurrentEditRefused`, MULTI-AGENT rule into the dispatch brief
- 2026-12-24 11:10 SIGNAL-GAP a ConcurrentEditRefused failure has no typed writer identity (agent id and tool), only summary text - RoslynSentinel.Common/EditApplication/WriteFailureExceptions.cs WriteFailure (plan_apply_changes_result_outcome Step 19) - code TODOs in RoslynSentinel.Tests.Common/EditAttributionConflictRefusalTests.cs and EditAttributionRevalidationTests.cs
  - Outcome: TODO.md: Typed writer hint for `ConcurrentEditRefused`, MULTI-AGENT rule into the dispatch brief
- 2026-12-24 11:45 SIGNAL-GAP a ScopedLedgerOwnedByOtherAgent refusal has no typed opener agent id or blocking tool, only summary text - RoslynSentinel.Common/EditApplication/WriteFailureExceptions.cs WriteFailure (plan_apply_changes_result_outcome Step 21) - code TODO in RoslynSentinel.Tests.Battery.Basic/ScopedLedgerOperatingModeTests.cs
  - Outcome: TODO.md: Typed writer hint for `ConcurrentEditRefused`, MULTI-AGENT rule into the dispatch brief
- 2026-12-20 23:30 MoveFile(addInternalsVisibleTo: true) did not add the two test-project InternalsVisibleTo grants the move needed - seen in a private-server rehearsal of plan_services_core_tools_core_navigation.md (scratch worktree, no run id); not re-reproduced - no code spot
  - Outcome: TODO.md: MoveFile edge analysis and refusal
- 2026-12-23 20:05 MoveFile addInternalsVisibleTo: true does not add the grants a set move needs and the call is still refused with CS0122 - eval: probe worktree, 104 files to Engines.Core, grants needed for Services.Basic and Tests.Common, server fa10897b - no code spot
  - Outcome: TODO.md: MoveFile edge analysis and refusal
- 2026-12-23 20:05 MoveFile(addProjectReferences, addInternalsVisibleTo) adds a redundant ProjectReference and InternalsVisibleTo when the destination project already compiles the needed type through a linked <Compile Include> file; build is 0 errors with both removed - probe for plan_service_tests_into_service_projects (server fa10897b) - no code spot (plan-design session does not edit C#)
  - Outcome: TODO.md: MoveFile edge analysis and refusal
- 2026-12-23 MoveFile build refusal suggests 'include these files in moves' for errors in files already in the move set (no usable retry) - seen in plan-design dry run - no code spot yet (design session, no C# edits)
  - Outcome: TODO.md: MoveFile edge analysis and refusal

## Round 4

- 2026-12-23 17:50 stayers after phase 6d, re-check in 6e (lower-layer users keep them in Common): WirePaths, WireShapeKeys, WireShapeOptions, WireShapeConverter, WireKeys, LargeResultHelper, LargeResultHints, OmittedPart, ServerBuildInfo, ToolSurfaceNames, ToolSurfaceSource, SequenceDescriptor, SequenceKind, PagingOrder, ToolGuidanceCollector, ToolErrorDetail - plan_common_phase6d_delivery_move Step 10 - TODO on each type naming its user
  - Outcome: TODO.md: Phase 6e: the rest of `Common`
- 2026-12-23 Owner: full-suite runs hit high CPU load and solution-load-timeout flakes from tests using the real PersistentWorkspaceManager (LoadSolutionAsync appears in 58 test files per a text search, not all of them real loads); not measured; not part of plan_pwm_test_double_real_hub.md - no code spot
  - Outcome: TODO.md: Isolate heavy test areas, Area 3
- 2026-12-23 00:40 MoveFile new refusals have no test: several source or destination projects in one `movableSubsetOnly` call, `movableSubsetOnly` with `namespaceHandling: copyAndObsolete`, and the own-need cycle (no retry); retry hints and block reasons only read from code - plan_movefile_set_moves Steps 2-3 Defaults (low likelihood, add when one bites) - RoslynSentinel.Services.Basic/FileEdits/MoveFileSubsetStep.cs and MoveFileCycleRefusal.cs (no marker yet)
  - Outcome: TODO.md: Two MoveFile refusals have no test
- 2026-12-23 19:35 MoveFile movableSubsetOnly + namespaceHandling update refuses the whole call ("1 pair(s) of edits that overlap") instead of leaving the file behind - eval: dry run in a probe worktree, RoslynSentinel.Common/Snippets/NearMissCorrection.cs, server 67c363da - no code spot
  - Outcome: TODO.md: Namespace update can produce overlapping edits in one moved file
- 2026-12-23 follow-up (owner deferred): let a write caller declare batch intent, all-or-nothing vs partial success (`rollbackOnPartialFailure` is the only signal today) - P7 Decision Q23; plans/plan_apply_changes_result_outcome.md Q2 - no code spot
  - Outcome: TODO.md: Caller-declared batch intent
- 2026-12-24 06:08 CopyAndObsoleteCheckResult, CopyAndObsoleteEditResult and CopyAndObsoleteMigrationResult still carry Refusal, so CopyAndObsoleteMigration.RunAsync turns the thrown refusal of the caller rewrite back into one (design rule 1 drops failure members) - plan_result_root_on_named_dtos Step 9 - TODO at the SentinelException catch in RoslynSentinel.Engines.Basic/CopyAndObsolete/CopyAndObsoleteMigration.cs
  - Outcome: TODO.md: CopyAndObsolete results still carry `Refusal`
- 2026-12-23 punchlist: IntroduceSymbol(newType: parameter/localVariable) records no Added EditEffect - AdvancedRefactoringService IntroduceSymbol apply call - no code spot
  - Outcome: TODO.md: `IntroduceSymbol(newType: parameter)` records no added-symbol effect
- 2026-12-24 23:25 RunUpliftBatchAsync adds no System.Threading/System.Threading.Tasks usings, so a caller file without them is skipped (CS0246) and flagged NeedsManualReview - RoslynSentinel.Engines.Advanced/AsyncBatchEngine.cs RunUpliftBatchAsync - code TODO there
  - Outcome: TODO.md: Async uplift adds no `System.Threading` usings
- 2026-12-24 23:59 next-call sentences composed into BatchResultSummary.Directive are still text, not hints - plan_otherdata_payload_pruning Step 4 (owner Q5) - code TODO RoslynSentinel.Common/CallGuards/BatchResultSummary.cs:50
  - Outcome: TODO.md: `BatchResultSummary.Directive` holds next-call sentences as text

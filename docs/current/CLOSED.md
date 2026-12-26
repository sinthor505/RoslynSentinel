# CLOSED — fixed/resolved history

Permanent record of issues that were found and fixed (or confirmed as an upstream bug outside
RoslynSentinel's control). Split out of TODO.md on 2026-09-10 to keep that file open-items-only;
entries below are otherwise unchanged from when they were closed. Newly-fixed TODO.md items should
be moved here going forward, not deleted.
Only the newest month (2026-12) is kept here. Older entries are archived unchanged:
[archive/closed_2026-11.md](archive/closed_2026-11.md), [archive/closed_2026-10.md](archive/closed_2026-10.md), [archive/closed_2026-09.md](archive/closed_2026-09.md) and [archive/closed_2026-08.md](archive/closed_2026-08.md).
Entries moved here from TODO.md on 2026-10-17 carry their original text plus an "Evidence" line.

## INBOX 12-25 16:15, 17:03, 17:09 (x2) write-path leftovers - resolved (2026-12-26)

Evidence: batch L8, edge-gate refusal carries the holder fact, MoveFile and the file-edit services read through IFileSystem, the unread progress parameters are removed; Services.Basic 2475 passed.

## NOTE comments for leave-as-is decisions - resolved (2026-12-26)

NOTE comments for leave-as-is decisions of the 2026-12-25 todo review (2026-12-25) - add `// NOTE:` (behaviour, reason, date) at: `TestCategoryTaggingEngine.PlanCoreAsync`, `CommentingService` per-file failures and `BridgeSkippedInfo` (causes stay text: no production code reads a typed field), `SentinelCallToolResult.Fail` (replaces its `TODO`: no production path carries a result of another type) and the 3-candidate cap of the near-miss list in `SymbolNavigationEngine`; effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: batch L6: five NOTE comments

## Implementer-lanes hook gaps - resolved (2026-12-26)

Implementer-lanes hook gaps (2026-10-14) - `enforce-dogfood.ps1` does not enforce `maxAcceptance` or the other non-file `Limits:` values, does not check `Call sites:` counts against `maxCallSites`, and counts `.cs` paths in an `Operation:` line after `Files:` as Files entries; `journal-improvement-planner.md:55` still says "3 files or fewer"; effort S - [plan](plans/closed/plan_implementer_lanes_tiers_and_tool_gap_reporting.md) "Review follow-ups"

Evidence: batch L6; hook tests 286 passed

## enforce-dogfood lets git grep on .cs through - resolved (2026-12-26)

`enforce-dogfood` hook lets `git grep` on `.cs` through (2026-12-23) - block it in the reader rule with a `Search(mode: text)` hint (`enforce-dogfood.ps1`); folder-wide `Grep` stays allowed by design; the reported `MoveFile`/`Select-String` false positives are dropped until a blocked command text is in hand; effort S

Evidence: batch L6; hook tests 286 passed

## INBOX 12-25 05:00 PlanStepRunner ignored a removed flag - resolved (2026-12-26)

Evidence: batch L5, removed flags exit 2 naming the replacement.

## Temp leftover sweep at server start - resolved (2026-12-26)

Sweep leftover temp files at server start (2026-12-25) - decided 2026-12-25 (owner): once per server start, in the background, delete temp entries not written for 4 hours; only names this repo or its `dotnet` calls create: `rs-initrepo-template-*`, `rs-gitenv-*`, `RoslynSentinelTests_*`, `ReadFileTests_*`, children of `RoslynSentinelInMemory`, `roslynsentinel_runtest_*`, `roslynsentinel-hunk-*`, `Microsoft.NET.Workload_*.log`, and random 8.3-named folders only when empty; never another folder, because running programs keep live state in temp; add `SweepTemp` to `RuntimeStateRetention`, called beside `ServerStartupHelpers.SweepOldLogs`; check: tests show that old matching entries go, and that fresh, unknown and non-empty random-named ones stay; effort S

Evidence: batch L5: RuntimeStateRetention.SweepTemp; SweepTemp tests in RuntimeStateRetentionTests

## Small server leftovers - resolved (2026-12-26)

Small server leftovers (2026-12-25) - add RoslynSentinel.AgentLoop to the four server-source lists (a stale binary looks fresh); reword the `C:\scratch` example in `ScratchRoot`; guard the 0/0 progress fraction in `RunUpliftBatchMultiAsync`; delete the unreferenced `ApplyCancellationTokenToFileResult` record and the unused `WorkspaceTools` `backgroundReloadSource` constructor parameter; effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: batch L5; the WorkspaceTools parameter was already gone

## One hash for error texts - resolved (2026-12-26)

One hash for error texts: `ErrorPolicyDocument.ContentHash` and `ErrorVariantLoader.HashOf` use the same normalization (CRLF, end trimmed, no BOM), so checkouts with different line endings give the same hash (marker at `ErrorVariantLoader.cs:77`) (2026-12-07); effort S

Evidence: batch L4: ErrorPolicyDocument.HashText

## Tool-test retarget leftovers - resolved (2026-12-26)

Tool-test retarget leftovers (2026-12-21) - turn the four "no service method" TODOs in `RoslynSentinel.Tests.Tools.Advanced` into NOTEs (`DescribeAdvancedToolOptionsToolTests.cs:15`, `GenerateMappingBareFileNameTests.cs:20`, `GenerateMappingEditEffectTests.cs:33`, `GenerateMappingToolTests.cs:41`); effort S - [plan](plans/closed/plan_tool_tests_codemod_retarget.md)

Evidence: batch L4: the four TODOs are NOTEs

## Health-report timeout tests check message text - resolved (2026-12-26)

Two health-report timeout tests check message text (2026-12-25) - drop the SIGNAL-GAP markers and the "timed out" text asserts (`OrchestrationTests.cs:80-81`, `SolutionWideFunctionalTests.cs:74-75`); the assert on the message source stays, no production code reads a typed field; effort S

Evidence: batch L4: stale, no SIGNAL-GAP marker or timed out assert left in either file (Search)

## Test hygiene leftovers - resolved (2026-12-26)

Test hygiene leftovers (2026-12-25) - restore `System.Data` in the fixtures that say `System.SuccessData` (13 matches, 3 files); delete the temp root in `InMemoryWorkspace.Dispose`; move `ToolHintRatchetTests` to `RatchetBaselineFile`; effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: batch L4

## Refusal retry-or-block-reason ratchet - resolved (2026-12-26)

Ratchet: every refusal names a verified retry or a block reason (2026-12-16) - per-file count baseline of sentinel throw sites with neither marker, plus the missing `BlockReasonRenderer` unit test; the typed `BlockReason` fact is built; effort M - [proposal](proposals/proposal_refusal_retry_ratchet.md)

Evidence: batch L3: UnmarkedRefusalRatchetTests with docs/known-unmarked-refusals.txt and BlockReasonRendererTests

## INBOX 12-25 21:37 process-state ratchet accepted a method marker - resolved (2026-12-26)

Evidence: batch L3, only a class-level marker counts; classes fixed, five stale baselines lowered.

## ToolSignatureCatalogReflection namespace rule - resolved (2026-12-26)

`LayeringRatchetTests` namespace rule is unenforced (2026-12-23) - assert the `ToolSignatureCatalogReflection` namespace from `Tests.Server`, which already references `Server.Advanced`; effort S - [triage](findings/finding_inbox_triage_2026-12-23.md)

Evidence: batch L3: asserted in ToolSignatureCatalogReflectionTests

## INBOX 12-26 03:26 flaky drifted-read delete test - resolved (2026-12-26)

Evidence: batch L2, the test wrote the drift while the watcher ran; an unreadable fold made the workspace stale (WorkspaceStale before StaleRead, inferred). Drift is now made in the observed-content ledger; no product race, Services.Basic 2475 passed.

## INBOX 12-26 02:08 obsolete MsAugmentResult shim assertions - resolved (2026-12-26)

Evidence: batch L1, one playbook script removed the assertions through the server tools and both shims are deleted.

## Last two build warnings - resolved (2026-12-26)

Fix the last two build warnings (2026-12-25) - CS8602 at `StructuralRefactoringEngine.cs:1973` (null check where `root` is loaded) and CS8620 at `CompilerErrorLookupHelper.cs:1200` (`$"{line}"` instead of `line.ToString()`), then `scripts/build.ps1 -UpdateBaseline`; check: the Solution baseline lists no warning; effort S

Evidence: batch L1: CS8602 and CS8620 fixed; Solution baseline lists no warning; 111 CS0618 left

## WorkspaceReadNavigationService is over 1500 lines - resolved (2026-12-26)

`WorkspaceReadNavigationService` is over 1500 lines (2026-12-23) - move the test-glob helpers to `SearchGlob` and the zero-hit recovery pass to its own static class; no plan needed; effort S - [triage](findings/finding_inbox_triage_2026-12-23.md)

Evidence: 775fa4771; glob helpers split out to SearchGlob, ZeroHitRecovery class

## Leftovers of roadmap Phase 5 area plans 6 and 7 - resolved (2026-12-26)

Leftovers of roadmap Phase 5 area plans 6 and 7 (2026-12-20) - delete the `[Obsolete]` `ControlFlowEngine` analyses that have no caller left (`ControlFlowEngine.cs:155,:252`), logged in `reference_removed_code.md`; effort S - [plan](plans/closed/plan_lookup_helpers_and_advanced_typed_facts.md)

Evidence: 6eb2e4f60; uncalled ControlFlowEngine analyses deleted, logged in reference_removed_code.md

## GenerateCallTreeAsync and AddBenchmarkStubAsync return their own report types - resolved (2026-12-26)

`GenerateCallTreeAsync` and `AddBenchmarkStubAsync` return their own report types, not `DocumentEditResult` with `Outcome = Modified` and report text in `UpdatedText` (one production caller each: `IntelligenceService.cs:99`, `CodeTransformTools.cs:1217`); wire change accepted (2026-12-23); effort S - [plan](plans/closed/plan_resolver_write_residue.md) Q33

Evidence: 23d87e3db; CallTreeResult, BenchmarkStubResult

## Move the switch and foreach pattern analyses to Engines.Modernization - resolved (2026-12-26)

Move `AnalyzeSwitchForPatternConversionAsync` and `AnalyzeForeachForLinqConversionAsync` with their result records from `Engines.Advanced/CodeAugmentEngine` to `Engines.Modernization`, tests follow (grab-bag marker at `CodeAugmentEngine.cs:94`; destination ruled in the closed Analysis/Modernization plan) (2026-12-23); effort S - [proposal](proposals/proposal_engines_basic_regrouping.md)

Evidence: faa19a9e4; PatternConversionAnalysisEngineTests

## Constructor-injection cleanup - resolved (2026-12-26)

Constructor-injection cleanup (2026-12-18) - 6 `Tools.Advanced` and 8 `Tools.Basic` classes still build their `*Service` in the constructor; register and inject them like `AsyncifyService`; effort M - [plan](plans/closed/plan_tool_migration.md)

Evidence: batch K6: 6 Advanced and 9 Basic tool classes take their services from DI; EveryToolClass_Resolves (ValidateOnBuild, ValidateScopes) in Tools.Basic and Tools.Advanced

## Implement InlineParameter - resolved (2026-12-26)

Implement `InlineParameter` (2026-12-23, owner) - `StructuralRefactoringEngine.InlineParameterAsync` always refuses: accept when every call passes the same constant, declare it as a local in the body and remove the parameter and call arguments through the `ChangeSignature` logic in one write (a same-named local added first is CS0136, and `ChangeSignature` refuses removing a parameter the body still uses); refuse other shapes with the reason; `ChangeSignature` is in `Engines.Basic`, so `InlineSymbol` (Advanced) reaches it through an interface in a `Core` project; effort M - [finding W20](findings/finding_inbox_triage_2026-12-12.md)

Evidence: batch K4: same-constant calls inline through ChangeSignature in one write, other shapes refused with the reason; InlineParameterTests

## Move the Common/BuildModel family to its users - resolved (2026-12-26)

Move the `Common/BuildModel` family to its users (2026-12-20) - deferred by Phase 6a (owner 6a.3 = A); rescoped 2026-12-22 (owner, 6c design): `DiagnosticReport`, `DiagnosticInfo` and `DiagnosticGroupSummary` stay in `Common` as shared DTOs (Common contracts such as `ApplyChangesResult` and `FailureDetail` use them); only `BuildResult` moves, to `Engines.BuildTest`, as the last step of the `GetDiagnostics` fold below (its only users outside the build area are the `verify` result fields) - [6a plan](plans/closed/plan_common_phase6a_independent_moves.md)

Evidence: 19bdc0c61 moved BuildResult to Engines.BuildTest, the only move the 6c ruling left

## SemanticFindReplace replaceInvocation retargets instance-method calls - resolved (2026-12-26)

`SemanticFindReplace(replaceInvocation)` retargets instance-method calls (2026-12-10) - decided 2026-12-25 (owner): take an instance source and target plus a `receiver` template (may use `{receiver}` for the old one), same parameter list; each site is bound speculatively and skipped with a reason otherwise, also when it would drop a receiver that holds a call; `InvocationReplacer.ResolveAsync`, `SemanticFindReplaceTools.cs`; effort M - [history](proposals/closed/proposal_retarget_forwarder_callers_extension.md)

Evidence: batch K3: optional receiver template, speculative binding per site, skip reasons; InvocationReplacerInstanceTests

## Fold GetDiagnostics into Build - resolved (2026-12-26)

Fold `GetDiagnostics` into `Build` (2026-12-22) - quickBuild already uses the same `DiagnosticEngine`, so retire the tool (no `summarize`/`topN`), keep quickBuild unthrottled, update agent and toolset lists, move `BuildResult` to `Engines.BuildTest`; also fixes solution `summarize` grouping only the first 50 (`WorkspaceBuildTestService.cs:73,:105`) and the message naming the nonexistent `get_project_diagnostics` (`DiagnosticEngine.cs:205`); effort M - [5.5 plan, Decision 5.5.6](plans/closed/plan_services_core_tools_core_workspace.md)

Evidence: batch K2: tool retired, BuildResult moved to Engines.BuildTest, quickBuild unthrottled; fast suites and BuildRunTest full 0 failures. Info diagnostics are no longer returned by any tool.

## GitEngine's unused ISolutionProvider constructor parameter dropped - resolved (2026-12-26)

Drop `GitEngine`'s unused `ISolutionProvider` constructor parameter after a server restart (batch J3 fixed the `ChangeSignature` refusals) - internal constructor first, then the two public ones (three `// TODO:` in `GitEngine.cs`); effort S - [plan](plans/closed/plan_query_kind_result_shapes.md) Step 6

Evidence: three ChangeSignature calls on the restarted server; Build 0 errors, Tests.Git 1121 passed, Tests.Git.ProcessState 128 passed (full suites)

## CreateProject leaves the new project out of the loaded solution - resolved (2026-12-25)

CreateProject leaves the new project out of the loaded solution (2026-12-19) - first check live that it still happens; then reload the solution at the end of `ProjectManagementService.CreateProject` and state it in the response; check: MoveFile into the new project works without LoadSolution; effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: batch J7: reproduced after fadeaecc; CreateProject now reloads and states the result; CreateProjectOwnWritesTests

## NamedArguments scopeName description - resolved (2026-12-25)

`NamedArguments` `scopeName` description lacks "required for scope project or file" (2026-12-23) - `Tools.Basic/NamedArgumentsTools.cs:54`; `minParameters` is optional as described; effort S - [triage](findings/finding_inbox_triage_2026-12-23.md)

Evidence: batch J4; tool surface goldens regenerated

## FixtureFieldIntroducer block reasons - resolved (2026-12-25)

`FixtureFieldIntroducer` refusals give no block reason (2026-12-23) - the four `HolderNotSupported` rows (`FixtureFieldIntroducer.cs:114,:127,:137,:172`) carry no names or reason; split into a typed reason per holder shape; check: one test per reason; effort S - [triage](findings/finding_inbox_triage_2026-12-23.md)

Evidence: batch J4; typed reasons; ForwarderIntroduceTests, ForwarderDeriveInitializerTests

## EditImpactAnalyzer next-step prose - resolved (2026-12-25)

`EditImpactAnalyzer` next-step prose names `ReplaceSnippet` parameters (2026-12-23) - reword `NextStepOf`/`NextStepFor` to tool-neutral words ("your replaced text", "the new text", "one call"); the calls already come from the `EditNextStep` fact; check: no `oldContent`, `newContent` or `batchEdits` in the strings of `Engines.Core/EditValidation`; effort S - [triage](findings/finding_inbox_triage_2026-12-23.md)

Evidence: stale: the only oldContent/newContent/batchEdits hits in Engines.Core/EditValidation are two doc comments (batch J4)

## Refusal and hint leftovers - resolved (2026-12-25)

Refusal and hint leftovers, one slice (2026-12-25) - `run_scan_detector` accepts `filePath` for scope=file; a `Member` `Type.Member` vs `containerName` conflict names both and the retry; a declaration-kind container miss keeps the hidden-test note; a cut Git status after stage/unstage/reset/abort says that `status` reads `maxEntries`; the `TagTestCategories` dry-run `next` becomes a fact; effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: batch J4; MemberAddManyGuardTests, TestCategoryTaggingToolTests, ScanDetector tests

## ChangeSignature ILogger<Self> constructor parameter - resolved (2026-12-25)

`ChangeSignature` refuses a new constructor parameter whose type names the class (`ILogger<Self>`) as a new call site (2026-12-25) - `CallBindingCheck` counts the type argument as a call of the constructor; skip type-position names that bind to a type; effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: batch J3; ChangeSignatureRemovalGapTests.AddConstructorParameterTypedByTheClass_IsNotCountedAsACall

## ReplaceSnippet/ReplaceRange on editorconfig and AdditionalFiles items - resolved (2026-12-25)

`ReplaceSnippet`/`ReplaceRange` answer NotFound for `.editorconfig` and AdditionalFiles items (2026-12-25) - `ResolveEditTargetAsync` should treat a non-regular project item as editable text (keep `DeleteFile` as is), or refuse naming that cause; effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: batch J2; ReplaceSnippetNonProjectFileTests

## CS0103 hint on a new file - resolved (2026-12-25)

CS0103 hint on a new file says a using would not resolve the name when it would (2026-12-25) - `CreateFile` has no committed document yet, so `DescribeCs0103Async` must take the usings from the pending text, or make no claim and list the candidate `using X;` lines; effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: batch J2; CompilerErrorLookupHelperTests

## Remove lineBefore/lineAfter from ReplaceSnippet and SnippetEdit - resolved (2026-12-25)

Remove `lineBefore`/`lineAfter` from `ReplaceSnippet` and `SnippetEdit` (2026-12-25) - decided 2026-12-25 (owner): this slice only, `matchLine` and `withinMember` replace them; the other tools stay in the parked entry; includes the hiding code in `McpToolSchemaPatcher.ApplyReplaceSnippetLimits`; effort M - [issue](issues/issue_contextsnippet_anchor_parameters.md)

Evidence: overnight batch I6 commit; SchemaLeanProfileTests CallPassingRemovedSnippetAnchor_IsRefused_NamingTheReplacements, ReplaceSnippetSchemaTests

## Brace fileGlob ending in ** skips files directly in that folder - resolved (2026-12-25)

Brace `fileGlob` whose alternative ends in `**` skips files directly in that folder (2026-12-25) - `Search` with `{A/**,B/**}/*.cs` silently returns partial or zero hits; expand braces before `GlobToRegex` in `SearchGlob.Matches`, keeping syntax errors; check: the brace glob returns the same files as its single globs together; effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: overnight batch I5 commit; SearchFileGlobTests

## Search accepts fileGlob in references, callers, implementations and attribute modes - resolved (2026-12-25)

`Search` accepts `fileGlob` in references, callers, implementations and attribute modes (2026-12-25) - decided 2026-12-25 (owner): filter the results and recompute the `ListSummary` per-file counts; drop the "To restrict by path use filePath" advice, since `filePath` pins the symbol in the usage modes; `SearchService.FindMisplacedSearchParameters`; effort M - [finding](findings/finding_todo_markers_overnight_review_2026-12-23.md)

Evidence: overnight batch I5 commit; SearchFileGlobTests

## MethodSignature(remove) uses the ChangeSignature engine - resolved (2026-12-25)

`MethodSignature(remove)` uses the `ChangeSignature` engine (2026-12-25) - decided 2026-12-25 (owner): route it through `ChangeSignatureEngine.ChangeSignatureAsync` with the old signature removed and delete `SignatureEditEngine.RemoveMethodParameterAsync` (one production caller), so any position and named-argument callers work; check: first a test for an extension method called as `x.Ext(a, b)`, whose call the old code appears to skip without an error (read in source, not reproduced); effort M - [finding](findings/finding_todo_markers_overnight_review_2026-12-23.md)

Evidence: overnight batch I4 commit; MethodSignatureCallSiteTests. The extension call was skipped as described, but the compile gate refused with CS1501, so it was not silent

## INBOX 2026-12-25 17:49 MoveAllTypesToFiles ambiguous retry names filePath - resolved (2026-12-25)

2026-12-25 17:49 MoveAllTypesToFiles ambiguous bare-name refusal says "as filePath" but the parameter is target - noticed during batch H4 - RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs MoveAllTypesToFilesTool (TODO:), text in DocumentLookup

Evidence: overnight batch I3 commit; one retry per candidate; MoveAllTypesToFilesTests, AmbiguousScopeNameRetryTests

## A solution that fails to load has its own LoadFailed error code - resolved (2026-12-25)

A solution that fails to load gets its own `LoadFailed` error code (2026-12-25) - decided 2026-12-25 (owner): `NotFound` stays for a path that does not exist; the two `NotFoundException` throws in `SolutionLoader`; effort S - [finding](findings/finding_todo_markers_overnight_review_2026-12-23.md)

Evidence: overnight batch I3 commit; LoadSolutionPathSanitizationTests, WorkspaceReloadFailureStatusTests, FailureMessageNextStepTests

## PropagateCancellationToken cannot be undone - resolved (2026-12-25)

PropagateCancellationToken cannot be undone (2026-12-24) - its operation record drops the pre-image the engine captured, so UndoChange refuses it and also blocks undo of earlier changes to the same files; record BeforeSource/AfterSource; `AsyncifyService.PropagateCancellationTokenCore`; effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: overnight batch I2 commit; AsyncifyToolsTests PropagateCt_*Undo*, ClearAsyncMigrationCandidateFlags_UndoChange_RestoresTheFlags. Also fixed: sibling Asyncify records and the UndoChange drift check over two writes to one file

## INBOX 2026-12-25 16:02 RetryFailedChanges does not report introduced errors - resolved (2026-12-25)

2026-12-25 16:02 RetryFailedChanges does not compile-check or report introduced errors, though other files may have changed since the failure; recommended: report mode (writes and lists errors), owner decision - noticed during "RetryFailedChanges can overwrite newer edits" - RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs RetryFailedChangesAsync (TODO:)

Evidence: overnight batch I1 commit; PartialWriteRollbackTests, WriteFailureToolTests; owner ruling: report mode

## INBOX 2026-12-25 16:30 failed pre-image read lets the write go on - resolved (2026-12-25)

2026-12-25 16:30 A failed pre-image read is logged and the write goes on; FoldPending skips a null pre-image (read in source, not reproduced; EOL guard effect not verified) - noticed during "Write guards fail closed" - RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs CapturePreImagesAsync (TODO:)

Evidence: overnight batch I1 commit; PartialWriteRollbackTests, WriteFailureToolTests; owner ruling: refuse with WriteGuardFailed

## MoveFile edge analysis and refusal - resolved (2026-12-25)

MoveFile edge analysis and refusal (2026-12-23) - grant InternalsVisibleTo and references for internal members and extension methods of public moved types, treat a file the destination already links as at home, and stop telling callers to include files already in `moves`; effort M - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: overnight batch H6 commit; MoveSetEdgeAnalyzerTests, MoveFileSetErrorGroupTests

## One comment rule for every type and member move - resolved (2026-12-25)

One comment rule for every type and member move (2026-12-25) - decided 2026-12-25 (owner), replaces the 2026-12-23 ruling "drop detached comments", because a type split loses that text from both files: doc comments and the `//` or `/* */` comments directly above a declaration move with it; a comment separated by a blank line (section divider, detached note) stays in the source file, or goes with the next type when the source file is deleted; `#region` lines stay dropped in type splits; one shared helper for `SplitFileRewriter` and `MoveMemberTextEdits`, with the reason as a `// NOTE:`; flip `MoveTypeToFile_DropsDetachedPlainComment`; effort M

Evidence: overnight batch H5 commit; DeclarationComments.cs; BasicRefactoringEngineFormatCharacterizationTests, MoveMemberCommentRuleTests. No split path deletes its source file, so the goes-with-the-next-type branch has no caller; the NOTE in DeclarationComments.cs records it

## INBOX 2026-12-25 05:52 MoveAllTypesToFiles solution-relative target NotFound - resolved (2026-12-25)

2026-12-25 05:52 MoveAllTypesToFiles refuses a solution-relative `target` as NotFound while its message suggests that same path; the absolute path works - scope `file`, target RoslynSentinel.Common/ToolEnums.cs, Phase 6e probe (journal 2026-12-25_831d7a04, 04:35) - no code spot

Evidence: overnight batch H4 commit; same issue as the repo-relative file target entry; MoveAllTypesToFilesTests

## MoveAllTypesToFiles refuses a repo-relative file target - resolved (2026-12-25)

MoveAllTypesToFiles refuses a repo-relative file target (2026-12-21) - resolve `target` with `ResolveFromWire` for scope=file (`CoreRefactoringService.MoveAllTypesToFilesTool`); effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: overnight batch H4 commit; MoveAllTypesToFilesTests relative-target cases

## MoveMember misses usings for the source namespace and breaks private pull-ups - resolved (2026-12-25)

`MoveMember` misses usings for the source's own namespace and breaks private pull-ups (2026-12-23) - add the source's enclosing namespace when the target cannot see it; pull up an explicit or implicit private member of any kind as `protected`, not `virtual`; check: two tests that apply through the compile gate; effort S - [triage](findings/finding_inbox_triage_2026-12-23.md)

Evidence: overnight batch H3 commit; MoveMemberCallBindingTests MoveToAnotherNamespace_AddsTheSourceNamespaceUsing*, PullUpPrivateMembers_BecomeProtectedNotVirtual*

## MoveMember removes the unused receiver field after forwarder removal - resolved (2026-12-25)

MoveMember leaves the unused receiver field after forwarder removal (2026-12-19) - unparked 2026-12-25 (owner), done together with the moved-effect entry; only the opt-in `unresolvedSites` modes hit it; a field that is still referenced stays, with today's note naming it; fix is keeping the `IFieldSymbol` on `ForwarderMethod` and reusing `MemberEditEngine.RemoveMemberSetAsync` (refuses while referenced) from `ForwarderCleanup.CleanUpForwardersAsync`, code TODO at `CoreRefactoringService.cs` `MoveMemberWithForwardingAsync`; effort M

Evidence: overnight batch H2 commit; MoveMemberUnresolvedSitesTests IntroduceThenForward_UnreferencedReceiverField_IsRemoved

## A forwarding MoveMember records the move - resolved (2026-12-25)

A forwarding `MoveMember` records the move (2026-12-25) - decided 2026-12-25 (owner): record a Moved effect for each forwarder the second phase actually removed, none for a forwarder that stays; `CoreRefactoringService.MoveMemberWithForwardingAsync`; do it with the leftover receiver field entry; effort M - [finding](findings/finding_todo_markers_overnight_review_2026-12-23.md)

Evidence: overnight batch H2 commit; MoveMemberUnresolvedSitesTests IntroduceThenForward_*

## RetargetForwarderCallers refuses a dropped write and offers only fixups that can work - resolved (2026-12-25)

RetargetForwarderCallers drops a write in a replaced receiver and offers fixups that cannot work (2026-12-25) - refuse when a replaced receiver holds an assignment or `++`/`--` (`ForwarderSiteRetargeter.RetargetSiteAsync`); list `callSiteFixups` keys only for reasons a fixup can resolve (`UnresolvedCallSiteGroup.FormatLine`); take it together with the lone-candidate entry; effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: overnight batch H1 commit; ForwarderRetargetSiteTests, UnresolvedCallSiteGroupsTests (reproduced first)

## Forwarder retarget refuses a lone candidate with two or more old holders - resolved (2026-12-25)

Forwarder retarget refuses a lone candidate when the type has two or more old holders (2026-12-25) - decided 2026-12-25 (owner), replaces D3 of the linked plan, because the rewrite compiles against the wrong object; the site goes to `unresolved` and `callSiteFixups` can resolve it, one old holder behaves as before; `ForwarderSiteRetargeter.ResolveInstanceReceiver`; check: first reproduce with `Old _a; Old _b; New _aNew;` and `_b.Run()`; effort S - [plan](plans/closed/plan_retarget_forwarder_callers_holder_identity_fix.md)

Evidence: overnight batch H1 commit; ForwarderRetargetSiteTests (reproduced first)

## RemoveFolders deletes through IFileSystem - resolved (2026-12-25)

2026-12-25 08:42 Leftover of the same step: `Directory.Delete` in RemoveFolders also bypasses IFileSystem and has no TODO - plan_pwm_test_double_real_hub batch report - RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs:565

Evidence: overnight batch G slice G5 commit "refactor: write-path leftovers"; Tests.Services.Basic

## File-edit services use IFileSystem for their File and Directory calls - resolved (2026-12-25)

2026-12-25 08:33 Direct File.* / Directory.CreateDirectory calls in the two file-edit services bypass IFileSystem, so they do not see the test double's in-memory files - plan_pwm_test_double_real_hub Step 3, implementer default - RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs and WorkspaceFileEditService.cs (TODO: comments)

Evidence: overnight batch G slice G5 commit "refactor: write-path leftovers"; Tests.Services.Basic. Content reads through FileIoHelper remain (new INBOX line)

## Compile next-step text names no parameter the tool lacks - resolved (2026-12-25)

2026-12-25 15:34 A DeleteFile compile refusal says "keep it in newContent", a parameter DeleteFile does not have - live check with OperationBlobHelper.cs on build 488e08e99 - RoslynSentinel.Engines.Core/EditValidation/EditImpactAnalyzer.cs NextStepFor

Evidence: overnight batch G slice G4 commit "fix: compile-refusal retries, caller-neutral next steps, cancel-safe BulkComment"; EditImpactAnalyzerTests

## A cancel in BulkComment keeps the undo record - resolved (2026-12-25)

2026-12-25 17:30 A cancel between two per-file writes of BulkComment throws past the operation blob, so files already written have no undo record (read in source) - noticed during "A cancel never leaves a half-written batch" - RoslynSentinel.Services.Advanced/Refactoring/CommentingService.cs RunAsync (TODO:)

Evidence: overnight batch G slice G4 commit "fix: compile-refusal retries, caller-neutral next steps, cancel-safe BulkComment"; StaleReadCommentingTests

## A stale target gets the reread, not a validateOnApply:false retry - resolved (2026-12-25)

2026-12-25 16:00 A DeleteFile compile refusal for a stale-read referenced file offers validateOnApply:false, which is then refused with StaleRead (same gate-before-stale order as WriteFile) - F3 finish, DeleteFile compile gate - RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs DeleteFileTool (TODO:)

Evidence: overnight batch G slice G4 commit "fix: compile-refusal retries, caller-neutral next steps, cancel-safe BulkComment"; CompileRefusalRetryTests

## Compile refusals offer the validateOnApply:false retry - resolved (2026-12-25)

2026-12-25 15:00 Compile rejections of WriteFile, ApplyDiff, ApplyUnifiedDiff and ReplaceSnippet offer no validateOnApply:false retry hint (DeleteFile now does) - the DeleteFile brief assumed WriteFile named it - RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs WriteFileTool (TODO:)

Evidence: overnight batch G slice G4 commit "fix: compile-refusal retries, caller-neutral next steps, cancel-safe BulkComment"; CompileRefusalRetryTests

## Typed writer hint for ConcurrentEditRefused, MULTI-AGENT rule into the dispatch brief - resolved (2026-12-25)

Typed writer hint for `ConcurrentEditRefused`, MULTI-AGENT rule into the dispatch brief (2026-12-23) - the writer becomes a typed `IEngineHint` (path, agent id, agent type, tool, time, reason) and the policy sentence ("stop and report to your dispatcher with a line starting MULTI-AGENT: ...") is dropped from every `ConcurrentEditRefused` text copy (the two guards in `WriteChokepoint`, `WorkspaceFileEditService.UndoConcurrentEditConflict`, `OpenerTrackingLedger.OpenerConflict`, and the asserts on it in `ScopedLedgerOperatingModeTests`, `Tests.Common/EditAttributionConflictRefusalTests.cs:77` and `EditAttributionRevalidationTests.cs:102`); the MULTI-AGENT rule extends the existing wording in the brief in `.claude/skills/dispatch-implementer/SKILL.md` (tool-text rule: facts and options only; owner chose option A, P7 Decision Q14); the same typed fact also carries the `WriteLockBusy` holder and the `ScopedLedgerOwnedByOtherAgent` opener, with one renderer, and closes the four SIGNAL-GAP test markers; effort M - [plan](plans/closed/plan_pwm_p7_write_chokepoint_pipeline.md)

Evidence: overnight batch G slice G3 commit "refactor: typed other-agent fact for concurrent-writer refusals"; Tests.Common, Tests.Services.Basic, Battery.Basic ScopedLedger

## RetryFailedChanges can overwrite newer edits - resolved (2026-12-25)

`RetryFailedChanges` can overwrite newer edits (2026-12-25) - it writes the cached content again with validation off and `StaleReadPolicy.None`, and records no undo; refuse when the file changed since the failure, and record an undo; `WriteChokepoint.RetryFailedChangesAsync`, `WorkspaceFileEditService`; check: a file edited after the failure is refused and left as is; effort S

Evidence: overnight batch G slice G2 commit "fix: refuse a stale retry and record its undo"; WriteFailureToolTests

## RetryFailedChanges writes no operation blob - resolved (2026-12-25)

2026-12-25 17:30 RetryFailedChanges writes no operation blob, so a retried write cannot be undone - noticed during "A cancel never leaves a half-written batch" - RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs RetryFailedChanges (TODO:)

Evidence: overnight batch G slice G2; WriteFailureToolTests.RetryFailedChanges_Success_CanBeUndoneAsync

## Partial-write rollback bookkeeping - resolved (2026-12-25)

Partial-write rollback bookkeeping (2026-12-25) - keep restore-failed files in Succeeded/PostImages so memory, attribution and observed state see them, never delete on rollback a file whose pre-image read failed, and pass `rollbackOnPartialFailure: true` on multi-file batch writes; decided 2026-12-25 (owner): no undo record for partial writes until one is observed; check: a test with a failing restore sees memory equal to disk; effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: overnight batch G slice G1 commit "fix: rollback bookkeeping for partial writes"; RoslynSentinel.Tests/PartialWriteRollbackTests.cs

## A cancel never leaves a half-written batch - resolved (2026-12-25)

A cancel never leaves a half-written batch (2026-12-25) - decided 2026-12-25 (owner): cancellation works until the first file is touched and returns `Cancelled`; from then on the write, rollback and undo record run without the token, because undo records of applied files must survive a cancel; `WriteChokepoint` delete and write loops and `RetryFailedChangesAsync`, `ValidateAndApplyService`, `OperationBlobWriter` (TODO markers there); check: a cancel before the first write returns `Cancelled` with nothing written, a cancel during the loop writes every file; effort M - [proposal](proposals/proposal_throw_typed_exceptions_not_failure_results.md)

Evidence: last cancel check before the first file; delete/write loops, rollback, sync and undo blob take no token; markers removed; WriteCancellationTests (cancel before first write, during write and delete loops, during partial failure, retry); BulkComment gap and RetryFailedChanges blob are INBOX lines; commit subject: fix: a cancel never leaves a half-written batch

## Write guards fail closed - resolved (2026-12-25)

Write guards fail closed (2026-12-23) - `WriteChokepoint.RefuseIfConcurrentEdit` and `RefuseIfForeignWriteBreaksBuildAsync` log and let the write through when the guard itself throws; decided 2026-12-23 (owner): refuse and name the guard failure; check: a test where the guard throws writes nothing; effort S - [triage](findings/finding_inbox_triage_2026-12-23.md)

Evidence: RefuseIfConcurrentEdit and RefuseIfForeignWriteBreaksBuildAsync refuse with WriteGuardFailed when the check throws, cancellation propagates; EditAttributionRevalidationTests (both guards, nothing written); commit subject: fix: write guards fail closed

## DeleteFile and MoveFile successes hint a ReadFile of a path just removed - resolved (2026-12-25)

DeleteFile and MoveFile successes hint a ReadFile of a path just removed (2026-12-21) - `WriteChokepoint.BuildUnobservedTargetFinding`: no `ReadTargetHint` for a deleted path; effort S - [triage](findings/finding_inbox_triage_2026-12-25.md)

Evidence: BuildUnobservedTargetFinding skips deleted paths; the AppliedChangeSummary.Facts route gave no hint for either; StaleReadWriteToolsTests (delete, delete plus rewrite), MoveFileTests (no source path in facts); commit subject: fix: no ReadFile hint for a path the write removed

## `DeleteFile` skips the compile gate - resolved (2026-12-25)

`DeleteFile` skips the compile gate (2026-12-23) - deleting a referenced `.cs` succeeds silently (`WholeFileWriteService.cs:143` passes no `validateChanges`); add `validateOnApply = true` as on `WriteFile`, the refusal naming the `validateOnApply:false` retry (also the way to delete mutually referencing files); check: deleting a referenced file is refused and the retry deletes it; effort S

Evidence: DeleteFile has validateOnApply=true with a validateOnApply:false retry hint; DeleteFileCompileGateTests (refused and nothing deleted, retry deletes, unreferenced .cs and .md delete); commit subject: fix: run the compile gate on DeleteFile

## Compile-gate rule: text tools may leave errors, semantic tools are strict - resolved (2026-12-25)

Compile-gate rule: text tools may leave errors, semantic tools are strict (2026-12-01) - report mode is parked, see its own line; decided 2026-12-23 (owner): state the rule (`validateOnApply:false` on text tools only, semantic tools always strict, one batch call is one atomic set under its tool's gate, item loops skip and report) and make a `validateOnApply:false` write compile and return the errors it left; `Member` gets the flag only if leaf-first ordering still bites; effort S - [idea, Decisions](ideas/idea_compile_gate_report_mode.md)

Evidence: validateOnApply:false writes compile once and return the new errors in validationResult; rule stated in plan-design Tool authoring rules; ReportModeWriteTests (in WriteFailureToolTests.cs); Member got no flag (revisit only if leaf-first ordering still bites); report mode stays parked in the idea doc; commit subject: feat: validateOnApply:false writes return the errors they leave

## Compile gate misses a repeated identical error - resolved (2026-12-25)

Compile gate misses a repeated identical error (2026-12-23) - `ValidationEngine.cs:262,:373` keeps the baseline as a set of `Id|Message|Path`, so once a file holds an error an identical second one passes the strict gate (also after any `validateOnApply:false` write); decided 2026-12-23 (owner): fix by counting per key; check: a write adding a second identical error is refused; effort S

Evidence: ValidationEngine counts baseline errors per Id|Message|Path; ValidationEngineTests (second identical error refused, moved error passes, one of two removed passes); commit subject: fix: count baseline diagnostics per key in the compile gate

## Phase 6e: the rest of Common - resolved (2026-12-25)

Phase 6e: the rest of `Common` (2026-12-20) - approved plan, 11 steps, Batched, after `plan_query_kind_result_shapes`; hint types, tool attributes, error policy and telemetry move up, `ToolEnums.cs` is split to its real homes, `FailureRouter` and `ToolGraph` go, no file stays in the root namespace; four interim groups stay in `Common` with reasons; effort L - [plan](plans/closed/plan_common_phase6e_rest_of_common.md), [roadmap](plans/plan_roadmap_layering_and_project_splits.md)

Evidence: 9f8ad2291..7c6151e13, aef4f0520; 22 test projects with 0 failures after Step 10; 128 tool names unchanged on build 7c6151e13; plan plans/closed/plan_common_phase6e_rest_of_common.md; leftovers in the TODO.md item "Common leftovers after Phase 6"

## Result taxonomy stage 4: Query kind (Core, Basic, Git and BuildTest projects) - resolved (2026-12-25)

Result taxonomy stage 4: Query kind for engine bare collections, primitives and tuples (2026-12-24) - approved plan for the Core, Basic, Git and BuildTest projects (49 baseline lines), 15 steps, Batched; before stage 5; effort L - [plan](plans/closed/plan_query_kind_result_shapes.md), [design](design/design_result_taxonomy.md)

Evidence: 9b506468b..c083eeac5; LayerReturnShapeRatchetTests, no line of these projects left; three output shapes checked live; plans/closed/plan_query_kind_result_shapes.md. The Advanced and Analysis lines stay until an area is touched.

## PWM after P7: the test double runs the real workspace manager - resolved (2026-12-25)

PWM after P7: the test double runs the real workspace manager (2026-12-22) - approved plan, 3 sequential steps, Batched; start after `plan_toolset_legacy_flag_removal` is closed (both edit `Tests.Server`); effort L - [plan](plans/plan_pwm_test_double_real_hub.md), [proposal](proposals/proposal_pwm_composition_facade.md)

Evidence: 6691c96f2, 2af624746, 04206cc80; FakeWorkspaceManagerFileSystemTests, WorkspaceDiskAccessRatchetTests; 23 test projects 0 failed; plans/closed/plan_pwm_test_double_real_hub.md

## Snippet refusal text still orders the caller - resolved (2026-12-25)

Snippet refusal text still orders the caller (2026-12-24) - reword `AmbiguityAdvice`, its two lead-ins and the tool-call-markup diagnosis as facts and options, keep the selector names (the caller needs them for the retry), and delete both `TODO` markers in `SnippetErrorFormatter.cs`; effort S

Evidence: this commit: AmbiguityAdvice, both lead-ins and the tool-call-markup diagnosis are facts, both TODO markers removed; the tie note is an INBOX line; plan side_channel_batch_2026_12_25

## Git hunks and worktree-add notes carry advice - resolved (2026-12-25)

Git hunks and worktree-add notes carry advice (2026-11-30) - move the advice text into `GitHintRenderer`; the other notes are narration and stay; `AppliedChangeSummary.Note` stays with roadmap D-Q54; effort S - [done plan](plans/closed/plan_typed_response_hints_slot.md)

Evidence: this commit: hunk, worktree, tag and revert advice moved to hints or cut; the hunks hint carries hunkIds and hunkFingerprint; plan side_channel_batch_2026_12_25

## Tool-surface controller stage G, P4: legacy flags removed - resolved (2026-12-25)

Tool-surface controller stage G, P4 (2026-12-01) - remove the legacy tool-surface flags; plan approved 2026-12-23 (12 steps, Batched; not beside the service-tests move plan); effort L - [plan](plans/closed/plan_toolset_legacy_flag_removal.md), [proposal](proposals/proposal_json_toolset_definitions.md)

Evidence: b7bfc5d08, ca62a37d9, 57cfc191d, 4e8d2eaf2, 42c455de7, b1fc36ddc, 35997732d, c1f396e68, a06ec810a, 5af28714b, 5b72d281f, 9ce37aca2; 12 test projects 0 failed at 9ce37aca2

## Class-split pilot follow-up (metrics) - resolved (2026-12-25)

Class-split pilot follow-up (2026-12-18): owner exports Visual Studio code metrics and compares them with `RoslynSentinel-ScratchDir/CodeMetrics/2026-12-18.csv` (rows named in Step 15), then records the deltas in the finding; steps 1-14 are implemented, effort S - [plan](plans/closed/plan_class_split_pilot_small_engines.md), [finding](findings/finding_class_split_candidates_from_code_metrics.md)

Evidence: The owner's export 2026-12-25_v1.csv was compared with 2026-12-18.csv; the deltas are in findings/finding_class_split_candidates_from_code_metrics.md ("Metrics deltas"). Hot methods improved, only the feature move-out (item C) made its class smaller. plan_class_split_pilot_small_engines is closed.

## Session test-run policy, Step 7 measurement - resolved (2026-12-25)

Session test-run policy, Step 7 measurement, due 2026-12-26 (2026-12-12) - Steps 1-6 are done (policy, script defaults, hygiene check, `enforce-test-scope` hook); count unapproved solution-wide runs against the baseline in the plan; effort S - [plan](plans/closed/plan_session_test_run_policy.md)

Evidence: Outcome HELD, measured 2026-12-25 for the window from 2026-12-13T02:21Z: 0 unapproved solution-wide unfiltered RunTest calls (baseline 10), 2 refusals, 0 approvals, 1 non-nightly all-project worktree run (baseline about 66).

## Remove the dead external-drift session halt - resolved (2026-12-25)

Remove the dead external-drift session halt (2026-11-15) - nothing set `_sessionHalted`, harmless dead code (the field no longer exists in PWM source as of 2026-12-20, so the code TODO is gone; only a test name still mentions it); unpark when it misleads a reader or blocks a change to its callers - [plan](plans/closed/plan_tool_experience_journal_fixes.md)

Evidence: Obsolete: _sessionHalted no longer exists; the remaining SessionHaltedException is the live unrecoverable breaker (WriteChokepoint.ThrowIfHalted).

## Snippet not-found wording leftovers - resolved (2026-12-25)

Snippet not-found wording leftovers (2026-11-02) - left after the snippet-matching rewrite: `contextSnippet` deprecation tracking; the NearMissList hint shows at most 3 candidates (`SymbolNavigationEngine.cs:2192`); the `ExtractMethodSafeAsync` not-found site has no test; `RealProjectPatternTests` asserts only the message prefix, not the node kind found; the "position resolved but wrong node kind" labeling sweep (Category B) in the remaining engines such as `MappingEngine` and `MsToolAugmentEngine`; not re-verified 2026-12-24, carried over from the doc cleanup - [finding](findings/closed/finding_snippet_notfound_wording_confusion_audit.md)

Evidence: Todo review 2026-12-25: ambiguity refusals replaced the deprecation tracking; the 3-candidate cap is deliberate and shows "+N more" (its NOTE is in the TODO.md entry "NOTE comments for leave-as-is decisions"); the Category B sweep is done (SnippetNodeKindError.Describe); only a nearly unreachable ExtractMethodSafeAsync site has no test.

## SymbolRelationshipService includeTests notes are text only - resolved (2026-12-25)

`SymbolRelationshipService` includeTests notes are text only (2026-12-23) - `DroppedTestHitsNote` and `HiddenTestHitsHint` become a typed `RetryInputsHint` as `HiddenFamilyFacts` does; `PreviewRenameImpact`'s hint stays (intentional, commented); check: with includeTests false the response carries the retry input; effort S - [triage](findings/finding_inbox_triage_2026-12-23.md)

Evidence: 271576613 (payload pruning step 9): the includeTests retry is a typed RetryInputsHint; the remaining note text carries counts only.

## Refresh docs/known-long-message-pins.txt - resolved (2026-12-25)

Refresh `docs/known-long-message-pins.txt` (2026-12-23) - run `MessageTextRatchetTests` with `ROSLYNSENTINEL_UPDATE_LONG_MESSAGE_BASELINE=1`; check: the diff shows only decreases; effort S - [triage](findings/finding_inbox_triage_2026-12-23.md)

Evidence: 4d755ea69 lowered the baseline to the measured counts (2801 to 2763), decreases only.

## Nightly red: 3 CompilerErrorLookupHelperTests - resolved (2026-12-25)

Nightly red: 3 `CompilerErrorLookupHelperTests` (2026-12-23) - the CS0101 "declared twice" hint sees one location of a merged duplicate type (`SymbolNavigationEngine.cs:341` keeps the first only); give the helper every declaring location and flatten that `foreach`; check: the three tests pass; effort S - [triage](findings/finding_inbox_triage_2026-12-23.md)

Evidence: 0cc8869ff (LocateSymbolAsync everyDeclaration, used by the CS0101/CS0102 hint); nightly 2026-12-24 at 040d890e4: 0 failed.

## Phase 6f: SubAgent feature into `Services.SubAgent` / `Tools.SubAgent` - resolved (2026-12-25)

Phase 6f: SubAgent feature into `Services.SubAgent` / `Tools.SubAgent` (AgentLoop layering, 2026-12-13) - approved 2026-12-24, 8 steps; starts after the service-tests and legacy-flag-removal plans land; effort L - [plan](plans/closed/plan_subagent_layering_phase6f.md), [issue](issues/closed/issue_agentloop_layering.md)

Evidence: 89f808886..0a1469061 - 8 steps done, plan plans/closed/plan_subagent_layering_phase6f.md; full run of 14 projects 0 failed, live SubAgent and SubAgentEval calls work

## `otherData` and payload pruning - resolved (2026-12-25)

`otherData` and payload pruning (2026-12-24) - 13 steps: delete repeated text and dead members, move next-call advice to `hints`, `FileResolved` on view results, `SIGNAL-GAP` markers become plain comments; run after Phase 6c, the service-test move, result taxonomy stage 3 and the apply-changes outcome plan; effort L - [plan](plans/closed/plan_otherdata_payload_pruning.md)

Evidence: 44baccf90 - 13 steps done, plan plans/closed/plan_otherdata_payload_pruning.md; full suite of 25 projects 0 failed

## Service tests still outside Tests.Services.* - resolved (2026-12-24)

Follow-up to tool boundary plan 4: service tests still outside `Tests.Services.*` (2026-12-20) - the 11 `GitService`-only files in `Tests.Git` (273 tests) come later (owner), and after the codemod retarget (2026-12-21) 27 test files (recounted 2026-12-23; 13 of them test the tool layer and stay) in `Tests.Tools.Basic`, `Tests.Tools.Advanced` and `Tests.Asyncify` still name a tool class, so plan 4's wider goal and Phase 5.2b stay open; service tests also stay in `Tests.Git.ProcessState`, `Tests.Tools.Basic.BuildRunTest` and `RoslynSentinel.Tests`; the move plan was approved 2026-12-23 (21e10b898) and runs after the Phase 6c hub-families move; effort L - [plan](plans/closed/plan_service_tests_into_service_projects.md), [earlier plan](plans/closed/plan_tool_tests_to_services.md)

Evidence: same plan as the 5.2b entry (9e3066b84..0034d9675); Tests.Git, Tests.Git.ProcessState and BuildRunTest stay as they are (owner, 2026-12-23), the rest is held by ServiceTestPlacementRatchetTests

## Roadmap Phase 5.2b: service tests are in the service test projects - resolved (2026-12-24)

Roadmap Phase 5.2b: service tests move into the `*Service` test projects (2026-12-23) - 15 test-only steps, adds `Tests.Tools.Experimental` and a placement ratchet; effort M - [plan](plans/closed/plan_service_tests_into_service_projects.md)

Evidence: 9e3066b84..0034d9675; 13 test projects plus Tests.Common with 0 failures, no test lost

## Tests assert on DTOs and ResultError, TestCall retires - resolved (2026-12-24)

Follow-up to tool boundary plan 4: tests read DTOs and `ResultError`, `TestCall` retires (2026-12-20) - script rewrite of about three quarters of the sites, hand edits for the rest; runs after the queued plans named in its Execution rules; effort L - [plan](plans/closed/plan_tests_assert_dtos_testcall_retires.md)

Evidence: e477c813c..c8a697b43; 14 test projects with 0 failures, counts equal the baseline; no TestCall reference left in code

## TODO-marker review: the owner-decision markers are settled - resolved (2026-12-24)

TODO-marker review: settle the owner-decision markers from the overnight run (2026-12-24) - 7 steps (notes and deletions, three refusals, outline and retry fixes, batch cancellation, `Type.Member` for `Member`); not beside the apply-changes outcome plan; the typed-facts group stays with the `otherData` plan; effort M - [plan](plans/closed/plan_todo_marker_owner_decisions.md), [finding](findings/finding_todo_markers_overnight_review_2026-12-23.md)

Evidence: 189dbea36, e43d6b250, 268ba20cb, d90a6582d, a4e502099, 25ce8f856, 0ff56354b; 17 and 14 test projects with 0 failures; closing marker check clean

## ApplyChangesResult outcome redesign: a failed or partial write throws - resolved (2026-12-24)

`ApplyChangesResult` outcome redesign (2026-12-24) - a failed or partial write throws and a returned result means success, 27 steps; caller-declared batch intent is a follow-up (INBOX); effort L - [plan](plans/closed/plan_apply_changes_result_outcome.md)

Evidence: 30296bdff..1e8a4a635 (27 steps); 18 test projects with 0 failures; live write check on the new build

## Result taxonomy stage 3, plan 1 of 2: IOperationSuccess, and a red Build or RunTest throws - resolved (2026-12-24)

Result taxonomy stage 3, plan 1 of 2: `IOperationSuccess` replaces `IOperationResult`, and a red Build or RunTest throws (2026-12-24) - 13 steps, Steps 1 and 4 done (e3fe0f663); `IOperationResult` becomes `[Obsolete]` as the migration tracker; effort L - [plan](plans/closed/plan_operation_success_contract.md)

Evidence: e3fe0f663, 0d142cca3..9914abee9; live check on 9914abee9: a red Build returns isError true, errorData.errorCode BuildFailed and its rows in successData.errors; 55 IOperationResult implementers left, counted by OperationResultCodeSweepTests

## Result taxonomy stage 3, plan 2 of 2: named result DTOs implement IOperationSuccess - resolved (2026-12-24)

Result taxonomy stage 3, plan 2 of 2: named result DTOs of the Core and Basic projects implement `IOperationSuccess` (2026-12-24) - 10 steps, 47 methods; can start now; effort L - [plan](plans/closed/plan_result_root_on_named_dtos.md)

Evidence: 1623bf1c8..3eda420ec; both return-shape baselines hold no named-no-root line of Engines.Basic, Services.Core or Services.Basic, and one accepted line of Engines.Core (cleared by plan_apply_changes_result_outcome Step 23)

## Phase 6c: movable part of the Common hub families - resolved (2026-12-24)

Phase 6c: move the movable part of the `Common` hub families (2026-12-20) - 59 of 121 files move (52 to `Engines.Core`, 7 to the service projects), 52 stay and get a ratchet baseline naming what holds each; effort M - [plan](plans/closed/plan_common_phase6c_hub_families_move.md)

Evidence: d25d01dc4..172c204988; 59 of 123 files moved, 64 stay under a ratchet (docs/known-common-hub-stayers.txt); Common 265 -> 206 files

## PWM drift, status and candidate finding moved off the manager - resolved (2026-12-24)

PWM: move drift tracking, status reporting and candidate finding off the manager and mark the views (2026-12-23); effort M - [plan](plans/closed/plan_pwm_extract_drift_status_candidates.md)

Evidence: d05bc0c63..b63786f16; plans/closed/plan_pwm_extract_drift_status_candidates.md

## RetargetForwarderCallers reported retargeted calls as unresolved - resolved (2026-12-24)

`RetargetForwarderCallers` listed 75 unresolved sites after a successful apply (2026-12-24) - reference search cascades through a type implementing two interfaces that declare the same method; one shared filter now drops calls that never reach the forwarder; also fixups on cast receivers, `IgnoredFixupKey` on refused rows, and `[Obsolete]` text naming the exposing property; effort M - [blocker](blockers/closed/blocking_error_retargetforwardercallers_reports_retargeted_calls_as_unresolved.md)

Evidence: 96aa381a7; the original dry run on fa81e2289 went from 75 unresolved to 0

## Result taxonomy stage 2: return-shape ratchets - resolved (2026-12-24)

Result taxonomy stage 2: return-shape ratchets for the engine and service layers (2026-12-24) - two reflection ratchets in `Tests.Server` with generated baselines that may only shrink (about 232 engine and 99 service methods do not return an `IOperationResult` type today); test code and docs only; result taxonomy stages 3 to 5 (not designed) follow it; effort M - [plan](plans/closed/plan_result_return_shape_ratchets.md), [design](design/design_result_taxonomy.md)

Evidence: 76a90b9cc, ad72d294a, 4373e62f4, 2ef5cb951, 92de8328d, 6a51e9543; Tests.Server 2269 passed, 0 failed

## PersistentWorkspaceManager split follow-ups F1-F4, F6, F7 - resolved (2026-12-23)

PersistentWorkspaceManager split follow-ups F1-F4, F6, F7 (2026-11-30) - NOT DESIGNED as runs; PWM is 745 lines on 2026-12-23 (`Engines.Core.Workspace`); F1 is DONE and the state-helpers part of F6 is DONE (PWM P4, 2026-12-21: `FileBaseline`, `DriftList`, `PendingFoldQueue`, `WorkspaceLoadTracker`, `PathKeys`); F2 is done (`DebouncedFileWatcher`), F6 is partly done (`WorkspaceKernel`, `ReloadCoordinator` and `SolutionLoader` own the load errors and debounce state; `_failedChangesCache` is a P7 holder); F5 is done (cf7142aed, `_compilationCache` removed); F3 folded into the P7 plan (closed 2026-12-23), F4's `AllowExactRestoreWhenWorkspaceStale` const was removed in 87eafab3b (P7 Step 5), F7 (partial files, goal about 1,450 lines) stays here; F4's dead `_sessionHalted` latch no longer exists in PWM source (see the parked "Remove the dead external-drift session halt" entry); the designs are in the closed split plan and overlap the composition-facade proposal; each needs its own plan-design; effort DS - [plan](plans/closed/plan_split_persistent_workspace_manager.md), [proposal](proposals/proposal_pwm_composition_facade.md)

Evidence: todo review 2026-12-23: split follow-ups done or obsolete - F1/F6 by PWM P3-P6, F2 DebouncedFileWatcher, F3 by the P7 plan, F4 names absent from production source, F5 cf7142aed, F7 replaced by P6/P7 helpers (proposal mapping table); remaining PWM work is the "PWM after P7" entry.

## ChangeNamespace overlapping mappings - resolved (2026-12-23)

`ChangeNamespace` overlapping mappings (2026-12-23) - a file and its containing folder in one mapping set are refused with a cause but no verified one-call retry (`ChangeNamespaceEngine.cs` `PlanAsync`); add the retry or a test; effort S - [triage](findings/finding_inbox_triage_2026-12-23.md)

Evidence: refusal names the file and cause (ChangeNamespaceEngine.cs:82-86), covered by PlanAsync_Mappings_FileAndFolderHoldingIt_RefusesAsync

## Phase 6d: result delivery and tool-surface types out of Common - resolved (2026-12-23)

Phase 6d: move result delivery and tool-surface types out of `Common` (2026-12-20) - approved 2026-12-23, ten steps, batched; runs before Phase 6c; effort L - [plan](plans/closed/plan_common_phase6d_delivery_move.md)

Evidence: 8784fa872..67c363da4; plan_common_phase6d_delivery_move IMPLEMENTED (plans/closed/)

## Doc cleanup, second pass: 31 close-only docs moved to closed/ - resolved (2026-12-24)

The owner asked (2026-12-23) to close the docs the open-doc table marked "close only": nothing was left in them but a Status fix and a move. Each moved doc's Status line names its evidence (earlier status kept below it); inbound links and ten path mentions in code comments, hooks and config were repointed.

- Plans: plan_implementer_lanes_tiers_and_tool_gap_reporting (committed; tier table out of date), plan_full_suite_nightly_and_tail_shard (SUPERSEDED by plan_cut_test_git_spawns_with_template_repos; leftovers stay in "Full-run speed").
- Proposals: edit_snippets_batch_only_ab_test (owner kept EditSnippets 2026-11-23), first_person_turn_injection (SUPERSEDED), instance_move_preview_position_map_classification, unify_autostage_return_shape (built), journal_digest_followup_decisions (decision record), playbook_runner (phase 1 done; phase 2 parked with no TODO line), splitfacademember_tool (not pursued).
- Ideas: thin_tool_tests_move_down, modifyenum_error_should_surface_implied_removals (SUPERSEDED), read_tool_metadata_envelope_followups (owner ruling D4), tool_attribution (premise gone).
- Findings: ambiguous_refusals_in_practice_and_widening_coverage, overnight_token_path_slips (measurements done, follow-ups tracked), anonymous_and_untyped_return_shapes, applydiff_escape_sequence_and_linecount_header, batch_edit_errors_lose_tool_exception_code, battery_basic_slow_test_classification, build_quickbuild_spurious_error_cascade, constructorparameter_methodsignature_no_retype_operation, lookups_pick_wrong_target_on_first_match_or_fallback, matchstrictness_internal_param_evaluation, member_view_signature_truncated_at_attribute_line, modeleval_first_slice_rework_cold_read, multifile_signature_change_sequencing_friction, recorded_ambiguous_results_are_mostly_overloads, result_pipeline_accreted_wire_concerns, snippet_notfound_wording_confusion_audit, test_suite_degradation_under_load (fixed by b46a9c7b2), write_capable_symbol_picks_remaining.

Evidence: each moved doc's Status line. Their leftovers (playbook runner phase 2, implementer-lanes hook gaps, snippet not-found wording) became TODO.md P3 lines on 2026-12-24.

## Doc cleanup: 35 finished docs moved to closed/ - resolved (2026-12-23)

A read-only review of every top-level plan, proposal, idea, finding and blocker (2026-12-23) found docs that were finished, superseded or dropped but still sat at the top level. None had an open TODO.md line of its own; inbound links were repointed.

- Plans: plan_ambiguity_selected_hash (SUPERSEDED), plan_parameter_rename (IMPLEMENTED, afc093fd6), plan_agent_tooling_hooks_and_small_ergonomics (Steps 8-9 built by plan_read_block_http_launcher_retention_fileinfo).
- Proposals: extract_class_with_forwarding_members_tool, get_file_outline_nesting_filters_signatures, marshaller_owns_echo_and_stamps, roslyn_features_host_adapter, typed_response_pipeline_wire_writer, worktree_location_check (all already IMPLEMENTED or CLOSED); member_accepts_multiple_declarations, mcpserverstatus_single_view_parameter, type_consumers_placement_tool, batch_modifier_tools, create_project_register_own_writes, internal_whitespace_tolerance_contract_for_snippet_helpers (built; Status lines corrected); retarget_forwarder_callers_extension (SUPERSEDED by the scripted codemod).
- Findings: getdiagnostics_ignores_diagnostic_suppressors, inbox_triage_2026-12-18, modeleval_first_slice_scenarios_grade_beyond_their_prompts, type_consumers_live_acceptance_retargeting_and_audit_agreement (already FIXED); core_change_cost_causes_and_non_split_remedies, hand_kept_tool_classification_lists (closed in this file earlier); compile_gate_rejection_omits_source_line (fixed in code), nochange_producer_classification (its plan closed 2026-12-13), implement_plan_midrun_questions_planning_gaps (committed in d2c917459).
- Ideas: background_compilation_warmup, explicit_intent_selection_helpers, slip_first_scenarios (IMPLEMENTED); peer_shared_holds_file, split_git_read_write_tools, editlines_and_anchor_attributes (dropped by the owner); haiku55_implementer_tier_limit_evals (tier raised without the evals).
- Blockers: blocking_error_no_tool_renames_a_parameter (FIXED 2026-12-10), blocking_error_replacesnippet_schema_invites_anchor_only_edits (every listed defect fixed in current code), blocking_error_movemember_no_retype_tool_for_di_chain_call_sites (blocked work finished another way; retype stays PARKED in TODO.md).

Evidence: each moved doc's Status line names its evidence; review report kept outside the repo. Left open on purpose: docs with owner calls or leftover steps (for example plan_shared_symbol_resolver_refuses_wrong_targets, plan_unknown_parameter_rejection_reduction, blocking_error_movemember_fieldmap_cross_project_same_type pending its live dry run) and proposal_instance_move_preview_position_map_classification (three `.cs` comments cite its path).

## Batch namespace tool (mappings form, matchFolder multi-target, shadowing per group) - resolved (2026-12-23)

TOOL-GAP: no batch namespace tool (2026-12-01) - ChangeNamespace takes one file or folder and one namespace per call (`ChangeNamespaceEngine.cs` `PlanMovesAsync`, refusal at about :140, refuses more than one target); add `mappings: [{path, namespace}]` as a fourth form with one build check and one undo handle, and lift the `matchFolder` multi-target refusal in the same change (the core set overload already handles several targets, `ShadowingFactsAsync` needs a per-target loop; finishes the deferred D7, owner 2026-12-19); includes the leftover of tidying moved-file namespaces to match folders; check first against MoveFile's per-file update namespaces (221a9cb7a); effort M

Evidence: punchlist item 7; ChangeNamespaceEngineTests, ChangeNamespaceToolTests Mappings_*

## Advanced wrappers record Added EditEffect - resolved (2026-12-23)

Adding edits through the Advanced wrappers record no Added `EditEffect` (2026-12-14) - `ConvertAnonymousToNamed`, `IntroduceParameterObject`, `IntroduceSymbol`, `SyncInterface`, `GenerateMapping`; the marker is a NOTE (not a `TODO:`) at `AdvancedRefactoringService.cs:63` in `ValidateAndApplyAsync`; check the planned edit-effects retirement (`SolutionLoader.cs:188` TODO) before starting; effort S

Evidence: punchlist item 9; AdvancedEditEffectEmitterTests, GenerateMappingEditEffectTests (IntroduceSymbol parameter/local left, code TODO)

## MoveMember with a staying private helper - resolved (2026-12-23)

TOOL-GAP: `MoveMember` cannot move methods into an existing class in another project when they call a private helper that stays behind (2026-12-11) - refused although the target had its own matching `SetSource`; hit splitting test files, worked around with `MoveFile` copyAndObsolete + `ReplaceRange`; `MemberMoveEngine.cs` `RequireNoUnmovedDependencies` (sibling binding, about :1008) binds a staying sibling to the target only for fields, not methods: bind a staying static helper to the target's matching member when signature and body are equivalent (a signature-only match could silently change behaviour); the same refusal reported a same-name field of the same type from a referenced project as 'incompatible' (`fieldMap` IWorkspaceManager, 2026-12-19 and 2026-12-20 probes); effort M

Evidence: punchlist item 8; MoveMemberCallBindingTests (staying helper cases)

## Wrong or stale tool and test text - resolved (2026-12-23)

Wrong or stale tool and test text (2026-12-15) - `ReplaceRange` description says "Compile-checked before writing", untrue for a new file in no project (`WorkspaceTools.cs:132`, `ValidationEngine.cs:196-199`; text pinned at `EditArmToolSurfaceTests.cs:214` and in `_catalog.json` goldens, goldens not yet checked); test comments citing the old `PersistentWorkspaceManager.cs:2891` (now `BuildUnobservedTargetFinding`, `Engines.Core.Workspace/PersistentWorkspaceManager.cs:1536`): `CreateFileDeleteFileTests.cs:1059/1083/1256`, and `UndoChangeTests.cs:183,240` cite the old Common path; `StaleReadWriteToolsTests:270` no longer cites it; effort S

Evidence: 0a9af8cd; ReplaceRange description now "Compile-checked before writing, except .cs files in no project." (goldens regenerated, EditArmToolSurfaceTests updated; Harness 103/103, ModelEval 51/51, Tests.Server budget+ratchet green; claude-lean budget 56515 met exactly). Test comments cite WriteChokepoint.BuildUnobservedTargetFinding by name. UndoChangeTests:183 dropped the stale Common path; :240 and StaleReadWriteToolsTests:270 were not stale.

## `MoveType` drops plain `//` comments above a moved type - resolved (2026-12-23)

`MoveType` drops plain `//` comments above a moved type; `ChangeNamespace` leaves a redundant `using` of the file's own namespace for non-moving files (2026-12-14) - doc comments are kept (test at `BasicRefactoringEngine.cs:271`); probe both with a read-only dry run first (the `MoveFile` redundant-using claim is unverified; the `ChangeNamespaceEngine.cs:170` code TODO cited earlier does not exist); effort M

Evidence: 80ee3704 (SplitFileRewriter keeps the contiguous // block directly above the type; tests MoveTypeToFile_KeepsAdjacentPlainCommentBlock, _DropsDetachedPlainComment, _DropsRegionDirective). ChangeNamespace half does NOT reproduce: ChangeNamespaceEngineTests.Change_CallerAlreadyInTheNewNamespace_GetsNoSelfUsing already pins no self-using for non-moving files in the new namespace (37/37 ChangeNamespaceEngineTests pass). The MoveFile redundant-using variant was never verified and is not claimed here.

## Hand-built `ResultError` sites flatten errors - resolved (2026-12-23)

Hand-built `ResultError` sites flatten errors (2026-12-14) - `MigrationScanSummary` already forwards the inner `FlagPhase` facts (`IHasFacts`, `MigrationEnvelope.cs:48-70`); left: the hand-built `ResultError` and re-wrap sites (`AsyncifyService.cs:322`, `IntelligenceService.cs:138`, `AdvancedRefactoringService.cs:216`, `SubAgentModelRun.cs:37-135`, plus Build/RunTest and `ScanTools` sites still to locate), no typed per-item failure (owner 2026-12-18); effort S - [finding](findings/finding_per_area_data_carrier_variants.md)

Evidence: 833b4e5e (AdvancedRefactoringService IntroduceSymbol constant branch now copies constResult.Facts; owner ruling 2026-12-18: fix only the one real loss). AsyncifyService already copies Facts (applyResult.Facts, line 315). SubAgentModelRun sites are by-design message-only validation errors. Build/RunTest and ScanTools sites no longer exist. Tools.Experimental CodeTransformTools sites are argument-required refusals (low tier). No dedicated test: ExtractConstantSafeAsync error path with Facts is not cheaply reachable; IntroduceInlineTests and BatteryTwentyFourTests pass.

## `Search` lists a partial type once - resolved (2026-12-23)

`Search` lists a partial type once (2026-12-14) - `SymbolNavigationEngine.cs:297-345` emits one candidate row per `symbol.Locations` entry, so a type partial over 7 files lists 7 rows (the largest refusals, 11.6k-14.0k chars, 55% with no retry); fold the locations of one symbol into one candidate, same-name different symbols still list; acceptance: a lookup of a 3-file partial returns one candidate; the `GetMethodSource` overload refusal stays as is (owner 2026-12-18); effort S - [finding](findings/closed/finding_ambiguous_refusals_in_practice_and_widening_coverage.md)

Evidence: 74135dd1; SymbolNavigationEngineTests LocateSymbol_PartialTypeOverThreeFiles_ReturnsOneCandidate, TwoDistinctSameNameTypes_ReturnsTwoCandidates, scoped-file test

## `Invoke-WorktreeTests.ps1` stalls on a leftover Roslyn build host - resolved (2026-12-23)

`Invoke-WorktreeTests.ps1` stalls on a leftover Roslyn build host (2026-12-19) - a filtered run of 7c693125 sat about 25 minutes after `Tests.Services.Basic` had written its trx: its `Microsoft.CodeAnalysis.Workspaces.MSBuild.BuildHost.dll` process was still alive (no CPU) and that project's log was empty; the pipe-hold hypothesis does not fit (the script redirects to files, `scripts/Invoke-WorktreeTests.ps1:432-436`); decided 2026-12-23: give the `Wait-Process` a per-project time limit that kills the process tree (code TODO at `Invoke-WorktreeTests.ps1:294`); effort S

Evidence: New -ProcessTimeLimitMinutes (default 30) via Wait-ProcessLimited on the ratchet, parallel and sequential branches kills the process tree; a project killed after its trx counts by the trx with a summary note, without a trx it fails; scratch repro killed a hung child at 3s and left a quick one alone; code TODO removed

## Raise the implementer tier one step - resolved (2026-12-23)

Raise the implementer tier one step (2026-12-01) - owner 2026-12-19: no pattern of significant errors in the December runs of `.claude/journal/implementer-ledger.md`, so raise the `.claude/implementer-tiers.json` depth cap one tier now (tier 1 -> 2; confirm the index base in plan_implementer_lanes_tiers_and_tool_gap_reporting.md first; sweep is already at its top entry) instead of running the replay ladder, and add to the `dispatch-implementer` skill that the dispatcher watches for struggles and failures and reports them; the worktree replay stays dropped unless monitoring shows a pattern; effort S - [idea](ideas/closed/idea_haiku55_implementer_tier_limit_evals.md)

Evidence: implementer-tiers.json depth.tier 2 (D2); dispatch-implementer SKILL names D2/T2 and dispatcher reporting of struggles

## Cut the MCP SDK dependency below Tools.* and add layering ratchets R1-R3 - resolved (2026-12-23)

Cut the MCP SDK dependency below `Tools.*` and add layering ratchets R1-R3 (2026-12-23) - code done 2026-12-23 (Steps 1-7), awaiting close-out; separate from 6d; effort L - [plan](plans/closed/plan_sdk_free_below_tools.md)

Evidence: 96301027a, cd78511fd, e25eb6be9, e845a581b, 3f0840edb, 6bde697b6, a414b0b6d, e0b7bc9f3, 498920c9c, b4abe294c; plan closed/plan_sdk_free_below_tools.md

## PWM P7 write chokepoint as a pipeline - resolved (2026-12-23)

PWM P7 write chokepoint (2026-12-22) - code landed 2026-12-23 (Steps 1-7, commits 1f96a2629..520971cd91: `WriteChokepoint` guard list by lock phase, edit-attribution rules on `EditAttributionState`, ten guard-order pins, own refusal code for the opener conflict; PWM is 746 lines); Step 8 (docs, stub search, plan close) remains, then this entry moves to CLOSED.md; effort L - [plan](plans/closed/plan_pwm_p7_write_chokepoint_pipeline.md)

Evidence: 1f96a2629, 006216df7, 698056e91, c7eb0f893, 87eafab3b, cd51ba16b, 520971cd9, c856669db; plan closed/plan_pwm_p7_write_chokepoint_pipeline.md; PWM 746 lines

## Move the line-ending policy out of Common - resolved (2026-12-23)

Move the line-ending policy out of `Common` (2026-12-20) - left out of Phase 6a; belongs with the hub plan (Phase 6c) - [6a plan](plans/closed/plan_common_phase6a_independent_moves.md)

Evidence: Folded into Phase 6c (LineEndings is one of its families, 9 files) by owner confirmation 2026-12-23; the Phase 6c line now names it.

## Test and build-baseline hygiene - resolved (2026-12-23)

Test and build-baseline hygiene (2026-12-12) - what is left: sub-line 5 only, `Tests.Services.Basic` depends on `Tools.Basic` through `TestEngines.CreateProvider` (needs a DI and support-project split, design); sub-lines 1, 3, 4, 8 done (4598a98bd, f0e8d3482), 7 done (538f94505), 2 and 6 stale; effort S - [finding W18](findings/finding_inbox_triage_2026-12-12.md)

Evidence: Dropped by owner 2026-12-23: sub-line 5 (Tests.Services.Basic depends on Tools.Basic through TestEngines.CreateProvider, Tests.Support.Basic/TestEngines.cs:55-56) accepted as is, cost exceeds benefit; sub-lines 1, 3, 4, 7, 8 done (4598a98bd, f0e8d3482, 538f94505), 2 and 6 stale.

## Paging and single-data shape edges - resolved (2026-12-23)

Paging and single-data shape edges (2026-12-14) - left after 7338894b5: an offload pointer keeps `errorData` nested under single-data (code TODO in SingleDataWireShape.HoistErrorData); effort S - [finding W6](findings/finding_inbox_triage_2026-12-14.md)

Evidence: By design: RoslynSentinel.Server.Advanced/Response/SingleDataWireShape.cs:120 NOTE keeps errorData nested for an offload pointer because it already has a top-level message; low likelihood, no caller hit it (finding W6). Closed by todo-review 2026-12-23.

## Core change-cost causes - resolved (2026-12-23)

Core change-cost causes (2026-11-21) - the verification loop and per-site idioms make core changes costly, and the fix is not decided; effort DS - [finding](findings/closed/finding_core_change_cost_causes_and_non_split_remedies.md)

Evidence: The four remedy plans are resolved: plan_shorten_verification_loop closed 2026-12-07, plan_test_placement_guardrail_and_shared_test_helpers IMPLEMENTED 2026-11-24, plan_shared_tool_execution_pipeline superseded 2026-12-14, plan_central_engine_throw_and_lookup_helpers superseded 2026-12-20 (built as plan_lookup_helpers_and_advanced_typed_facts). Residual cost unmeasured; closed by todo-review 2026-12-23.

## Filler items listed in the doc cleanup plan - resolved (2026-12-23)

Filler items listed in the doc cleanup plan (2026-12-20) - eight small items from TODO.md, one `implementer-senior` dispatch each, after the approved plans; effort M - [plan](plans/closed/plan_roadmap_phase_0_3_doc_cleanup.md)

Evidence: All eight items are closed in CLOSED.md dated 2026-12-20 (FileNotFound candidates, FailFast as hang, additionalTools check, BulkComment host check, tab state, missing write guards, six member kinds, McpServerStatus view); plan plans/closed/plan_roadmap_phase_0_3_doc_cleanup.md is IMPLEMENTED 2026-12-20. Closed by todo-review 2026-12-23.

## Phase 5.5 workspace slice: workspace-management services and tools into Services.Core/Tools.Core - resolved (2026-12-23)

Phase 5.5 workspace slice: workspace-management services and tools into `Services.Core`/`Tools.Core` (2026-12-22) - four-way split of `WorkspaceProjectManagementService`, `GetWorkspaceHealth` drops `verify`; 8 steps, implementer-senior; after the MoveFile plan; effort M - [plan](plans/closed/plan_services_core_tools_core_workspace.md)

Evidence: 0b37e6b2f, c2887fd13, 7f5fcac7a, 5ddde45a8, 3b3dfc817, 74d0836f9, 606f06cc2, 0c14c8c35, 5e0fa8f3f, a3fa1c9da, fccdfcee9; MoveMember fieldMap fix 5f6a02510; plan closed/plan_services_core_tools_core_workspace.md

## TODO marker review: stale and fixed markers, INBOX lines closed (2026-12-23)

- 2026-12-19 21:00 CS1501/CS7036 batch hint names another tool's batchEdits parameter: FIXED, Options reworded to tool-neutral text (T85; T84 escaped-quote wording also reworded).
- 2026-12-20 04:37 SIGNAL-GAP scoped near-name retry (enum member, constructor parameter, attribute): FIXED, ScopedMessage now returns a RetryTargetHint per candidate (skill todo-markers, T156).
- 2026-12-18 22:58 SIGNAL-GAP other-file ReadTargetHint carries no declaring type: FIXED, the container name is passed (T129).
- 2026-12-19 04:40 / 13:10 / 23:25 SearchRetryProbeTests.ProbeAsync_WithZeroBudget_ReturnsNoRetries flaky under parallel runs: FIXED, ProbeAsync returns early on a zero budget (T167/T168; race diagnosed from reading, unproven).
- 2026-12-19 14:00 Selects != false assertions on candidate rows are vacuous: FIXED, the three assertions removed (T146).
- 2026-12-21 19:00 ToolSurfaceParityTests planstep-default-include comment cites RunnerOptions.Default: FIXED, stale comment block removed (skill todo-markers, T133).
- 2026-12-19 11:00 TestProjectDetector.IsTestProject forwarder: FIXED, all callers repointed to Common.Lookup.TestProjectCheck and the forwarder removed (skill todo-markers, T89).
- 2026-12-19 16:00 Missing-parameter hint renders ListWorkspaceSolutions() without its required workspacePath: FIXED, the hint call now passes workspacePath (skill todo-markers, Server.Advanced batch A).
- 2026-12-20 09:00 ExtractMembersToPartialAsync keeps an unreachable classNode null wrapper and empty return: FIXED, dead check removed (RequireClass throws; skill todo-markers).
- 2026-12-20 09:58 QualityService constructor still took unused antiPatternEngine, codeStyleAnalysisEngine, stackOverflowEngine: FIXED, parameters removed (ChangeSignature; QualityTools' own constructor kept).
- 2026-12-19 14:40 MigrationCandidate flagging decided the attribute class exists by file name only: FIXED, a MigrationCandidateAttribute declared in another document now counts (all three flag variants; tests in Tests.Asyncify).
- 2026-12-19 16:50 Verify-PlanAnchors read InternalsVisibleTo only from the .csproj and skipped the toolset clause for constant tool Names: FIXED, it also reads Directory.Build.props and [assembly: InternalsVisibleTo] attributes, and resolves a constant Name to its literal (scripts/Verify-PlanAnchors.ps1; slice, number and probe rows were handled or remain separate).
- 2026-12-19 17:25 INBOX triage line for Verify-PlanAnchors (doc comment IDs, slice/number rows, then .csproj-only InternalsVisibleTo): FIXED, nothing of it is left open except probe rows (own TODO in the script).
- 2026-12-19 17:32 Verify-PlanAnchors reported a false MISS for a McpToolsetControl tool row (the private playbook server never serves it): FIXED, the row is SKIPped with the playbook refusal as the reason.

## MoveFile set moves: every blocker in one refusal, a namespace per file, movableSubsetOnly - resolved (2026-12-23)

MoveFile set moves: every blocker in one refusal, a namespace per file, `movableSubsetOnly` (2026-12-22) - enabling plan for Phase 6c/6d; 5 steps, implementer-senior; first in the overnight chain; effort M - [plan](plans/closed/plan_movefile_set_moves.md)

Evidence: c9b93d25b, 7b0d8bbca, 04cdc9390, 34221c2b5, 221a9cb7a; plan closed/plan_movefile_set_moves.md; live dry runs in the 6c and 6d probe records

## PWM P5 kernel-dependent role interfaces - resolved (2026-12-22)

PWM P5: move the five kernel-dependent role interfaces off PersistentWorkspaceManager (2026-12-21) - `IWorkspaceReloadFailureProvider`, `IBackgroundReloadSource`, `IEdgeGateLeaseSource` to `LoadTracking`, `IEditAttributionLedgerProvider`, `IEditEffectIndexProvider` to `EditAttribution`; 13 steps, about 133 test sites rewritten by `RetargetForwarderCallers` (property mode) and about 45 by hand; effort L - [plan](plans/closed/plan_pwm_p5_kernel_dependent_role_interfaces.md)

Evidence: commits b1003b919..d51d2550c; plan_pwm_p5 closed; 488 tests green

## PWM P4 state helpers - resolved (2026-12-21)

- [DONE 2026-12-21, commits 9e79f22e6..e7ed71a3e plus the docs commit; move to CLOSED.md at the next triage] PWM P4 state helpers (2026-12-21) - `DriftList`, `PendingFoldQueue`, `WorkspaceLoadTracker`, `FileBaseline` (moved `_internalChanges` unchanged) and `PathKeys`, keyed by `FilePathWrapper`; 12 steps, Batched; F1 and the state-helpers part of F6 below are done by it; effort L - [plan](plans/closed/plan_pwm_p4_state_helpers.md)

Evidence: 9e79f22e6, 3734e91b2, f2de86996, bfe54033e, 3bf291d25, 441751417, f2ccbeeb1, 8dc53410a, f2e1affd3, 3a44e2f65, e7ed71a3e, 13783bb08; PWM 3395 -> 3187 lines; plan_pwm_p4_state_helpers.md

## Phase 6b: neutral OperationContext below the tool layer and the CallGuards split - resolved (2026-12-21)

Phase 6b: neutral `OperationContext` below the tool layer and the `CallGuards` split (2026-12-20) - runs after Phase 6a is committed - [plan](plans/closed/plan_common_phase6b_operation_context_split.md)

Evidence: IMPLEMENTED 2026-12-21, c75ec765b..2e0694ca8; docs/current/plans/closed/plan_common_phase6b_operation_context_split.md

## Phase 6a: independent moves out of Common - resolved (2026-12-21)

Phase 6a: the independent moves out of `Common` (2026-12-20) - runs before Phase 6b - [plan](plans/closed/plan_common_phase6a_independent_moves.md)

Evidence: IMPLEMENTED 2026-12-21, 0f85758a7..f18b7b910; docs/current/plans/closed/plan_common_phase6a_independent_moves.md

## Phase 5.5 navigation slice into Services.Core and Tools.Core - resolved (2026-12-21)

Phase 5.5 navigation slice into `Services.Core` and `Tools.Core` (2026-12-20) - Part A is runnable now, Part B after tool boundary plan 4 Steps 1-6 - [plan](plans/closed/plan_services_core_tools_core_navigation.md)

Evidence: Part A 788d8dd28..a8b053011, Part B ec9fd79ee..7b67d7fc7

## Retarget the tool-test classes onto services by scripted codemod - resolved (2026-12-21)

Retarget the 25 tool-test classes onto services by scripted codemod (2026-12-20) - replaces the `RetargetForwarderCallers` extension (it failed its own static gate); runs after tool boundary plan 4 Steps 1-3 (Steps 9-10 also need Steps 5-6); needs the owner-approved hook bypass for scripted `.cs` edits - [plan](plans/closed/plan_tool_tests_codemod_retarget.md) - [proposal](proposals/closed/proposal_retarget_forwarder_callers_extension.md)

Evidence: 0c3fc030b..a0c603db3; 152 test files moved to Tests.Services.*; 2780 passing tests before and after the moves

## Tool boundary plan 4, Steps 1-6 - resolved (2026-12-21)

Tool boundary plan 4, Steps 1-6: shared test helpers, service factories, tool-free test files into `Tests.Services.*` and a ratchet (2026-12-20) - runs after the Phase 5 tail and Phase 5.5 Part A, and gates Phase 5.5 Part B and Phase 6d - [plan](plans/closed/plan_tool_tests_to_services.md)

Evidence: c11c5c2d1..9a3739cd1; ServiceTestsNameNoToolClassRatchetTests

## Phase 5 tail: hint-gap reasons - resolved (2026-12-21)

Phase 5 tail: a reason on every hint-gap baseline line, and the CS0618 sweep (2026-12-20) - SIGNAL-GAP lines leave the Phase 5 gate, and the owner reviews the reason groups once before Phase 5 is written as done - [plan](plans/closed/plan_phase5_tail_hint_gap_reasons.md)

Evidence: docs/current/plans/closed/plan_phase5_tail_hint_gap_reasons.md (3a7b3e401..5354128ea); every baseline line carries a reason, no deferred gap left (92 lines), 0 CS0618

## PWM composition facade P3, WorkspaceKernel and lock API - resolved (2026-12-20)

PWM composition facade P3, WorkspaceKernel and lock API (2026-12-20) - plan approved, not started; Step 3 must not run while `plan_common_phase6a_independent_moves` or `plan_common_phase6b_operation_context_split` edits `PersistentWorkspaceManager`; effort M - [plan](plans/closed/plan_pwm_p3_workspace_kernel_and_lock_api.md)

Evidence: 8ed40c4b0, 7456f689b, ac3ced9df, 2e324da64; WorkspaceKernelTests 11/11; Tests.Engines.Core 392, Tests.Common 850, Tests 1328 pass (fast)

## RetargetForwarderCallers rewrote a call to another holder's field - resolved (2026-12-20)

`RetargetForwarderCallers` rewrites a call on one holder to the field planned for another (2026-12-20) - silent wrong write; a plan matches a site only when its receiver is the planned old field, refused sites get `HolderNotSupported` with the planned field in `RelatedNames`; the extension is wanted afterwards (own plan-design session); effort S - [plan](plans/closed/plan_retarget_forwarder_callers_holder_identity_fix.md), [blocker](blockers/closed/blocking_error_retargetforwardercallers_rewrites_call_to_another_holders_field.md)

Evidence: d4ea7a69e, 59ff526ce; tests T1-T6 in ForwarderIntroduceTests and ForwarderDeriveInitializerTests; plans/closed/plan_retarget_forwarder_callers_holder_identity_fix.md

## McpServerStatus single view parameter - resolved (2026-12-20)

McpServerStatus single `view` parameter (2026-11-25) - one `view` enum `status | summary | settings | allSettings`, default `status`; the tool listing views are dropped because plan_playbook_runner moves the listing to `McpToolSearch` (owner 2026-12-19), so run it after that plan; `settings` stays hidden but bound; re-check the schema budget; effort M - [proposal](proposals/closed/proposal_mcpserverstatus_single_view_parameter.md)

Evidence: McpServerStatus takes view = status | summary | settings | allSettings (default status); old settings parameter stays bound but hidden (ParameterRules DeprecatedHidden); goldens regenerated; no budget raise (claude-lean 54351 of 54499); tests ServerStatusSettingsTests, ToolArgumentCaseNormalizationTests (unknown view is InvalidArgument), ParameterSurfaceTests; leftover (non-status views still carry the non-nullable status fields) is a code TODO with an INBOX line

## GetFileOutline/ListAll/Search skip six member kinds - resolved (2026-12-20)

GetFileOutline/ListAll/Search skip event, indexer, operator, conversion, destructor and delegate members (2026-11-29) - `OutlineWalker.ExtractDeclarations` (Engines.Basic/OutlineWalker.cs:43) has no case for the six kinds; add them and the ListAllKind values; no new Search modes; delegate stays out of the type-kind check; claude-lean budget headroom is 200 chars, raise it per convention; effort M

Evidence: OutlineWalker.ExtractDeclarations, OutlineKinds and ListAllKind now cover event, indexer, operator, conversion, destructor and delegate; OutlineMemberKindsTests, OutlineKindsTests; no schema budget raise needed (measured claude-lean 54232 of 54499, headroom 267; the 200-char figure was stale); tool-surface goldens regenerated; leftovers in INBOX (top-level delegate absent from GetFileOutline, overloaded operator/indexer signatures)

## Missing write guards - resolved (2026-12-20)

Missing write guards (2026-12-12) - two gaps left after 3838eb1f7: `replaceInvocation` misses recursion through a helper outside the target type (code TODO at `SemanticReplaceEngine.cs:550`) and `invertBoolean` misses static-init reads through another type (`InvocationReplacer.cs:51`); in-type recursion is already done; effort M - [finding W7](findings/finding_inbox_triage_2026-12-12.md)

Evidence: replaceInvocation helper recursion was already closed (ReachableFromAsync/RecursionPathReason); invertBoolean early static read through another type now refused (SemanticReplaceEngine.FindReadBeforeStaticInitializationAsync follows methods and properties of any source type); SemanticReplaceEngineTests StaticReadBeforeInitialization/AfterInitialization cases

## BulkComment checks the model host before seeding - resolved (2026-12-20)

BulkComment checks the model host before its seed write (2026-12-07) - a dead host today seeds [ContentHash] attributes, then fails every member with the raw exception text and ends AllItemsFailed; reuse the SubAgent pre-run GET /models check (PreconditionNotMet, "model host is unreachable") before SeedContentHashesAsync; no new LlmUnreachable code; effort S - [plan](plans/closed/plan_result_envelope_status_rules.md) Q24

Evidence: ILlmClient.CheckReadyAsync (default no-op); LmStudioClient lazy model plus real check through shared LlmHostCheck (extracted from SubAgentModelRun, LlamaServerModels moved to Common/Llm); CommentingService.RunAsync checks before SeedContentHashesAsync (skipped for dryRun, which never calls the model); LlmHostCheckTests, LmStudioClientReadinessTests, BulkCommentHostCheckTests; Tests.Server, Tests.Common, Tests.Engines.Advanced, Tests.Tools.Advanced, Tests.Harness, Tests.Ratchets green

## Tab state keeps the toolset name of a tool - resolved (2026-12-20)

Tab state saves tool names only (2026-12-12) - after a restart `McpServerStatus` reports `ExposedBy` "runtime" for toolset-enabled tools; keep the toolset name in the saved tab state (needs a state-format change; code TODO in `ServerStartupHelpers.ApplyStartupToolsets`, `ServerStartupHelpers.cs:212`, `ServerStatusTools.cs:154`); the `FindCallersAsync`/`FindImplementationsForMemberAsync` test-coverage TODO moves to the code TODO markers entry; effort S - [finding W19](findings/finding_inbox_triage_2026-12-12.md)

Evidence: TabToolsetState.ToolSetByTool (optional, old files load as runtime); saved by the RuntimeNamesChanged path and StopServer keepToolsets; ApplyStartupToolsets restores it through ToolsetService.SetEnabled(restoredToolSets); StartupToolsetRestoreTests (restart keeps ExposedBy toolset:name, old file stays runtime), McpServerStatusToolsetCountTests StopServer_KeepToolsets_SavesToolsetNameForToolsetEnabledTool; Tests.Server, Tests, Tests.Ratchets green

## TestInstanceLauncher unknown additionalTools test and text - resolved (2026-12-20)

`TestInstanceLauncher`: no end-to-end test launches with an unknown `additionalTools` name, and its failure text ("serves only McpServerStatus") is wrong for the `--toolsets` path where the base surface still serves (2026-12-15) - add the test mirroring `TestInstanceLauncherTests.cs:571` and word the text per path; effort S

Evidence: new explicit E2E TestInstanceLauncher_EndToEnd_UnknownAdditionalToolsName_LaunchFailsAndStopsChild (passed by name, asserts InvalidArgument and no tracked instance); the failure text itself was already path-neutral (f0e8d3482), only a code comment said "serves only McpServerStatus": reworded per path

## RunTest host abort text no longer claims a hang - resolved (2026-12-20)

RunTest reports a test host crash (`FailFast`) as "per-test hang timeout" (2026-12-14) - `TestRunEngine.cs:954` says hang for every abort and the marker can name the test before the crashing one; reword neutrally and drop the TODO in `RunTestRerunAdapterProbeTests.HostCrash_AfterAFailure_KeepsTheFailedRowAndPrintsTheAbortText`; effort S

Evidence: TestRunEngine abort Detail reworded neutrally (hang timeout or host crash; last started test may precede the stopping one; names a filtered RunTest retry); stale TODO dropped from RunTestRerunAdapterProbeTests; Tests.Tools.Basic.BuildRunTest full and Tests.Ratchets green

## Candidate facts from FileNotFoundMessage.OutsideSolutionComposed - resolved (2026-12-20)

Emit `Candidate` facts from `FileNotFoundMessage.OutsideSolutionComposed` (2026-12-19) - it lists same-name paths in the text only, so no ReadFile hint follows; add one `FileNotFoundHint(Candidate, path)` per same-name path as `Compose` does (`RoslynSentinel.Common/NotFound/FileNotFoundMessage.cs:108`), also in the `target is null` branch that returns none; update the test that pins `Keys == [OutsideSolution]` (`FileNotFoundMessageTests.cs:143`) and add a `target is null` case; effort S

Evidence: OutsideSolutionComposed emits one FileNotFoundHint(Candidate, path) per same-name path, also with no load target; FileNotFoundMessageTests (updated Keys pin, new no-target case); Tests, Tests.Ratchets, Tests.Server ratchet subset green

## Roadmap Phase 5 area plan 8: remove the Engines.Basic references - resolved (2026-12-20)

Roadmap Phase 5 area plan 8: remove the `Engines.Basic` references (2026-12-20) - approved plan, 27 steps, runs after area plans 6 and 7; effort L - [plan](plans/closed/plan_remove_engines_basic_references.md)

Evidence: 5ab9af486..c77ff6d87 (Step 26 038bdc1ae, Step 27 c77ff6d87); FlavorReferenceRatchetTests

## INBOX: member-view container retry and unused lookup parameters - resolved (2026-12-20)

Closed lines of 2026-12-19 06:55 and 07:50 (member-view container "Did you mean" retry was text with empty facts) and 23:25 (`NameTargetLookup.RequireSingleCore` 'next' and `retryCall` unused).

Evidence: da5c1aff1 (`DeclarationNotFound.Describe` returns one `RetryTargetHint` per candidate; `SymbolNavigationMissTests.MemberView_MisspeltContainer_*` asserts it), ae5d6c68c (parameters removed).

## Central engine throw and lookup helpers (superseded) - resolved (2026-12-20)

Central engine throw and lookup helpers (2026-11-21) - DRAFT plan for engine error kinds and bare "not found." messages, stale against the resolver plans (2026-12-10 note); to be redesigned on the `Engines.Core` lookups under roadmap Phase 5; unpark when that redesign is started - [plan](plans/closed/plan_central_engine_throw_and_lookup_helpers.md)

Evidence: Superseded, never run as written: redesigned and built as area plans 6 and 7. Plan: [plan](plans/closed/plan_central_engine_throw_and_lookup_helpers.md).

## Roadmap Phase 5 area plans 6 and 7: shared lookup helpers and Advanced typed facts - resolved (2026-12-20)

Roadmap Phase 5 area plans 6 and 7: shared lookup helpers and Advanced typed facts (2026-12-20) - approved plan, 42 steps; effort L - [plan](plans/closed/plan_lookup_helpers_and_advanced_typed_facts.md)

Evidence: ae5d6c68c..32c6ee508 (41 steps) plus the close commit (Closes: plan_lookup_helpers_and_advanced_typed_facts). Plan: [plan](plans/closed/plan_lookup_helpers_and_advanced_typed_facts.md).

## Roadmap Phase 0.3: doc hygiene - resolved (2026-12-20)

Close the finished docs, give the untracked docs a TODO line, fix stale anchors and mark Phase 0.3 done in the [roadmap](plans/plan_roadmap_layering_and_project_splits.md).

Evidence: 9bc65f4cc (splitting reference anchors), 9a21b707e (idle-restart and in-memory test tier plans closed), 426b4840e (three proposals closed), 1ee4c615e (TODO lines), fb04ce815 (stale TODO entries), c264de076 (roadmap). Plan: [plan](plans/closed/plan_roadmap_phase_0_3_doc_cleanup.md).

## Red `EnvVarDeclarationGuardTests.Test_Literals_AreDeclared` - resolved (2026-12-20)

Fix red `EnvVarDeclarationGuardTests.Test_Literals_AreDeclared` (2026-12-18) - declare `ROSLYNSENTINEL_UPDATE_TOOL_ENVELOPE_BASELINE` as a test-harness setting in `Tests.Harness/TestHarnessSettings.cs` beside the `UPDATE_TOOL_RETURN_BASELINE` one and regenerate `docs/generated/configuration.md` with `ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1`; the nightly's only failure; effort S

Evidence: `RoslynSentinel.Tests.Harness/TestHarnessSettings.cs` declares `ROSLYNSENTINEL_UPDATE_TOOL_ENVELOPE_BASELINE` (`UpdateToolEnvelopeBaselineSetting`) and `docs/generated/configuration.md` lists it. Checked by search; the test was not run.

## Roadmap Phase 5 area plan 4: move, signature, extraction and rename report typed facts - resolved (2026-12-20)

Roadmap Phase 5 area plan 4: move, signature, extraction and rename report typed facts (2026-12-19) - APPROVED plan, 11 steps, no open question; effort L - [plan](plans/closed/plan_move_signature_rename_typed_facts.md)

Evidence: docs/current/plans/closed/plan_move_signature_rename_typed_facts.md implemented 2026-12-20 (15ae220be..28561a000)

## Phase 5 area plan 5: type files and project structure report typed facts - resolved (2026-12-20)

Roadmap Phase 5 area plan 5: type files and project structure report typed facts (2026-12-19) - APPROVED plan, six steps, no open question; effort M - [plan](plans/closed/plan_type_files_and_project_structure_typed_facts.md)

Evidence: 130c59ca2..819c58e9b, landed a4d74d7de

## ReplaceSnippet deletion doubled the next line indentation - resolved (2026-12-20)

`ReplaceSnippet` deletion with `newContent: ""` can double the next line's indentation and reports success (2026-12-19) - inferred trigger: `oldContent` without leading indentation but with a trailing line break; widen the matched span to the line start on an empty replacement (as `SnippetTokenEquivalence.TryAccept` does), single and batch paths, with a test on the exact text; reproduce first; trace in `blockers/blocking_error_replacesnippet_deletion_doubles_next_line_indent.md`; effort S

Evidence: ad65e01c0; reproduced then fixed, 1301 Snippet/NewContentIndenter/Ratchet tests passed

## Phase 5 area plan 3: member, declaration and semantic edits typed facts - resolved (2026-12-19)

Phase 5 area plan 3: member, declaration and semantic edits report typed facts and typed exceptions (2026-12-19) - approved, 16 steps, batched; run with `/implement-plan` after area plan 2 lands; effort L - [plan](plans/closed/plan_member_and_semantic_edits_typed_facts.md)

Evidence: plan_member_and_semantic_edits_typed_facts, 23400e775..a9e51572d

## Member(remove) counts implementing classes' usages - resolved (2026-12-19)

`Member(remove)` counts usages of implementing classes' members as usages of the interface member (`ISolutionProvider.CurrentSolution`: 195 usages, also with `skipPrecheck`) (2026-12-14) - count only `ReferencedSymbol`s whose `Definition` is the removed symbol, in `MemberEditEngine.RemoveMemberAsync` and `RemoveMemberSetAsync`; effort S

Evidence: b6f8e1e22; MemberRemoveTests, SafeDeleteTargetTests

## Phase 5 area plan 2: edit validation and file edits report typed facts and typed exceptions - resolved (2026-12-19)

Phase 5 area plan 2: edit validation and file edits report typed facts and typed exceptions (2026-12-19) - approved, 16 steps, batched; run with `/implement-plan`; effort L - [plan](plans/closed/plan_edit_validation_and_file_edits_typed_facts.md)

Evidence: plan_edit_validation_and_file_edits_typed_facts implemented (0b6971144..bdde24bff); fast suites of 15 covering test projects at bdde24bff, 0 failed

## Engines.Basic regrouping step 4, second slice: mixed test files - resolved (2026-12-19)

Engines.Basic regrouping step 4, second slice: organize the mixed test files related to the first slice's moves; 5 steps; effort M - [plan](plans/closed/plan_engines_mixed_test_files_organization.md)

Evidence: 2ffdf8dd4, 4be90e7eb, 48022a779, 64a42d2be, 5a37eb131; 4593 baseline test names of the five engine and battery projects all present and passing

## Workspace and leftover typed facts - resolved (2026-12-19)

Workspace and leftover typed facts (roadmap Phase 5 area plan 1, approved 2026-12-19); `/implement-plan`; never at the same time as the server-control tools move; effort L - [plan](plans/closed/plan_workspace_leftovers_typed_facts.md)

Evidence: 7a55249c6..87f2c1672; plans/closed/plan_workspace_leftovers_typed_facts.md; Build 0 errors, touched test runs 0 failures

## Engines.Analysis and Engines.Modernization projects, first slice - resolved (2026-12-19)

Engines.Basic regrouping step 4, first slice (2026-12-19): create `Engines.Analysis` and `Engines.Modernization` and move the first code; effort L - [plan](plans/closed/plan_engines_analysis_modernization_projects.md)

Evidence: 415ddb612, 900ffe816, aa2e2126b, 669019fc5, a11f62f04, 111113083, 7f20e24bb; plans/closed/plan_engines_analysis_modernization_projects.md

## Playbook runner and McpToolSearch - resolved (2026-12-19)

Playbook runner and McpToolSearch (2026-12-01) - PowerShell playbooks over a private HTTP server, a `run-playbook` skill, and `McpToolSearch` taking over the `McpServerStatus` tool listing; Steps 4-6 wait for plan_server_control_tools_move to land; the in-process runner is parked in the proposal; effort M - [plan](plans/closed/plan_playbook_runner.md)

Evidence: c256b67b2, ba845604a, 851d87a9c, 8053d3297, a5434c9e0, 186773a2d; also closes the 2026-12-19 INBOX line on the stale Get-ToolMigrationInventory.ps1 list (fixed in Step 5/6); plans/closed/plan_playbook_runner.md

## Server-control tools into Server.Advanced - resolved (2026-12-19)

Server-control tools into `Server.Advanced` (tool boundary plan 3, approved 2026-12-19); `/implement-plan`; effort L - [plan](plans/closed/plan_server_control_tools_move.md)

Evidence: 124b363e3, 35679b78a, 38e6499b9, 023a6ffe5, 4769cf554, 946a82eba; plans/closed/plan_server_control_tools_move.md. Open: live restart check

## Roadmap Phase 5, area plan 0: navigation typed facts - resolved (2026-12-19)

Roadmap Phase 5, area plan 0: navigation engines and services report typed facts, `Rendering` writes their next steps (2026-12-18) - run started 2026-12-18 (away, batched); effort L - [plan](plans/closed/plan_navigation_typed_facts.md)

Evidence: c6bf76e5c..516977d54; docs/current/plans/closed/plan_navigation_typed_facts.md

## MoveType file handling - resolved (2026-12-19)

`MoveType` file handling (2026-11-24) - NOT DESIGNED; TOOL-GAP from plan_isolate_git_area_into_own_project Step 8: only `ownFile`/`outerScope` targets (add a `targetFile` destination; `GitErrorDetails` went into `GitHintText.cs` via `Member(addTopLevelType)` plus delete), FormatWholeDocumentAsync reformats unrelated members in `MoveTypeToFileAsync` and `MoveAllTypesToFilesForDocumentAsync` (format only the changed spans; BasicRefactoringEngine.cs); effort M

Evidence: dropped 2026-12-19 (owner review): whole-document format now runs only on the new file (BasicRefactoringEngine.cs:233, :399); a targetFile destination is a rare Advanced-tier case covered by Member(addTopLevelType) plus remove

## Move service tests into new *Service test projects (Phase 5.2b) - resolved (2026-12-19)

Move service tests into new `*Service` test projects, roadmap Phase 5.2b (2026-12-02) - after Phase 5.2; tests that call a `*Service` directly leave the `*Tools` test projects (partial 2026-12-10, see roadmap Phase 5.2b); includes the Advanced service tests into `Tests.Services.Advanced` (plan I5); effort DS - [roadmap](plans/plan_roadmap_layering_and_project_splits.md)

Evidence: folded into the tool boundary design plan 4 (tests to services, merges 5.2b; plan_tool_boundary_design.md:15, :92, :222-224), tracked by the Tool boundary plans 3-5 entry; the Advanced service tests into Tests.Services.Advanced (project exists, empty) are now named in roadmap Phase 5.2b; closed in todo review 2026-12-19

## Peer coordination: shared holds file - resolved (2026-12-18)

Peer coordination: shared holds file (2026-11-09) - NOT DESIGNED; holds exist only in chat text; idea: git-ignored per-session hold files; effort S - [idea](ideas/closed/idea_peer_shared_holds_file.md)

Evidence: dropped by owner 2026-12-18: the StaleRead refusal, ExternalFileDrift and the coordinate-run WAIT/RUN verbs cover the hazard; a holds file helps only with 3 or more uncoordinated sessions

## Split Git into read and write tools - resolved (2026-12-18)

Split Git into read and write tools (2026-11-10) - ~2.3k vs 4.3k chars per tool; claude-lean total grows 300-600 chars unless the write tool is gated off eval surfaces - [idea](ideas/closed/idea_split_git_read_write_tools.md)

Evidence: dropped by owner 2026-12-18: GitRemote already holds the remote operations (on demand in claude-lean) and Git is 4444 chars, under the 5000 budget

## Move the result-envelope family into namespace Common.Envelope - resolved (2026-12-18)

Move the result-envelope family into namespace `RoslynSentinel.Common.Envelope` (2026-12-13) - the Phase 4.0b leftover, own plan (owner, S8-D17); parked 2026-12-15: roadmap Phase 5.4 decides which project the family lives in, so a namespace move now could be done twice; unpark or drop when that design is approved (design approved 2026-12-17: the family's home is `Server.Advanced`, so this namespace move is moot; drop it, Phase 6 moves the family); effort M - [plan](plans/closed/plan_result_envelope_step8.md)

Evidence: dropped: the Phase 5.4 design approved 2026-12-17 puts the family in Server.Advanced (plan_tool_boundary_design.md:3 and :80); Phase 6 moves it

## Model eval: positions vs target names for skipped batch edits - resolved (2026-12-18)

Model eval: how models read skipped batch edits, positions vs target names (2026-12-07) - the attribute batch reports each no-effect edit with both; A/B arms index-only, names-only and both, on a batch remove that only partly matches; measure repeated calls, retries on the wrong item and wrong claims about what landed, then drop what does not help; needs a new scenario; effort M - [plan](plans/closed/plan_result_envelope_status_rules.md) Q18

Evidence: dropped by owner 2026-12-18: the batch result already carries both index and target (RefactoringStructuralService.cs:554-559) and an all-miss batch is already NotFound

## PWM composition facade P2 follow-up (ledger and resolver accessors) - resolved (2026-12-18)

PWM composition facade P2 follow-up: `IScopedOperationLedger` and `ISymbolResolver` off PWM and `IWorkspaceManager` behind `OperationLedger` and `Symbols` accessors (2026-12-18) - ten steps, designed with the owner, API exception accepted; effort L - [plan](plans/closed/plan_pwm_p2_followup_ledger_and_symbol_resolver.md), [proposal](proposals/proposal_pwm_composition_facade.md)

Evidence: 02b3a732d..6b16b86ad plus the closing commit; plan plans/closed/plan_pwm_p2_followup_ledger_and_symbol_resolver.md

## PWM P2 follow-up: IScopedOperationLedger and ISymbolResolver off PWM - resolved (2026-12-18)

INBOX line 2026-12-18 04:54 (PWM P2 follow-up not yet planned) - done by [plan](plans/closed/plan_pwm_p2_followup_ledger_and_symbol_resolver.md), commits 02b3a732d..365a82194: PWM and `IWorkspaceManager` no longer implement `IScopedOperationLedger` or `ISymbolResolver`; both roles are reached through the accessors `OperationLedger` and `Symbols` ([proposal](proposals/proposal_pwm_composition_facade.md)).

## Tool migration (Phase 5.4 plan 2) - resolved (2026-12-18)

Tool migration, roadmap Phase 5.4 plan 2 (2026-12-17) - meta-tool extraction, forwarder transform, stragglers into services, conversion sweeps of ~126 tools; after plan 1; effort L - [plan](plans/closed/plan_tool_migration.md), [design](plans/plan_tool_boundary_design.md)

Evidence: edb13daf3..a2153f5cd; 117 of 128 tool methods return the plain result, 8 Asyncify pre-checks deleted

## PWM composition facade P2: breaker, rate-limiter and observed-ledger interfaces off PWM and IWorkspaceManager - resolved (2026-12-18)

PWM composition facade P2: remove the breaker, rate-limiter and observed-ledger interfaces from PWM and `IWorkspaceManager`, callers use `Breakers`/`RateLimiter`/`ObservedContent` accessors (2026-12-17) - scoped ledger and symbol resolver are a follow-up plan; effort L - [plan](plans/closed/plan_pwm_p2_role_interface_removal.md), [proposal](proposals/proposal_pwm_composition_facade.md)

Evidence: plan plans/closed/plan_pwm_p2_role_interface_removal.md; commits 2acbcc4d..06a21b73, docs 9f60c912, 10008bab; Build 0 errors; filtered test runs 0 failures; follow-up for IScopedOperationLedger and ISymbolResolver in INBOX

## ChangeSignature cluster moved to ChangeSignatureEngine and ChangeSignatureAsync phases extracted - resolved (2026-12-18)

Move the ChangeSignature cluster to `ChangeSignatureEngine` and extract the phases of `ChangeSignatureAsync` (2026-12-17) - 15 steps: baseline, new class and receivers, one `MoveMember` of 23 members, characterization tests, named records, then phase extraction (CC 129, 638 lines); the 1600-line result and a `ChangeSignatureCallSitePlanner` split are a follow-up; effort L - [plan](plans/closed/plan_change_signature_phase_extraction.md), [finding](findings/finding_class_split_candidates_from_code_metrics.md)

Evidence: plan_change_signature_phase_extraction IMPLEMENTED; steps 1-14 b904ce47b..2fb788f39 (Step 13 42d55398d, Step 14 2fb788f39); ChangeSignatureAsync 638 -> 82 lines; ChangeSignatureEngine.cs 1779 lines (follow-up ChangeSignatureCallSitePlanner split, see finding item 6)

## MoveMember unresolved instance call sites (unresolvedSites modes) - resolved (2026-12-18)

`MoveMember` unresolved instance call sites (TOOL-GAP of 2026-12-17: 63 sites in 19 classes `NoCandidateIntroducible`, 118 KB error): new `unresolvedSites` mode (`refuse` | `forwardUnresolved` | `introduceThenForward`) that moves with a kept forwarder then retargets callers, derives receiver initializers per holder, and groups unresolved sites per file; effort M - [plan](plans/closed/plan_movemember_unresolved_call_sites.md); evidence in [plan](plans/closed/plan_change_signature_phase_extraction.md) Q10

Evidence: e25c059c, ff1cc0ea, 7fb4a4aa, 89c7e83a, a993930d, 6211602e, 5e30ebb6 and the closing commit (plan_movemember_unresolved_call_sites; closed plan under plans/closed/); Forwarder, MoveMember, group-builder and ratchet tests green

## PWM P0 close-out: regression tests for the debounce-queue race and throwing lease dispose - resolved (2026-12-17)

PWM P0 close-out (2026-12-17) - the five P0 defects were fixed 2026-12-07 (68648939e); add two test seams plus regression tests for the debounce-queue race and a throwing write-lease dispose, and mark P0 done in the proposal; effort S - [plan](plans/closed/plan_pwm_p0_regression_tests.md), [proposal](proposals/proposal_pwm_composition_facade.md)

Evidence: a6d57e81f, 1213315c3, c7a831b9b; plans/closed/plan_pwm_p0_regression_tests.md; closing commit has Closes trailer

## Tool response route (Phase 5.4 plan 1) - resolved (2026-12-17)

Tool response route, roadmap Phase 5.4 plan 1 (2026-12-17) - a factory wrapper builds every response (results and thrown errors through one route), tools may return the plain result, two pilot tools converted; effort M - [plan](plans/closed/plan_tool_response_route.md), [design](plans/plan_tool_boundary_design.md)

Evidence: a12831608..be20ff99e (Closes plan_tool_response_route); verification run be20ff99 all passed, 266 s

## Lift navigation and support code to Engines.Core - resolved (2026-12-17)

Lift navigation and support code to Engines.Core (2026-12-17) - 21 files and their tests, after the test-project plan; effort M - [plan](plans/closed/plan_engines_core_navigation_support_lift.md)

Evidence: bfcdd649f, d20b7b56b, cf42aeec5, 46b1cdc3b; 4286 tests as before, 0 failures

## Infrastructure tests to their own projects - resolved (2026-12-17)

Infrastructure tests to their own projects (2026-12-17) - move ratchet, write-pipeline and BuildTest tests out of `Tests.Engines.Basic`; runs first; effort M - [plan](plans/closed/plan_infrastructure_test_projects.md)

Evidence: 3aa20d186, 35a4125e9, e9418272e; per-project totals sum to the baseline (3962/3957/5)

## Engines.Basic namespace grouping - resolved (2026-12-17)

Engines.Basic namespace grouping (2026-12-16) - group 22 capability folders of `Engines.Basic` into matching namespaces (final `Engines.Core.*`, `Engines.Analysis`, `Engines.Modernization` namespaces for known destinations), no project moves; effort L - [plan](plans/closed/plan_engines_basic_namespace_grouping.md), [proposal](proposals/proposal_engines_basic_regrouping.md)

Evidence: 45765843, 23470a63, 15b64d9b, f0444c3c, 33be54c7, aac55341, 013fbf43; 22 folders, fast-suite counts equal the baseline

## Dead-end checks for rendered hints (parked entry) - resolved (2026-12-16)

Dead-end checks for rendered hints (2026-11-28) - test and live check that no exposed tool can emit a hint naming a tool that is not callable; deferred by the owner until the first facts exist, must be designed before roadmap Phase 5 ends (needs R8); effort M - [proposal](proposals/proposal_engines_report_facts_tool_layer_writes_text.md), [roadmap](plans/plan_roadmap_layering_and_project_splits.md)

Evidence: superseded by the Phase 5.0 plan dead_end_checks, IMPLEMENTED 2026-12-16

## Phase 5.0 dead-end checks - resolved (2026-12-16)

Phase 5.0 dead-end checks (2026-12-16) - full-surface and primary-toolset hint tests, in-code pending markers, gap list in McpServerStatus and a generic not-found fallback hint; runs after Phase 5.3; effort M - [plan](plans/closed/plan_dead_end_checks.md)

Evidence: plan dead_end_checks IMPLEMENTED 2026-12-16 (5f462dc39..4a0e6e13e and the closing commit); closed/plan_dead_end_checks.md

## Exception taxonomy (roadmap Phase 5.3) - resolved (2026-12-16)

Exception taxonomy, roadmap Phase 5.3 (2026-12-15) - rename the `ToolException` family and `ToolErrorCode`, organize the family by kind of failure, convert the inline `ResultErrorException` errors, fold five codes and `EngineError`; 14 steps, runs before the rest of Phase 5; effort L - [plan](plans/closed/plan_exception_taxonomy.md)

Evidence: plan_exception_taxonomy IMPLEMENTED; commits 1e0ae8267..5ea22c018; T1-T12 pass; ratchet baseline 187 ResultErrorException sites for Phase 5

## MoveMember: optional `createStaticTarget` for a brand-new destination - resolved (2026-12-16)

Moving stateless instance members into a new static class took two calls because the static-conversion route needs an existing static target; `createStaticTarget: true` emits the new class as `static` and runs the conversion route, and the `DestinationNotCreatedYet` refusal names that exact retry when the members are convertible.

Evidence: the follow-up commit (createStaticTarget, widening on the instance and static-conversion routes, every declarator of a multi-variable field); MoveMemberStaticnessTests green

## MoveMember static batch with a const misrouted to the instance path - resolved (2026-12-16)

MoveMember of private static members (plus `const` fields) to a new static class left unqualified calls and `nameof(...)` in the source class unrewritten (CS0103), even with `callSiteFixups`; the batch took the instance route because five places detected static-ness by the `static` keyword and a `const` has none.

Evidence: bd8473b54 (one symbol-based `MoveMemberStaticness`, classification on the result, bare `nameof` qualified, `DestinationNotCreatedYet` status) and the follow-up commit (NUnit `TestCaseSource`/`ValueSource` `nameof` auto-rewritten to `typeof(Dest), nameof(Dest.X)`, other attributes refused with the corrected text, classification attached to refusals, mixed batch static sites rewritten, operator/event/delegate refusals); MoveMemberStaticnessTests green

## Shared text builders report typed facts - resolved (2026-12-15)

Shared text builders report typed facts, roadmap Phase 5 first plan (2026-12-14) - the file-not-found, declaration-not-found and snippet builders stop naming tools; `Rendering` writes their next steps into `hints`; 42 steps; coordinate with any run editing engine files; effort L - [plan](plans/closed/plan_shared_text_builders_typed_facts.md)

Evidence: plan_shared_text_builders_typed_facts: commits 7a18f40a1..e5e5bf7a1 (Steps 1-42); fast suites green on 9 test projects at e5e5bf7a1

## Search failures give verified one-call retries; fileGlob in symbol and declaration-kind modes - resolved (2026-12-15)

Search tool errors were one-try-unrecoverable (canned example, text-only fileGlob) - [plan](plans/closed/plan_search_failure_probe_and_fileglob_all_modes.md)

Evidence: ae1847707, 8f88d52ae, a55d51df1: fileGlob filters class/symbol results, the misplaced-parameter error echoes the caller's call and lists verified retries, zero-match notes carry verified retries; SearchRetryProbeTests pass

## TypeConsumers latency - resolved (2026-12-15)

TypeConsumers latency (2026-12-14) - 22 s warm after the parallel scan; measure before changing (server GC is a hypothesis); effort S - [finding W5](findings/finding_inbox_triage_2026-12-14.md)

Evidence: 9def9e869: server GC measured 24.6 s to 8.2 s cold and 25 s to 5.3 s warm (finding W5 closing evidence); ServerGarbageCollection=true in Server.Advanced.csproj

## Run the PowerShell script and hook tests - resolved (2026-12-15)

Run the PowerShell script and hook tests (2026-12-14) - add `scripts/Invoke-ScriptTests.ps1` over all `*.Tests.ps1` files and give it its own row in the nightly; effort M - [finding W4, Decisions](findings/finding_inbox_triage_2026-12-14.md)

Evidence: Invoke-ScriptTests.ps1 runs all 35 *.Tests.ps1 (exit 0, 898 s locally; exit 1 on a deliberately failing copy, Invoke-ScriptTests.Tests.ps1); own nightly row (last-script-tests.json, nightly.log, SessionStart line); stale usage-hooks test fixed; commit following 5c70095fb

## Comment and build-warning hygiene - resolved (2026-12-14)

Comment and build-warning hygiene (2026-12-14) - two stale or misplaced comments, stale line citations in tests, an unbaselined CA2016; effort S - [finding W4](findings/finding_inbox_triage_2026-12-14.md)

Evidence: 7db5c7c5a: comment moved, line citations replaced by member names, runtime-layer wording fixed; CA2016 stale: Build warnings (71) hold no CA2016

## ScenarioScorer fails any identical repeat of a failed call - resolved (2026-12-14)

ScenarioScorer fails any identical repeat of a failed call (2026-12-07) - `HasIdenticalResend` fails a test, fix, rerun cycle because a red RunTest is isError (ScenarioScorer.cs:369-390; latent, no such scenario today); effort S

Evidence: 5f3b1b5d4: a successful edit (ErrorPolicyIntentTable Edit intent) clears earlier failures in HasIdenticalResend; two ScenarioScorerTests

## FaultScenarios.SearchContainingTypeMiss no longer injects a fault - resolved (2026-12-14)

FaultScenarios.SearchContainingTypeMiss no longer injects a fault (2026-12-07) - its seeded Search symbol miss is now a success with a hint (ab3e4a7f; FaultScenarios.cs:113-134; never run live); effort S - [plan](plans/closed/plan_result_envelope_status_rules.md)

Evidence: 5f3b1b5d4: scenario now seeds a GetMethodSource missing-method call; FaultScenariosTests pin tool and arguments

## Eval fixture tool lists name the wrong tools - resolved (2026-12-14)

Eval fixture tool lists name the wrong tools (2026-12-14) - three read-only `BlockedToolNames` lists miss `ReplaceSnippet`, `Member` and other write tools, `MinimalToolNames` names three tools not served and no general edit tool, and SizeThreshold counts errors of the unserved `ApplyDiff` (code TODOs); effort S

Evidence: da5a194cb: shared EvalToolNameLists in Tests.ModelEval, four Live fixtures use it, EvalToolNameListsDriftTests (non-live, checks against eval-lean)

## Unused replaceSnippet parameters on the subagent child launcher - resolved (2026-12-14)

Unused `replaceSnippet*` parameters on the subagent child launcher (2026-12-14) - `SubAgentChildServerLauncher.BuildServerArguments` takes four it never emits; drop them and update the call sites and tests (code TODO); effort S

Evidence: 633db4d59: four parameters dropped from BuildServerArguments and LaunchAsync, call sites and SubAgentLaunchTests updated; Build clean

## LaunchTestInstance does not check the names in tools - resolved (2026-12-14)

`LaunchTestInstance` does not check the names in `tools` (2026-12-14) - an unknown name makes the child exit at startup and the launch reports only that exit (code TODO in `TestInstanceLauncher.cs`); effort S

Evidence: f0e8d3482: LaunchFromOutputAsync detects the child startup problem line (PostConfigure) for tools/additionalTools, throws TestInstanceException InvalidArgument and kills the child; unit tests IsStartupProblemLine/DescribeStartupProblems plus explicit E2E TestInstanceLauncher_EndToEnd_UnknownToolName_LaunchFailsAndStopsChild (passed by name)

## Wrong tool text that misleads dog-fooding - resolved (2026-12-14)

Wrong tool text that misleads dog-fooding (2026-12-12) - hook suggests a nonexistent toolset, RunTest names a nonexistent project, docCommentId source unexplained; effort S - [finding W15](findings/finding_inbox_triage_2026-12-12.md)

Evidence: ecded3dc5 (RunTest scopeName example now solution-neutral); the hook already names the GitRemote toolset via McpToolsetControl(names: [...]); docCommentId descriptions name Search(mode: symbol), issue doc moved to issues/closed

## RunTest repeats the zero-match sentence - resolved (2026-12-14)

RunTest repeats the zero-match sentence (2026-12-12) - it appears in `successData.detail`, in each `projectSummaries[].detail` and in the zero-match hint (`// TODO:` in `TestRunEngine.RunAsync`); effort S - [plan](plans/closed/plan_build_runtest_result_dtos.md) D11

Evidence: 291ed448a; RunTestTests.RunTest_FilterMatchesZeroTests_DetailReportsZeroMatchAsync asserts null per-project detail

## Gate-busy errors are typed only as a message - resolved (2026-12-14)

Gate-busy errors are typed only as a message (2026-12-12) - own `BuildGateBusy` code and a typed operation enum, deferred from Phase 4.2 (Q23 B); effort S - [finding W16](findings/finding_inbox_triage_2026-12-12.md)

Evidence: 630d553cd; GateBusyDetailTests, BuildIsolationTests, BuildVerificationNotRunTests

## Basic and Advanced tools build results through ToolCall - resolved (2026-12-14)

Basic and Advanced tools build results through `ToolCall` (2026-12-14) - hand-convert the 29 `return new SentinelCallToolResult<T>` sites in 7 files, keeping error codes and wording; effort M - [proposal](proposals/closed/proposal_tool_layer_envelope_sites.md)

Evidence: 58487401d; the two GetLargeResult page envelopes stay hand-built (reason in the proposal); WireGoldenTests unchanged and green

## Remove the obsolete ISolutionProvider.CurrentSolution - resolved (2026-12-14)

Remove the obsolete `ISolutionProvider.CurrentSolution` (2026-11-30) - make the evidence path at `RecordStages.cs:97` async with `GetSolutionAsync(ReadSource.Committed)`, retarget `PreferenceTests.cs:108` and delete the interface member (owner 2026-12-14); done when a references search on the member finds none, `RecordStages` has no CS0618 suppression and `PreferenceTests` passes; effort M - [plan](plans/closed/plan_pwm_di_role_registration.md)

Evidence: 8479ae66b, ac4004005; PreferenceTests, EditEffectNoteWiringTests, PersistentWorkspaceManagerApiSnapshotTests; references search on the interface member finds none

## Area exception types leave the Common error file - resolved (2026-12-14)

Area exception types leave the Common error file (2026-11-29) - BatchEditFailure, DiffApplyException, ToolBatchEditException move with their area plans (D-Q3); code TODO at ToolException.cs:360; effort S

Evidence: b370cb47e; DiffEngineTests, MemberRefactoringTests, AttributeReplaceRemoveTests, EditPreferenceTests

## Text edits on a .cs/.csx file outside every loaded project - resolved (2026-12-14)

Text edits on a .cs/.csx file outside every loaded project (2026-11-23) - let `ReplaceSnippet`/`ReplaceRange` edit it and say it was not compile-checked, by removing the exclusion in `NonProjectFile.Classify`; no load-path recording, partial-load and no-solution refusals stay (owner 2026-12-14); done when an orphan `.cs` edit applies with that warning, a failed-project load still refuses and a non-document `.cs` inside a project folder is tested; effort S

Evidence: b8a5ac313; ReplaceSnippetNonProjectFileTests (orphan edit warns, failed-project load refuses, excluded .cs in a project folder refuses); leftover in INBOX.md and NonProjectFile.Classify TODO

## Git line-range stage takes more than the range - resolved (2026-12-14)

Git line-range stage takes more than the range (2026-12-14) - a replace hunk stages all removed lines, so another session's lines can be deleted by the commit; reproduce first; effort S - [finding W2](findings/finding_inbox_triage_2026-12-14.md)

Evidence: b79639d5a; reproduced by the existing test that pinned 2 removed, 1 added; a cut removing more than it adds is now refused

## ChangeNamespace can write a broken build - resolved (2026-12-14)

ChangeNamespace can write a broken build (2026-12-12) - linked-file `using static` not rewritten; folder mode adds namespaces to files that had none; effort M - [finding W6](findings/finding_inbox_triage_2026-12-12.md)

Evidence: cb26dcd1c; ChangeNamespaceEngineTests repro tests failed before the fix (3 of 3) and pass after; 8985bb3f had not covered the linked-file case

## Writes keyed by the wire path instead of WriteTargetResolver - resolved (2026-12-14)

Writes keyed by the wire path instead of `WriteTargetResolver` (2026-12-12) - SortAndDeduplicateUsings and four generator/comment tools can create a second file; effort S - [finding W3](findings/finding_inbox_triage_2026-12-12.md)

Evidence: 4ab6162b4; fast suites of the covering test projects 0 failures at b8a5ac313

## Candidate rows, retry calls and usage search - resolved (2026-12-14)

Candidate rows, retry calls and usage search (2026-12-12) - retry calls echo large arguments per row, some valid targets are refused, facts only in message text; measured 2026-12-14: echoed row values median 26 chars (max 712), no refusal near the offload threshold, so a placeholder cap on large echoed values is cheap insurance, not urgent; effort M - [finding W12](findings/finding_inbox_triage_2026-12-12.md), [measurement](findings/closed/finding_ambiguous_refusals_in_practice_and_widening_coverage.md)

Evidence: 16262c901: filePath/line off candidate rows on the wire, signature/symbolKind narrow an ambiguous snippet, typed ResolvedTargetDocCommentId, usable project in declaration retries; retry-call argument echo kept (decision). Left as code TODOs: primary-constructor signal gap, GetMethodSource local-function suggestions.

## Positional record properties are not found - resolved (2026-12-14)

Positional record properties are not found (2026-12-12) - Search symbol/property/references return NotFound, so RenameSymbol gets no docCommentId for them; effort M - [finding W11](findings/finding_inbox_triage_2026-12-12.md)

Evidence: 16262c901: Search symbol/property/references already find them (stale, covered by tests); candidate suggestions include them (SymbolNotFoundDetailTests); declared-at is omitted when two declarations match (EditEffectEvidenceTests).

## Explicit-intent migration leftovers - resolved (2026-12-14)

Explicit-intent migration leftovers (2026-12-12) - unconverted H1 candidate picks and guarded indexes; effort S - [finding W10](findings/finding_inbox_triage_2026-12-12.md)

Evidence: e8ec5bf87: CrefQualifier uses CandidateSymbolPick, the other intentional picks carry plain comments; the SemanticReplaceEngine file-name fallback and the ResourceSafetyEngine Dispose pick were stale. The open-ended review of the remaining picks in docs/known-symbol-picks.txt is dropped (run scoping).

## Transforms and generators with wrong output - resolved (2026-12-14)

Transforms and generators with wrong output (2026-12-12) - convert_expression_body direction, format alignment, `using static` dedupe, uncompilable XML doc, decorator members; effort M - [finding W8](findings/finding_inbox_triage_2026-12-12.md)

Evidence: e8ec5bf87; TransformOutputTests, TransformRefusalTests, BugFixTests. GenerateDecoratorClass now refuses the unsupported shapes instead of generating them (code TODO in CodeGenerationEngine).

## Refusal and report accuracy leftovers - resolved (2026-12-14)

Refusal and report accuracy leftovers (2026-12-14) - one-line type replace, split-call comments, replaceInvocation counts, two codes for one refusal, hint operation key, cancellation swallowed; effort M - [finding W3](findings/finding_inbox_triage_2026-12-14.md)

Evidence: 7a9c714d2 (validated: true at 17 gated sites; previews and the no-apply site left), cba864e6a, 4f34d02b3. replaceInvocation counts: wording now says what was checked, TODOs stay in InvocationReplacer.cs

## Record edit effects for every Advanced edit - resolved (2026-12-14)

Record edit effects for every Advanced edit (2026-12-14) - moves and removals made through the Advanced wrappers are remembered for later not-found errors; done when a not-found after `MoveType` or `ExtractMembers` names the move; effort M - [superseded plan](plans/closed/plan_shared_tool_execution_pipeline.md)

Evidence: 7a9c714d2 (moves and removals; AdvancedEditEffectEmitterTests). Adding-only edits still record no Added effect (code TODO in AdvancedRefactoringService.ValidateAndApplyAsync, INBOX line)

## Lookup and edit-impact text on every rejected edit - resolved (2026-12-14)

Lookup and edit-impact text on every rejected edit (2026-12-14) - `ValidateAndApplyService` supplies it by default (interface in Common, implementation in Engines.Basic) instead of `SemanticFindReplace`, `NamedArguments`, `QualifyCrefs` and `TestCategory` rejecting without it; done when a compile-breaking `SemanticFindReplace` shows both; effort M - [superseded plan](plans/closed/plan_shared_tool_execution_pipeline.md)

Evidence: c8d24c2a8 (IValidationRejectionDescriber default in ValidateAndApplyService); SemanticFindReplaceToolTests; fast suites at 86815c0f3

## ChangeSignature primary-constructor and placeholder edges - resolved (2026-12-14)

ChangeSignature primary-constructor and placeholder edges (2026-12-12) - a retyped unnamed entry is silently dropped; placeholder names and line numbers can be off after a reused name; effort S - [finding W5](findings/finding_inbox_triage_2026-12-12.md)

Evidence: a2c8a2c03 (retyped unnamed primary-constructor entry refused). Rare report-only leftovers stay as code TODOs: ChangeSignatureRenameStage.ApplyAsync (placeholder name in errors), ChangeSignatureRenamedBase (line numbers)

## Snippet fallbacks that widen or misplace the target - resolved (2026-12-14)

Snippet fallbacks that widen or misplace the target (2026-12-12) - Introduce* extracts a larger expression for a partial snippet; rename handles can name the wrong project; effort M - [finding W4](findings/finding_inbox_triage_2026-12-12.md)

Evidence: b317adea5 (Introduce* refuses a partial snippet), 316f192c4 (reduced extension, handle project), 51662bb6b (updatedHandle was null when a rename changed the declaring file). Left as code TODOs: SnippetSymbolLocator.GetDeclarationSnippetAsync, ChangeSignatureHierarchy.IsInDroppedArgument (safe-side refusal)

## Writing paths that pick the first match by name or position - resolved (2026-12-14)

Writing paths that pick the first match by name or position (2026-12-12) - 13 INBOX lines: constructor, attribute, comment, docCommentId and MoveMember dependency picks can edit or skip the wrong declaration; refuse as ambiguous; effort M - [finding W1](findings/finding_inbox_triage_2026-12-12.md)

Evidence: 5b3e1d0ce (MoveMember dependency picks and split base), b317adea5 (constructor factory, anonymous-to-named), 68e4a7a24 (commenting re-find, stale constructor TODO; RemoveConstructorParameter already refused several matches). Stale: NamedArguments and docCommentId picks refuse across declarations, enum-member probe markers gone, ConvertProperty refuses two name matches. Left as code TODOs (not wrong writes): EditImpactAnalyzer.ResolveOldSymbol, MemberMoveEngine.CompanionDisplayName

## MoveType, MoveMember and ExtractClassWithForwarders write defects - resolved (2026-12-14)

MoveType, MoveMember and ExtractClassWithForwarders write defects (2026-12-14) - unrelated reformatting, missing usings and crefs, a nested enum not found and a dead private-type copy; effort M - [finding W1](findings/finding_inbox_triage_2026-12-14.md)

Evidence: 5b3e1d0ce (qualified sites, target usings, crefs; static moves, instance-move path unchanged), b317adea5 (nested enum to outer scope), 5efbb2b7d (reformatting, missing usings, dead nested type), 55e9dd2a7 (MoveAllTypesToFiles same-path overwrite found during the batch, now refused); fast suites 0 failures

## MoveMember counts calls to a moved member's own local functions - resolved (2026-12-14)

TOOL-GAP `MoveMember` counts calls to a moved member's own local functions as external call sites (2026-12-08) - measured moving 7 `SyntaxTargetResolver` builders (26 sites, 6 files, 3 projects): `Fit` and `Expand` calls inside `BuildContainerMissDetailCore` gave "5 call site(s) would silently change which method they bind to"; skip local-function calls inside the moved body; effort S - [plan](plans/closed/plan_resolver_foundation.md) Step 3

Evidence: 5b3e1d0ce (local functions identified by signature; real rebinds still refused); MoveMemberCallBindingTests; Tests.Engines.Basic fast 3563/0 at 51662bb6b

## Typed removed-attribute report for ModifyAttribute - resolved (2026-12-14)

Typed removed-attribute report for `ModifyAttribute` (2026-12-11) - an engine-level `AttributeRemovalResult` with typed rows, sentences built in the service, wire output unchanged (owner 2026-12-14); done when engine tests assert the rows, single and batch remove output is unchanged and the `DeclarationModifierEngine`/`RefactoringStructuralService` TODOs are gone; effort S - [plan](plans/closed/plan_resolver_write_residue.md) Q7, Q33

Evidence: f22a3ce53, 1ec7b51ad; AttributeReplaceRemoveTests, ModifyAttributeRemovalReportTests

## Member(remove) offers the using static route - resolved (2026-12-14)

`Member(operation: remove)` refuses when callers would rebind to a `using static` import (2026-11-23) - the refusal stays and, for static methods, gives the `SemanticFindReplace(replaceInvocation)` call to the shared method followed by the remove (owner 2026-12-14; no trial removal); done when following those two calls removes the local copy and `Build` has 0 errors; effort M

Evidence: 7f1e38865, 73c52d72f; MemberRemoveSetTests

## Member(remove) takes a set of members that reference each other - resolved (2026-12-14)

TOOL-GAP `Member(remove)` refuses a set of members that reference each other (2026-12-08) - doc `cref`s included, so the old members had to be detached by hand after a `CreateFile` copy; allow removing the set together or ignore references from other members being removed; effort S - [plan](plans/closed/plan_resolver_foundation.md) Step 3

Evidence: 7f1e38865, 73c52d72f; optional memberNames; MemberRemoveSetTests

## Member(replace) replaces a whole class or record - resolved (2026-12-14)

`Member(replace)` replaces a whole type (2026-12-12) - support class and record replace, compare direct members by kind, name and parameter types, apply and report dropped members in `OtherData` (owner 2026-12-14); done when a replace that omits a member applies and names it and one that keeps all reports none; effort M - [decisions](findings/finding_inbox_triage_2026-12-12.md)

Evidence: 231bb33f5, e024fdaaf; MemberReplaceTypeTests, MemberReplaceTypeToolTests

## Move RoslynFormattingHelper and ReplaceNodesResult to Engines.Basic - resolved (2026-12-14)

Move `RoslynFormattingHelper` and `ReplaceNodesResult` to `Engines.Basic` (2026-12-13) - a Phase 6 slice with a new namespace and callers' usings updated (owner 2026-12-14); done when `Build` has 0 errors and no new CS1574, neither file is under `Common/` and the Common namespace ratchet tests pass; effort M - [roadmap](plans/plan_roadmap_layering_and_project_splits.md)

Evidence: beaaa4967; Build 0 errors, 70 warnings before and after (no CS1574); Tests.Engines.Basic (incl. namespace ratchets), Tests.Tools.Basic and Tests.Engines.Advanced pass (fast)

## Hook rule for shell delete of a tracked file - resolved (2026-12-14)

Hook rule for shell delete of a tracked file (2026-12-12) - `enforce-dogfood.ps1` blocks no `rm`/`Remove-Item`/`del` of a tracked file although CLAUDE.md forbids it (`// TODO:` in the hook); effort S

Evidence: d8040c384: enforce-dogfood.ps1 blocks rm/Remove-Item/del of tracked files; enforce-dogfood.Tests.ps1 273 passed. Not caught: piped input, xargs rm, find -delete, [IO.File]::Delete

## Refuse a contextSnippet that touches two candidates - resolved (2026-12-14)

Refuse a `contextSnippet` that touches two candidates (2026-12-14) - a multi-line snippet is matched by its first non-blank character, so one starting with the previous method's closing brace picks the previous overload; reproduce first, then refuse as ambiguous; done when that case is refused with the file unchanged; effort S - `Engines.Core/Resolution/SyntaxTargetResolver.cs:470-494, :838-846`

Evidence: 22590e6f2: every non-nested candidate a match overlaps counts; OverloadAmbiguityHintTests reproduced it red first; Tests.Engines.Basic and Tests.Resolution pass

## INBOX lines folded or fixed during the 2026-12-14 punchlist (2026-12-15)

- INBOX 21:24 `CallableToolHintTests.IsCallable_UsesTheMcpServerStatusRule_...` failed when run alone: fixed in batch 11 (`Tools.Basic` is now loaded by the test); passes alone.
- Exception facts dropped on the bare-string route (`ToolErrorMapper.ToErrorMessage`, TODO.md, 2026-12-02): no fact producer reaches it, nothing testable; folded into the TODO.md entry "Error facts are lost when a catch keeps only `ex.Message`".
- The remaining 24 INBOX lines of 2026-12-14/15 became six TODO.md entries (rare-case refusals, Added `EditEffect`, `MoveType`/namespace usings, `Member(remove)` interface tool gap, stale tool and test text, `FailFast` as hang, `additionalTools` startup check) and additions to the `otherData` pruning review.
Evidence: TODO.md entries by those titles; commit of this triage.

## Pre-toolset refs cannot start a child with `--toolset` - accepted (2026-12-14)

INBOX 2026-12-14 14:11 (`SubAgentChildServerLauncher.cs`) and 15:03 (`RunnerServerLaunch.cs`): a child built from a ref older than the toolset flags does not know `--toolset`.
Evidence: owner decision Q14 of [plan_toolset_consumers_and_parameters](plans/closed/plan_toolset_consumers_and_parameters.md): no handling, a `// TODO:` marks each spot.

## Test instance `--mode` pass-through and unread `IKnownToolClassNames` - folded into stage G (2026-12-14)

INBOX 2026-12-14 (`TestInstanceModels.cs`, `TestInstanceLauncher.cs`): both wait for JSON toolsets P4.
Evidence: folded into the TODO.md entry "Tool-surface controller stage G"; code TODOs stay.

## Shared tool execution pipeline plan superseded - resolved (2026-12-14)

Shared tool execution pipeline (2026-11-21) - DRAFT plan folding six apply-wrapper copies into one `EditApplier` (partly done: `ValidateAndApplyService` is now a shared entry point and most wrappers moved to `Services.Basic`); unparked 2026-12-12: re-ground its stale paths, then plan-design; effort L - [plan](plans/closed/plan_shared_tool_execution_pipeline.md)

Evidence: owner 2026-12-14: ToolCall.RunAsync, the Ok/Fail factories and ValidateAndApplyService did most of it; the leftovers are two new READY entries; plan moved to plans/closed/plan_shared_tool_execution_pipeline.md

## Replace one constructor parameter with several - resolved (2026-12-14)

Replace one constructor parameter with several (2026-11-29) - NOT DESIGNED; ChangeSignature refuses retype (rename shipped 2026-12-11) and ConstructorParameter is add/remove/view only; the operation also updates ActivatorUtilities-style factory callers; design in a fresh chat; effort L

Evidence: dropped by owner 2026-12-14: existing tools do it as a compile-gated chain: ConstructorParameter(add) for each new parameter (callSiteFixups per site), rewrite the body uses, delete the old field and assignment, then drop the old parameter with ChangeSignature

## Two deferred run decisions kept as built - resolved (2026-12-14)

(1) The named-arguments and `SemanticFindReplace` tools, and some path-resolution failures, return unexpected exceptions as error envelopes through `ToolCall`, slightly beyond D4 of plan_services_return_dtos (Steps 11-12, 15-16). (2) `ResultErrorMemberAllowlist` in `OperationResultCodeSweepTests` keeps the envelope's own `ErrorData` entry added by plan_result_envelope_step8.

Evidence: owner kept both at the 2026-12-14 todo review; 97a1c06c.

## UnwrapResultEnvelope refusals - resolved (2026-12-14)

TOOL-GAP: `UnwrapResultEnvelope` refuses catches with extra statements or interpolated labels and non-forwarder callers (2026-12-13) - envelope step 7 finished those by hand; it could keep the catch, turn its return into a throw and wrap the callers; recommended: do not build it, the conversion is done; also does not scan other partial-class files or accept `.Fail`/`.Ok` returns; effort M - [plan](plans/closed/plan_services_return_dtos.md), [finding](findings/finding_inbox_triage_2026-12-14.md)

Evidence: dropped by owner 2026-12-14: the service conversion it was built for is finished (plan_services_return_dtos), so nothing waits on the refused shapes; the tool is kept; code TODOs stay in ResultUnwrapEngine.cs

## Result envelope step 8, plan 3: wire shapes - resolved (2026-12-14)

Result envelope step 8, plan 3: wire shapes (2026-12-14) - an opt-in single-`data` shape (`--wire-shape`) and its client reader; default bytes unchanged; 12 steps; effort L - [plan](plans/closed/plan_result_envelope_step8_wire_shapes.md)

Evidence: implemented 2026-12-14, plans/closed/plan_result_envelope_step8_wire_shapes.md (7abfacf8..e1fb0ad8)

## Delete the legacy toolset code, stage G P2 - resolved (2026-12-14)

Delete the legacy toolset code, stage G P2 (2026-12-13) - `ToolSetName`, `ToolsetCatalog`, the class tables, `ToolAllowList`; tests move to names first; effort L - [plan](plans/closed/plan_toolset_legacy_deletion.md)

Evidence: 8aba540f, 288ca064, 07b1a04f, a86396c1, 5aa3c15f, 24b58cb3, 9007815d, d8420758, dceacfd3, 07ec9f88; plans/closed/plan_toolset_legacy_deletion.md Step 8 (0 failed tests, golden files unchanged)

## Result envelope step 8, plan 2: filters as typed stages - resolved (2026-12-13)

Result envelope step 8, plan 2: response filters become typed stages (2026-12-13) - host filter and one stage list, writer outermost, `Enter` fills the context, `Transport`; after plan 1; own plan-design (D59); effort DS - [plan](plans/closed/plan_result_envelope_step8.md) S8-D9, [proposal](proposals/closed/proposal_typed_response_pipeline_wire_writer.md)

Evidence: d290f428, a2b6c511, f09f465d, 00cb80f9, fa35b508, f1d14d7f, 3ac84e31, 43dfd07d, 18335ac2, beaeaba7; Tests.Server fast 1392 passed, 0 failed, 33 skipped; serialization stays inside the tool call (owner Q1), so no outermost writer

## Result envelope step 8, plan 1 of 3 - resolved (2026-12-13)

Result envelope step 8, plan 1 of 3 (2026-12-13) - wire-neutral envelope cleanups and `WireKeys`, the `ToolCallContext.Response` slot, then D35 (error facts into `hints`); 15 steps; effort M - [plan](plans/closed/plan_result_envelope_step8.md)

Evidence: Implemented a353425c..bacbc804 (plans/closed/plan_result_envelope_step8.md); step tests and fast suites 0 failures

## Result envelope step 7: services return DTOs - resolved (2026-12-13)

The Basic services return DTOs, envelope step 7 (2026-12-13, approved) - after part 2 of the Services.Advanced move; 594 envelope references in 21 files; effort L - [plan](plans/closed/plan_services_return_dtos.md)

Evidence: c67e6bfb..27554079; docs/known-envelope-references.txt at 0; close test runs 0 failures

## Services.Advanced extraction, part 2 - resolved (2026-12-13)

Convert the Advanced services to domain results and move them into `Services.Advanced`, part 2 (2026-12-13, approved) - only after part 1, the `Common` namespace sweep and the rewrite tool; its Step 4a re-checks then; effort L - [plan](plans/closed/plan_move_advanced_services_into_services_advanced.md)

Evidence: 00aa43b8, 74deaba4, 1da7e4b1, 813e91e9, 351d1e1a, 8ef0137f, 32858838; plan_move_advanced_services_into_services_advanced

## Generic Exception error-code sweep in the Basic projects - resolved (2026-12-13)

Generic `Exception` error-code sweep in the *Basic projects (2026-12-04) - after plan_result_envelope_status_rules, sweep what it leaves of the 48 `ToolErrorCode.Exception` uses (Services 26, Engines 20, Tools 2); the other 35 stay under the ratchet (d132b8f0) and envelope step 7; effort M - [plan](plans/closed/plan_result_envelope_status_rules.md), [proposal](proposals/closed/proposal_first_person_turn_injection.md)

Evidence: 4c0053aa, 33574e47, d9da69c9. Re-measured 45 uses (Engines.Basic 20, Services.Basic 23, Tools.Basic 2): the causes that could be told apart now carry their code (rename refusal, hover on a non-symbol node, impact-analysis lookup miss, InspectSymbol pass-through, ProjectDoc write failures; 2 literals removed, baseline 70 to 68). The rest are unclassified catches, internal-state failures or unreachable defensive branches and stay under ExceptionCodeUseRatchetTests. Tests: Engines.Basic 3535, Services.Basic 400, Tools.Basic 1765, 0 failures.

## Member view range fields - resolved (2026-12-13)

Member view range fields (2026-12-12) - add `returnedStartLine`/`returnedEndLine` when cut, rename to `memberStartLine`/`memberEndLine`, and `ReadFile`/`GetMethodSource` descriptions say to pass `endLine` when continuing; effort M - [decisions](findings/finding_inbox_triage_2026-12-12.md)

Evidence: punchlist #14; member.memberStartLine/memberEndLine replace startLine/endLine, returnedStartLine/returnedEndLine added when the source is cut, ReadFile/Member/GetMethodSource descriptions name the endLine to pass; MemberSourcePagingTests, ToolResultMarshallerOnModeTests; tool surface goldens regenerated (also picks up the SemanticFindReplace description from 222e3c19)

## StopServer with default keepToolsets lost an enabled toolset - resolved (2026-12-13)

`StopServer` with default `keepToolsets` lost a toolset enabled by `McpToolsetControl` (2026-12-12) - check the probe's `launch.log` and `StopServer` text first (a server without `--tab-state-dir` saves nothing), add a test and fix only if it reproduces, and correct the `EnabledToolSetsChanged` comment in `ServiceRegistrationExtensionsBasic.cs` (the code uses `RuntimeNamesChanged`); effort S

Evidence: punchlist #15; reproduced with --mode=claude-lean,subagenteval (the joined mode name did not match claude-lean, so no tab toolset store was registered); fixed in LegacyArgsFor; StopServer without --tab-state-dir now names runtime tool changes it will not keep; ToolSurfaceArgsTests.ModeList_WithClaudeLean_RegistersToolsetControlDependencies, McpServerStatusToolsetCountTests.StopServer_NoTabStateDir_NamesRuntimeEnabledToolsThatAreLost

## Typed transcript ToolResultFormat field - resolved (2026-12-13)

Typed transcript `ToolResultFormat` field (2026-11-26) - type it as the existing enum (string today, `AgentTranscript.cs`, written in ModelAgentRunner), still writing and reading the lower-case `json`/`plain`/`xml` strings, pinned by a round-trip test (the `ReasoningReplayMode` record half was dropped 2026-12-12); effort S - [plan](plans/closed/plan_triggered_thinking_reasoning_as_content.md)

Evidence: punchlist #16; AgentTranscript.ToolResultFormat is the ToolResultFormat enum with lower-case JSON member names; ToolResultFormatRunnerTests.TranscriptFormat_RoundTripsAsLowerCaseText

## A not-found answer notes the caller's own removal too - resolved (2026-12-13)

A not-found answer notes the caller's own removal too (2026-12-12); effort S - [decisions](findings/finding_inbox_triage_2026-12-12.md)

Evidence: punchlist #13; the own-removal note is returned on its own by both the single-file and cross-file lookups (NotFoundEvidence.cs); NotFoundEvidenceTests.OwnRemovalAlone_OneNote_AndNoGitNote, AcrossFiles_OwnRemovalAlone_OneNote, AcrossFiles_OwnRemovalsDoNotCrowdOutForeignNote

## Close plan_error_codes_follow_cause - resolved (2026-12-13)

Close plan_error_codes_follow_cause (2026-12-12) - check its unverified leftovers, fix or record each, close the plan and keep a PARKED line for the `CodeTransformTools` conversion; effort S - [plan](plans/closed/plan_error_codes_follow_cause.md)

Evidence: 8cdcc343 (RetryFailedChanges NotFound; BatteryTwentyTests RetryFailedChanges_NoFailedChanges_IsNotFound); plan moved to plans/closed/ with a "Closing check" section

## replaceInvocation signature refusal groups call sites - resolved (2026-12-13)

`replaceInvocation` signature refusal groups call sites into compatible and incompatible (2026-12-12) - by how the result is used, with examples; nothing is rewritten; effort S - [decisions](findings/finding_inbox_triage_2026-12-12.md)

Evidence: punchlist #12 commit; SemanticFindReplaceConstructionTests ReplaceInvocation_ReturnOrConstraintDiffers_RefusesWithGroupedSites

## replaceInvocation rewrites calls inside the target type - resolved (2026-12-13)

`replaceInvocation` rewrites calls inside the target's type (2026-12-12) - all except those in the target method; list them for recursion review with a `// TODO:` at each; effort M - [decisions](findings/finding_inbox_triage_2026-12-12.md)

Evidence: punchlist #11 commit; InvocationReplacerExtensionTests Extension_InsideTargetContainingType_FlagsSiblingAndSkipsTargetMethod, SemanticFindReplaceConstructionTests ReplaceInvocation_InsideTargetType_FlagsAndCommentsRewrittenSitesOnly

## convert_out_params_to_value_tuple messages - resolved (2026-12-13)

`convert_out_params_to_value_tuple` messages (2026-12-12) - stop suggesting `contextSnippet` (not forwarded) and say nothing was written; effort S - [decisions](findings/finding_inbox_triage_2026-12-12.md)

Evidence: punchlist #10 commit; CodeTransformToolsOutcomeTests ConvertOutParamsToValueTuple_OverloadedName_RefusalOffersNoSelectorRetryCall

## Leak scan reads every Dispose body - resolved (2026-12-13)

The leak scan reads every `Dispose` body, including expression bodies (2026-12-12) - check: the `Dispose()`/`Dispose(bool)` pattern yields no "never disposed" row; effort S - [decisions](findings/finding_inbox_triage_2026-12-12.md)

Evidence: punchlist #9 commit; NewImplementationsTests DetectMemoryLeaks_NoFlag_WhenDisposeForwardsToBlockOverloadThatDisposesConditionally and _OneRow_WhenExpressionBodiedDisposeDisposesOneOfTwoFields

## invertBoolean alias retarget keeps the Document on each site - resolved (2026-12-13)

`invertBoolean` alias retarget keeps the Document on each site (2026-12-12) - drop both path lookups; refuse with the cause (not accessible, or access not checked) and a retry call; effort S - [decisions](findings/finding_inbox_triage_2026-12-12.md)

Evidence: 88544ac1; SemanticReplaceEngineTests alias retarget tests (run detached)

## Multi-variable field writes are refused - resolved (2026-12-13)

Multi-variable field writes are refused (2026-12-12) - `Member` remove, or a replace that drops a sibling, on `int a, b;` shows the split; `InlineField` refuses the same (it inlines the first variable's value); the field usage check looks up each variable's symbol; effort S - [decisions](findings/finding_inbox_triage_2026-12-12.md)

Evidence: punchlist item #6: MultiVariableFieldGuard (TargetIneligible with a ReplaceSnippet split); usage check per variable symbol; MemberAddReplaceViewTests, MemberRefactoringTests, BugFixTests

## Linked-file projectName refusal gives ready retry calls - resolved (2026-12-13)

Linked-file `projectName` refusal gives ready retry calls (2026-12-12) - `ResolveRenameTargetBySnippetAsync` adds one `RenameSymbol` call per project that contains the file, like its ambiguous branch, with a test; effort S

Evidence: punchlist item #5: one RenameSymbol call per containing project; RenameSymbolSnippetRouteTests

## Member(replace) of a type declaration refuses with a ReplaceRange call - resolved (2026-12-13)

`Member(replace)` of a type declaration refuses with its kind and a `ReplaceRange` call instead of NotFound (2026-12-12); effort S - [decisions](findings/finding_inbox_triage_2026-12-12.md)

Evidence: punchlist item #7: TargetIneligible with kind, lines and a ReplaceRange call; MemberRefactoringTests

## ConstructorParameter(add) says when it creates a constructor - resolved (2026-12-13)

`ConstructorParameter(add)` says when it creates a constructor (2026-12-12) - on a class with no instance constructor (static-only included) the success text adds that a public constructor was created, behaviour unchanged, with a test; effort S

Evidence: punchlist item #4: DocumentEditResult.ConstructorCreated and a success sentence

## UsingDirective add with simplifyExisting formats only what it shortened - resolved (2026-12-13)

`UsingDirective` add with `simplifyExisting` formats only what it shortened (2026-12-12) - plain add is already fixed; check: on a misindented file the diff has only the using and shortened lines; effort S - [finding W21](findings/finding_inbox_triage_2026-12-12.md)

Evidence: punchlist item #2: the whole-document format after Simplifier was removed; AddUsingDirectiveFormatCharacterizationTests

## All-miss attribute remove batch returns NotFound - resolved (2026-12-13)

An all-miss attribute remove batch returns NotFound (2026-12-12) - like the single route (today InvalidArgument); partial misses stay successful with `NoEffectEdits`; effort S - [finding W9](findings/finding_inbox_triage_2026-12-12.md)

Evidence: punchlist item #1: ModifyAttributeBatch returns NotFound when every edit is a remove and none matched; ModifyAttributeBatchTests

## Move PersistentWorkspaceManager into Engines.Workspace - resolved (2026-12-13)

Move PersistentWorkspaceManager out of Common into `RoslynSentinel.Engines.Workspace` (approved 2026-12-13) - [plan](plans/closed/plan_move_persistent_workspace_manager_into_own_project.md); effort S

Evidence: 968fb0b0; plan_move_persistent_workspace_manager_into_own_project

## UnwrapResultEnvelope tool - resolved (2026-12-13)

`UnwrapResultEnvelope`: tool that rewrites envelope-returning service methods (2026-12-13) - run `/implement-plan`; after the `Common` namespace sweep; effort M - [plan](plans/closed/plan_envelope_unwrap_tool.md)

Evidence: 6f11374b; plans/closed/plan_envelope_unwrap_tool.md

## Services.Advanced extraction, part 1 - resolved (2026-12-13)

Extract the `Tools.Advanced` logic into seven `*Service` classes, `Services.Advanced` part 1 (2026-12-13, owner approved) - run `/implement-plan`; waits for a clean tree; effort M - [plan](plans/closed/plan_extract_advanced_services.md)

Evidence: 66cda7ea..5788357a; five test projects 0 failures; plans/closed/plan_extract_advanced_services.md

## Common hub-family namespace sweep (roadmap Phase 4.0b) - resolved (2026-12-13)

Common hub-family namespace sweep, second plan of roadmap Phase 4.0b (2026-12-01) - WorkspaceManagement, EditApplication, OperationLedger, NotFound, ErrorVocabulary, Lookup, CallContext into family namespaces; run after the roadmap Phase 4.3 Build/RunTest move is closed (owner, 2026-12-12); effort L - [plan](plans/closed/plan_common_hub_family_namespace_sweep.md)

Evidence: 75dbe876..9ede3f6c; fast runs on 037315c1, 0 failures; plans/closed/plan_common_hub_family_namespace_sweep.md

## Move the Build/RunTest engines into `Engines.BuildTest`, roadmap Phase 4.3 - resolved (2026-12-13)

Move the Build/RunTest engines into `Engines.BuildTest`, roadmap Phase 4.3 (2026-12-12) - 9 steps; runs before the hub-family sweep and the concurrent RunTest plan; effort M - [plan](plans/closed/plan_isolate_build_test_area_into_own_project.md)

Evidence: IMPLEMENTED 2026-12-13. 4f0e890d, ef44c78f, b4a24724, 16288df5, f84d7d32, dc6cdb90, 72e751eb, c410751b, docs 7acaf1e7.

## Hook test FC3 expected a block the server no longer needs - resolved (2026-12-12)

`friction-cases.Tests.ps1` FC3 wanted DENY for `ReplaceSnippet` with `filePath` beside `batchEdits`; both the hook and the server accept that shape, so the case now expects allow and the outdated hook header comments are corrected.

Evidence: `friction-cases.Tests.ps1` pass=17 fail=0

## Dogfood hook blocked a single-quoted argument holding a backtick - resolved (2026-12-12)

`Remove-QuotedProse` kept any quoted literal holding a backtick, so prose naming a git command was read as one; only double-quoted literals are kept for a backtick now.

Evidence: `enforce-dogfood.Tests.ps1` pass=256 fail=0, with a new case for the drill command

## Record a run's worktree and check the checkout at the steps that write - resolved (2026-12-12)

Record a run's worktree and check the checkout at the steps that write (2026-12-12) - includes the hook fix above; run `/implement-plan docs/current/plans/plan_worktree_location_check.md`; effort M - [plan](plans/closed/plan_worktree_location_check.md)

Evidence: 4a8a31e3, 5ec00779, drill 41c1d325 and 4cf056d1

## Hooks treated a -wt- sibling worktree as outside the repo - resolved (2026-12-12)

`enforce-dogfood.ps1` treats a sibling git worktree as outside the repo (2026-12-12) - built-in Read of its `.cs` is allowed; TODO at `.claude/hooks/enforce-dogfood.ps1:64`; effort S

Evidence: 4a8a31e3 (repo-roots.ps1; `RoslynSentinel-wt-*` siblings only); enforce-dogfood.Tests.ps1 pass=255 fail=0; drill: built-in Read denied in RoslynSentinel-wt-drill.

## Hook test relied on a missing RoslynSentinel-TestRuns folder - resolved (2026-12-12)

The `git -C <sibling dir sharing repo-name prefix> status` case in `enforce-dogfood.Tests.ps1` now runs on a fixture that creates the folder (plan_worktree_location_check, Step 1).

## Full-suite staleness warning - resolved (2026-12-12)

Full-suite staleness warning needs investigation (2026-12-12) - scheduled task RoslynSentinel-NightlyFullRun already runs the suite daily at 06:00; the server commit warning still fires after 40 fast runs and in every solution with no marker, with no off switch (options: a Claude Code hook, or silent without a marker); effort S - [finding W17](findings/finding_inbox_triage_2026-12-12.md)

Evidence: 258b1edd deleted the marker and its warnings; the nightly run and its session-start line replace it (plan_session_test_run_policy, D3).

## Build/RunTest results carry their own failure data; RunTest saves each run (plan_build_runtest_result_dtos) - resolved (2026-12-12)

Build/RunTest results carry their own failure data; RunTest saves each run to files (2026-12-12) - roadmap Phase 4.2b, 10 steps; effort L - [plan](plans/closed/plan_build_runtest_result_dtos.md)

Evidence: cc33f949..896c6a91; full run at 1472724b 14672 passed, 0 failed; live red Build and failing/incomplete RunTest checked

## Unverified wrong-write reports - resolved (2026-12-12)

Unverified wrong-write reports (2026-12-12) - six reports not reproduced (Member remove of one variable in `int a, b;`, containerName dropped by Member, bare-name write creating a new file, ExtractMethod type pick, a Member replace NotFound on a record, ChangeSignature containerName on primary constructors); effort S - [finding W2](findings/finding_inbox_triage_2026-12-12.md)

Evidence: todo review 2026-12-12: four stale (ExtractMethod pick a702873d; primary-constructor containerName 2153a047; lookup audit examples and bare-name write fixed in source); multi-variable field and Member(replace) of a type moved to their own READY lines

## INBOX lines already fixed - closed at triage (2026-12-12)

Evidence is from two read-only agents reading current source; not re-run.

- RecordSearchOutcome doc comment cited a removed field - ICircuitBreaker.cs:74 now says "that search's match count".
- value_task transform picked the interface method - the line itself records the fix in plan_resolver_foundation F14.
- Unused ReadFilePagingLoopTests page constants - no match in the file.
- ExtractConstant literal fallback and containing-type pick - refuses more than one distinct literal; tracks the type by annotation.
- ApplyAttributeBatch and ReplaceAttribute picked the first attribute of a kind - both refuse as Ambiguous on more than one match.
- NamedArguments and QualifyCrefs resolved the wire path directly - both use WriteTargetResolver.ResolveAsync.
- SemanticFindReplace NRE on parameterless FirstOrDefault - blocker moved to blockers/closed/ on 2026-12-12.

## Intent selection part B: migrate bare First/Last/Single to the helpers, ban them per project (RS0030), retire the First* ratchet rules - resolved (2026-12-12)

Intent selection, part B: migrate bare First/Last/Single, ban them per project with BannedApiAnalyzers (2026-12-12) - gated on part A; about 800 sites in 17 projects, RS0030 at zero per project, ratchet cut to the indexer rule; effort L - [plan](plans/closed/plan_explicit_intent_selection_migration.md)

Evidence: plan_explicit_intent_selection_migration Steps 1-10: 9da72122, 30227e6f, f257fe19, 0605de33, Step 5 e42e055f..30d4f40b, Step 6 c3c0a1d7 and a3143196, Step 7 76ef3a95 (enforce), Step 8 c373eac5, Step 9 5c35b974; RS0030 at 0 in every production project; full run of 5c35b974 15042 tests 0 failures

## INBOX: the two FirstMatchRatchetTests rules keep separate baselines - resolved (2026-12-12)

The two FirstMatchRatchetTests rules kept separate baselines (in-code dictionary with reasons, docs/known-symbol-picks.txt without) - resolver plan 4 Step 20.

Evidence: rule 1 (name-keyed picks, in-code `Baseline`) was retired in plan_explicit_intent_selection_migration Step 9, commit 5c35b974; the one remaining rule uses docs/known-symbol-picks.txt only

## Intent selection part A: helper family, SemanticFindReplace extension-syntax fix (TOOL-GAP closed), pick classification - resolved (2026-12-12)

Intent selection, part A: helper family, `SemanticFindReplace` extension-syntax fix, pick classification (2026-12-12) - `IntentSelection` helpers in `Common.Utilities` (AnyOne, FirstInOrder, LastInOrder, ExactlyOne), closes the TOOL-GAP that `replaceInvocation` skips every extension-syntax call (124 of 124 in `Engines.Basic`), and a reviewed intent class for the baselined picks; effort L - [plan](plans/closed/plan_explicit_intent_selection_helpers.md)

Evidence: 8abf193d (IntentSelection + IntentSelectionHelperTests); 8dad331e (replaceInvocation retargets extension-syntax calls; closes the TOOL-GAP that skipped 124 of 124 sites in Engines.Basic; InvocationReplacerExtensionTests); e367160e and 5ffa40b6 (docs/pick-intent-classification.txt, owner-approved); full run on e367160e 0 failures; plan_explicit_intent_selection_helpers

## Resolver plan 5, Basic write residue (plan_resolver_write_residue) - resolved (2026-12-11)

Resolver plan 5, Basic write residue (2026-12-11) - fixes 10 wrong-target writes among the Basic first-match picks (SafeDelete and Member(remove) on partial types, primary-constructor ChangeSignature, RemoveConstructorParameter, MoveMember partial target, duplicate and multi-list attributes, local-function and nested-type snippets, NamedArguments, ExtractConstant/ExtractMethod re-finds, explicit preferredTarget), migrates 35 ad-hoc picks onto shared helpers and classifies the rest of the Basic table; 25 steps, 14 waves; effort L - [plan](plans/closed/plan_resolver_write_residue.md), [finding](findings/closed/finding_write_capable_symbol_picks_remaining.md)

Evidence: Steps 1-25 committed 04555a45..23abe969, closing commit carries Closes: plan_resolver_write_residue; full test pass 0 failures at 532646ed; finding classification of the 89 Basic members

## Roslyn Features host adapter - resolved (2026-12-11)

Roslyn Features host adapter (2026-12-11) - one shared adapter in a new `Engines.RoslynFeatures` trial project that composes Roslyn Features headless (refactoring providers, code fixes, IDE analyzers, ExtractInterface by reflected options) and returns typed results for the write chokepoint, plus an Experimental `use_index_from_end_roslyn` smoke path; prerequisite for every audit candidate below; 11 steps; effort L - [plan](plans/closed/plan_roslyn_features_host_adapter.md)

Evidence: 6b447dd2, 0f1612fe, ca8d45dc, 53352378, 12bbbf1d, cfe9c5c5, f3f40098, 2dd64d72, 9fd2e5b6, 7882123d, b528c348; full run 14517 passed, 0 failed; rehome follow-up in TODO.md

## Resolver plan 4 of 4, reads and ratchet - resolved (2026-12-11)

Resolver plan 4 of 4, reads and ratchet (2026-12-09) - read-side picks refuse or disclose, exact retry call per candidate row, override/implementation families as one usage target, `TraceVariableLifetime` (D19), `Search(references/callers)` signature and `symbolKind`, `containerName` on every tool, wider ratchet; APPROVED 2026-12-10, 21 steps; effort L - [plan](plans/closed/plan_resolver_reads_and_ratchet.md)

Evidence: IMPLEMENTED 890c7095..13904f54 (warning fix 28d632a5); whole-solution build and every test project passed at 13904f54 with 0 failures

## Roslyn Features engine audit - resolved (2026-12-11)

Roslyn Features engine audit (2026-12-11) - per engine operation a call, copy or keep verdict against Roslyn Features at the 5.12.0 pin; the headless public-API route is probed (refactorings, code fixes, IDE analyzers; ChangeSignature and ExtractInterface through reflected options); plus a host adapter proposal and VS Code prior art; read-only, 14 steps; effort L - [plan](plans/closed/plan_roslyn_features_engine_audit.md)

Evidence: plan_roslyn_features_engine_audit (plans/closed/); finding findings/finding_roslyn_features_engine_audit.md; commits 9319341f..1fd0cd6f

## Six parameter-rename INBOX findings - resolved (2026-12-11)

- 2026-12-10 18:15 and 22:05: the rename cascade no longer expands downward from a metadata member (`1f6718fb`).
- 2026-12-10 20:00: ChangeSignature renames in the same call, so the one-ready-call-per-parameter refusal is gone (`d7be5b54`).
- 2026-12-10 21:00: parameter renames no longer report residual code hits that bind to another symbol (`89934777`).
- 2026-12-10 22:00: a reorder, add or remove rewrites every override and interface declaration (`bf3651bd`).
- 2026-12-10 23:30: every document of a linked file is updated (`8985bb3f`).

Evidence: plan_parameter_rename_phase2.

## Parameter rename phase 2: ChangeSignature renames and rewrites the hierarchy - resolved (2026-12-11)

Parameter rename phase 2 (2026-12-10) - `ChangeSignature` renames parameters (alone or mixed with reorder/add/remove) and rewrites the whole hierarchy, interface pairs included (covers "Make ChangeSignature change both together"); linked-file write fix first; parameter type change not built; effort L - [plan](plans/closed/plan_parameter_rename_phase2.md)

Evidence: 8985bb3f, 23285580, 1f6718fb, 89934777, 9e4a9ca1, d87ae49b, ae916ed7, bf3651bd, 29bf730e, 996bf712, 24cbe204, cb638bf7, 6360dd21, d7be5b54, e22caafb, 108959fd

## ChangeSignature changes interface and implementations together - resolved (2026-12-11)

Make ChangeSignature change both together (2026-12-08) - change an interface member and its implementations in one operation instead of refusing the pair; owner decision in the resolver plan (Q25), related to the parked refusal item below; effort L - [plan](plans/plan_shared_symbol_resolver_refuses_wrong_targets.md)

Evidence: bf3651bd, 29bf730e, 996bf712, d7be5b54 (plan_parameter_rename_phase2); ChangeSignatureHierarchyTests, ChangeSignatureRenameToolTests

## Parameter and local rename via RenameSymbol - resolved (2026-12-10)

Parameter and local rename via `RenameSymbol` (2026-12-10) - snippet route (`filePath` + `contextSnippet` + `symbolName`), `renameCounterparts` cascade, scoped residual scan, ChangeSignature refusal with a ready call; unblocks resolver plan 4's `containingType` rename after Step 7; ChangeSignature rename and type change are phase 2; effort L - [plan](plans/closed/plan_parameter_rename.md)

Evidence: 54f02c55, 37161c9d, c9fe4ff7, f9755746, 642a44bc, e7cc7de8, c77d03f1, 65c501f5

## Resolver plan 3 of 4, narrowing parameters - resolved (2026-12-10)

Resolver plan 3 of 4, narrowing parameters (2026-12-09) - signature inside `methodName` for `GetMethodSource` and `ChangeSignature`, `containerName` on `ChangeSignature`, `containingType` on `FindReferences`, D35 `Member(remove)` precheck, selector-gap reference doc and `CLAUDE.md` line; the hash selector is dropped (parked idea); 11 steps; effort M - [plan](plans/closed/plan_resolver_selector_parameters.md)

Evidence: plan_resolver_selector_parameters 11 steps; full suite 0 failed on f6670a40

## Build/RunTest engines report facts, the tool layer writes the text (roadmap Phase 4.2) - resolved (2026-12-09)

Build/RunTest engines report facts, the tool layer writes the text, roadmap Phase 4.2 (2026-12-09) - 20 steps in 12 waves: `CallArgs`, three fact families with renderers, producers per area, `isCallable` leaves `BuildEngine`, not-found kinds, gate-busy detail; owner-decided wire changes recorded in the plan; effort L - [plan](plans/closed/plan_build_runtest_facts_extraction.md)

Evidence: plan_build_runtest_facts_extraction: 4466a99f..2729ccdf; full run at 2729ccdf 14425 tests, 0 failed

## Resolver foundation, plan 1 of 3 - resolved (2026-12-09)

Resolver foundation, plan 1 of 3 (2026-12-08) - lookups act on the named target or fail: shared resolver in `Engines.Core`, exact `containerName`, no silent picks, `SafeDelete`, `InlineMethod` and `InlineClass` fixes; starts after the result envelope plan is IMPLEMENTED; effort L - [plan](plans/closed/plan_resolver_foundation.md) - [finding](findings/closed/finding_lookups_pick_wrong_target_on_first_match_or_fallback.md)

Evidence: plan_resolver_foundation IMPLEMENTED 2026-12-09; code HEAD e6e0b312, full suite 0 failed (1141 s); commits listed in plans/closed/plan_resolver_foundation.md

## Result envelope step 6 plan 2: statusMessage, warningDetails and findings leave the envelope - resolved (2026-12-08)

Result envelope step 6 plan 2, roadmap Phase 4.1e (2026-12-07) - `statusMessage`, `warningDetails` and `findings` leave the envelope for `otherData`; effort L - [plan](plans/closed/plan_result_envelope_status_message_warnings_findings.md)

Evidence: Plan plans/closed/plan_result_envelope_status_message_warnings_findings.md, commits 6a48c04c to 3570d248; full suite green at 410df6c8 (all projects, 0 failed)

## RenameSymbol success dropped the write-safety findings - resolved (2026-12-08)

INBOX 2026-12-08 20:30: RenameSymbol success return appears to put apply.Findings (write-safety findings) in neither the envelope nor the payload - code reading, not tested - RefactoringSignatureService.cs:304-322.

Evidence: fixed by d1ffdfcf (result envelope plan 2, step 6)

## Bare offload pointer for a successful write with many findings - resolved (2026-12-08)

INBOX 2026-12-08 19:10: A successful write with many findings returns a bare offload pointer with no changeId or status, and its resultId holds an emptied successData - 3 ChangeNamespace calls in session transcripts.

Evidence: fixed by 726233c2 (step 15); ToolResultMarshallerOnModeTests.ManyItems_KeepsChangeIdAndStatus and ManyItems_StillOverThresholdAfterTheCut_ReturnsTheFullTextForTheBackstop

## Side-payload response just under the threshold became a bare pointer - resolved (2026-12-08)

INBOX 2026-12-08 19:10: A side-payload response just under the threshold is pushed over it by the largeResult block added after the size check - 1 RunTest call, 19283 chars against 19200.

Evidence: fixed by 726233c2 (step 15); ToolResultMarshallerDetachedTests.AtThreshold_StaysInline

## Plan: Move the 9 unwrapped [McpServerTool] methods to SentinelCallToolResult<T> - resolved (2026-12-08)

Plan: Move the 9 unwrapped [McpServerTool] methods to SentinelCallToolResult<T> - [doc](plans/closed/plan_wrap_unwrapped_tool_returns_in_sentinel_call_tool_result.md)

Evidence: IMPLEMENTED 2026-11-05 (295c2227; full solution run 6542 tests, 0 failed; live check after restart passed).

## Plan: guard test placement (core-subject tests out of Advanced test projects) and share the test helpers that keep being copied - resolved (2026-12-08)

Plan: guard test placement (core-subject tests out of Advanced test projects) and share the test helpers that keep being copied - [doc](plans/closed/plan_test_placement_guardrail_and_shared_test_helpers.md)

Evidence: IMPLEMENTED 2026-11-24 (Steps 1-10d; commits in the step status below). The optional namespace tidy (D3) was done later in 2629f858.

## Mutation breaker directive named a tool that does not exist - resolved (2026-12-07)

- [OPEN] Mutation breaker directive names a tool that does not exist (2026-12-07) - it said "until reset_breaker is called by the user", but the tool is ResetMutationBreaker

Evidence: 13e4713b; MutationCircuitBreaker.cs now names ResetMutationBreaker (found by the 2026-12-08 guidance tidy)

## Namespace tidy of moved test files - superseded (2026-12-08)

Tool for tidying the namespaces of moved files (2026-11-30). ChangeNamespace already accepts a folder; the batch form is the TODO.md entry "TOOL-GAP: no batch namespace tool".

Evidence: 2629f858 did the test namespace tidy, enforced by TestNamespaceRatchetTests

## Workspace stale on every load: apphost.exe access denied - resolved, no code change (2026-12-08)

INBOX 2026-12-08 13:07: LoadSolution marked the workspace stale ("CreateAppHost" task failed, access denied on RoslynSentinel.Server.Advanced\obj\Debug\net10.0\apphost.exe) while an HTTP server started from the repo's own bin\Debug was running.

Evidence: after the owner stopped that server, a forced LoadSolution succeeded without the stale mark and apphost.exe was rewritten. If it comes back, stop the server running from bin\Debug

## Result envelope step 6, plan 1: paging and count fields - resolved (2026-12-08)

Result envelope step 6, plan 1: paging and count fields leave the services (2026-12-08) - [plan](plans/closed/plan_result_envelope_paging_and_counts.md)

Evidence: 58b16430..637271b2; full suite at ba131007, 0 failures

## No tools/list_changed after a restart for 2026-07-28 stdio clients - resolved (2026-12-08)

INBOX 2026-12-08 10:45: a stdio client on 2026-07-28 gets no tools/list_changed after a launcher-started restart: the filter waits for the `initialized` notification, which that revision does not send.

Evidence: 0a9705c0 registers `ToolListSubscriptionHandler` for both transports, so a client is notified when it subscribes; `McpToolsetControlTests.RestartedStart_ClientOn20260728_GetsOneListChangedWhenItSubscribes` and `OpenSubscription_ClientDisconnect_EndsTheSubscriptionAndStopsTheHost`. Live (wire log of Claude Code 2.1.339 over stdio, server started directly, answered the probe in 2.6 s): it stayed on 2026-07-28, subscribed, and got the acknowledgement and one tools/list_changed.

Why launcher-started sessions negotiated 2025-11-25 (measured 2026-12-08, before the faster start below): Claude Code sends `server/discover` first and falls back to `initialize` after about 3 s without an answer (2.93 s in two runs with the server delayed 6 s and 15 s). A launcher start took about 5 s at best (launcher script about 2.5 s, server about 2.5 s before it reads stdin), so both requests were already queued when the server started reading. No setting for the 3 s was found; the 90 s connection timeout does not change it. On 2025-11-25 tool-list changes arrive through the broadcast, so nothing is lost

Faster start (2026-12-08): background work after startup (1a2c07e4), a detached sweep (ca1c843f), and tool schemas built on first use (e8f84b0d) bring a launch on an existing Release build to 3.1-3.3 s on an idle machine, so Claude Code 2.1.339 through the launcher still falls back to 2025-11-25 (4 of 4 runs). ReadyToRun (680a4f21) brought it to 2.6-2.8 s and kept 2026-07-28 in 3 of 3 runs, but doubled the build time; dropped again by owner decision 2026-12-08

## HTTP tool-list push over 2026-07-28 subscriptions - resolved (2026-12-08)

HTTP tool-list push over 2026-07-28 subscriptions (2026-12-01) - owner 2026-12-07: do not switch to `Stateful` sessions; the goal is to stay on 2026-07-28 and set up `subscriptions/listen`; outcome G saw Claude Code 2.1.339 send no subscription, cause not checked - [plan](plans/closed/plan_stateless_http_toolset_enablement.md)

Evidence: 70d3659f adds `ToolListSubscriptionHandler` on the HTTP host; 6 new tests in `HttpToolsetEnablementTests`; live: Claude Code 2.1.339 over HTTP stayed on 2026-07-28, subscribed, and found `TypedMember` right after the enable without a reconnect. Cause: the stateless SDK path does not advertise `tools.listChanged` or grant a subscription without a custom handler

## ModelEval test project placement - resolved (2026-12-08)

Move the remaining model-free Tests.ModelEval fixtures into Tests.Harness (2026-11-23) - piecemeal moves parked for one placement session over the eval test projects; unpark when that session writes its placement plan - [issue](issues/closed/issue_modeleval_test_project_placement.md)

Evidence: 044c2215, 2629f858 (plan_live_model_test_project): live fixtures moved to Tests.ModelEval.Live; offline fixtures stay in Tests.ModelEval and now run in the nightly selection

## Live plan-mode check for the read tools (punchlist #13) - resolved (2026-12-07)

Live plan-mode check for the `ReadOnly = true` read tools (2026-11-22) - code half done and recorded in CLOSED.md; remaining: a live Claude Code plan-mode call of ReadFile on a restarted server must succeed (owner morning checklist); effort S

Evidence: ReadFile succeeded in Claude Code plan mode on a restarted server (build 992a2759), 2026-12-07

## Toolset stage G small leftovers (punchlist #31) - resolved (2026-12-07)

Toolset stage G small leftovers (2026-12-01) - one test stays on the obsolete `SetEnabled` until McpServerStatus can name the toolset of a tool enabled by name (it reports a bare `toolset:`; code TODO at ExposedBy in ServerStatusTools.cs); order and comments done (d08e1565); effort S

Evidence: 002af7cc (with d08e1565); owner decision 2026-12-07: ExposedBy is toolset:<name> or runtime; McpServerStatusToolListingTests

## Expose ConvertMethodToPropertyAsync (punchlist #63) - resolved (2026-12-07)

Expose ConvertMethodToPropertyAsync (2026-11-29, rest done in ff1a9c05) - the engine rewrites call sites and is tested, but no ApplyMethodCodeTransform transform writes, so exposing it there needs a write step (owner decision: write through validate-and-apply with dryRun, or return Changes only); code TODO in CodeTransformTools.ApplyMethodCodeTransform; effort S

Evidence: d0ed0af8, 992a2759; owner decision 2026-12-07: transform convert_method_to_property writes through validate-and-apply with dryRun; CodeTransformMethodToPropertyTests

## Flaky and load-sensitive tests (punchlist #12) - resolved (2026-12-07)

Flaky and load-sensitive tests (2026-12-07) - code done (94a35f39, 22be709f; the warm-up metrics CSV had no marker left after e8a0e6af); remaining: three full runs with 0 failures (git timeouts moved to the concurrent RunTest entry); effort S

Evidence: 94a35f39, 22be709f; full runs with 0 failures at 91e63acc, 2ebc7e31 and f3886ecb; no flaky comment left in the Move test files

## Build-warning baselines regenerated (punchlist #18) - resolved (2026-12-07)

Build-warning baselines are empty (2026-12-02) - both `docs/known-build-warnings.*.txt` hold only headers while the build reports about 130 warnings; run `scripts/build.ps1 -UpdateBaseline` per flavor and check the parser if still empty; effort S

Evidence: build.ps1 -UpdateBaseline for both flavors: Solution 131 warnings, all in test projects; Advanced 0, which is correct

## Ratchet test gaps (punchlist #27) - resolved (2026-12-07)

Ratchet test gaps (2026-12-07) - the literal ratchet misses `.GetString()` checks (the SourceCountBaseline move and header totals are done, 9097702f); effort S

Evidence: 292b852d, 9097702f; LiteralErrorCodeRatchetTests

## Engine rewrite edge cases (punchlist #26) - resolved (2026-12-07)

Engine rewrite edge cases (2026-12-07) - tuple conversion skips expression bodies (OutParamRefactoringEngine.cs:255); code TODO; the AsSpan and invertBoolean parts are done (2345b755, 9f3eae26); effort S

Evidence: 292b852d, 2345b755, 9f3eae26; NewFeaturesTests

## Search folder glob hides test-project hits (punchlist #35) - resolved (2026-12-07)

Search folder glob can still hide test-project hits (2026-12-07) - `GlobNamesTestProject` matches project names, not folder names such as `RoslynSentinel.Tests.Basic/`; effort S

Evidence: 1646e8c7; SearchSolutionTextIncludeTestsTests

## Agent loop stop reason for an incomplete response (punchlist #32) - resolved (2026-12-07)

Agent loop has no stop reason for an incomplete response (2026-11-30) - ModelAgentRunner does not catch ResponseIncompleteException; effort S

Evidence: 11d9509a; RunnerToolHostTests

## Confirmation-code leftovers (punchlist #30) - resolved (2026-12-07)

Confirmation-code leftovers (2026-11-30) - ToolEnums.cs:124-131, ToolOptionAttribute.cs:54, the `ConfirmationRequired` doc in SentinelCallToolResult.cs, dead tests in ApplyDiffSizeGuardTests; effort S

Evidence: a5f424fa; ApplyDiffSizeGuardTests

## MultiDocumentEditResult dead code (punchlist #19) - resolved (2026-12-07)

MultiDocumentEditResult is dead code (2026-12-07) - only ResultStatusTests uses it; effort S

Evidence: a5f424fa; logged in reference_removed_code.md

## Ambiguous top-level candidates say they are top level (punchlist #6) - resolved (2026-12-07)

Ambiguous top-level candidates say they are top level (2026-12-07) - they carry `isTopLevel: true` and `containingNamespace`, omit `containingType`, and the error text says "in namespace X" (`DescribeCandidateLocations`, SymbolNavigationEngine.cs:3635); effort S

Evidence: 0092e0d4; AmbiguousCandidateTopLevelTypeTests, GenericContainerNameTests

## Lost typed facts on Build and TestInstance errors (punchlist #3) - resolved (2026-12-07)

Lost typed facts on Build and TestInstance errors (2026-11-27) - give "project has no file path" its own message (BuildEngine.cs:299) and delete `ToolTargetIneligibleException.SuggestedTool` (ToolException.cs), leaving the two other typed fields with roadmap Phase 4.2; effort S - [roadmap](plans/plan_roadmap_layering_and_project_splits.md)

Evidence: 3bf895ef; BuildEngineTests

## CallToolFailureHandler apostrophe escaping (punchlist #15) - resolved (2026-12-07)

CallToolFailureHandler escapes apostrophes unlike other refusals (2026-12-07) - serialize with WireSerializerOptions (code TODO in CallToolFailureHandler.ToFailureResult); regenerates the wire goldens A.Thrown.GoldenThrow and A.Thrown.RenderFactProbe, so do it after plan_result_envelope_status_rules releases them (raw exception text is sanitised, a45ee9dd); effort S

Evidence: d6314e34; WireGoldenTests

## ExtractMethod whole-body selector wholeBodyOf (punchlist #25) - resolved (2026-12-07)

ExtractMethod whole-body selector (2026-11-29) - expose extractEntireBody on the tool (RefactoringExtractionDocsService.cs:~290) so a long body need not be pasted as exactSourceBlock; check claude-lean budget headroom; effort S

Evidence: 853de4ea, 1f5f4b56; ExtractMethodEolEndToEndTests

## SemanticFindReplace replaceInvocation (punchlist #51) - resolved (2026-12-07)

TOOL-GAP: SemanticFindReplace `replaceInvocation` (2026-12-04) - no tool rewrites calls of one static method into another with arguments unchanged (only `replaceConstruction`); measured ~250 `TestEngines.PersistentWorkspaceManager(...)` sites in ~190 test files went through per-file ReplaceSnippet batches; suggested `operation: replaceInvocation, symbol: <method docCommentId>, factory: <target docCommentId>`; effort M - [plan](plans/closed/plan_test_workspace_fake_migration.md)

Evidence: 14f333ef, 37b828a8; SemanticFindReplaceConstructionTests

## Result envelope step 5: one isError rule across tool families - resolved (2026-12-07)

Result envelope step 5: one `isError` rule across tool families (2026-12-07) - 13 steps, no eval; run `/implement-plan`; effort L - [plan](plans/closed/plan_result_envelope_status_rules.md)

Evidence: 467d59a5..f38c1659, 18744e3f, 5c88b002; full run at 18744e3f: 0 failures; plan in plans/closed/

## ChangeSignature layout for a single argument on its own line - resolved (2026-12-07)

ChangeSignature layout for a single argument on its own line (2026-12-07) - put each new argument on its own line too and update the pinning test (ChangeSignatureLayoutTests.cs); effort S

Evidence: 957d1355, 9f3eae26; ChangeSignatureLayoutTests

## MoveMember keep modes carry private helpers - resolved (2026-12-07)

MoveMember keep modes carry private helpers (2026-11-27) - listed private helpers move without a forwarder in keep modes (RequireKeepModeEligible, MemberMoveEngine.cs:30); building a Service wrapper in one call is covered by ExtractClassWithForwarders; effort M

Evidence: 685ae82f; MoveMemberKeepDelegatorTests, MoveMemberRefusalTests

## Prune unused usings from the ExtractClassWithForwarders new file - resolved (2026-12-07)

Prune unused usings from the ExtractClassWithForwarders new file (2026-11-29) - prune them from the new file (code TODO at ExtractionSolutionOps.cs:13), with no usings knob and no change to ChangeNamespace; effort S

Evidence: c769a1b0; ExtractClassWithForwardersToolTests

## Typed signal for the removed backing field - resolved (2026-12-07)

Typed signals instead of message text (2026-12-07) - RefactoringSignatureService.cs:568, :582 matches `fieldRemoved='True'`; `Finding` has no path field; effort S

Evidence: 99fffe68, 22be709f (DocumentEditResult.BackingFieldRemoved); MemberRefactoringTests passed. No path field added to Finding: owner decision 2026-12-07, left to envelope step 6

## McpServerStatus wire size test depends on build state - resolved (2026-12-07)

McpServerStatusWireSizeTests depends on build state (2026-12-03) - fails when a newer bin/ adds the ~6,400-char `binaryStaleness` block (46,381 > 40,960), passes in a clean worktree; effort S

Evidence: 9f741e92 (stale lists capped at 5; test measures without the staleness block); McpServerStatusWireSizeTests passed

## ChildProcessCapture output truncation - resolved (2026-12-07)

ChildProcessCapture may truncate output under load (2026-12-04) - read the pipes on dedicated threads as `Git/GitProcess.cs` does and keep the partial text when a pipe stays held; done when ChildProcessCaptureTests pass and a starved-pool test receives every line; effort M

Evidence: e4c6083a; ChildProcessCaptureTests incl. RunAsync_ThreadPoolOccupied_StillDrainsEveryLine passed at 9f741e92

## One callability rule - resolved (2026-12-07)

One callability rule (2026-11-29) - route WriteToolAdviceHelper advice through `ActiveToolSurface.IsCallable` and delete `ToolToDeclaringClass`, without gating McpServerStatus on it (the failure-handler half is dropped); effort M - [plan](plans/closed/plan_tool_surface_controller_stage_e.md)

Evidence: bd072ef7; WriteToolAdviceHelperTests, ClaudeLeanModeTests, ReplaceSnippetSizeGuardTests passed at 43af1123

## ResultPager.Fit cut marked incomplete - resolved (2026-12-07)

ResultPager.Fit cut still reports the response complete (2026-12-07) - `isComplete=true` and the pre-cut line range survive the cut (code TODO at ToolResultMarshaller.cs:334); effort S

Evidence: d348dab2; ToolResultMarshallerOnModeTests

## Removing the first using keeps the header comment - resolved (2026-12-07)

Removing a file's first using drops the header comment (2026-12-05) - RoslynFormattingHelper.cs:202 restores the next token's old leading trivia (confirmed by reading); effort S

Evidence: 782ddf27; RemoveUsingHeaderTriviaTests

## False attribution note after the caller's own removal - resolved (2026-12-07)

False attribution note after the caller's own removal (2026-12-07) - when the caller's own newer write removed the term, the note says so (tool, age, reason) in both the single-file and cross-file lookups (NotFoundEvidence.cs; sighting changeId 8fe541fb); done when a test with an older foreign write and a newer own removal passes; effort S

Evidence: edacc738, 4ddd9e6e; NotFoundEvidenceTests

## Warning when only the namespace line is stripped - resolved (2026-12-07)

ReplaceSnippet warns when only the namespace line is stripped (2026-12-07) - the edit succeeds with a warning naming the moved types (code TODO above `DescribeNoTypeLeft`, WorkspaceFileEditService.cs); effort S

Evidence: 04a5500b; ReplaceSnippetNoTypeLeftGuardTests

## No-type-left refusal for the diff writers - resolved (2026-12-07)

"No type left" refusal for the diff writers (2026-12-07) - ApplyDiff (diff form) and ApplyUnifiedDiff get the refusal `DescribeNoTypeLeft` gives the snippet writers; effort S

Evidence: 04a5500b, 4ddd9e6e; ReplaceSnippetNoTypeLeftGuardTests

## LoadSolution reports what its pre-load restore skipped - resolved (2026-12-07)

LoadSolution reports what its pre-load restore skipped (2026-12-07) - keep the skip and report "N projects still unrestored; forceReload retries" (`RestoreBeforeLoadAsync`, WorkspaceProjectManagementService.cs:711); effort S

Evidence: 1b61cde7, 4ddd9e6e; LoadSolutionForceReloadRestoreTests

## Warm-up close-out: reload warm-up on by default - resolved (2026-12-07)

Warm-up close-out: reload warm-up on by default (2026-11-30) - flip the `CompilationWarmupOptions.OnReloadSetting` default, update the defaults test, regenerate `docs/generated/configuration.md`, set the plan Status IMPLEMENTED and move it to `plans/closed/` (trailer `Closes: plan_background_compilation_warmup`); effort S - [plan](plans/closed/plan_background_compilation_warmup.md)

Evidence: 4f2a0ee1; CompilationWarmupOptionsTests; plan moved to plans/closed/

## Cosmetic GitImpl names - resolved (2026-12-07)

Cosmetic GitImpl names after the rename (2026-11-29) - the _gitImpl field is done (now _gitOperations, in the Impl-to-Services rename); left: Tests.Git helpers NewGitImpl, Impl(IGitReader), CommitsThroughGitImpl (they return GitEngine, not a GitService), 2 test names, comments and assertion strings that still say GitImpl; mechanical, do with the next Git-area edit; effort S - [plan](plans/closed/plan_isolate_git_area_into_own_project.md)

Evidence: f8f864f8; Git test classes passed at 5494023c; locals named impl left as is

## Git show reads a file at a commit - resolved (2026-12-07)

Git show cannot read a file at a commit (2026-12-05) - `ref:path` fails with "Could not parse commit metadata" (GitEngine.cs:2543); effort S

Evidence: b3532021, 5494023c; GitDiffShowToolParityTests

## Stale paths in reference docs - resolved (2026-12-07)

Stale paths in reference docs and one finding (2026-12-01) - old `Common/` file paths and `Impl` names in reference_architecture_map, reference_code_file_write_paths, reference_working_conventions, finding_hand_kept_tool_classification_lists; effort S

Evidence: 81a399d8

## Tool-comparison tasks R2, N2, S1 - resolved (2026-12-07)

Tool-comparison tasks R2, N2, S1 target a removed method (2026-11-30) - scripts/tool-comparison/tasks.psd1 needs the instance `ValidateAndApplyService.ValidateAndApplyAsync` and new baselines; effort S

Evidence: 81a399d8; harness setup-only run matched; M2 and N1 baselines noted in INBOX

## WholeFileRewriteAgentTests edit arms - resolved (2026-12-07)

WholeFileRewriteAgentTests edit arms (2026-11-21) - wire `EditArmToolSurface.RegisterBasic` into WholeFileRewriteAgentTests, which also stops the EditSnippets arm showing ReplaceRange; no eval run; effort M

Evidence: 8ea61050; build and EditArmToolSurfaceTests, no eval run

## Two-spelling batch test - resolved (2026-12-07)

Two-spelling batch test expects the wrong outcome (2026-12-05) - rewrite it to expect both edits applied once on the fake (the fake is not at fault: the old edit commented out a comma) and add a real refusal case with a bare name plus a full path (PathCaseLookupRegressionTests.cs); effort S

Evidence: e894ca8e, d08e1565; PathCaseLookupRegressionTests (the refusal case asserts InvalidArgument)

## ScenarioReport label length - resolved (2026-12-07)

ScenarioReport counts any line with a colon as a Report line (2026-11-30) - DONE/Report-only grading can be satisfied from prose; effort S

Evidence: 38d68cda; ScenarioReportTests

## GitRemote after toolset enable retested (punchlist #4) - resolved (2026-12-07)

Retest the "GitRemote not callable after toolset enable" blocker (2026-12-07) - retest it: it may be stale, or a bug stops it enabling while other tools show live; effort S - [blocker](blockers/closed/blocking_error_gitremote_not_callable_after_toolset_enable.md)

Evidence: Not reproduced 2026-12-07 in a main session: enable, ToolSearch, worktree list all worked; blocker moved to blockers/closed/

## Implementer offload tripwire ignores unechoed changedFiles (punchlist #23) - resolved (2026-12-07)

Implementer offload tripwire fires on apply tools' stored changedFiles (2026-12-05) - small responses stop an implementer (.claude/agents/implementer.md:79, implementer-sweep.md:58); effort S

Evidence: .claude/agents/implementer.md, implementer-sweep.md; owner approved 2026-12-07

## CLAUDE.md sibling-project rule reworded (punchlist #22) - resolved (2026-12-07)

CLAUDE.md "sibling projects cannot see each other" is too broad (2026-11-30) - Advanced projects reference Basic ones; reword as one-way within the 40 bytes spare; effort S

Evidence: CLAUDE.md Architecture section; owner approved 2026-12-07; checked Engines.Advanced and Tools.Advanced csproj references

## Background compilation warm-up after LoadSolution - resolved (2026-12-07)

Background compilation warm-up after LoadSolution (2026-11-30) - staged pass (compilations, then per-tree semantic models) in Engines.Core with an `IWorkspaceWarmup` hook in the manager, depth/reload/debounce startup settings and a `McpServerStatus` field; measured in a spike: first TypeConsumers walk 33 s to 16 s, first Search references 7.2 s to about 4 s; Steps 1-11 built and tested, Step 12 A/B done (keep `models` as default depth: first TypeConsumers 40.3 s off, 35.7 s compilations, 19.4 s models); remaining: the reload experiment (running since 2026-11-30, see the review item below) - [plan](plans/closed/plan_background_compilation_warmup.md)

Evidence: closed by owner 2026-12-07: built (Steps 1-11, Step 12 A/B); the remaining reload default flip and plan close-out are the warm-up close-out entry in TODO.md

## Shorten the verification loop - resolved (2026-12-07)

Shorten the verification loop (2026-11-21) - fast and full runs done; left: Step 13 gate (from 2026-11-29) and E-row sharding - [plan](plans/closed/plan_shorten_verification_loop.md)

Evidence: closed by owner 2026-12-07: Step 13 gate decided, no affected-test selection plan (548 RunTest calls, fast project runs 0.1 h of 15.2 h); E-row sharding folded into the parked Full-run speed entry; plans/closed/plan_shorten_verification_loop.md

## Hand-kept tool lists review - resolved (2026-12-07)

Review the hand-kept tool lists (2026-11-28) - about ten tables classify tools (toolsets, claude-lean, error policy, oversize advice, failure routing); decide: replace `WriteToolAdviceHelper`'s table and `IsExposed` with `ActiveToolSurface` reflection, the dead `GuidanceHint` reader is deleted (3760249e, plan_render_hints_at_top_layer D37), keep or fold `FailureRouter`, drift tests for the claude-lean lists, and how `[ToolRole]`/the D-Q52 role table relate (`ToolsetCatalog` and the claude-lean lists are now data in `claude-lean.json`, plan json_toolset_definitions P1; P2 deletes the C# types); takes Q89 of the layering proposal; own session; effort M - [finding](findings/closed/finding_hand_kept_tool_classification_lists.md), [proposal](proposals/proposal_engines_report_facts_tool_layer_writes_text.md)

Evidence: closed by owner 2026-12-07: FailureRouter stays until Asyncify goes tier 2; [ToolRole] stays with layering Q89; the advice table moves to the "One callability rule" entry; set membership goes to toolset P2

## Envelope flags omit-when-default - resolved (2026-12-07)

Envelope flags omit-when-default (2026-11-27) - `SentinelCallToolResult.HasMoreData` is a non-nullable `bool`, so `"hasMoreData":false` rides on every response; make it nullable or `WhenWritingDefault` like `NextOffset`; wire-shape change for every tool, so read `references/reference_tool_response_pipeline.md` first and check tests, evals and prompts that read the field (code TODO at `SentinelCallToolResult.cs` HasMoreData); effort M

Evidence: closed by owner 2026-12-07: folded into result envelope step 6 (the steps 6-8 TODO entry)

## Forwarder retarget and cleanup gaps - resolved (2026-12-07)

Forwarder retarget and cleanup gaps (2026-11-29) - the introducer refuses a site in a nested or derived type of the holder or a second same-typed field (FixtureFieldIntroducer.cs:103, :126); code TODOs; effort M

Evidence: closed by owner 2026-12-07: not pursued until a real run hits it; the code comments in FixtureFieldIntroducer.cs stay

## Render-hints plan defaults accepted - resolved (2026-12-07)

Open defaults of plan_render_hints_at_top_layer, including the weaker T19 (its thrown case only counts one suggestion).

Evidence: closed by owner 2026-12-07: accepted as built; no TODO.md entry existed.

## Bare file name lookup resolves a unique name - resolved (2026-12-07)

`DocumentLookup.FindDocumentOrNull` backs the MoveMembersToBaseType, SemanticReplace and NamedArguments lookups: a unique bare file name resolves and an ambiguous one throws `ToolAmbiguousMatchException`.

Evidence: closed by owner 2026-12-07: keep this behaviour; no TODO.md entry existed.

## INBOX triage closures (2026-12-07)

Lines closed at triage; evidence checked against source or the 802dd1cb nightly.

- Fixed: absolute paths in compile-gate rejections (049125c7); startup snapshot of enabled tools (fcfd9093); API snapshot baseline and five pre-sweep test failures (pass in nightly); zero-hit Search not naming excluded tests; CLAUDE.md over budget (4b6bf0ac); test names after the IHasFacts rename (3760249e); EolResolverTests race (b8e439b7); test-project discovery in Invoke-WorktreeTests.ps1 (2adb7438); vacuous using-directive diff assert (2455fe95).
- Superseded: the long-message-pin "lower the baseline" skip, twice (b1d71f0f). The nightly failure at 802dd1cb on the same test is a different cause, fixed by fabf6193 (not re-run at HEAD).
- Tracked elsewhere: compile-gate rejection size and the obsolete CurrentSolution caller (own TODO entries); redundant using after namespace change (usings cleanup entry); ScanTools naming a missing tool and silent no-effect attribute batch edits (plan_result_envelope_status_rules).
- Not pursued: TypeConsumers downward-move analysis (documented limit, no caller); one error-only ReplaceRange offload under the threshold (single sighting); hand-kept server-source project list (accepted by owner 2026-12-03); no direct test for the empty `ToolException.Facts` default (trivial).

## Unused compilation cache removed - resolved (2026-12-07)

Per-project Compilation cache on PersistentWorkspaceManager (follow-up F5 of the PWM split; INBOX 2026-11-30 16:30) - no production reader, so the cache, `IWorkspaceReader.GetCompilationAsync` and its implementations were removed - [proposal](proposals/closed/proposal_compilation_cache.md)

Evidence: SUPERSEDED proposal; Build clean on top of 74a780f8

## Result envelope steps 2-4 - resolved (2026-12-07)

Result envelope steps 2-4, roadmap Phase 4.1e (2026-12-07) - central `workspaceVersion` stamp filter, `Tools.Core` tool-method wrapper piloted on `TypePlacementService`, three refusals with an error code; run `/implement-plan`; effort L - [plan](plans/closed/plan_result_envelope_stamp_wrapper_refusals.md)

Evidence: 892dbf36, d132b8f0, 2cca79da, b4c12525; full suite on b4c12525 had 2 failures not from this plan

## Result envelope steps 0 and 1 - resolved (2026-12-06)

Result envelope steps 0 and 1, roadmap Phase 4.1e (2026-12-06) - wire goldens of complete responses, then every refused or failed write and a failed `generate_to_string_safe` become errors with their own code; 11 steps, run with `/implement-plan`; effort M - [plan](plans/closed/plan_result_envelope_goldens_and_failures_as_success.md)

Evidence: 9ab6243f; plans/closed/plan_result_envelope_goldens_and_failures_as_success.md; full suite 0 failures

## Plan: Result envelope step 1 - envelope contract, pipeline core and ownership prep (roadmap Phase 4.1e) - resolved (2026-12-06)

Plan: Result envelope step 1 - envelope contract, pipeline core and ownership prep (roadmap Phase 4.1e) - [doc](plans/closed/plan_result_envelope_step1_contract_and_pipeline_core.md)

Evidence: SUPERSEDED 2026-12-06. Never finished, nothing built: the step order it belongs to (D50) was replaced by D60 of the result envelope proposal. Still used: the golden capture design (Q8, Q9) for step 0 there, and the Q2, Q7, Q10, Q14 and Q19 results if step 8 takes up the typed pipeline.

## Git hints onto the fact channel (roadmap Phase 4.1c) - resolved (2026-12-05)

Git hints onto the fact channel, roadmap Phase 4.1c (2026-12-05) - APPROVED, 15 steps, run with /implement-plan; effort M - [plan](plans/closed/plan_git_hints_onto_fact_channel.md)

Evidence: plan_git_hints_onto_fact_channel IMPLEMENTED, last code 751170d5; full run 0 failures

## Schema and echo test fixtures run in parallel; process-wide write ratchet - resolved (2026-12-05)

Free the schema and echo test fixtures from [NonParallelizable] and add a process-wide write ratchet (2026-12-05) - 15 steps; effort M - [plan](plans/closed/plan_static_option_test_isolation.md)

Evidence: 2adb7438..4171ba29; Tests.Server median serial 64.0 s -> 22.3 s (3 runs each), 0 failures; also closes INBOX 2026-12-05 01:02 (OrientationBreakerOptions writes), 03:13 (more process-wide writes) and 12:55 (HaltStamp test order)

## WorkingDirectoryLeakGuard had no callers - resolved (2026-12-05)

INBOX 2026-12-05 09:25: the guard had no caller left but its own tests, and the leak detector's message still pointed to it. Guard and tests deleted, message fixed - [removed code](references/reference_removed_code.md)

Evidence: last commit containing it ac862f41; no remaining text match for WorkingDirectoryLeakGuard in .cs files

## Move tests onto FakeWorkspaceManager (remainder) - resolved (2026-12-05)

Move tests off PersistentWorkspaceManager onto FakeWorkspaceManager, remainder (2026-12-05) - first round done (plans/plan_test_workspace_fake_migration.md); left: new delegating fake members, 36 whole-file and 7 mixed-file swaps, two working-directory writers, path tests moved down; effort L - [plan](plans/closed/plan_test_workspace_fake_migration_remainder.md)

Evidence: fe826083..cb31b2fb; two full runs of 10 test projects with 0 failures; plans/closed/plan_test_workspace_fake_migration_remainder.md

## Static-option NP minimal slice - resolved (2026-12-05)

Static-option NP minimal slice (2026-12-04) - drop `[NonParallelizable]` from McpToolsetControlTests (reader-only, 17 s of Tests.Server serial time), correct the stale validator-cache NP comments, mark the EolResolverTests race; the wider settings overlay is parked in proposals/proposal_scoped_static_options_overlay.md; effort S - [plan](plans/closed/plan_static_option_np_minimal_slice.md)

Evidence: 0519238a, b8e439b7; three Tests.Server fast runs and a full run at e56ea4e6, 0 failures

## Render hints in one layer above the tools (roadmap Phase 4.1r) - resolved (2026-12-04)

Render hints in one layer above the tools, roadmap Phase 4.1r (2026-12-03) - new `RoslynSentinel.Rendering` project renders typed facts at the marshaller and the failure handler, success next steps go to the envelope's `hints`, old render machinery deleted; runs before Phase 4.1c; Steps 1a-10 committed 2026-12-04, left: full-suite run and closing the plan; effort S - [plan](plans/closed/plan_render_hints_at_top_layer.md)

Evidence: plans/closed/plan_render_hints_at_top_layer.md; 3b3b3b11, 980b502b; full run at 3b3b3b11: 6 failures, none from this plan (5 predate it, 1 flake that passed alone)

## Tool return/error code taxonomy for locating and counting tool responses - resolved (2026-12-04)

Tool return/error code taxonomy for locating and counting tool responses - [doc](proposals/closed/proposal_tool_error_code_taxonomy.md)

Evidence: SUPERSEDED 2026-12-04. Folded into plan_render_hints_at_top_layer (Q24, D24, D25): error code plus a typed TargetKind, no numeric scheme. Code unification runs in slices (Git codes in Phase 4.1c, legacy literals and the EngineError fold in a small plan, not-found builders in Phase 5). The generic-Exception audit below is not part of those slices; per-tool error counts by code exist in McpServerStatus toolTelemetry.

## CLAUDE.md over its size budget - resolved (2026-12-03)

CLAUDE.md is 7 bytes over its 15,360-byte budget (2026-12-02) - the Services layer was added to the layering line in Phase 4.1 (owner D20 postponed trimming); run the `tidy-guidance` skill, then `scripts/Test-GuidanceHygiene.ps1` must report no SIZE-OVER; effort S

Evidence: f6f78f59 (Step 12 of plan_move_basic_services_into_services_basic): 15,355 bytes, no size finding

## Move the Basic service classes into Services.Basic (Phase 5.2) - resolved (2026-12-03)

Move the Basic `*Service` classes into `Services.Basic`, roadmap Phase 5.2 (2026-12-03) - 35 files into seven area sub-namespaces; run `/implement-plan`; effort M - [plan](plans/closed/plan_move_basic_services_into_services_basic.md)

Evidence: 35ccc908..222195d2, f6f78f59, b396c6f4; full run 13,974 tests; ToolsBasicProjectContentTests; plans/closed/plan_move_basic_services_into_services_basic.md

## Pilot the exception channel (roadmap Phase 4.1b) - resolved (2026-12-02)

Pilot the exception channel, roadmap Phase 4.1b (2026-12-02) - mapper kernel stays in Common, ToolErrorMapper moves to Services.Core and renders exception facts, ThreadSafetyEngine:131 converted end to end; 10 step rows, run `/implement-plan` in a fresh chat; effort M - [plan](plans/closed/plan_services_exception_channel_pilot.md)

Evidence: aee5ea57, ea7dfad3; plans/closed/plan_services_exception_channel_pilot.md

## Cut Tests.Git wall time - resolved (2026-12-02)

Cut Tests.Git wall time (2026-12-02) - move the 7 process-state fixtures (145 results) into a new `RoslynSentinel.Tests.Git.ProcessState` project so their 3.4-minute serial tail overlaps the main Git project (probe: Tests.Git alone 5m21 after the split vs about 9 min), then a gated Part B parallelizes 5 large fixtures only if Step 6 still measures above 6 min; supersedes the Tests.Git parts of the parked full-run-speed plan below (its D41 reversed); 11 step rows, run `/implement-plan` in a fresh chat; effort M - [plan](plans/closed/plan_git_tests_wall_time_split_and_parallel.md)

Evidence: Part A 421e47ac..7d7c0e0e (Test-Parallel wall 567 -> 409 s, Tests.Git 9.35 -> 6.44 min, PARTIAL); Part B tried and reverted 5732215f (SLOWER); plans/closed/plan_git_tests_wall_time_split_and_parallel.md

## Phase 4.1 docs-engine pilot - resolved (2026-12-01)

Phase 4.1 docs-engine pilot (2026-12-01) - `DocTrailerEngine` reports facts, the Services layer writes the text; creates `Services.Core` and `Services.Basic`; plan APPROVED, 17 step rows (Step 3 first, main session direct; Steps 9 and 11 direct); run `/implement-plan` in a fresh chat; effort S - [plan](plans/closed/plan_services_docs_engine_pilot.md)

Evidence: Plan IMPLEMENTED 2026-12-02, commits 5916cd5e..e45fac07 (plans/closed/plan_services_docs_engine_pilot.md); live check passed; full run shows only the 6 failures that also fail at 46d44909.

## Common family namespace sweep (roadmap Phase 4.0b, easy and medium families) - resolved (2026-12-01)

Common family namespace sweep, roadmap Phase 4.0b (2026-12-01) - family map, ratchet, then one folder and namespace slice per easy or medium Common family (16 steps; hubs and tool-layer families excluded); run `/implement-plan` in a fresh chat; effort L - [plan](plans/closed/plan_common_family_namespace_sweep.md)

Evidence: plan_common_family_namespace_sweep: steps 1,3-15 commits 98df24d4..f2e87011; full run f2e87011 green except 6 failures that also fail on e87b0509

## TODO marker sweep: stale, quick and clear-medium items fixed - resolved (2026-12-07)

- INBOX lines closed (28): ChangeNamespaceEngine derives a declared namespace privately; BatteryToolFactory shim; ObservedContentLedgerStoreTests header; RenameSymbol SuccessData anonymous object; IsGeneratedPath suffix duplicates; five PWM 16:32 lines (BOM-only drop, delete-fold hash entry, rename OldFullPath, debounce snapshot, write-lease finally); IsWatchedExtension list duplicate; ClassifyReloadTrigger extension rules; ChangeSignature layout coverage; "After Step 5" toolsets-ignored warning; DocumentationService (extracted) stale header; AddRendering idempotence; deleting a tag empty ref; two Asyncify write paths; projects architecture doc generator and worktrees; reference_tool_response_pipeline LiteralResults; ConvertOutParamsToValueTupleAsync (complex usage, call sites, local-declaration); GetAsyncMigrationProgressAsync; CleanupImplicitSpans; ImpactAnalyzer raw ex.Message; InvertBooleanLogic appears (negated targets, stale spans); ClearAsyncMigrationCandidateFlags resolvedFilePath.
- Commits: ab066221, 68648939, 9498f34f, 5f48c22a, 0047c452, 08038488, 823f2796, babeb8f5, 46e813ff, bcab4f22, a5790aec, 748051ab, aecf0a67, 131256f7, 55e987e1, d4160ab9, 0d0c03c7, e4055edf.
- 2026-12-20 INBOX line closed: TypeFileSyncHint had no type name - a66b6bf3c.
- INBOX line closed: 2026-12-25 21:00 A failed LoadSolution of another solution flags the still loaded one as stale, so every source edit is refused until a forced reload, and the first hint repeats the load of the broken file with forceReload. Evidence: SolutionLoader.KeepsAnotherSolution; WorkspaceReloadTrackingTests.FailedLoadOfAnotherSolution_LeavesTheLoadedOneUsable, FailureMessageNextStepTests
- INBOX line closed: 2026-12-25 19:21 The ambiguous bare-name refusal of filePath-style inputs lists the candidate paths but has no per-candidate retry, the input name is unknown in the shared lookup. Evidence: AmbiguousPathHint and renderer; FileBareNameAutoResolveTests, WriteTargetResolverTests, AmbiguousPathHintRendererTests
- INBOX line closed: 2026-12-25 19:21 An ambiguous bare file name passed on as a string loses FilePathWrapper.Relative, so the engine can report not found instead of ambiguous (read in source, not reproduced). Evidence: AmbiguousPathHint and renderer; FileBareNameAutoResolveTests, WriteTargetResolverTests, AmbiguousPathHintRendererTests
- INBOX line closed: 2026-12-25 19:21 ReadFile and GetFileOutline refuse an ambiguous bare filePath as NotFound with no per-candidate retry. Evidence: AmbiguousPathHint and renderer; FileBareNameAutoResolveTests, WriteTargetResolverTests, AmbiguousPathHintRendererTests
- INBOX line closed: 2026-12-25 17:13 A CS0103 refusal for an unknown name says a using directive is required because a same-named member exists in some type; a using cannot bring a member of a class in scope, and the listed projects were not referenced. Evidence: batch J2; CompilerErrorLookupHelperTests
- INBOX line closed: 2026-12-25 19:42 ChangeSignature and MethodSignature(remove) leave the removed parameter's <param> doc tag behind (CS1572). Evidence: batch J3; ChangeSignatureRemovalGapTests (param tag deleted, paramref rewritten)
- INBOX line closed: 2026-12-25 06:55 The snippet ambiguity tie note still orders the caller ("Use matchLine ...", "Widen ... or use a different tool"). Evidence: batch J4
- INBOX line closed: 2026-12-25 07:19 The insert anchor miss and the variable miss still say "Retry with" and report no retry fact. Evidence: batch J4
- INBOX line closed: 2026-12-25 07:19 ReplaceSnippet already-applied texts still order the caller ("Do not send it again", "send the batch again without batchEdits[i]") and the file-not-found directory branch says "Pass the path of a source file inside it". Evidence: batch J4
- INBOX line closed: 2026-12-25 19:59 Search references/callers hidden-family call-site count ignores fileGlob. Evidence: batch J4
- INBOX line closed: 2026-12-25 15:41 A write that fails partway can leave a half-written file that is neither restored nor re-read into the workspace (read in source, unverified). Evidence: batch J5; PartialWriteRollbackTests, StaleReadCommentingTests, AsyncifyToolsTests
- INBOX line closed: 2026-12-25 16:33 BulkComment's seed-phase [ContentHash] writes are not in the operation blob, so UndoChange does not restore them (read in source). Evidence: batch J5; PartialWriteRollbackTests, StaleReadCommentingTests, AsyncifyToolsTests
- INBOX line closed: 2026-12-25 18:47 PropagateCancellationToken counts a nothing-to-forward file as Succeeded while its record item is Skipped, so UndoChange on that changeId reports a recording gap instead of nothing written. Evidence: batch J5; PartialWriteRollbackTests, StaleReadCommentingTests, AsyncifyToolsTests
- INBOX line closed: 2026-12-25 18:47 Asyncify handler phase flag-cleanup and NeedsManualReview flag writes record no pre-image, so UndoChange cannot revert them and may refuse on drift. Evidence: batch J5; PartialWriteRollbackTests, StaleReadCommentingTests, AsyncifyToolsTests
- INBOX line closed: 2026-12-25 18:47 BulkComment records no AfterSource, so UndoChange has no drift check for its items. Evidence: batch J5; PartialWriteRollbackTests, StaleReadCommentingTests, AsyncifyToolsTests
- INBOX line closed: 2026-12-25 04:11 MoveMember of static members that use a constant staying in the source class is refused with CS0103 instead of qualifying the constant or naming it as a companion. Evidence: batch J6; MoveMemberStayingStaticAndNewFileTests, ForwarderCleanupReceiverFieldTests
- INBOX line closed: 2026-12-25 04:18 MoveMember createStaticTarget writes the new file with no class doc, an unused using and a blank line before the closing brace. Evidence: batch J6; MoveMemberStayingStaticAndNewFileTests, ForwarderCleanupReceiverFieldTests
- INBOX line closed: 2026-12-25 07:20 Member(replace) silently drops a plain `//` comment line placed above the member in newMemberSource. Evidence: batch J6; MoveMemberStayingStaticAndNewFileTests, ForwarderCleanupReceiverFieldTests
- INBOX line closed: 2026-12-25 17:39 Forwarder cleanup keeps a receiver field that only a constructor assigns, so the usual injected field always stays; recommended: drop it with its assignment when private and the value is a parameter or new, owner decision. Evidence: batch J6; MoveMemberStayingStaticAndNewFileTests, ForwarderCleanupReceiverFieldTests
- INBOX line closed: 2026-12-25 17:44 MoveMember adds no using for a same-file move between two namespaces (the compile check refuses it). Evidence: batch J6; MoveMemberStayingStaticAndNewFileTests, ForwarderCleanupReceiverFieldTests
- INBOX line closed: 2026-12-26 00:00 ChangeSignature methodName misses an overload differing only in nullable annotation and its hints retry the wrong overload. Evidence: batch K1; SignatureNullableMatchingTests, ChangeSignatureSignatureMatchingTests

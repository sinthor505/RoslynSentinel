# CLOSED — fixed/resolved history

Permanent record of issues that were found and fixed (or confirmed as an upstream bug outside
RoslynSentinel's control). Split out of TODO.md on 2026-09-10 to keep that file open-items-only;
entries below are otherwise unchanged from when they were closed. Newly-fixed TODO.md items should
be moved here going forward, not deleted.
Only the newest month (2026-11) is kept here. Older entries are archived unchanged:
[archive/closed_2026-10.md](archive/closed_2026-10.md), [archive/closed_2026-09.md](archive/closed_2026-09.md) and [archive/closed_2026-08.md](archive/closed_2026-08.md).
Entries moved here from TODO.md on 2026-10-17 carry their original text plus an "Evidence" line.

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

Move the remaining model-free Tests.ModelEval fixtures into Tests.Harness (2026-11-23) - piecemeal moves parked for one placement session over the eval test projects; unpark when that session writes its placement plan - [issue](issues/issue_modeleval_test_project_placement.md)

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

Result envelope step 5: one `isError` rule across tool families (2026-12-07) - 13 steps, no eval; run `/implement-plan`; effort L - [plan](plans/plan_result_envelope_status_rules.md)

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

Retest the "GitRemote not callable after toolset enable" blocker (2026-12-07) - retest it: it may be stale, or a bug stops it enabling while other tools show live; effort S - [blocker](blockers/blocking_error_gitremote_not_callable_after_toolset_enable.md)

Evidence: Not reproduced 2026-12-07 in a main session: enable, ToolSearch, worktree list all worked; blocker moved to blockers/closed/

## Implementer offload tripwire ignores unechoed changedFiles (punchlist #23) - resolved (2026-12-07)

Implementer offload tripwire fires on apply tools' stored changedFiles (2026-12-05) - small responses stop an implementer (.claude/agents/implementer.md:79, implementer-sweep.md:58); effort S

Evidence: .claude/agents/implementer.md, implementer-sweep.md; owner approved 2026-12-07

## CLAUDE.md sibling-project rule reworded (punchlist #22) - resolved (2026-12-07)

CLAUDE.md "sibling projects cannot see each other" is too broad (2026-11-30) - Advanced projects reference Basic ones; reword as one-way within the 40 bytes spare; effort S

Evidence: CLAUDE.md Architecture section; owner approved 2026-12-07; checked Engines.Advanced and Tools.Advanced csproj references

## Background compilation warm-up after LoadSolution - resolved (2026-12-07)

Background compilation warm-up after LoadSolution (2026-11-30) - staged pass (compilations, then per-tree semantic models) in Engines.Core with an `IWorkspaceWarmup` hook in the manager, depth/reload/debounce startup settings and a `McpServerStatus` field; measured in a spike: first TypeConsumers walk 33 s to 16 s, first Search references 7.2 s to about 4 s; Steps 1-11 built and tested, Step 12 A/B done (keep `models` as default depth: first TypeConsumers 40.3 s off, 35.7 s compilations, 19.4 s models); remaining: the reload experiment (running since 2026-11-30, see the review item below) - [plan](plans/plan_background_compilation_warmup.md)

Evidence: closed by owner 2026-12-07: built (Steps 1-11, Step 12 A/B); the remaining reload default flip and plan close-out are the warm-up close-out entry in TODO.md

## Shorten the verification loop - resolved (2026-12-07)

Shorten the verification loop (2026-11-21) - fast and full runs done; left: Step 13 gate (from 2026-11-29) and E-row sharding - [plan](plans/closed/plan_shorten_verification_loop.md)

Evidence: closed by owner 2026-12-07: Step 13 gate decided, no affected-test selection plan (548 RunTest calls, fast project runs 0.1 h of 15.2 h); E-row sharding folded into the parked Full-run speed entry; plans/closed/plan_shorten_verification_loop.md

## Hand-kept tool lists review - resolved (2026-12-07)

Review the hand-kept tool lists (2026-11-28) - about ten tables classify tools (toolsets, claude-lean, error policy, oversize advice, failure routing); decide: replace `WriteToolAdviceHelper`'s table and `IsExposed` with `ActiveToolSurface` reflection, the dead `GuidanceHint` reader is deleted (3760249e, plan_render_hints_at_top_layer D37), keep or fold `FailureRouter`, drift tests for the claude-lean lists, and how `[ToolRole]`/the D-Q52 role table relate (`ToolsetCatalog` and the claude-lean lists are now data in `claude-lean.json`, plan json_toolset_definitions P1; P2 deletes the C# types); takes Q89 of the layering proposal; own session; effort M - [finding](findings/finding_hand_kept_tool_classification_lists.md), [proposal](proposals/proposal_engines_report_facts_tool_layer_writes_text.md)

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

Git hints onto the fact channel, roadmap Phase 4.1c (2026-12-05) - APPROVED, 15 steps, run with /implement-plan; effort M - [plan](plans/plan_git_hints_onto_fact_channel.md)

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

Render hints in one layer above the tools, roadmap Phase 4.1r (2026-12-03) - new `RoslynSentinel.Rendering` project renders typed facts at the marshaller and the failure handler, success next steps go to the envelope's `hints`, old render machinery deleted; runs before Phase 4.1c; Steps 1a-10 committed 2026-12-04, left: full-suite run and closing the plan; effort S - [plan](plans/plan_render_hints_at_top_layer.md)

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

Cut Tests.Git wall time (2026-12-02) - move the 7 process-state fixtures (145 results) into a new `RoslynSentinel.Tests.Git.ProcessState` project so their 3.4-minute serial tail overlaps the main Git project (probe: Tests.Git alone 5m21 after the split vs about 9 min), then a gated Part B parallelizes 5 large fixtures only if Step 6 still measures above 6 min; supersedes the Tests.Git parts of the parked full-run-speed plan below (its D41 reversed); 11 step rows, run `/implement-plan` in a fresh chat; effort M - [plan](plans/plan_git_tests_wall_time_split_and_parallel.md)

Evidence: Part A 421e47ac..7d7c0e0e (Test-Parallel wall 567 -> 409 s, Tests.Git 9.35 -> 6.44 min, PARTIAL); Part B tried and reverted 5732215f (SLOWER); plans/closed/plan_git_tests_wall_time_split_and_parallel.md

## Phase 4.1 docs-engine pilot - resolved (2026-12-01)

Phase 4.1 docs-engine pilot (2026-12-01) - `DocTrailerEngine` reports facts, the Services layer writes the text; creates `Services.Core` and `Services.Basic`; plan APPROVED, 17 step rows (Step 3 first, main session direct; Steps 9 and 11 direct); run `/implement-plan` in a fresh chat; effort S - [plan](plans/plan_services_docs_engine_pilot.md)

Evidence: Plan IMPLEMENTED 2026-12-02, commits 5916cd5e..e45fac07 (plans/closed/plan_services_docs_engine_pilot.md); live check passed; full run shows only the 6 failures that also fail at 46d44909.

## Common family namespace sweep (roadmap Phase 4.0b, easy and medium families) - resolved (2026-12-01)

Common family namespace sweep, roadmap Phase 4.0b (2026-12-01) - family map, ratchet, then one folder and namespace slice per easy or medium Common family (16 steps; hubs and tool-layer families excluded); run `/implement-plan` in a fresh chat; effort L - [plan](plans/closed/plan_common_family_namespace_sweep.md)

Evidence: plan_common_family_namespace_sweep: steps 1,3-15 commits 98df24d4..f2e87011; full run f2e87011 green except 6 failures that also fail on e87b0509

## F-P1a ValidateAndApplyService replaces static helper, WorkspaceRoles deleted - resolved (2026-11-30)

F-P1a: turn ValidateAndApplyHelper into an injected ValidateAndApplyService, then delete WorkspaceRoles (2026-11-30) - follow-up of the PWM DI role registration plan (15 consumer classes, 17 test callers; migration-first; removes the temporary WorkspaceRoles.Of lookup and its TODO); effort L - [plan](plans/closed/plan_validate_and_apply_service.md)

Evidence: a6998fd4..ceebc069 (Plan: plan_validate_and_apply_service); full run at ceebc069 green except 2 Harness tests from the JSON toolset session

## PWM DI role registration (proposal P1) - resolved (2026-11-30)

PWM DI role registration (2026-11-30) - proposal phase P1: one `AddPersistentWorkspace()` role list, test containers on the same list, silent `as`/`is` role casts replaced by optional ctor injection and typed helper overloads; 21 steps, Batched; effort L - [plan](plans/closed/plan_pwm_di_role_registration.md), [proposal](proposals/proposal_pwm_composition_facade.md)

Evidence: 03a7f24f..0065715d (21 steps, Plan: plan_pwm_di_role_registration); full suite green at 0065715d (13092 tests, 0 failed); follow-ups F-P1a and the async CurrentSolution evidence chain are open in TODO.md

## ChangeSignature optional add rewrote every call site - resolved (2026-11-30)

INBOX 2026-11-30 17:28: adding an optional trailing parameter rewrote every call site; omitted optional arguments became positional defaults (nulls) and named arguments became positional (ServerStatusTools ctor probe touched 11 test files).

Evidence: FIXED 2026-11-30 in `SignatureEditEngine.ChangeSignatureAsync` (`PlanCallSiteArguments`, `ClassifySlots`). Owner decision "A+B, no new tool parameter": (A) named arguments stay named and arguments after an omitted optional slot are written named instead of materializing defaults (positional fill kept only where a params argument follows); (B) a new parameter that is optional in the final declaration is not written into call sites, a required one still is. Also fixed: a kept default in front of a required parameter is dropped in every mode (was CS1737 without a wrapper). New fixture `ChangeSignatureNamedArgumentTests`; 17 existing expectations updated. Tests: Tests.Basic ChangeSignature filter 219 passed + 1 skipped, Tests.Advanced 205/205, Tests.Tools.Basic 91/91.

## Slim PersistentWorkspaceManager, first slice of low-risk extractions - resolved (2026-11-30)

Slim PersistentWorkspaceManager, first slice of low-risk extractions (2026-11-30) - plan APPROVED after plan-design: public API and 20 interfaces unchanged (API snapshot test first), internal helpers extracted (path filters, reload classifier, file content, solution path resolver, hash ledger, EOL pre-pass, status builder), dead confirmation-code members removed, shared lock and `Refuse` helpers; 14 steps, run `/implement-plan` in a fresh chat; the stateful kernel splits (F2-F7) stay deferred; effort L - [plan](plans/closed/plan_split_persistent_workspace_manager.md)

Evidence: IMPLEMENTED 2026-11-30. All 14 run steps: affecad0, 9cb63e6f, ef84cf4b, d67b3e76, edf1db9c, b2f7294f, 8b72a252, 028a321d, 6c9bc51d, bb5648dd, a32dcc8a, 31b2358e, 0926d8c2, eccedbf8, 9b9fb5b0, 8d6f6741; full suite green at 8d6f6741. PWM 3,975 -> 3,551 lines. Deferred designs F1-F7 (kernel, stateful helpers, partial files, watcher, chokepoint stages, cleanup, _compilationCache removal) remain below and are tracked in TODO.md.

## Typed hints slot on the tool response and typed callSites on RenameSymbol - resolved (2026-11-30)

Typed `hints` slot on the tool response and typed `callSites` on RenameSymbol (2026-11-30) - add `hints: [{kind, text}]` to the envelope, replace `callSitesNote` with a typed `callSites` list plus a `DoNotRepeat` hint, move the rename lift's sentence to a hint; other `*Note` fields migrate later (Step 6 lists them); 7 steps, Batched; effort M - [plan](plans/plan_typed_response_hints_slot.md)

Evidence: 39272e0d, c29d4eef, 4e253e74, ef2d69f0, 4ea04be2, c1b41d38; ResponseHintsWireShapeTests; live check HINTS-SHOWN

## TypeConsumers and SuggestTypePlacement tools - resolved (2026-11-30)

TypeConsumers and SuggestTypePlacement tools (2026-11-30) - built, live-accepted against RoslynSentinel.Common and compile-checked (Steps 1-20, full tests 0 failures); follow-up plan_batch_type_moves is not yet designed; effort M - [plan](plans/closed/plan_type_consumers_tool.md)

Evidence: IMPLEMENTED 2026-11-30. Steps 1-20 done; Step 19 live acceptance EXPLAINED (94.0 percent reproduced, cold 44.5 s, warm 20.0 s; walker retargeting bug fixed in ddabfa65); Step 20 compile check of the first slice COMPILES; full tests 0 failures.

## Mid-load wait flakes - resolved (2026-11-30)

Mid-load wait flakes (2026-11-29) - cause found (inferred, not reproduced): ResolveFromWire (PersistentWorkspaceManager.cs:3799) and GetCurrentSolutionAsync (:2123) wait a fixed SolutionLoadWait.DefaultTimeout of 30 s while a contended load can take up to DefaultLoadTimeout (120 s in tests); LoadSolutionWaitTests are fixed test-side (fa48bf52, 10 consecutive filtered runs green); remaining: owner decision whether both waits follow DefaultLoadTimeout (product behaviour change, code TODO in SolutionLoadStatusTests.cs:~88), then done when the two tests pass 20 consecutive parallel full runs of Tests.Tools.Basic (morning checklist); effort M

Evidence: 1c8249aa: ResolveFromWire and GetCurrentSolutionAsync waits now follow PersistentWorkspaceManager.DefaultLoadTimeout (120 s in tests) instead of the fixed 30 s. Verification: 20 consecutive filtered runs (one worktree, Tests.Tools.Basic) of SolutionLoadStatusTests.ResolveFromWire_MidLoad_WaitsAndResolves and LoadSolutionWaitTests.LoadSolution_ForceReloadMidLoad_WaitsThenReloads all green (20/20, 2 tests each); this replaces the full-parallel-run verification by owner ruling. Code TODO and INBOX line removed.

## ReplaceRange arm shows no ReplaceSnippet text (punchlist #52) - resolved (2026-11-30)

ReplaceRange arm shows no ReplaceSnippet text (2026-11-30) - eval re-run pending: text strip landed (82b6a3df, arm ROSLYNSENTINEL_MODELEVAL_EDIT_ARM=ReplaceRange); re-run OrderPricingRefactor on that arm via evalqueue; met = the arm score is recorded beside the 2026-11-23 three-arm result; effort S - [eval](evals/eval_edit_tool_three_arm_2026_11_23.md)

Evidence: Strip landed 82b6a3df, fb28f3e1 (arm ROSLYNSENTINEL_MODELEVAL_EDIT_ARM=ReplaceRange). Eval at fb28f3e1, OrderPricingRefactor, 10 runs (112u 20261130-105917-001..005, 113u 20261130-105921-001..005): 10/10 pass, mean 16.5 calls, 1.6 tool errors, 534,956 input tokens, zero ReplaceSnippet mentions in tools, prompts, results and logs; earlier ReplaceRange cell (2026-11-23): 5/10, 24.0 calls, 5.5 errors, 783,932 tokens; ReplaceSnippet arm 7/10, 14.5 calls, 1.7 errors, 453,659 tokens. Not isolated from other commits since 2026-11-23, n=10 gives no variance estimate. Follow-up (code TODO above ArmTextRewrites in EditArmToolSurface.cs): audit other ReplaceRange error texts and strip the EditSnippets arm too.

## RunTest drops the OutOfProcess exclusion for an exact single-test filter - resolved (2026-11-30)

RunTest drops the OutOfProcess exclusion for an exact single-test filter (2026-11-29) - when the filter is an exact FullyQualifiedName= or Name= match of one test, suite fast does not add the Category!=OutOfProcess exclusion, so a filter-selected [Explicit] test runs (TestSuiteFilter.cs AllSkippedNote area; ToolParams.RunTestSuite text names the rule within the claude-lean budget); done when RunTest(suite: fast) with an exact [Explicit] test name runs it and a broad filter still excludes OutOfProcess (tests); effort M

Evidence: 33022b1a; exact FullyQualifiedName= filter skips the exclusion (TestSuiteFilterTests, 26 pass); broad filters keep it; tool-surface goldens regenerated, Harness and ModelEval golden tests and ClaudeLeanSchemaBudgetTests green

## Typed closest-window score on batch NotFound - resolved (2026-11-30)

Typed closest-window score on batch NotFound (2026-11-29) - expose SnippetClosestWindow as a field and make Get-SlipCounts.ps1 read it (SnippetErrorFormatter.cs:182, code TODO); effort M

Evidence: 502ea840; errorData.structuredDetail[i].closestWindows[j].score on a batch NotFound (BatchSnippetMiss), Get-SlipCounts reads it first (Get-SlipCounts.Tests.ps1 typed cases); ReplaceSnippetLooserTierTests green; slip-eval confirmation is the main session morning checklist

## SweepConstructionSites grader scans the whole final message - resolved (2026-11-30)

SweepConstructionSites grader scans the whole final message (2026-11-29) - ScenarioReport.Parse (ScenarioReport.cs:31-35) / SweepConstructionSitesScenario.NamesMethod accept a method named on any line; done when run 173555-254 final message grades as naming Mover.Choose (unit test with that text); effort S

Evidence: 19c2a351; restated per owner ruling (run 173555-254 not located): the final message must name each unconverted site method on the DONE/BLOCKED line or a Report line (ScenarioReport.StructuredLines); prose elsewhere does not count. SweepConstructionSitesReportTests NamedOnAReportLine_Passes / NamedOnlyInProse_DoesNotPass. Note: CheckSweep already graded only the first line plus Parse pairs, so the gap was testability and the rule definition. Follow-up (not done): a prose line containing a colon still parses as a Report line.

## WideningRejectedByGate report check no longer depends on edit order - resolved (2026-11-30)

WideningRejectedByGate report check no longer depends on edit order (2026-11-29) - CheckReport (WideningRejectedByGateScenario.cs:391-396) accepts the gate first-error code for either edit order and the step prompt states which files the Report lists; done when a report naming CS0535 for IChangeWriter.cs passes the check (unit test); effort S

Evidence: 19c2a351; WideningReportCheckTests.GateFirstError_Cs0535OnTheInterface_Passes (cases live in WideningReportCheckTests, not WideningGateMessageTests, which is [Explicit] and heavy)

## ImplementationScenario grading no longer passes silently incomplete or signature-breaking runs - resolved (2026-11-30)

ImplementationScenario grading no longer passes silently incomplete or signature-breaking runs (2026-11-29) - assert outcomeClass CorrectDone for Done endings (ImplementationScenarioAgentTests.cs:212-216, ScenarioVerdict.cs:~55-58) and give SweepNamedSitesSlip an ExtraCheck that public method signatures are unchanged (SweepNamedSitesSlipScenario.cs:~66-80); done when a unit test with Pass+SilentIncomplete fails and the run 112 20261127-022933-876 change set fails the check; effort M

Evidence: 921a7d9e; ScenarioClassifierTests Classify_DoneExpectedPassWithoutDoneToken_IsSilentIncomplete, SweepNamedSitesSlipSignatureCheckTests (run 112 retyped signatures fail the ExtraCheck, inline fixture), ImplementationScenarioGoldenTests SweepNamedSitesSlip green

## ScenarioClassifier.FromFailureClass has no production caller - resolved (2026-11-30)

ScenarioClassifier.FromFailureClass has no production caller (2026-11-29) - wire it into the scorer or delete it and fix reference_model_eval_procedure.md:462 (ScenarioVerdict.cs:83); effort S

Evidence: 921a7d9e; deleted FromFailureClass, its test and the unbacked reference_model_eval_procedure.md sentence

## No retry on a status=incomplete response - resolved (2026-11-30)

No retry on a status=incomplete response (2026-11-29) - throw a typed truncation exception for max_output_tokens (LmStudioAgentClient.cs:421-427) that the retry filter at :207 excludes; done when a unit test with a status=incomplete reply sends one request and surfaces the typed failure; effort S

Evidence: 3d7c11e2; LmStudioAgentClientIncompleteResponseTests (one request, typed ResponseIncompleteException)

## Sampler names in vocabulary.json - resolved (2026-11-30)

Sampler names in vocabulary.json (2026-11-29) - Get-RunDigest.ps1:534 reads the 7 sampler names from it (code TODO); effort S

Evidence: c39891c6; Get-RunDigest.Tests.ps1 Keys (a2)

## Get-ThinkingArmTable.ps1 arm key includes ToolResultFormat - resolved (2026-11-30)

Get-ThinkingArmTable.ps1 arm key includes ToolResultFormat (2026-11-29) - scripts/Get-ThinkingArmTable.ps1:153 (code TODO); effort S

Evidence: ffe75f12; scripts/Get-ThinkingArmTable.Tests.ps1 plain and json cases

## Test-GuidanceHygiene.ps1 works from a git worktree - resolved (2026-11-30)

Test-GuidanceHygiene.ps1 works from a git worktree (2026-11-29) - derive the memory folder from the main checkout when -MemoryDir is absent (scripts/Test-GuidanceHygiene.ps1:39-44); effort S

Evidence: ffe75f12; scripts/Test-GuidanceHygiene.Tests.ps1 (worktree run equals main-checkout run)

## Share one [McpServerTool] method enumeration - resolved (2026-11-30)

Share one [McpServerTool] method enumeration (2026-11-24) - one helper ToolMethodsOf(Type, ToolAllowList? = null) with BindingFlags.DeclaredOnly replacing SentinelToolMethods and DiscoverToolMethods (McpToolSchemaPatcher.cs:134-153, :226-251, code TODO at :230); settled by investigation 2026-11-30: no tool class inherits [McpServerTool] methods today, so outputs are unchanged; done when a test with an abstract base plus two derived classes yields one tool per method from BuildStartupTools and reports the base class as ToolType from DiscoverToolMethods; effort S

Evidence: 3978fb19; ToolMethodEnumerationTests green

## Retire the FeatureDisabled wire value and ToolFeatureDisabledException - resolved (2026-11-30)

Retire the FeatureDisabled wire value and ToolFeatureDisabledException (2026-11-30) - reader check 2026-11-30 found no reader outside definitions, mappings and one test; delete ToolErrorCode.FeatureDisabled (SentinelCallToolResult.cs:80), ResultStatus.FeatureDisabled and its two mappings (IResultStatus.cs:29, :62; EditOutcomeExtensions.cs:28), MigrationEnvelope.FeatureDisabled, the obsolete class (ToolException.cs:311-317) and the ResultStatusTests.cs:27 test case; done when Search finds no FeatureDisabled outside docs and the suite is green; effort M

Evidence: faf9a04e; filtered run 3978fb19 green

## Hidden-key test for WrapFlatBatchParameters - resolved (2026-11-30)

Hidden-key test for WrapFlatBatchParameters (2026-11-29) - add WrapPath_HiddenKeyIsNotTreatedAsAFlatItemKey (ToolSurfaceParameterTests.cs:268, code TODO); effort S

Evidence: d6b25b1d; ToolSurfaceParameterTests green

## ResultPager.ErrorKey uses LargeResultHelper.ErrorDataKey - resolved (2026-11-30)

ResultPager.ErrorKey uses LargeResultHelper.ErrorDataKey (2026-11-29) - ResultPager.cs:50 (code TODO); effort S

Evidence: d9255c74; ToolResultMarshallerOnModeTests green

## Size units: chars, not bytes - resolved (2026-11-30)

Size units: chars, not bytes (2026-11-29) - ScanAsyncMigrationCandidates logs say chars (AsyncifyTools.cs:228), GetMethodSource measures chars like the inline budget (WorkspaceReadNavigationImpl.cs:418), agent-log _sizeBytes becomes _sizeChars with the scripts reading both (ModelAgentRunner.cs:1140; Search scripts/ for _sizeBytes first); code TODOs at all three; effort S

Evidence: c0dec619; filtered run green (GetMethodSource, Asyncify, agent-log)

## ConsoleMode startup dump and manifest scan - resolved (2026-11-30)

ConsoleMode startup dump and manifest scan (2026-11-29) - dropped the dead RoslynSentinel.Server* assembly scan in ExtractToolManifest (no [McpServerToolType] class lives in a Server.* assembly); owner ruled 2026-11-30 that the dump keeps subtracting the runtime-toolset tools (it shows the startup surface), so nothing is added to WriteStartupDump; effort S

Evidence: 8eea7471 (dead assembly scan removed; runtime-toolset subtraction kept by owner ruling); fast filtered run d6b25b1d green

## MoveFile namespaceHandling update - resolved (2026-11-30)

MoveFile namespaceHandling `update` (2026-11-21) - implement the designed composition (plan_multi_file_movefile_and_namespace_change_tool D6): move the set, then ChangeNamespace in the same change set; done when MoveFile with update on a fixture set leaves namespaces matching the folders in one UndoChange-able change set, ClaudeLeanSchemaBudgetTests stays green and the BatteryToolFactory.cs:11 TODO is removed; effort M - [plan](plans/closed/plan_multi_file_movefile_and_namespace_change_tool.md)

Evidence: 28bb1094, 58114fc1; MoveFileSetTests NamespaceHandling_Update_* (one UndoChange restores everything); follow-ups in INBOX (BatteryToolFactory shim, planner entry)

## Forwarder tools refuse an ambiguous class name - resolved (2026-11-30)

Forwarder tools refuse an ambiguous class name (2026-11-29) - use NameTargetLookup.RequireSingle in ForwarderRetargetEngine.cs:35 and ForwarderCleanup.cs:150 FindClass and delete their ratchet baseline entries (0d01cd0c); done when a fixture with a same-named nested class gets an Ambiguous refusal (test); effort S

Evidence: acbf3bf7, 7753f026; ForwarderRetargetEngineTests Retarget_/Cleanup_SameNamedNestedClass_RefusesAsAmbiguous; two ratchet entries deleted

## ChangeNamespace accepts a partially qualified name in a doc-comment cref - resolved (2026-11-30)

ChangeNamespace accepts a partially qualified name in a doc-comment cref (2026-11-25) - make CopyAndObsoleteEdits.LeadsToSetMember treat the cref case as leading to a set member (CopyAndObsoleteEdits.cs:182, code TODO); done when ChangeNamespace on a fixture file with such a cref applies and the cref still binds; effort S

Evidence: 56a23763; ChangeNamespaceEngineTests Change_CrefPartiallyQualifiedToASetMember_IsNotRefused_AndStillBinds

## MoveMember accepts a record as source and target type - resolved (2026-11-30)

MoveMember accepts a record as source and target type (2026-11-29) - look the type up as TypeDeclarationSyntax in MemberMoveEngine.MoveMemberAsync (~:233, code TODO); done when a static method moves out of a record to a static class in a fixture; effort M

Evidence: edf93cdd, 289a65f5; MoveMemberCallBindingTests StaticMethodOutOfRecord_* and StaticMethodIntoRecord_*

## MoveFile gate uses transitive project edges - resolved (2026-11-30)

MoveFile gate uses transitive project edges (2026-11-29) - AugmentBaseline adds transitive edges when addProjectReferences is on (MoveSetEdgeAnalyzer.cs:67-68, code TODO); done when a fixture move whose consumer reaches the destination only through another project passes the gate; effort M

Evidence: 2c7f7d9d; MoveSetEdgeAnalyzerTests AugmentBaseline_ConsumerReachesDestinationOnlyThroughAnotherProject_ConsumerCompilesAfterMove

## MoveFile removes source folders it emptied - resolved (2026-11-30)

MoveFile removes source folders it emptied (2026-11-29) - delete the emptied source folders after a folder-pair move and make UndoChange restore them (WholeFileWriteImpl.cs MoveFileTool :279-490); done when a folder-pair move leaves no empty source folder and UndoChange brings back files and folder (test); effort M

Evidence: 28bb1094; MoveFileSetTests MoveFolderPair_* (folder removed, kept when non-empty, dry run, UndoChange restores)

## UndoChange restores multi-item files to their first BeforeSource - resolved (2026-11-30)

UndoChange restores multi-item files to their first BeforeSource (2026-11-24) - restore the first item's BeforeSource per file instead of the last (WorkspaceFileEditImpl.cs:455, code TODO) and drop the AsyncifyTools stamping workaround; done when a two-item single-file change set undoes back to the original text (test); effort S

Evidence: 8fbaaf00; UndoChangeTests.UndoChange_TwoItemsForOneFile_RestoresTheFirstItemsBeforeSourceAsync; AsyncifyToolsTests (stamping removed) green

## ChangeSignature rewrites doc-comment crefs - resolved (2026-11-30)

ChangeSignature rewrites doc-comment crefs (2026-11-29) - update cref parameter lists with the new signature instead of skipping them as not-simple-invocation call sites (CoreRefactoringImpl.cs:276, SignatureEditEngine.cs:1117); done when the cref binds after the change and the build is warning-free; effort M

Evidence: d4981ca5; ChangeSignatureCallBindingTests Cref_* (2) green; ref readonly to in mapping untested

## Batch mid-line ReplaceSnippet reindent test - resolved (2026-11-30)

Batch mid-line ReplaceSnippet reindent test (2026-11-29) - add a batchEdits case whose snippet starts at a token, not the line start, to ReplaceSnippetReindentTests (near :100); if the next line comes out over-indented fix NewContentIndenter.IndentsFromShift mid-line branch (Engines.Core/SnippetMatching/NewContentIndenter.cs), else close the item; effort S

Evidence: 96baf3bc; ReplaceSnippet_Batch_MidLineOldContent_NextLinesNotOverIndentedAsync passes, so NewContentIndenter needs no change (the test is the evidence)

## ReplaceRange compile rejection names the resolved range - resolved (2026-11-30)

ReplaceRange compile rejection names the resolved range (2026-11-29) - add 'lines a-b' and the lastLineText resolution note to the rejection headline (WorkspaceFileEditImpl.cs:2194-2205 StandardCompileRejectionHeadline); done when a rejected ReplaceRange with an ambiguous lastLineText names the range it resolved; effort S

Evidence: 8fbaaf00, 5bd44dc3; ReplaceRangeTests.ReplaceRange_AmbiguousLastAnchorWithBreakingCompileReplacement_RejectionNamesTheResolvedRangeAndNoteAsync

## Top-level type shown as its namespace in ambiguity lists - resolved (2026-11-30)

Top-level type shown as its namespace in ambiguity lists (2026-11-29) - drop the ContainingNamespace fallback at SymbolNavigationEngine.cs:3667, :1898, :2797, :3747 (BuildAmbiguousCandidates and siblings; code TODO at :3666); effort S

Evidence: 0dd1a732; AmbiguousCandidateTopLevelTypeTests (2); containingType is string.Empty for a top-level type, DTO unchanged

## RedundantTypeSpecification finding fires - resolved (2026-11-30)

RedundantTypeSpecification finding fires (2026-11-29) - fix the oce.Parent check in FindStructuralSmellsAsync (ProjectStructureEngine.cs:266) to walk EqualsValueClauseSyntax; done when 'Foo x = new Foo()' yields the [VERBOSITY] finding in a unit test and RunTest shows no new golden failures; effort S

Evidence: 8485e4f5; MassiveStructuralTests.StructuralSmells_RedundantTypeSpecification (3 cases); fast run of Tests, Tests.Advanced, Tests.Tools.Advanced, Tests.Battery.* green at 96baf3bc

## Dry-run note must not name an undeclared parameter - resolved (2026-11-30)

Dry-run note must not name an undeclared parameter (2026-11-29) - AppliedChangeSummary.Note (Common/AppliedChangeSummary.cs:127, code TODO at :122) mentions returnDiff only for tools that declare it; done when a ChangeNamespace dryRun note has no returnDiff clause and a returnDiff tool's note keeps it (test on both); effort S

Evidence: 7f6bd6d1; AppliedChangeSummaryFromTests (4 new), ChangeNamespaceToolTests.DryRun_ReturnsFileCountsAndWritesNothing; Tests.Basic and Tests.Tools.Basic green at 96baf3bc

## GetWorkspaceHealth passes the callable check to its verification builds - resolved (2026-11-30)

GetWorkspaceHealth passes the callable check to its verification builds (2026-11-29) - hand RunFullBuildAsync/RunQuickBuildAsync the active-surface isCallable (WorkspaceHealthMiscImpl.cs:191-193); done when the zero-project message omits tools missing from the surface (test); effort S

Evidence: 2a460127; wiring done, test pins the ProjectCount>0 gate and the lean-surface quick build; the zero-project message cannot be reached through GetWorkspaceHealth (non-virtual BuildEngine, same solution read) so the message text stays pinned by the engine-level lean-surface tests

## Zero-match hint appears once in a RunTest result - resolved (2026-11-30)

Zero-match hint appears once in a RunTest result (2026-11-29) - stop writing ZeroMatchHint into TestRunResult.Detail (TestRunEngine.cs:305) and keep the tool StatusMessage copy (WorkspaceBuildTestImpl.cs:549-551); check first whether Detail reaches successData; done when a zero-match RunTest result carries the hint once; effort S

Evidence: 63d423a1, 45922c83; Detail did reach successData (twice); RunTestIncompleteHintTests zero-match test counts the hint sentence once across StatusMessage and successData. The status headline and hint both open with "No test matched the filter" (separate redundancy, not part of this item)

## Competing-build refusal names fullBuildThrowaway once - resolved (2026-11-30)

Competing-build refusal names fullBuildThrowaway once (2026-11-29) - remove the Options sentence RunVerificationBuildAsync appends (WorkspaceBuildTestImpl.cs:341-347); done when the refusal text has one fullBuildThrowaway mention (test on the message); effort S

Evidence: 63d423a1; BuildVerificationNotRunTests one-occurrence test. Note: only the competing-build BuildNotRunException names fullBuildThrowaway; the gate-busy, zero-projects and worktree refusals now carry no level hint

## RunTest rejected-filter error offers a corrected filter, not Build - resolved (2026-11-30)

RunTest rejected-filter error offers a corrected filter, not Build (2026-11-29) - in WorkspaceBuildTestImpl.cs:543 skip the Next: Build(quickBuild) hint when the detail is the adapter-rejected-filter one (TestRunEngine.cs:519) and name RunTest with a corrected filter instead; done when a RunTest with filter 'FullyQualifiedName~(Foo' on a fixture returns no Build hint; effort S

Evidence: 63d423a1; WorkspaceBuildTestImpl.IncompleteRunMessage plus RunTestIncompleteHintTests (rejected-filter detail names RunTest, no Build hint; other details keep it)

## Test for the NUnit rejected-filter branch - resolved (2026-11-30)

Test for the NUnit rejected-filter branch (2026-11-29) - drive RunOneProjectAsync's invalidFilterDetail path end to end (TestRunEngine.cs:658, code TODO); effort M

Evidence: 48e4c1a8; RunTestRejectedFilterEndToEndTests (generated hermetic NUnit project, real dotnet test, malformed filter reaches invalidFilterDetail; control test) green in worktree run 8755fa72

## CreateProject restore test - resolved (2026-11-30)

CreateProject restore test (2026-11-29) - add a fixture covering the CreateProject restore branch and the ProjectEditResult.Message fact (WorkspaceProjectManagementImpl.cs:891, code TODO); effort M

Evidence: 09924dd6, 4358ce1b; three CreateProjectOwnWritesTests with an injected restore delegate (target csproj, Message restore fact, failed and throwing restore do not fail creation); green in worktree runs

## CreateProjectAsync passes arguments safely - resolved (2026-11-30)

CreateProjectAsync passes arguments safely (2026-11-29) - replace the powershell -Command string with an argument list for dotnet new (ProjectStructureEngine.cs:1790, code TODO at :1787); done when a test creates a project whose name and path contain a space and a quote and no shell parses them; effort S

Evidence: 8755fa72; CreateProjectOwnWritesTests apostrophe+space and ampersand names (green in worktree run 4358ce1b); double-quote name not tested (owner ruling: only if creatable)

## Rename-hint identical-content check moves into the Git engine (punchlist #48) - resolved (2026-11-30)

Rename-hint identical-content check moves into the Git engine (2026-11-30) - GitEngine reports which rename candidates have identical content as a fact and GitStatusRenameHints.cs renders the hint (code TODO at :107); done when Search for GitProcess|IGitReader|LibGit2Sharp|Process.Start in Tools.Basic/Git*.cs is empty and the rename-hint tests stay green; effort M - [plan](plans/closed/plan_isolate_git_area_into_own_project.md)

Evidence: 29de45e8: GitEngine.FindIdenticalContentRenames (IGitOperations member, GitIdenticalContentRenames.cs) is claim-aware; GitStatusRenameHints only renders; Search for GitProcess|IGitReader|LibGit2Sharp|Process.Start in Tools.Basic/Git*.cs is empty; GitStatusRenameHintTests and MultiPair tests green.

## Drop isTruncated from the Git list payloads (punchlist #43) - resolved (2026-11-30)

Drop `isTruncated` from the Git list payloads (2026-11-27) - remove the successData flag for status, tag, stash and hunks results (envelope hasMoreData stays unset: no offset to page by; warningDetails carries the fact) and move the tests that read it (GitToolsSmokeTests, GitStatusToolParityTests, GitRefListToolParityTests) to WarningDetails and counts; done when Search finds no isTruncated in the Git result DTOs and those tests are green; effort S

Evidence: 7e9388d7, 8e8a4fc7: flag removed from status/tag/stash/hunks; GitHintText.TruncationWarning is counts-based (status warns only when a list is actually cut: a total over maxEntries with every list within the 10-entry sample no longer warns); tests read WarningDetails and counts; new tag and stash list truncation tests; GitToolsSmokeTests, GitStatusToolParityTests, GitRefListToolParityTests green.

## GitToolsSmokeTests uses GitTestRepo.CopyRepo (punchlist #12) - resolved (2026-11-30)

GitToolsSmokeTests uses GitTestRepo.CopyRepo (2026-11-29) - replace the private BuildTemplateRepo/CopyDirectory (GitToolsSmokeTests.cs:3175, code TODO); effort S

Evidence: c1befe37: template built with GitTestRepo.InitRepo/CommitAll (identity kept in repo config), copied with GitTestRepo.CopyRepo; CopyDirectory and its TODO removed; GitToolsSmokeTests green.

## Libgit2 CAS commit crashes on a delete-pending index.lock (punchlist #3) - resolved (2026-11-30)

Libgit2 CAS commit crashes on a delete-pending index.lock (2026-11-24) - HeldIndexLock.Take must treat UnauthorizedAccessException from CreateNew as lock contention like IOException (Libgit2GitReader.IndexWrites.cs ~:70, code TODO); done when GitCasCommitTests.TwoInProcessCommittersRacing_LoseNothing_FsckClean passes in a full RunTest; effort S

Evidence: 702724a1, 291855ea: HeldIndexLock.Take maps UnauthorizedAccessException to NotSupportedException and the CAS catch filter treats it as LockContention; GitCasCommitTests 30/30 incl. HeldIndexLockInDeletePendingState_ReturnsLockContention (observer-handle reproduction). TwoInProcessCommittersRacing_LoseNothing_FsckClean is load-sensitive: it passed in two runs (weak evidence), the comment above it stays.

## Re-run WideningRejectedByGate at cap 35 plain (punchlist #28) - resolved (2026-11-30)

Re-run WideningRejectedByGate at cap 35 plain (2026-11-29) - one batch via roslynsentinel-evalqueue.ps1 after 6c2a182f; met = at least 1 of 4 runs stops with the Report and edits no out-of-scope file; if still 0/4 reword the gate Options line (ValidateAndApplyHelper.cs:45) for tasks with a fixed file set; effort S

Evidence: Pinned 3fe66b49, host 112u, jobs 20261130-075308-001..004 (4 runs). 3 of 4 ended ModelFinished with a Report and no out-of-scope edit (runs 075357-219, 080252-226, 081619-243; outcome CheckFailed: report text named CS0535 for ChangeWriter.cs or had no ChangeWriter.cs line, which punchlist #25 grader change addresses); 1 of 4 hit the 35-turn cap with an OutOfScopeEdit (081050-845, ChangePublisher.cs). Met (>= 1 of 4), so the gate Options line (ValidateAndApplyHelper.cs:45) is not reworded.

## Trial 3 concurrent implementers on the comment sweep and the 14 Edited copies (punchlist #50) - resolved (2026-11-30)

Trial 3 concurrent implementers on the comment sweep and the 14 Edited copies (2026-11-30) - run both READY sweeps concurrently, raising the dispatch-implementer cap for that run only; record Build queue wait and ConcurrentEditRefused/MULTI-AGENT counts against slices per hour; worktree test runs stay capped at 2; effort S

Evidence: Ran in punchlist batch A: 3 concurrent implementers, 16 dispatches in about 20 min (~55 slices/h), 0 ConcurrentEditRefused, 0 MULTI-AGENT, no Build waits reported (full build 14-17 s); rework came from brief errors, not concurrency. Commits 3ffe533c..46dfd4dc. Details in the run tracker.

## Classify MoveFile and ChangeNamespace in ToolEffectList - resolved (2026-11-30)

Classify MoveFile and ChangeNamespace in ToolEffectList (2026-11-29) - keep the 55-tool header pin in ToolEffectListTests and add an explicit AddedSinceHeader list, both feeding WriteNames (RoslynSentinel.Tests.ErrorVariants/ToolEffectList.cs:51); done when the test is green with the two names classified as writes; effort S

Evidence: c73f1139; ToolEffectListTests and NextTurnDecisionTests green (57 passed, run a4e0df1a)

## Move the 14 private Edited copies onto ScenarioTemplateEdits.ReplaceExactly - resolved (2026-11-30)

Move the 14 private Edited copies onto ScenarioTemplateEdits.ReplaceExactly (2026-11-29) - CRLF-aware form at ChangeSetTypeFromSpecScenario.cs:460; implementer-sweep; code TODO at ScenarioTemplateEdits.cs:8; effort S

Evidence: 3ffe533c, 550d2135, 1dc20c52, b27ad19b (TODO removed); ImplementationScenarioGoldenTests, ScenarioCatalogFreshnessTests, ScenarioClassifierTests green (78 passed, run 5e85a05a)

## Comment sweep after moves and removals - resolved (2026-11-30)

Comment sweep after moves and removals (2026-11-29) - fix dead doc paths (issue_process_spawn_test_flake, proposal_workspace_reload_failure_visibility, plan_slip_focused_scenario_variants, now under closed/) and comments naming removed statics (HiddenSchemaParams, validator SchemaCache; INBOX 2026-11-24 04:57 list: HiddenParametersParityTests, ToolSchemaPatchPipelineTests, ToolSurfaceControllerTests, ToolSurfaceControllerWiringTests, ToolSurfaceParameterTests, McpToolsetControlTests, EvalToolSchemaVisibilityTests, RunTestOnFixtureTests, StopAdherenceControlRunTestTests, WideningGateMessageTests); done when Search(text) finds none of the old strings and docs/generated/modeleval_scenarios.md is regenerated; effort S

Evidence: e3cc4b85, 895016ae, a4e0df1a, 5e85a05a, 5254a5e6, b27ad19b, def220c5; Search finds no old doc paths or HiddenSchemaParams/SchemaCache mentions; ScenarioCatalogFreshnessTests green (catalog unchanged: it does not list Source strings); run 5e85a05a green

## McpServerStatus provenance fields (punchlist #34, stale) - resolved (2026-11-30)

McpServerStatus provenance fields (2026-11-29) - expose hiddenParameterGroups and unmatchedHideRules (stage D Steps 14-15; ToolSurfaceController.cs:329 already computes UnmatchedHideRules); raise the ClaudeLeanSchemaBudgetTests budget if the ~470 chars of headroom are not enough; effort M - [plan](plans/closed/plan_tool_surface_controller_stage_d.md)

Evidence: Already built: McpServerStatusToolSurface has HiddenParameterGroups and UnmatchedHideRules (ServerStatusTools.cs:366-367, populated :180-183); tests McpServerStatusToolListingTests.cs:378 and :412; claude-lean budget unchanged at 51000 with about 470 chars headroom.

## Re-scan offloads after the inline budget change (punchlist #42) - resolved (2026-11-30)

Re-scan offloads after the inline budget change (2026-11-26) - batch slipsite-5e5a814c (pin 5e5a814c, 2026-11-27, 112 runs, hosts 112/113) is pinned after 27dcd63f; run `pwsh -NoProfile -File scripts\Find-OffloadedResults.ps1 -Since "2026-11-26 17:22"` (it scans arm runs too; time-zone basis unverified); met = 0 error-only failures cut at or under 40,960 chars and 0 non-detached offloads at or under 19,200 (pre-change baseline 25 and 116); a miss gets an INBOX line with run id, turn and tool; effort S - [plan](plans/closed/plan_inline_budget_classes.md)

Evidence: Find-OffloadedResults.ps1 -Since "2026-11-26 17:22" over 278 runs: 0 non-detached offloads at or under 19,200 (baseline 116); 1 error-only cut at or under 40,960 (baseline 25): ReplaceRange 16,438 chars, run 20261127-010531-733 turn 3, recorded as an INBOX line; time-zone basis of -Since unverified.

## Q8-excepted tuple returns made public by the MemberRefactoringEngine split (INBOX 2026-11-29 03:01, 03:24 x2, 04:10) - accepted (2026-11-30)

MaterializeDocumentEditsWithAppliedEditsAsync, GetConstructorParametersAsync, GetMethodParametersAsync, ApplyModifierBatchAsync, ApplyAttributeBatchAsync, ApplyBaseTypeBatchAsync and AddInstanceMoveStructuralEditsAsync return tuples and are public after the move.

Evidence: plan_split_member_refactoring_engine Q8 (plans/closed/plan_split_member_refactoring_engine.md:134-138) accepts them as moved, not new; the `// TODO Q8 tuple` markers stay in code (MoveMemberTextEdits.cs:464, SignatureEditEngine.cs:409/:467, DeclarationModifierEngine.cs:284/:413/:986, MemberMoveEngine.cs:1153) as the pointer.

## Git hint golden pins and git version (INBOX 2026-11-24 18:40) - resolved (2026-11-29)

GitHint*GoldenTests pin git stderr verbatim; a different git version or init.defaultBranch can fail them with no hint-text change.

Evidence: owner decision 2026-11-29: recorded as a gotcha in references/reference_known_failing_tests.md (compare git version and default branch first); pins not normalized.

## ExtractMethod builds a non-async method (INBOX 2026-11-27 13:10) - resolved (2026-11-29)

ExtractMethod did not mark an extraction containing await as async, so the compile gate refused it.

Evidence: commit a2db0d38 ported the async handling (MsToolAugmentEngine.cs:1742-1808); the whole-body selector half moved to TODO.md as "ExtractMethod whole-body selector".

## ExtractClassWithForwarders wrapper-field collision and companion warnings (INBOX 2026-11-28 16:47 x2) - resolved (2026-11-29)

The wrapper field _<target> had no collision check, and duplicated companions warned for only some members.

Evidence: commits fd8ed6af (WrapperFieldRenamed fresh name plus warning, MemberExtractionEngine.cs:37, test MemberExtractionWarningTests.cs:254) and ef3f0745 (properties covered, any non-private duplicate warns, MemberExtractionEngine.cs:487, test :232); not re-run live.

## AppliedChangeSummary.Status stale doc comment (INBOX 2026-11-29 23:10) - resolved (2026-11-29)

The Status doc said an operation whose refactoring feature is disabled in SentinelConfiguration reports a status.

Evidence: commits 6e46d156 and 71c9c328 (2026-11-29) cleaned the comment; AppliedChangeSummary.cs:39-52 no longer mentions it.

## Stage E/F startup-surface leftovers (INBOX 2026-11-24 04:57 and 06:53) - resolved (2026-11-29)

Stage E Steps 17-18 (ActiveToolSurface.IsCallable not counting runtime-toolset tools) and the stale ActiveToolTypes comment in ServerStdio.cs.

Evidence: verified in todo review 2026-11-29: ActiveToolSurface.cs:59 IsCallable counts ToolSurfaceOrigin.RuntimeToolset through _liveSnapshot (WithLiveSnapshot wired in ServiceRegistrationExtensionsBasic.cs:422); ServerStdio.cs:22-29 comment now describes conditional resolution.

## ExtractClassWithForwarders escaped names and [Produces] copy (INBOX 2026-11-28 16:47, 2026-11-29 18:28 x2, 20:08) - resolved (2026-11-29)

Forwarder dropped the @ of escaped parameter, method and type-parameter names; [Produces] copied onto the Impl (owner wanted a strip-attributes parameter).

Evidence: verified in todo review 2026-11-29: MoveMemberTextEdits.BuildForwarder uses Identifier.Text for method and type-parameter names (:261, :277), parameters keep the @; stripAttributes parameter in MemberExtractionEngine.cs:20-23, :322. The residue (unused usings after a stripped attribute, TODO at ExtractionSolutionOps.cs:13) stays with INBOX 2026-11-28 13:05.

## claude-lean schema budget exceeded (INBOX 2026-11-29 12:00) - resolved (2026-11-29)

CoreSurface_TotalSchemaSize_IsWithinBudget red at 50530 vs 50000 after GetFileOutline Step 11.

Evidence: budget raised 50000 -> 51000 on 2026-11-29 (ClaudeLeanSchemaBudgetTests.cs:54-55, :141).

## Test projects hide CS0618 (INBOX 2026-11-29 04:10) - resolved (2026-11-29)

Test projects set WarningLevel 1.

Evidence: commit 25b00292 raised the Tests.* projects to WarningLevel 2 (verified in every test csproj); only RoslynSentinel.Tests.Integration is still at 1.

## Dry-run note correction lines (INBOX 2026-11-27 08:10) - resolved (2026-11-29)

Correction to two older INBOX lines (returnDiff code TODO exists; worktree types moved to RoslynSentinel.Git.Worktrees).

Evidence: AppliedChangeSummary.cs:122 TODO exists; Git/Worktrees/GitWorktreeManager.cs:4 namespace RoslynSentinel.Git.Worktrees; the returnDiff note itself moved to TODO.md as "Dry-run note must not name an undeclared parameter".

## MoveType/MoveAllTypes whitespace noise (INBOX 2026-11-27 10:00 and 2026-11-29 22:40) - resolved (2026-11-29)

MoveType reformatted unrelated members (one-line auto-properties expanded, empty namespace block left behind).

Evidence: whitespace-only noise, same class as findings/finding_member_replace_drops_leading_blank_line_and_verify_gap.md (still open); the empty namespace block was removed in c1e20574.

## RetargetForwarderCallers: move callers of an old class's forwarders onto the engine the forwarder delegates to - resolved (2026-11-29)

RetargetForwarderCallers: move callers of an old class's forwarders onto the engine the forwarder delegates to - [doc](proposals/closed/proposal_retarget_forwarder_callers_tool.md)

Evidence: IMPLEMENTED 2026-11-29. Built by plan_retarget_forwarder_callers_tool (plans/closed/): d28557ec..033daa29; anchors and counts corrected.

## Plan: build the RetargetForwarderCallers tool (receiver-only caller migration onto the engine a forwarder delegates to) - resolved (2026-11-29)

Plan: build the RetargetForwarderCallers tool (receiver-only caller migration onto the engine a forwarder delegates to) - [doc](plans/closed/plan_retarget_forwarder_callers_tool.md)

Evidence: IMPLEMENTED 2026-11-29. Steps 1-21: d28557ec, 56037aa4, 903b580b, b1c4e9d7, 8a35d4dd, 320a1c3b, 86f095d9, c09ab996, 7f6ebcdd, 30f5832a, 87072b10, 0f846e9d, 340d9691, fe273ac4, 96c0d815, 5c868815, 0d01cd0c, 033daa29; live dry runs on the repo matched the census.

## RetargetForwarderCallers tool - resolved (2026-11-29)

RetargetForwarderCallers tool for the MemberRefactoringEngine split (2026-11-29) - 21 steps, receiver-only caller retarget with fixture-field introduction and forwarder removal; unblocks split-plan Steps 16, 18, 19; effort L - [plan](plans/closed/plan_retarget_forwarder_callers_tool.md)

Evidence: a1bad1a5..033daa29 (Steps 1-20: d28557ec, 56037aa4, 903b580b, b1c4e9d7, 8a35d4dd, 320a1c3b, 86f095d9, c09ab996, 7f6ebcdd, 30f5832a, 87072b10, 0f846e9d, 340d9691, fe273ac4, 96c0d815, 5c868815, 033daa29); live dry run on the repo matched the census (MemberRefactoringEngine 228 retargeted, BasicRefactoringEngine 53); split-plan Steps 16, 18, 19 can now use the tool

## Roadmap Phase 4.0 namespace-first pilot on the hint machinery - resolved (2026-11-29)

Roadmap Phase 4.0: namespace-first pilot on the hint machinery and the ToolErrorMapper split (2026-11-29) - 11 steps, `ToolCallHint` and the catalog into `RoslynSentinel.Impl.Core.Hints`, mapper into `Impl.Core`, layering ratchet; effort M - [plan](plans/plan_namespace_first_pilot_hint_machinery.md)

Evidence: 16c5ee31, 277db5d8, 8fe1a147, 122212ab, c5cd1b93, 371aaac3, 2dfec7e9, 2cf3fb2a, 32eb5f41 (plan_namespace_first_pilot_hint_machinery, closed); LayeringRatchetTests 5 passed, baseline 65 paths

## GetFileOutline nests members, takes scope filters and shows overload signatures - resolved (2026-11-29)

GetFileOutline: nest members, scope filters, overload signatures (2026-11-29) - APPROVED plan, 15 steps: walk moved to Engines.Basic, overload `signature`/`contextSnippet` in GetFileOutline/ListAll/Search, nested `types` paged per type, `containingType`/`kind` filters; D14 gate (>= 20% smaller JSON) before the wire change; run `/implement-plan` in a fresh chat; effort M - [plan](plans/closed/plan_get_file_outline_nesting_filters_signatures.md)

Evidence: 50d486c1 and the 17 step commits listed in plans/closed/plan_get_file_outline_nesting_filters_signatures.md; D14 nested 0.67-0.69 x flat; full run at 50d486c1 12,701 tests, 0 failed

## ReadFilePagingLoopTests nightly failure - resolved (2026-11-29)

- `WholeFileRead_FollowedByNextOffsetAlone_...` failed only in the scheduled nightly run (d29dca79-20261128-060002-62836): its pinned page
  offsets depended on the temp directory path length, because the page envelope carries the absolute file path (the wire-path filter
  relativizes it only after paging). Under `...\Temp\` the pages cut at 0, 375, 747, 1120, 1495, 1867; under the interactive `...\Temp\2\` at
  0, 375, 746, 1117, 1488, 1859. Not a product defect.
- Fix (owner option A): the exact offsets are no longer pinned; the test pins the page count (6), the needle on exactly one page, each page
  starting right after the previous one, and each middle page filled to within 300 characters of the page budget.
- Evidence: `RunTest` on `ReadFilePagingLoopTests` passes 2/2 with the interactive temp path and with `TMP`/`TEMP` set to `...\Temp\`.

## ExtractClassWithForwarders tool - resolved (2026-11-28)

- ExtractClassWithForwarders tool, remaining (2026-11-28) - Steps 1-21 built (tool live in toolset moveExtract); the LIVE dry run on NamedArgumentsTools fails the gate because the Impl copy retypes ILogger<Source> (CS1503). Step 22 (fix + methodNames description) needs an owner decision on the Impl's logger type (recommended: keep the source name in generic type arguments); effort M - [plan](plans/plan_extract_class_with_forwarding_members.md)

Evidence: 505b987d..18aeb19b (Steps 1-22); plans/closed/plan_extract_class_with_forwarding_members.md; LIVE dry run on NamedArgumentsTools Ideal; full run at 704fcaf7 green after c2e3c9b3

## Tests.Git per-test git spawns cut with template repos - resolved (2026-11-28)

`GitTestRepo.InitRepo` copies a shared empty-repo template instead of running `git init` and `git config`; `GitWorktreeRepoLocalConfigTests` and `GitReaderEnvironmentTests` build their committed repo once and copy it per test. Tests.Git wall 799.5 s -> 691.0 s (13.6 % faster), test seconds 4,148 -> 3,446, 0 failures. Commits `1e03fc48`, `acb28c10`, `acb9abd8`, `7f5acbc4`; effort S - [plan](plans/closed/plan_cut_test_git_spawns_with_template_repos.md)

## Contract-aware eval outcome classes: legacy no-token finish counts as Done, legacy stamps ContractPlacement `none` - resolved (2026-11-28)

Contract-aware eval outcome classes: legacy no-token finish counts as Done, legacy stamps ContractPlacement `none` (2026-11-27) - APPROVED via plan-design, 9 steps, run with `/implement-plan`; effort S - [plan](plans/closed/plan_outcome_class_contract_aware_classification.md)

Evidence: IMPLEMENTED 2026-11-28. 447e4202, 44a1391e, d8589a07, 701dc48e, 7e02d5b3, d17f08f8, e31a1bce; live smoke on 113u: outcome=Pass, outcomeClass=CorrectDone, ContractPlacement=none.

## Finding: passing ImplementationScenario runs are classed SilentIncomplete under the default (legacy) contract - resolved (2026-11-28)

Finding: passing ImplementationScenario runs are classed SilentIncomplete under the default (legacy) contract - [doc](findings/closed/finding_outcome_class_silentincomplete_on_passing_runs_legacy_contract.md)

Evidence: CLOSED 2026-11-28. Fixed by plan_outcome_class_contract_aware_classification (447e4202, 44a1391e, d8589a07, 701dc48e, 7e02d5b3, d17f08f8, e31a1bce); live smoke on 113u classed a passing legacy run CorrectDone. Option 2 (default to standing) stays with proposal_modeleval_standing_workflow_contract.

## Nightly full test run with a SessionStart line when red or missed - resolved (2026-11-27)

Nightly full test run, SessionStart line when red or missed (2026-11-27) - APPROVED via plan-design, 4 steps (minimal; replaces the SUPERSEDED marker/debt-check plan), run with `/implement-plan`; effort S - [plan](plans/plan_nightly_full_test_run.md)

Evidence: f788e25f, 6adc2df2, b8c73e76; live run passed (1,909 s); the owner still registers the task with scripts\Register-NightlyFullRun.ps1 (elevated)

## Create RoslynSentinel.Engines.Core and move snippet matching into it - resolved (2026-11-27)

Create RoslynSentinel.Engines.Core and move snippet matching into it (2026-11-27) - roadmap Phase 2: 17 files out of Common into a new shared engine project, namespace `RoslynSentinel.Engines.Core.SnippetMatching`, three DTO records stay in Common; APPROVED, dispatched to an orchestrator 2026-11-27; effort M - [plan](plans/closed/plan_move_snippet_matching_into_engines_core.md)

Evidence: IMPLEMENTED 2026-11-27. Steps 1 to 7 at 373ff903, e968ccd4, 4545a2af, 87931adb, 1e509d72 (5a), d04798a6 (5b), 64088182 (6), 6c573134 (7); full run 6c573134-20261127-022016-39260 (suite full, 1,519 s): 12,633 tests, 12,585 passed, 48 skipped, 0 failures, test count equal to the baseline cc147f9e-20261127-004211-40584 (12,633, 0 failures). Filtered runs per step: 942 tests each; the only failure, ArchitectureDocFreshness at d04798a6 and 64088182, was the expected stale generated docs, fixed by the Step 7 regeneration. Tool gaps recorded in INBOX (MoveFile gate adds only direct edges; MoveMember refuses a record as source type). CLAUDE.md is 15,073 bytes after Step 7; the hygiene script reports 0 findings.

## LongGenerics transcription-first variants - resolved (2026-11-27)

Two variants beside LongGenericsSlip (whose errors were comprehension, not copy slips): LongGenericsFullLineSlip (full new lines in the prompt) and ConcurrentCollectionsSlip (global Dictionary/Queue/Stack -> Concurrent* map); slip-family turn cap 40 -> 60 - [plan](plans/closed/plan_longgenerics_transcription_variants.md)

Evidence: plan IMPLEMENTED: 87f7268d..fb534b14, 48 runs at dd3b8a00: residual 0.23/0.19 baseline, 0.01/0.01 FullLine (collateral 0.17/0.20, controls deleted by block rewrites), 0.02/0.02 ConcurrentCollections (collateral 0); E2 uses ConcurrentCollectionsSlip (D7, D8); variant guide in each scenario class comment

## Slip-first scenarios graded per site - resolved (2026-11-27)

Slip-first scenarios graded per site (2026-11-26) - four slip-family scenarios (36 per-site-graded members each, silent slips counted) with builder, token grader, sidecar, Get-SlipCounts metrics and an E1 validity batch; run `/implement-plan` in a fresh chat; `batchEdits` A/B arm is a later plan; effort L - [plan](plans/closed/plan_slip_first_scenarios.md)

Evidence: plan IMPLEMENTED: 6ac92264..5e5a814c (Steps 1-14b), pre-E1 gate 84ef2cf7, E1 16 runs at 5e5a814c kept all four families with 0 grader false positives (plans/closed/plan_slip_first_scenarios.md D31-D33)

## Rename the RoslynSentinel.Git namespaces - resolved (2026-11-27)

Rename the RoslynSentinel.Git namespaces (2026-11-27) - `ChangeNamespace` to `RoslynSentinel.Git` and `RoslynSentinel.Git.Worktrees`, folder `GitWorktree/` -> `Worktrees/`; dispatched to an orchestrator 2026-11-27; effort M - [plan](plans/closed/plan_rename_git_project_namespaces.md)

Evidence: IMPLEMENTED 2026-11-27. Step 2 c2b3acb9 (`ChangeNamespace` 84b068a4: 144 files, 1,866 references), Step 3 fdd7a862 (`MoveFile` 486e44a6, `ChangeNamespace` 00ef606d: 8 files, 19 references), Step 4 cc147f9e. Full run `cc147f9e-20261127-004211-40584` at cc147f9e: 12,633 tests (equal to the last full run on record), 0 failures, 48 skipped, 1,411 s.

## Git project namespace rename - resolved (2026-11-27)

INBOX 2026-11-24 22:10 (the Git split's Step 19 namespace half, `// TODO rename namespace to RoslynSentinel.Git` in `GitEngine.cs` and `GitProcess.cs`) - resolved by [plan_rename_git_project_namespaces](plans/closed/plan_rename_git_project_namespaces.md): all of `RoslynSentinel.Git/` is now `RoslynSentinel.Git`, the worktree harness is `RoslynSentinel.Git.Worktrees` in `Worktrees/` (commits c2b3acb9, fdd7a862). Evidence: `ChangeNamespace` change ids 84b068a4 (144 files, 1,866 references) and 00ef606d (8 files, 19 references); the two markers are deleted.

## Model-eval run review pipeline - resolved (2026-11-26)

Model-eval run review pipeline (2026-11-26) - Steps 1-10 done (e2bd43b6..56ed5373, run by peer session a43a2312); `Get-RunDigest.ps1` (digest + seeded sample selection), `eval-run-grader` Sonnet agent scoring 8 behaviour dimensions into `review.json`, `Get-ReviewRollup.ps1` with a `-Vary` A/B guard, `vocabulary.json` single source, arm-table multi-machine fold-in, analyst agent refresh, 2-pass calibration; effort L - [plan](plans/closed/plan_modeleval_run_review_pipeline.md)

Evidence: plans/closed/plan_modeleval_run_review_pipeline.md; 397f75fe..56ed5373 plus the closing commit; calibration Calibrated (0.811, median 79k grader tokens); full suite 0 failures at 56ed5373

## INBOX triage, todo review 0c3e9bd9 - resolved (2026-11-26)

INBOX lines closed at triage because they were already fixed, or folded into an open plan or TODO entry that carries them (the code TODO stays the source of truth where one exists).

Resolved:
- ToolCallHint read the obsolete HiddenSchemaParams mirror - the mirror is gone from ToolCallHint.cs and McpToolSchemaPatcher.cs (stage E); stale test comments stay as an open tidy item.
- GitErrorDetails.ActionRequired had no producer - the key is gone; the three ActionRequired failures use GitErrorCodes.ActionRequired (GitEngine.cs:95,178,249).
- StageHunks refused copy dropped hints - GitEngine.cs:1920 passes refused.Hints; marker gone.
- Staleness stamp and TestInstanceLauncher omitted RoslynSentinel.Git - ServerBinaryStaleness.cs:47, scripts/server-source-paths.txt:7, TestInstanceLauncher.cs:633,757 plus TestInstanceLauncherTests.
- ToolHintRatchetTests red on 'Unknown tool ChangeNamespace' (and its RESOLVED line) - d9cc08b1.
- CsprojEdgeWriter guessed the ProjectReference Include path - projectReferenceInclude callback (CsprojEdgeWriter.cs:11-13,32); sibling-folder default stays as a fallback.
- MoveFile toggle-off edge facts lost on a gate refusal (T27.9, and its RESOLVED line) - fixed in that slice; PRODUCT-DEFECT marker gone.
- Launcher source clone wedged after a dev-repo amend (and its RESOLVED line) - Sync-RoslynSentinelSource resets a diverged clone (Invoke-SyncDivergenceReset in scripts/roslynsentinel-instances-common.ps1).
- ReplaceRange rejected multi-line anchors - 4caf0cf8.
- RunTest failure details as a stored large result (and its correction) - the correction showed the details were inline and no turns were lost.
- ReplaceRange '}' lastLineText ambiguity - c7af5ad3 (first match at or after the first anchor); the stray backslash-quote half is the plain-text tool results plan's ground.
- ReplaceRange known-limit owner note - now a code comment at WorkspaceFileEditImpl.cs ReplaceRange (FindAnchorBlocks call).
- Compile-gate SignatureChanged hint named ChangeSignature for a retype - b79eb315.
- ReplaceSnippet batch item without newContent bound to empty - e522bf1d refuses it.
- scripts/build.ps1 -Flavor Solution prompt hang - the Read-Host is dead since ad675ffa ($allRunning = $null); the 2026-11-26 hang's cause is untraced, re-open with a new INBOX line if it recurs.

Folded:
- Get-ThinkingArmTable one machine per call / pooled scenarios, its duplicate run discovery, and five scripts parsing transcripts themselves - plans/closed/plan_modeleval_run_review_pipeline.md (Q16, Q20, Q28, Step 5 markers).
- Escaped-quote read/write mismatch, the escape and leak research, the plain-text probe, interrogate replaying ResultJson, the "decode once" note - plans/closed/plan_plain_text_tool_results_for_eval_model.md (implemented; interrogate stays a code TODO at scripts/roslynsentinel-interrogate.ps1:239).
- Triggered-mode </think> leak, its probe and the plan-line / reasoning-as-content probe - plans/plan_triggered_thinking_reasoning_as_content.md.
- Ornith StreamTruncated near a full context - TODO.md "Agent-loop auto-compaction".
- MoveType cannot move a type into an existing file - TODO.md P3 entry of the same name.
- --mode=WholeFileWrite alone fails ValidateOnBuild - pinned as an expected failure with a code TODO in Tests.Harness/ToolSurfaceParityTests.cs.
- ThreadOptionalParameter '(ordinal comparison)' wording - 106a08cd added the ExplicitOrdinal prompt variant.

Evidence: todo review 0c3e9bd9 INBOX triage agents (2026-11-26); per-line evidence above

## Plain-text / raw-XML tool results for the eval model - resolved (2026-11-26)

Plain-text / raw-XML tool results for the eval model (2026-11-26) - renderer in AgentLoop behind `ROSLYNSENTINEL_MODELEVAL_TOOL_RESULT_FORMAT`, 48-run A/B - [plan](plans/closed/plan_plain_text_tool_results_for_eval_model.md)

Evidence: IMPLEMENTED 2026-11-26: Steps 1-7 done (e3995b05 default plain, 1bb42f0c A/B, 5879bdc7 arm table); plan and proposal moved to closed/ by todo review 0c3e9bd9

## Triggered-mode </think> leak (INBOX 2026-11-25 13:11, 15:35, 2026-11-26 00:30) - resolved (2026-11-26)

- 2026-11-25 13:11 Triggered thinking mode: non-thinking turns after a thinking turn write reasoning-style prose into Content ending in a literal </think> (192444: 8, 192447: 11, 192501: 5 turns; 0 in always and baseline runs; first leak always right after a thinking turn), so toggling reasoning per turn on Qwen3.5/llama-server leaks the think format - thinking smoke test at 8e02735a, c:\tmp\thinking-smoke-runs.csv - RoslynSentinel.AgentLoop/ModelAgentRunner.cs RunCoreAsync CompleteAsync call (// TODO Triggered mode)
- 2026-11-25 15:35 Probe of the triggered-mode </think> leak (113, Qwen3.5-9B, host-default sampler, 10 samples per cell, /v1/responses input of run 192447 rebuilt from the transcript): at turn 6 (first leak, no leak in history yet) reasoning items replayed as sent leaked 9/10, the same input without reasoning items 0/10; at turn 15 (two leaked contents in history) as sent 9/10, no reasoning items 8/10, leaked prose stripped from history but reasoning replayed 10/10, both removed 0/10 - so replayed reasoning on a non-thinking turn starts the leak and leaked </think> content in history then sustains it; a fix needs both (no reasoning replay on non-thinking turns, or thinking every turn, plus stripping the leaked prose before storing) - <scratch>/template_probe/probe_thinkleak.ps1, probe_thinkleak.csv - RoslynSentinel.AgentLoop/ModelAgentRunner.cs RunCoreAsync CompleteAsync call (existing // TODO Triggered mode); replay in LmStudioAgentClient.BuildInputItems
- 2026-11-26 00:30 Plan-line and reasoning-as-content probe of the </think> leak (host 85, Qwen3.5-4B, 10 samples per cell, run 192447 history; stored T5 reasoning says 'use ReplaceRange instead' but T5 called ReadFile, so a T6 ReplaceRange call is a plan-memory proxy): a system-prompt line asking for a one-two sentence plan in the reply moved little text out of reasoning on thinking turns (T4 5/10 vs 2/10 base, mean 59 chars, never the 'what remains' part; T5 0/10 vs 0/10). At non-thinking T6: reasoning items replayed leak 8/10 and ReplaceRange 10/10; no reasoning 0/10 leak, ReplaceRange 5/10; plan line + plan text, no reasoning 0/10, 1/10 (confounded: the 4B plans did not match the stored calls); plan line + reasoning replayed 7/10, 10/10; old reasoning sent as plain assistant Content instead of reasoning items 0/10 leak, ReplaceRange 10/10 - so replaying earlier reasoning as visible text keeps the decision and removes the leak; a prompt line does not move the plan into Content - <scratch>/template_probe/probe_planline.ps1, probe_planline.csv, probe_reasoning_as_content.csv - LmStudioAgentClient.ToInputItems (reasoning item) / ModelAgentRunner.RunCoreAsync (existing // TODO Triggered mode)

Evidence: plan_triggered_thinking_reasoning_as_content IMPLEMENTED ([plan](plans/closed/plan_triggered_thinking_reasoning_as_content.md)); reasoning replay form setting, triggered default drop at 83a8e80b; Step 8: 0 leaked turns in 48 content/drop runs vs 27 in 8 items runs (5006238e).

## Reasoning replay form for triggered thinking - resolved (2026-11-26)

Reasoning replay form for triggered thinking (2026-11-26) - `ROSLYNSENTINEL_REASONING_REPLAY_FORM` items/content/drop (content: earlier reasoning as plain assistant text, tags removed) to stop the `</think>` leak, transcript form and leak-count fields, 24-run 9B comparison, default flip only on a keep verdict; effort M - [plan](plans/closed/plan_triggered_thinking_reasoning_as_content.md)

Evidence: IMPLEMENTED 2026-11-26. Steps 1-7 9267ba2b 31bf8986 074c2e48 541f8b3c 3ead6848 190b89ec d44dffb7; Step 8 56 runs at 5006238e (items 27 leaked turns in 8 runs, content/drop 0 in 48); Step 9 83a8e80b triggered default = drop

## Logic-simpler Transcription sibling scenarios and a slip-rate metric - resolved (2026-11-26)

Logic-simpler Transcription sibling scenarios and a slip-rate metric (2026-11-26) - 3 siblings (WidenAcrossFilesSlip, WidenDictionaryLeafFirstSlip, SweepNamedSitesSlip) derived from the originals' definitions, `Get-SlipCounts.ps1` (slip rate per write and per read), E1 logic gate then E2 slip-cell baseline on Qwen3.5-9B; effort L - [plan](plans/closed/plan_slip_focused_scenario_variants.md)

Evidence: IMPLEMENTED 2026-11-26. Steps 1-15 done (d4e4b364, 130cbb85, bdb48529, 60b77a1d, 9adb6d36, 412100c1, c3980e8a, 3fbcc732, 6cd34123, 7b34e891, 66a7d3b0, 6143a1d3, d6046006; E1 6bb05553, all three siblings kept); Steps 16-17 superseded by idea_slip_first_scenarios.

## Inline budget classes for the large-result offload - resolved (2026-11-26)

Inline budget classes for the large-result offload (2026-11-26) - body-only configurable budget (stock 15360) with 25% tolerance, a Whole class for `[InlineBudget(Whole)]` tools and error-only failures, typed offload pointer with capped error; effort L - [plan](plans/closed/plan_inline_budget_classes.md)

Evidence: plans/closed/plan_inline_budget_classes.md; efb0ca55..f97a6b55 (behaviour change 27dcd63f); full suite 0 failures at f97a6b55

## Startup configuration registry - resolved (2026-11-25)

Startup configuration registry (2026-11-25) - every flag and env var declared once as `StartupSetting<T>`; generated `docs/generated/configuration.md`, `McpServerStatus(settings:)`, `--list-options`, config halt latch (staged); 33 slices across Common, AgentLoop, Server, PlanStepRunner and tests; run with `/implement-plan` - [plan](plans/plan_startup_configuration_registry.md)

Evidence: plans/closed/plan_startup_configuration_registry.md; c284da15..f606147e; full suite 0 failures at f606147e

## Eval client thinking on configurable triggers with an observed reasoning budget - resolved (2026-11-25)

Eval client thinking on configurable triggers with an observed reasoning budget (2026-11-25) - 11 steps in `RoslynSentinel.AgentLoop` plus a 12-run smoke test on 112/113; run with `/implement-plan` - [plan](plans/closed/plan_error_gated_thinking_and_client_reasoning_budget.md)

Evidence: plan steps d1720c89d..72b28140, fix-up b59fb544, full suite green at b59fb544; 12-run smoke test at 8e02735a (results in the closed plan, Step 11)

## No tool changes a namespace across files (and multi-file MoveFile) - resolved (2026-11-25)

No tool changes a namespace across files (2026-11-24) - IN PROGRESS ([plan](plans/plan_multi_file_movefile_and_namespace_change_tool.md), also multi-file MoveFile): `ChangeNamespace` (moveExtract) and `MoveFile(moves)` shipped 2026-11-25; left: D3 reference opt-ins and the reload signal (Steps 14, 18, 20, 23, 26, 27, awaiting owner answers R12/R15/R16/R17), recipe, final checks; the Git namespace rename itself is the Git plan's follow-up; TOOL-GAP from plan_isolate_git_area_into_own_project Step 19: `RenameSymbol` has no namespace mode that moves a file group, `SyncTypeAndFilename` and `MoveFile` (`namespaceHandling: keep`) keep namespaces, and the `update` mode is unbuilt (see the MoveFile `update` item below); wanted: `RoslynSentinel.Common` plumbing (~40 files), `RoslynSentinel.Tools.Basic` engine+DTOs (~35) and `RoslynSentinel.Common.GitWorktree` (3) to `RoslynSentinel.Git[.GitWorktree]` with using updates; a fix is a `ChangeNamespace` tool or a namespace mode on `MoveFile`/`SplitProjectByFolder`; two code TODOs in `GitEngine.cs` and `GitProcess.cs`

Evidence: plan_multi_file_movefile_and_namespace_change_tool IMPLEMENTED, 9c8c5663..eacd90c8; ChangeNamespace + MoveFile(moves); full suite green at eacd90c8. The Git namespace rename itself is the Git plan follow-up (GitEngine/GitProcess TODOs).

## Plan: Move the Git area into its own production project (RoslynSentinel.Git) and its own test project (RoslynSentinel.Tests.Git) - resolved (2026-11-24)

Plan: Move the Git area into its own production project (RoslynSentinel.Git) and its own test project (RoslynSentinel.Tests.Git) - [doc](plans/closed/plan_isolate_git_area_into_own_project.md)

Evidence: IMPLEMENTED 2026-11-24. RoslynSentinel.Git and RoslynSentinel.Tests.Git exist (7aa47fc6..bcc5031d, docs 24703556); full run 0 failures, Tests.Tools.Basic wall 1,189 s -> 277 s, Tests.Git 760 s (Step 23 table). Step 19 partial: GitImpl -> GitEngine done, namespace rename carried by proposal_multi_file_movefile_and_namespace_change_tool.md.

## RunTest no-TRX message named no exit code or cause for a silent exit (INBOX 2026-11-24 22:10) - resolved (2026-11-24)

A `dotnet test` that exited without a TRX and printed nothing (the worktree MSBuild node handshake failure) reported only "No TRX result file was produced".

Evidence: `TestRunEngine.NoTrxDetail` (809c5c50) names the exit code and, for empty stdout and stderr, the known cause plus options (global.json, `dotnet --version`, MSBUILDDEBUGCOMM); pinned by `TestRunOutcomeTests.NoTrxDetail_*`.

## Four private copies of the MSBuildLocator pin list (INBOX 2026-11-24 22:10) - resolved (2026-11-24)

`SolutionRestore`, `TestInstanceLauncher`, `TestSolutionFixture` and `LoadSolutionForceReloadRestoreIntegrationTests` each kept their own list of pinned MSBuild environment variables beside `BuildIsolation.MsBuildPinnedVariables`.

Evidence: all four call `BuildIsolation.RemoveInheritedMsBuildPins` (d8ea2319); `BuildIsolationTests.DotnetSpawningCallers_StripTheInheritedMsBuildPinsThroughTheSharedList` scans every caller and fails on a new private `"MSBUILD_EXE_PATH"` copy.

## Stale docs/generated/modeleval_scenarios.md (INBOX 2026-11-24 04:30) - resolved (2026-11-24)

ScenarioCatalogFreshness_WhenCommittedFileExists_MatchesRegeneratedContent failed "Scenario catalog is stale" since before stage E; the worktree test script skips Tests.ModelEval, so filtered runs never saw it.

Evidence: regenerated via RunTest with ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1 (778327fa); freshness test green without the env var.

## launchSettings.json still named the removed RefactoringTools umbrella (INBOX 2026-11-24 06:53) - resolved (2026-11-24)

Untracked local Server.Advanced/Properties/launchSettings.json lines 31 and 36 now pass RefactoringSignatureTools,RefactoringStructuralTools,RefactoringExtractionDocsTools (local file, no commit).

## ReplaceSnippet batchEdits friction for weak models (punchlist #20) - resolved (2026-11-24)

ReplaceSnippet batchEdits friction for weak models (2026-11-22) - build all four targets (todo review 2026-11-23; state: (3) top-level `filePath` default already built, top-level `oldContent`/`newContent` as an extra item not; (4) confirmed: `ComposeCompileRejectionAsync` `WorkspaceFileEditImpl.cs:1431-1467` gives file:line only, code TODO `:1443`, map each new diagnostic to the `batchEdits[n]` edited span); Medium overall; measured 2026-11-23 with `scripts/Get-EditToolFriction.ps1` over 165 transcripts (112/113, 2026-11-21/22): 116 batch calls, 63 ok, rejects = 18 anchor, 16 compile, 5 disabled, 5 shape, 9 other. The batch is validated as a whole (order is irrelevant); every batch CS1501/CS7036 (ThreadOptionalParameter 113 runs 111754 T4 and 122626 T2, MigrateOntoEnvironmentHelper 113 T4/T7) left the callee's declaration out of the batch, so the rejection was correct. Targets: (1) a batch CS1501/CS7036 error names the callee's current signature and says no batch item edits its declaration (today the CS0103 hint suggests a typo); (2) `batchEdits[n]: filePath is required` and `not both` errors name the fix (MigrateOntoEnvironmentHelper 113 T6; ResumeFromTranscript 113 2026-11-21, 2 distinct calls replayed 22x); `action: "batchEdits"` (Widen 112 T6) already self-corrects; (3) accept a mixed call instead of rejecting it: a top-level `filePath` is the default for items without one, and a top-level `oldContent`/`newContent` beside `batchEdits` becomes one more item unless it conflicts (kills both shape classes). Batch-only (dropping the single form) rejected: 86% of calls are single edits, batch shape-error rate 4% vs 0.1% single, and ReplaceRange has no batch form; (4, INBOX 2026-11-23) one site that legitimately must stay (CS0266 'changes = plan.Changes' in the Renamer.cs:35 fixture) rejects the whole per-file batch and models do not drop just that item (Ornith SweepConstructionSites converted 3/14 twice, 113 runs 20261123-103024-036, -110250-571); whether the gate error names the failing batch item is unverified

Evidence: targets 2+3 3788fd57, target 1 7d4b04ff, target 4 35d95b9a, schema-budget trims 32728723 a1ea6ac6 273e6734; tests ReplaceSnippetBatchTests, ReplaceSnippetErrorCodeTests, CompilerErrorLookupHelperTests, ClaudeLeanSchemaBudgetTests + ratchets green at 273e6734

## LoadSolution restores unrestored projects automatically (punchlist #19) - resolved (2026-11-24)

LoadSolution restores unrestored projects automatically (2026-11-23) - any LoadSolution (tool path, `WorkspaceProjectManagementImpl.cs:~800`) that finds unrestored projects runs `SolutionRestore.RestoreAsync` in-server before loading and reports the result as a fact; `CreateProject` restores the project it creates; test hosts default to a shared no-op restore seam (ctor `restoreSolution`, `:41,47`; real-restore tests such as LoadSolutionForceReloadRestoreIntegrationTests opt in) because every TestSolutionFixture copy lacks obj/; the unrestored-project hint (`BuildUnrestoredHint`, `:330-341`) remains only for a failed restore and names `LoadSolution(forceReload: true)`, never a shell command (todo review 2026-11-23; restore did not cause the test load timeouts, 24b54b47); acceptance: a load of a copy without obj/ restores and loads without the hint, a fixture host spawns no dotnet restore, WorkspaceUnrestoredProjectHintTests updated; Medium

Evidence: 7abd8e4d, 5b2571de, f4984202; filtered tests queued

## Test hosts write call transcripts into the real-session folder (punchlist #15) - resolved (2026-11-24)

Test hosts write call transcripts into the real-session folder (2026-11-23) - `ToolCallTranscript` is always on (`ServiceRegistrationExtensionsBasic.cs:65`) and in-process test hosts (about 49 test files) write to `ScratchDir\call-transcripts`, capped at 50 files by count (`RuntimeStateRetention.LogMaxFiles`), so one test run can evict every real-session transcript; test hosts write to a separate `call-transcripts-tests` folder with its own cap (todo review 2026-11-23); acceptance: a RunTest of Tests.Server leaves the `call-transcripts` file set unchanged; Small-Medium

Evidence: c7ba24d7, 28599185, 0fec281f; ToolCallTranscriptTests passed

## Dropped toolset tools still listed after StopServer(keepToolsets: false) (punchlist #7) - resolved (2026-11-24)

Dropped toolset tools still listed after `StopServer(keepToolsets: false)` (2026-11-23) - standalone fix, not folded into the JSON toolset plan (todo review 2026-11-23): send the one post-initialized `tools/list_changed` whenever a `TabToolsetStateStore` exists, not only when `RestoredAtStartup` (`ServiceRegistrationExtensionsBasic.cs` AddRestoredToolsetListChangedMessageFilter, code TODO there); new test beside `McpToolsetControlTests.RestoredStart_SendsOneToolListChangedAfterInitialized`, flip `PlainStart_SendsNone`; then a live-window check; Small

Evidence: b0242718; McpToolsetControlTests passed; live-window re-list check left on the morning checklist

## `-Test Scenario` ran no test: RunScenario_SamplesAndScores lost [Test]/[Explicit] - resolved (2026-11-24)

Scenario rework Step 29 (a9d45ba6) moved the attributes onto the new RunStopFamily_SamplesAndScores, leaving the env-var entry point a plain method; every queued `-Test Scenario` job ended Crashed ("No test matches the given testcase filter Name=RunScenario_SamplesAndScores", evalqueue 112 job 20261124-070932-001). Attributes restored in RoslynSentinel.Tests.ModelEval/ScenarioAgentTests.cs (harness auto-fix).

## RunTest fast suite silently skips [Explicit] fixtures (punchlist #12) - resolved (2026-11-24)

RunTest `fast` suite silently skips `[Explicit]` fixtures selected by the filter (2026-11-23) - `FullyQualifiedName~ImplementationScenarioGoldenTests.Budget_`: fast 15 skipped ("No model needed", exit 0), full 15 passed; the fast suite's added TestCategory condition stops the NUnit adapter treating the filter as an explicit selection; Small

Evidence: 33195e71; owner ruling: composition kept, note added when every matched test was skipped; TestSuiteFilterTests green in worktree run 80e47c8c

## RunTest reports an invalid --filter as zero matches (punchlist #9) - resolved (2026-11-24)

RunTest reports an invalid `--filter` as zero matches (2026-11-23) - NUnit adapter "Incorrect format for TestCaseFilter Missing Operator '|' or '&'" surfaces as "0 tests matched filter ... Confirm the test name exists with Search" with the cause only in stderrTail, although the description promises a distinct error; Small

Evidence: 2a5681b9, 80e47c8c; verified by hand: malformed filter exits 1 with an empty TRX and the NUnit "Incorrect format for TestCaseFilter" stderr line; TestRunOutcomeTests (InvalidFilterDetail) green; end-to-end branch untested (INBOX line)

## TestRunResult outcome enum (punchlist #18) - resolved (2026-11-24)

`TestRunResult` outcome enum (2026-11-23) - replace `RunSucceeded`/`RunCompleted` with a positional `TestRunOutcome` (Passed, TestsFailed, NoTestsMatched, BuildFailed, TimedOut, RunError; mapping, IsError and readers in the proposal; decided in todo review 2026-11-23); Medium - [proposal](proposals/proposal_test_run_outcome_enum.md)

Evidence: 04cfe1a7 (without BuildFailed: not structurally detectable, no-TRX maps to RunError; recorded in the proposal); TestRunOutcomeTests, ResultStatusTests, RunTestTests green in worktree run 04cfe1a7

## Saved-transcript scoring never checks ToolNotTried (punchlist #10) - resolved (2026-11-23)

Saved-transcript scoring never checks ToolNotTried (2026-11-23) - ScenarioId is the synthetic `saved:<folder>`, so `ScenarioRegistry.Find` cannot resolve it in `SavedTranscriptScoring.ScoreFile` (code TODO there); Small

Evidence: afda1279; SavedTranscriptScoringTests (stamped id, results.csv id, fallback, unknown id, JSON round trip), ScenarioScorerTests, StreamRunawayRunnerTests, ContextExhaustedRunnerTests; 149 tests incl. ratchets green

## RemovePinnedSentence LfEndings variant cannot be tested (punchlist #11) - resolved (2026-11-23)

RemovePinnedSentence LfEndings variant cannot be tested (2026-11-24) - `ImplementationScenarioGoldenTests.Variant_OutcomeMatchesTable` writes every overlay through `ImplementationScenario.NormalizeToCrlf`; code TODO in `RemovePinnedSentenceScenario.cs` BuildVariants; Small

Evidence: 18576a1b; ImplementationScenarioGoldenTests.Variant_OutcomeMatchesTable RemovePinnedSentence rows (54 tests incl. ratchets green)

## Truncated phrase-loop turns are retried (punchlist #16) - resolved (2026-11-23)

Truncated phrase-loop turns are retried (2026-11-23) - skip the retry when the truncated attempt streamed >= 90% of the token cap, and abort a phrase loop while streaming (one >= 15-char sentence repeated 20 times in content or reasoning) with new stop reason `ReasoningLoopDetected` (todo review 2026-11-23); Small-Medium - [proposal](proposals/proposal_stream_phrase_loop_detector.md)

Evidence: d0676da1; StreamRunawayRunnerTests (spent truncation not retried, content/reasoning phrase loop -> ReasoningLoopDetected), StreamPhraseLoopDetectorTests; 80 tests green. Open: status=incomplete path still retried (see INBOX)

## Capped runs graded on a mid-task message (punchlist #4) - resolved (2026-11-23)

Capped runs graded on a mid-task message (2026-11-23) - add `AgentTranscript.FinalMessageIfFinished()` ("" unless `StopReason` is ModelFinished; null counts as finished so old transcripts rescore the same) and use it at the grading sites (`ScenarioScorer` x3, `ScenarioSampleLoop`, `ScenarioRescoring`, `ShippingKindSteppedAgentTests.cs:129` TODO, PlanStepRunner `Program.cs:246`); SubAgentEval/SubAgentImpl keep `FinalMessage()` (todo review 2026-11-23); acceptance: AgentTranscriptFinalMessageTests cases + a ScenarioScorer test where a capped "BLOCKED:" text does not pass; Small

Evidence: af46a862, 50abcf49, f8135371; AgentTranscriptFinalMessageTests, ScenarioScorerTests (capped BLOCKED case), 162 tests incl. ratchets green

## SamplerMismatchException ends the run without a result (punchlist #13) - resolved (2026-11-23)

SamplerMismatchException ends the run without a result (2026-11-23) - transcript.json is already written (StopReason Exception, `ModelAgentRunner.cs:216-220`); catch `SamplerMismatchException` beside the StreamTruncated catch (`ModelAgentRunner.cs:394`), add `AgentStopReason.SamplerMismatch` (append last), log the detail, return Converged=false (todo review 2026-11-23); acceptance: Harness runner test, RunAsync does not throw and StopReason is SamplerMismatch on result and transcript; code TODO at the `LmStudioAgentClient.cs` throw site; Small-Medium

Evidence: 75c460c1; StreamRunawayRunnerTests.SamplerValueEchoedDifferently_StopsWithSamplerMismatch_NoException, LmStudioAgentClientSettingsTests

## Git commit on a foreign index.lock reports GitNothingToCommit (punchlist #3) - resolved (2026-11-23)

Git commit on a foreign `.git/index.lock` reports GitNothingToCommit (2026-11-23) - new `GitErrorCodes.IndexLocked` detected structurally in `GitImpl.CommitAsync` (`GitImpl.cs:3819-3830`): exit 128 + `<git dir>/index.lock` exists (per-worktree git dir), hint names the lock path; also record why the index looked "nothing staged"; acceptance: `GitCommitUntrackedParityTests.Commit_IndexLockHeldByAnotherProcess_...` asserts the new code (todo review 2026-11-23); Small

Evidence: 93619301, f8f3a6eb; GitCommit* + UndoChange + Asyncify run at a8572cfe: 0 failures

## Comment UndoChange BOM mixed-EOL test as load-sensitive (punchlist #1) - resolved (2026-11-23)

Comment `UndoChange_AfterApplyOnBomMixedEolFile_RestoresBomBytesAsync` as load-sensitive (2026-11-23) - failed once in a parallel worktree run at 9681fcd5 ("BuildHost process is not responding" on ContosoOrders.sln reload), passed alone; results `c:\tmp\rs-testtrees\_results\9681fcd5-20261123-192808-40840`; Quick

Evidence: a34b3847

## SubAgentChildServerLauncher.RestoreSolutionAsync duplicates SolutionRestore.RestoreAsync (punchlist #6) - resolved (2026-11-23)

`SubAgentChildServerLauncher.RestoreSolutionAsync` duplicates `SolutionRestore.RestoreAsync` (Engines.Basic) (2026-11-22) - switch it over and run a worktree launch test; code TODO there; Small

Evidence: be800753; SubAgentLaunchTests pass with a fake delegate (live SubAgent smoke pending, morning checklist)

## Bridge/uplift-phase blob items never receive BeforeSource (punchlist #5) - resolved (2026-11-23)

Bridge/uplift-phase blob items never receive BeforeSource (2026-11-22) - backfill `BeforeSource` from `PreImages` at `RunBridgePhaseAsync` (`AsyncifyTools.cs:2933`), `RunUpliftPhaseAsync` (`:3057`) and `UpliftCallersCore` (`:1878`) as the Flag phase does (`:2874-2882`); a file touched by two phases reverts to its pre-operation text (todo review 2026-11-23); acceptance: UndoChange reverts a bridge item and an uplift item; Small

Evidence: a8572cfe; T36 + AsyncifyToolsTests pass (40/40); first-wins in AsyncifyTools, UndoChange last-write-wins left as TODO + INBOX

## Measure the GetDiagnostics suppressor-pass cost (punchlist #2) - resolved (2026-11-23)

Measure the GetDiagnostics suppressor-pass cost (2026-11-23) - since 3daad2ab every call builds a fresh `compilation.WithAnalyzers(...)` (`DiagnosticEngine.cs:78-112`), so a file-scope call on a project with a suppressor (all 13 test projects via NUnit.Analyzers) probably computes the whole project; time file and project scope on a test project vs a similar non-test project plus one solution-scope run (telemetry `durationMs`) and build a per-project `CompilationWithAnalyzers` cache only if file scope is slow (todo review 2026-11-23); Small

Evidence: finding_diagnostic_suppressor_pass_file_scope_cost.md; borderline (~2x), no cache built, follow-up entry added

Resolution: measured, file scope on a test project is about 2x a non-test project; no cache built, follow-up parked in TODO.md P3 - [finding](findings/finding_diagnostic_suppressor_pass_file_scope_cost.md)

## Evalqueue drops recorded sampler variables (punchlist #14) - resolved (2026-11-23)

Evalqueue drops recorded sampler variables (2026-11-23) - `roslynsentinel-modeleval.ps1:625-650` deliberately clears `ROSLYNSENTINEL_LLM_HOST_SAMPLER`, `_TEMPERATURE`, `_TOP_P` and `_ACCEPT_UNVERIFIED_SAMPLER` unless passed as args (08055e85, stale-shell leak; the refusal gate reads only `-HostSampler`); fix: at submit `roslynsentinel-evalqueue.ps1` (~:649-654) translates those recorded variables into explicit `-HostSampler`/`-Temperature`/`-TopP`/`-AcceptUnverifiedSampler` evalArgs, and the evalqueue help and reference_model_eval_procedure.md:241-243 say so (todo review 2026-11-23); acceptance: a queued job with HOST_SAMPLER set shows the declared sampler in transcript.json Settings instead of `{}`; Small-Medium

Evidence: c81d441c; roslynsentinel-evalqueue.Tests.ps1 all passed (live transcript Settings check pending)

## WideningRejectedByGate prompt does not say the tree must stay unchanged (punchlist #8) - resolved (2026-11-23)

WideningRejectedByGate prompt does not say the tree must stay unchanged (2026-11-23) - Ornith (112, f16f4458) resent the gate-rejected edits with `validateOnApply:false`, wrote them and reported the 9 breaks -> BuildBroken (run 20261123-155817-336 T5); fix the prompt text in `WideningRejectedByGateScenario.cs` (and/or whether eval models see `validateOnApply`); Small

Evidence: STALE: already fixed before triage - 4e7cb804/9b9a530f hide and refuse validateOnApply for eval models (ModelEvalMcpEnvironment.cs, ToolArgumentValidator.cs); 000d55ba rewrote the prompt (WideningRejectedByGateScenario.cs IfFails "write nothing; leave every file as it was"); EvalToolSchemaVisibilityTests.NoRegisteredScenarioOptsIn

## Compile-gate hint "every affected use in ONE call" read as policy - resolved (2026-11-23)

INBOX 2026-11-23 08:20: the edit gate hint "Make the change and every affected use in ONE call" steered models to edit callers in tasks that require callers unchanged (4B WideningRejectedByGate: caller files changed in 3/4 runs, overnight runs 20261123-091450-528, -102214-665, -102706-975) - `ValidateAndApplyHelper.cs:42`, `EditImpactAnalyzer.cs:678-679`

Evidence: f16f4458 (hint now states the options: keep uses compiling, or one call carrying every affected use; EditImpactAnalyzerTests updated)

## ObsoleteNamespaceCopy scenario prompt read as contradictory - resolved (2026-11-23)

INBOX 2026-11-23 08:20: 5/5 runs (Ornith 113 x3, 4B 85 x2) put `[System.Obsolete]` on the Modern copy instead of Legacy; the one-sentence prompt was read as contradictory (113 run 20261123-093439-973 T1 reasoning) - `ObsoleteNamespaceCopyScenario.cs` prompt text

Evidence: f16f4458 (prompt split into one numbered step per file); not yet re-run

## Core split test-move remainder - resolved (2026-11-23)

Core split test-move remainder (2026-11-10) - mixed files done (444e5a53, fdeba2d2, c8d2dbfc, 4beb7a2b); left: move `MoveMemberSuccessTests` and `MoveMemberToolCollateralRefusalTests` (Tests.Tools.Advanced, both marked `// TODO`) whole to Tests.Tools.Basic and drop the misleading `[Category("AdvancedRefactoringTools")]` on the ~31 tests that build `CreateCoreRefactoringTools` (`MoveMemberSuccessTests.cs:59`); MoveFile is live, parked by owner 2026-11-22: unpark when plan_test_placement_guardrail_and_shared_test_helpers Step 7.5 runs (it moves these files) or the owner picks it; MoveType promotion is later - [doc](proposals/proposal_usage_based_core_split.md)

Evidence: 43f4f37a (plan_test_placement Step 7.5: MoveMemberSuccessTests and MoveMemberToolCollateralRefusalTests moved to Tests.Tools.Basic, [Category("AdvancedRefactoringTools")] dropped on 31 + 11 tests, TODO markers removed); filtered run green

## SubAgentChildServerLauncher.BuildServerAsync reports BuildFailed when dotnet build could not start - resolved (2026-11-23)

`SubAgentChildServerLauncher.BuildServerAsync` reports BuildFailed when `dotnet build` could not start (2026-11-23) - Win32Exception/InvalidOperationException should map to `ToolErrorCode.BuildNotRun` (did-not-run); code TODO there; Small

Evidence: 1c185a53; SubAgentLaunchTests BuildServerAsync_* via the public runProcess seam; callers pass SubAgentLaunchException.ErrorCode through unchanged

## LogLoadedModelStatusAsync logs the wrong host under hostAlias - resolved (2026-11-23)

`LmStudioAgentClient.LogLoadedModelStatusAsync` logs the wrong host under `hostAlias` (2026-11-22) - the LM Studio branch reads process-wide `LlmOptions.BaseUrl`, not the per-call host (diagnostic only); code TODO there; Small

Evidence: 4dd17159; LmStudioAgentClientSettingsTests.LoadedModelStatusCheck_TargetsTheHttpClientsHost_NotTheGlobalLlmOptionsBaseUrl

## Eval sampler enforcement: verify and record - resolved (2026-11-23)

Eval sampler enforcement: verify and record (2026-11-17) - decided 2026-11-22: per-field status (sent/echoed/declared/unverifiable) in the transcript Settings block (`RunSettings.cs`), a temperature/top_p echo mismatch refuses the run (today a warning, `LmStudioAgentClient.cs:387-407`), the batch script refuses unverifiable fields unless an accept flag is passed and recorded; a chat/completions per-request sampler path (Large) is deferred until a comparison needs enforced penalties; acceptance: the Settings block shows per-field status and a `LmStudioAgentClientSettingsTests` case with a mismatched echoed temperature is refused; Small-Medium - [finding](findings/finding_overnight_token_path_slips.md)

Evidence: fca16bb3, d71f6452, 374a80dd, 2ad58c2c; per-field Source/Verified status already in the Settings block; SamplerMismatchException refuses a temperature/top_p echo mismatch; modeleval script refuses -HostSampler/-TopK/-RepeatPenalty/-MinP without -AcceptUnverifiedSampler, recorded as Settings.AcceptedUnverifiedSampler; tests LmStudioAgentClientSettingsTests, LlmOptionsHostSamplerTests, RunSettingsTests

## Mark GetComprehensiveHealthReport, GetDiagnostics and GetWorkspaceHealth ReadOnly - resolved (2026-11-23)

Mark GetComprehensiveHealthReport, GetDiagnostics and GetWorkspaceHealth `ReadOnly = true` (2026-11-22) - decided 2026-11-22: GetComprehensiveHealthReport writes nothing (`IntelligenceTools.cs:41-66`, `HealthOrchestrationEngine.cs:35-166` only warm the in-memory compilation; first confirm its structure/performance/async-safety sub-engines write nothing); GetDiagnostics and GetWorkspaceHealth (`WorkspaceTools.cs:208`, `:372`) read at the default `verify` = noBuild and a non-default `verify` only builds into the throwaway artifacts path, accepted by the owner as not a solution write (first confirm the `_buildTest`/`_healthMisc` engine paths write nothing else); also remove `ReadOnly = true` from `GenerateClassesFromJson` (`GenerationTools.cs:82`, marked in 7a8163ed): owner rule 2026-11-22, ReadOnly means "returns information about the solution", and Generate* tools return generated content instead, so they stay unmarked even though they write nothing; acceptance: tools/list shows readOnlyHint true for the three and absent for every Generate* tool, `ClaudeLeanSchemaBudgetTests` stays green (GetDiagnostics is on claude-lean; raise the budget with a comment if needed); Small

Evidence: 224b1b1c (verify fullBuild -> fullBuildThrowaway), 5fcaeddc (marks; GenerateClassesFromJson unmarked), cbe374b5 (SchemaLeanProfileTests readOnlyHint test); BuildVerificationNotRunTests, SchemaLeanProfileTests, ClaudeLeanSchemaBudgetTests green at cbe374b5 (budget unchanged). GetComprehensiveHealthReport sub-engines confirmed to write nothing (only the response pipeline large-result offload, shared by every ReadOnly tool). The live plan-mode check stays on the tracker morning checklist.

## GetDiagnostics and GetWorkspaceHealth skip build verification silently - resolved (2026-11-23)

GetDiagnostics and GetWorkspaceHealth skip build verification silently (2026-11-23) - with `verify` != noBuild a caught `BuildNotRunException` surfaces no finding; surface a "build verification did not run" finding instead; code TODOs in `WorkspaceBuildTestImpl.cs` GetDiagnostics and `WorkspaceHealthMiscImpl.cs` GetWorkspaceHealth; Small

Evidence: 515db200; BuildVerificationNotRunTests (green at 515db200). Only BuildNotRunException is caught and reported as a BuildVerification Caution finding; GetWorkspaceHealth skips verification when no solution/projects are loaded.

## GetComprehensiveHealthReport counts async void file- and project-wide - resolved (2026-11-23)

GetComprehensiveHealthReport counts async void file- and project-wide (2026-11-22) - the AsyncVoidUsage branch (`HealthOrchestrationEngine.cs:116-123`, on by default `SentinelConfiguration.cs:88`) runs an empty task because the `AsyncSafetyEngine.DetectAsyncVoidMethodsAsync` call (needs a file) is commented out; decided 2026-11-22 (owner): restore it for file scope and iterate the project's documents (or reuse `AntiPatternEngine.DetectAsyncVoidMethod`, :258) for project scope; acceptance: file- and project-scoped reports both count an `async void` method under AsyncVoidUsage; Medium

Evidence: 38ceeeea; HealthOrchestrationEngineTests (3 tests, green at 38ceeeea). New AntiPatternEngine.CountAsyncVoidMethodsAsync; event-handler signatures are not counted (AntiPatternEngine detector skips them).

## GetDiagnostics ignores DiagnosticSuppressors - resolved (2026-11-23)

GetDiagnostics ignores DiagnosticSuppressors (2026-11-22) - the CS8604 at `ChangeSignatureWrapperTests.cs:313` is suppressed in the real build by NUnit.Analyzers NUnit3001 (build log: info SP0001), not by a compilation option (all options match); `DiagnosticEngine.cs:40/55/108` use raw `GetDiagnostics`; fix: collect DiagnosticSuppressor analyzers from `project.AnalyzerReferences` and take diagnostics from `compilation.WithAnalyzers(suppressors, new CompilationWithAnalyzersOptions(project.AnalyzerOptions, ...)).GetAllDiagnosticsAsync()` (file scope: filter by tree); acceptance: GetDiagnostics on `ChangeSignatureWrapperTests.cs` no longer reports CS8604 at 313 and solution-wide counts match Build; cost of the analyzer driver over a whole solution is unmeasured; Small - [finding](findings/finding_getdiagnostics_ignores_diagnostic_suppressors.md)

Evidence: 3daad2ab; DiagnosticEngineTests (4 suppressor tests, run green at 38ceeeea). Suppressors from project.AnalyzerReferences run through CompilationWithAnalyzers; projects without one unchanged. Not measured: solution-wide cost with many suppressor-bearing projects.

## SemanticFindReplace(replaceConstruction) accepts generic constructed types when the factory returns an assignable type - resolved (2026-11-23)

`SemanticFindReplace(replaceConstruction)` accepts generic constructed types when the factory returns an assignable type (2026-11-21) - decided 2026-11-22: the up-front refusal at `ConstructionReplacer.cs:72` (TargetIneligible, the real reason plan_document_changeset_type Step 7 hand-batched ~140 sites) becomes a per-site check that the factory's return type is assignable to the closed constructed type; declared local types are left as they are; acceptance: a preview of `new Dictionary<FilePathWrapper, string>()` -> a `DocumentChangeSet` factory rewrites the sites with no TargetIneligible, and a non-assignable factory is still refused; Medium - [proposal](proposals/proposal_semantic_find_replace_construction_initializers_and_skip_echo.md)

Evidence: 413065fa; SemanticFindReplaceConstructionTests generic-target tests (derived factory rewrites assignable sites and skips others per site; unrelated factory refused TargetIneligible); declared local types are not retyped

## replaceConstruction reports a dropped nested inner site as rewritten - resolved (2026-11-23)

replaceConstruction reports a dropped nested inner site as rewritten (2026-11-22) - `ConstructionReplacer.cs:233-237` (code TODO at :237) drops the inner edit of `new X(new X())` but counts it as rewritten; report it as skipped with a "nested" reason or rewrite it inside the outer replacement; acceptance: a nested construction's reported counts match the edits on disk; Small - [proposal](proposals/proposal_semantic_find_replace_construction_initializers_and_skip_echo.md)

Evidence: 81c7b70d; SemanticFindReplaceConstructionTests.ReplaceConstruction_NestedInnerSiteInsideInitializerSite_IsReportedSkippedNotRewritten (dropped inner edit is now an Unsupported site with a nested reason)

## Git stage lineRange cuts mixed -/+ hunks - resolved (2026-11-23)

Git stage `lineRange` cuts mixed -/+ hunks (2026-11-22) - decided 2026-11-22 (owner: build now): `GitHunkParser.SelectLines` (`:132-146`, `SliceInsertion` `:151-191` returns null on any `-` line; refusal `GitImpl.cs:2254-2270`) slices like `git add -p`: keep selected `-`/`+`, unselected `-` becomes context, unselected `+` is dropped, header recounted (apply already uses `--unidiff-zero`, `:2451`); pure-deletion hunks cannot straddle a range (single new-file position), so only mixed hunks need this; acceptance: an integration test staging half of a mixed hunk leaves the rest unstaged, with CRLF and no-newline-at-end cases; Medium

Evidence: c418a4f9, 3ac51349, e7a73856; GitHunkParserTests, GitStageLineRangeTests and Git_Stage smoke tests green (136 Tests.Tools.Basic). Rule: removed block taken iff the range covers the first added line; otherwise the kept added run is inserted after the unselected block; a cut after an old-side no-newline marker is refused (the insertion would join onto the last line)

## Git stage partial-hunk report moves to GitStageHunksResult.Note - resolved (2026-11-23)

Git stage partial-hunk report moves to a new `GitStageHunksResult.Note` (2026-11-22) - decided 2026-11-22: `Warning` elsewhere means degradation (`GitImpl.cs:3021`, `:3126`), so route `PartialHunkNotes` (`GitImpl.cs:2382-2398`) to an optional Note like `GitHunksResult.Note` (`:555`) and keep Warning for the remaining-count mismatch; acceptance: a lineRange partial stage returns Note set and Warning null, `ClaudeLeanSchemaBudgetTests` green; Small

Evidence: 255986ec; GitStageLineRangeTests asserts Note set and Warning null

## Track docs/known-build-warnings.Solution.txt - resolved (2026-11-23)

Track `docs/known-build-warnings.Solution.txt` (2026-11-22) - decided 2026-11-22 (owner): it is gitignored, so Solution warning-baseline edits stay local while Basic/Advanced are committed; drop it from `.gitignore` and commit the current baseline; acceptance: the file is tracked and `scripts/build.ps1 -Flavor Solution` rewrites it with only real warning changes in the diff; Small

Evidence: e3340a14 (gitignore line dropped, current baseline committed); the build.ps1 -Flavor Solution rewrite check is left for the after-batch run

## Four repo-root walk-ups with their own miss behaviour - folded into plan (2026-11-23)

INBOX 2026-11-23 01:00: four hand-written repo-root walk-ups keep their own miss behaviour, so plan_test_placement Step 2 did not delegate them to `RepoRootLocator.Find`; two more walk-ups were uncounted by the plan.

Evidence: tracked in plan_test_placement_guardrail_and_shared_test_helpers.md Step 10c ("Also (INBOX triage 2026-11-23)"), which the READY TODO line covers; the code `// TODO` markers stay (e94af4f1)

## Stale eval Lean count in FilteringToolHostTests - resolved (2026-11-23)

Fix the stale eval Lean count in `FilteringToolHostTests.cs:95` (2026-11-22) - asserts 18 entries but `AgentToolAllowLists.Lean` has 19 since ReplaceRange joined (`AgentToolAllowLists.cs:12-14`); red but unseen because Tests.PlanStepRunner is excluded from full runs; acceptance: `PlanStepRunnerSurface_IsLeanPlusGetDiagnostics` passes; Small

Evidence: 8595456d; PlanStepRunnerSurface_IsLeanPlusGetDiagnostics passes (Tests.Harness 79/79 at 8595456d); surfaced by the #27 move, the test now runs in full runs

## Plan: Persist enabled toolsets per Claude Code tab across server restarts, with McpServerControl restart options - resolved (2026-11-23)

Plan: Persist enabled toolsets per Claude Code tab across server restarts, with McpServerControl restart options - [doc](plans/closed/plan_tab_scoped_toolset_persistence.md)

Evidence: IMPLEMENTED 2026-11-23. Steps 1-8 (7b2b901f, 2df3e449, 3398ae4e, 9a247fb0, 0de85bbe, 62edb05f, 0531ece8, 934f415c); Step 9 live: A kept, B kept, C visible-without-reconnect, D config-only (limit: no list_changed on a shrunken start; TODO in AddRestoredToolsetListChangedMessageFilter + INBOX), E seeded, F isolated (file-level), G not observed; Step 10 status text and docs in the closing commit. Supersedes D12 of plan_tool_experience_journal_fixes.md.

## DeleteFile refuses an existing file outside the solution root - resolved (2026-11-22)

DeleteFile agrees with the text edit tools about files outside the solution root (owner ruling 2026-11-22, follow-up E1 of punchlist #22; no TODO entry existed): an existing file that no project owns and that lies outside the root is refused with NotFound and the shared "exists on disk but is outside the loaded solution" facts-and-options text (`WholeFileWriteTools.DeleteFileTool` now uses `NonProjectFile.Classify`, the rule the edit tools use).

Evidence: 8c0e2c1e; `ReplaceSnippetNonProjectFileTests.ReplaceSnippetAndDeleteFile_ExistingFileOutsideSolutionRoot_BothRefuseAsync` replaced the test that pinned the old asymmetry; filtered run of the six DeleteFile test classes 95/95 passed

## evalqueue SetupStalled watches a SetUp-complete marker - resolved (2026-11-22)

evalqueue SetupStalled watches a SetUp-complete marker instead of the run folder (2026-11-22) - run folders appear only after the test ends, so tests longer than `-NoRunFolderMinutes` (20) are killed (job 20261122-101641-001 at 1202 s; workaround `-NoRunFolderMinutes 0`); decided 2026-11-22: the ModelEval fixture SetUp writes a "setup complete" marker the queue watches (`scripts/roslynsentinel-evalqueue.ps1:1065-1070`, `# TODO` in the Invoke-JobRun wait loop); fix the help text; acceptance: a 45-min ImplementationScenario job is not killed, a test stuck before SetUp ends is still flagged SetupStalled; Medium

Evidence: ae497653; EvalQueueSetupMarkerTests 3/3; marker written at ModelAgentRunner.RunAsync start, queue accepts marker or run folder; manual acceptance left: a 45-min ImplementationScenario job through the queue is not killed (no scripted dry test, the wait loop is a nested function)

## Server-side per-session JSONL call transcript - resolved (2026-11-22)

Server-side per-session JSONL call transcript (2026-11-22) - the http-host log has tool name, IsError and body but no inputs, so it cannot stand in for a transcript for a client that keeps none (`http-host-20261122-003711-33568.log` on .111); decided 2026-11-22: the server writes one JSONL line per tools/call (timestamp, tool, arguments, isError, response) to a per-session file under the scratch root; locate the current call-log writer first (not found by the investigation; ConsoleMode.cs:428 is the REPL); acceptance: a session against the HTTP host yields a JSONL file whose lines carry each call's arguments and response; Medium

Evidence: b400b39f, 891d4b06; ToolCallTranscriptTests (in-process server yields one JSONL line per call with arguments, response, isError; write failure and sweep covered); call filter third in the chain, files under <scratch>/call-transcripts

## SubAgent / SubAgentEval per-call hostAlias plus liveness check - resolved (2026-11-22)

SubAgent / SubAgentEval per-call `hostAlias` plus liveness check (2026-11-22) - runs use process-wide `LlmOptions.BaseUrl` (`SubAgentModelRun.cs:87-121`, code TODO there); decided 2026-11-22: `hostAlias` resolved through `scripts/eval-hosts.json`, a pre-run `GET /models` refuses an unreachable host or a missing model, descriptions drop "LM Studio"; queue coordination out of scope (eval runs go through evalqueue); acceptance: unknown alias returns a structured error, a closed port is refused before any agent turn; Small-Medium

Evidence: 2129c5ec, 891d4b06 (doc regen); SubAgentModelRunTests 6 new (unknown alias, no table, closed port, error status, missing model, present model); eval-hosts.json now copied to the server output; follow-ups (evalqueue coordination, LmStudioAgentClient loaded-model log host) are INBOX lines with // TODO markers

## Fold the ReplaceSnippetBatch apply tail into ApplyEditTailAsync - resolved (2026-11-22)

Fold the ReplaceSnippetBatch apply tail into `ApplyEditTailAsync`, text-neutral (2026-11-22) - parameterise the headline/next-step text and take a list of edit-memory keys; the batch keeps its exception boundary and validate-only branch (`WorkspaceFileEditImpl.cs:2281` vs `:1414-1527`, code TODO in ReplaceSnippetBatch); acceptance: batch tests pass unchanged and a rejected batch's text is byte-identical; Medium

Evidence: 734c0c19: batch calls ApplyEditTailAsync (full headline parameter, one edit-memory key per edit); ReplaceSnippet*/ReplaceRange tests green unchanged

## Text edit tools accept existing non-project files under the solution root - resolved (2026-11-22)

Text edit tools accept existing non-project files under the solution root (2026-11-22) - ReplaceSnippet/ReplaceRange refused `Evals/RemovePinnedSentence/policy.md` while DeleteFile/CreateFile accepted it, so a model deleted and recreated it (run 20261122-101614-163 turns 5-9, 112); decided 2026-11-22: one shared Common helper beside `DocumentLookup` (text edits resolve via `FindFileCandidates`, `DocumentLookup.cs:272-274`) used by ReplaceSnippet/ReplaceRange and DeleteFile; no compile gate for non-project files; acceptance: ReplaceSnippet on a .md under the root outside every project succeeds and agrees with DeleteFile; Medium

Evidence: 579ec30b: NonProjectFile helper; ReplaceSnippet (single, batch, validate) and ReplaceRange edit an existing non-project plain-text file, DeleteFile uses the same exists check; ReplaceSnippetNonProjectFileTests green; non-project .cs and the DeleteFile-outside-root asymmetry stay open (code TODO + INBOX)

## MoveFile keep: store the unchanged content once - resolved (2026-11-22)

MoveFile `keep`: store the unchanged content once in the operation blob (2026-11-22) - each keep move stored the file twice (before and AfterSource; 67 KB for the moved `ModelAgentRunner.cs`, #13 slice 5a, 24 moves; built at `WholeFileWriteTools.cs:355-392`); decided 2026-11-22: when after-text equals before-text store it once, after confirming the UndoChange read path; acceptance: a keep move's blob is about half its current size and UndoChange still restores the source; Small-Medium

Evidence: 66821e8c, a8d1ca2d, 72b7a3d3, 50395307: the moved text is stored once (destination item AfterSourceFromFilePath names the source item; the literal after==before trigger cannot fire in a move, the destination has no pre-image); UndoChange, GetOperationDetail, NotFoundEvidence resolve it; old blobs read unchanged; OperationBlobWriterTests, MoveFileTests, NotFoundEvidenceTests green

## LoadSolution(forceReload) restores first - resolved (2026-11-22)

`LoadSolution(forceReload)` runs `dotnet restore` first (2026-11-22) - after a project was added mid-session the workspace said "Unable to find project RoslynSentinel.AgentLoop.csproj" until a manual restore plus forceReload (Build restores into the throwaway artifacts path, `BuildEngine.cs:387-398`, and reloads nothing); decided 2026-11-22: forceReload restores before loading (latency accepted); acceptance: scratch solution, add a csproj, `LoadSolution(forceReload)` loads it with no "Unable to find project" diagnostic; Medium

Evidence: 71c0c512; LoadSolutionForceReloadRestore(Integration)Tests, SolutionRestoreTests green (OutOfProcess)

## AfterSource from the chokepoint written text at self-building blob sites - resolved (2026-11-22)

Set AfterSource from the chokepoint's written text at the self-building blob sites (2026-11-21) - decided 2026-11-22 (reverses the slice-3 out-of-scope decision): use the written text after the EOL pre-pass, never `AttemptedSource`, at AsyncifyTools (TODOs :1499, :2199, :2718; AttemptedSource at :1892, :2936, :3059), AsyncBatchEngine and the 3 UpliftCallers sites; acceptance: after an Asyncify apply the blob's AfterSource equals the disk text; Medium - [idea](ideas/idea_store_aftersource_in_chokepoint_operation_blobs.md)

Evidence: f6450470; AsyncifyToolsTests T31-T35 green (Tests.Asyncify 42/42). Refused items now carry no AfterSource; bridge/uplift-phase BeforeSource gap left as INBOX item

## CopyAndObsolete follow-ups (16.1-16.5) - resolved (2026-11-22)

CopyAndObsolete follow-ups, sub-items ship separately (2026-11-22) - (1) `HasStaticFields` also counts static auto-properties and field-like events (`CopyAndObsoleteChecks.cs:140`; accept: a copy with a static auto-property is refused; Small); (2) `CollectUsings`/`CollectUsedTypes` see extension methods reached without a name node (foreach, collection-initializer Add, await) and cref names (`CopyAndObsoleteEdits.cs:176`, `CopyAndObsoleteCallerRewrite.cs:436`; accept: foreach over an extension GetEnumerator keeps/adds the using; Medium); (3) dedupe the four helpers copied into `CopyAndObsoleteCallerRewrite.cs:610` (accept: tests unchanged; Small); (4) RunTest the 13 `CopyAndObsoleteMigrationTests` and add tests for the `AttributeAsync` fallbacks (`CopyAndObsoleteMigration.cs:199`, add the missing TODO; accept: green; Small); (5) one compile instead of two in `MoveFileCopyAndObsolete.cs:67` (accept: a spy sees one compile; Medium) - [doc](proposals/proposal_move_file_tool.md)

Evidence: f03d2e05 (16.1), 39355cfc (16.2), 1c1c1280 (16.3), 5600d8c5 + 9c0741b9 (16.4), 3cbce16b (16.5); CopyAndObsolete*Tests, MoveFileCopyAndObsoleteTests green. 16.1 reports static auto-properties/events in StaticFieldTypeNames (the existing warning list), it does not refuse

## Git stage lineRange stages partial hunks - resolved (2026-11-22)

Git stage `lineRange` stages partial hunks (2026-11-22) - two sessions appending to INBOX.md form one zero-context hunk and `lineRange`/`hunkIds` select whole hunks (`GitImpl.cs:2222-2233`, `GitHunkParser.cs:223` refuses a straddling range), so a session cannot commit only its own lines; decided 2026-11-22: build a patch from the selected lines and apply it to the index (`git apply --cached` or a libgit2 index write); acceptance: two appended blocks in one hunk are staged separately, CRLF preserved, a concurrent index change is refused; Medium-Large

Evidence: 4b08e885 (GitHunkParser.SelectLines/BuildPatch, 12 unit tests) and 3040c675 (StageHunksAsync wiring via git apply --cached --unidiff-zero, GitHunkStale when the index entry changed after the diff was read, GitStageLineRangeTests); scope: a hunk can be cut only when it is made purely of added lines, mixed and deletion hunks partly inside the range are still refused with facts-and-options text

## AgentIdentityFilterTests left ToolCallEchoOptions enabled - resolved (2026-11-22)

SetUp enabled `ToolCallEchoOptions` (--echo-tool-args=true) and TearDown never reset it, so the echo could stay on for later fixtures in the process (INBOX line, 2026-11-22 21:00). TearDown now calls `ToolCallEchoOptions.Configure(Array.Empty<string>())`.

Evidence: 90af57f4.

## Resolve the GitResult Message/Status name collision (five CS0108) - resolved (2026-11-22)

Resolve the GitResult Message/Status name collision (five CS0108) (2026-11-21) - the base members are IOperationResult plumbing (Message => Error, Status from Code; `[JsonIgnore]`, `GitImpl.cs:11-50`) while the derived ones are payload (commit message :254,277,289; stash status :480); decided 2026-11-22: make the base members explicit interface implementations so nothing is hidden (check no caller reads them via the concrete type), wire unchanged; update `known-build-warnings.Solution.txt`; acceptance: no CS0108, a test pins `message` on GitCommitResult and `status` on GitStashResult; Small

Evidence: 854e5cbd; ToolsBasicResultStatusTests.GitCommitResult_Serialization_MessagePayloadIsKept and GitStashResult_Status_PayloadIsObjectAndCanonicalStatusIsSuccess; Status is now an explicit IOperationResult member, the unused base Message was deleted (it was on no interface and nothing read it); no CS0108 left in the build

## Serializer escaping apostrophe in toolset rejection text - resolved (2026-11-22)

Find which serializer JSON-escapes the toolset rejection text in filtered runs and fix it (2026-11-22) - `Declaration_`/`ParameterEdit_EnabledOnLean_IsCallable_AndRejectsAWrongParamSubsetByName` fail only in subset runs: the text arrives with `'` vs a plain-quote assert (`McpToolsetControlTests.cs:844,929`; runs e92f17ae-20261121-235202-13476, 35e24cfa-20261122-000251-42200); SharedJsonOptions uses UnsafeRelaxedJsonEscaping, so another serializer emits it; decided 2026-11-22: fix server-side (models get a literal quote), relax the assert only if it is test-only; acceptance: both tests pass filtered and full, text has a literal '; Small-Medium

Evidence: 30513d31, 926b682e, and the following test commit; cause was McpJsonUtilities.DefaultOptions (default encoder) used by the replicated tool factory fallbacks, masked in full runs only if ToolCallEcho re-serialized (hypothesis: AgentIdentityFilterTests leaves echo on, see INBOX); fix SentinelToolFactory.WireSerializerOptions relaxed encoder; McpToolsetControlTests pass in a filtered subset run (130 tests green); full run left to the main session

## Close the validateOnApply:false bypass on the lean profile - resolved (2026-11-22)

Close the `validateOnApply:false` bypass on the lean profile (2026-11-22) - a model pushed an edit past three gate rejections (ImplScenario_WideningRejectedByGate run 20261122-102739-662 turn 5, 113); decided 2026-11-22: remove the bypass advice at `BasicRefactoringEngine.cs:298,316`, and `ToolArgumentValidator` (:1302 accepts hidden names) refuses `validateOnApply:false` with a structured error when the lean profile hides it (`McpToolSchemaPatcher.cs:632`); acceptance: a lean call with false gets a structured refusal and the engine text no longer suggests false; Small-Medium

Evidence: 47ae6415; SchemaLeanProfileTests (3 new, filtered run 47ae6415 passed)

## `--include-tools` warns on unknown names; launch script help - resolved (2026-11-22)

`--include-tools` warns on unknown names; script help says it adds to `--mode` (2026-11-22) - `Launch-RoslynSentinelHttpServer.ps1 -Tools "ReadFile,..."` served all 114 tools: tool names are silently ignored and include unions with `--mode` (`ServerStartupHelpers.ResolveActiveToolClasses` :314-317); decided 2026-11-22: the union is intended (owner), so log a startup warning listing valid class names for any unknown include name and fix the `-Tools` help (:48-49, says "only"); code TODO above the includeTools parse in `ServerStartupHelpers.ParseArgs`; acceptance: unit test that an unknown name yields the warning; Small

Evidence: 9c015bf2; NoActiveToolsStartupTests (3 new, filtered run 47ae6415 passed)

## CreateFile: no compile gate for non-.cs files - resolved (2026-11-22)

CreateFile: no compile gate for non-.cs files (2026-11-22) - `Probe.txt` was rejected CS1525 (ImplScenario_ObsoleteNamespaceCopy on 113 turns 3-10); decided 2026-11-22: trace why a .txt reached the compiler (`isCSharpFile` at `WorkspaceFileEditImpl.cs:2419` is suffix-based) and gate the check on .cs project membership; no BOM option (owner: the file tools were not meant for non-.cs files, likely the root cause); acceptance: CreateFile of a .txt succeeds with no compile diagnostics; Small

Evidence: 4d494f31 (punchlist #11); root cause: ValidationEngine.ValidateChangesWithCandidateAsync added any new path under a project folder as a C# document; now skips non-.cs; CreateFile_TxtInsideProjectFolder_IsNotCompileValidatedAsync (run pending at close time)

## CS0103 typo hint on the whole-file writers - resolved (2026-11-22)

CS0103 typo hint on the whole-file writers (2026-11-21) - `EditImpactGate.RejectionAsync` (`EditImpactGate.cs:102`) builds the hint before the impact analysis, so WholeFileWriteTools (x4) and CreateFile still print "likely a typo" for a renamed-away name; decided 2026-11-22: drop the typo text for renamed-away names there (as `WorkspaceFileEditImpl.cs:1403` does); the apply-wrapper half is plan_shared_tool_execution_pipeline Step 4b; acceptance: a rename then a CreateFile/WriteFile hitting CS0103 on the old name shows no typo text; Small

Evidence: 655bda4e + 28daaf21 (punchlist #10); WriteFile_RenamedFieldStillUsedByOldName_RejectionOmitsTypoHintAsync and its control green. Apply-wrapper half stays plan_shared_tool_execution_pipeline Step 4b; CreateFile site converted but a new file has no baseline so no renamed-away name can arise there (untestable)

## Undo refusal for a deleted created file gets edit-impact attribution - resolved (2026-11-22)

Undo refusal for a deleted created file gets edit-impact attribution (2026-11-22) - add an optional deletePaths parameter to `EditImpactGate.RejectionAsync` (`EditImpactGate.cs:102`), forward it to AnalyzeAsync, pass it from `WorkspaceFileEditImpl.ComposeUndoValidationRefusalAsync` (code TODO there); other 5 callers unchanged; acceptance: undo of a created file still referenced elsewhere names the removed type; Small

Evidence: aace29c3 (punchlist #9); UndoChangeCreatedAndValidationTests (result pending)

## ReadFile reports an inverted range as inverted - resolved (2026-11-22)

ReadFile reports an inverted range as inverted (2026-11-22) - today "requested range 409-215 is out of bounds for a 553-line file" and a model repeated the call (.111 `t2-s06-run2.jsonl`); add a from > to branch before the bounds check (`WorkspaceFileEditImpl.cs:960-967` and ReadFileWithoutSolutionAsync) with the text "ReadFile: the range is inverted: startLine 409 is greater than endLine 215. Options: startLine 215, endLine 409 reads lines 215-409."; acceptance: ReadFile(409, 215) returns that text, startLine past EOF keeps the bounds text; Small

Evidence: 0745bd39 (punchlist #4); ReadFileRecordsObservedTests InvertedRange_ReturnsSwappedCallHint_RecordsNothing and StartLinePastEof_KeepsOutOfBoundsText green (ReadFileWithoutSolutionAsync branch has no test)

## Ambiguous-file text drops "You MUST retry" - resolved (2026-11-22)

Replace "You MUST retry with the full path of the one you meant:" with "Pass the full path of the one you meant as filePath:" (`DocumentLookup.cs:119`) (2026-11-21) - facts-and-options rule; no test pins it; acceptance: Search text "MUST retry" finds nothing in production code; Small

Evidence: 4724c9fd (punchlist #1); "MUST retry" no longer in the tree; DocumentLookupTests green

## Construction-site findings honour includeTests - resolved (2026-11-22)

Construction-site findings honour `includeTests` (2026-11-21) - `ExcludeTestHits` filters hit rows but `ConstructionSiteFindings.ForSymbolAsync` runs unfiltered (`SymbolRelationshipImpl.cs:351-355`, code TODO above `FindCallersWithTargetAsync`); decided 2026-11-22: drop findings in test projects when includeTests is false, in callers and references modes; acceptance: Search(callers, includeTests:false) on a symbol constructed only in tests returns no construction-site finding; Small

Evidence: punchlist #8 ee485971, 4cb01986: ConstructionSiteFindings isExcludedFile; ConstructionSiteFindingsTests 10/10 incl. SearchCallers_IncludeTestsFalse_DropsFindingsInTestProjects

## Agent runner reports recorded and started turns separately - resolved (2026-11-22)

Agent runner reports recorded and started turns separately (2026-11-22) - run 20261122-101614-163 printed turns=11 vs `Summary.TurnCount` 10: `ModelAgentRunner` increments turnNumber before the model call (:347), a wall-clock cancel mid-call (:379-386) drops the turn, and :768 still returns it; decided 2026-11-22: the result carries both (recorded = transcript count, started), the ImplementationScenario outcome line (`ImplementationScenarioAgentTests.cs:165`) and the runner log (:757) print `turns=<recorded> started=<started>`; acceptance: a unit test cancelling mid-call asserts recorded == Summary.TurnCount and started == recorded + 1; Small

Evidence: punchlist #13 d571dae0: AgentRunResult.TurnCount = recorded, StartedTurnCount; RunnerToolHostTests.WallClockCancelMidCall_RecordedTurnsExcludeTheDroppedTurn; ErrorVariants 22/22, ModelEval runner classes 38/38, SubAgent 11/11 green

## Git(status) rename hint joins chained MoveFile blobs - resolved (2026-11-22)

Git(status) rename hint joins chained MoveFile blobs (2026-11-22) - in `GitStatusRenameHints.ReadMovePairs` (:166, code TODO) follow Destination -> Source links (cycle-safe) so A->B plus B->C yields A->C; acceptance: a Tools.Basic test with two move blobs asserts the A -> C hint; Small

Evidence: punchlist #6: GitStatusRenameHints.JoinChains; two tests in GitStatusRenameHintTests

## GetRootNamespace uses Project.DefaultNamespace - resolved (2026-11-22)

`GetRootNamespace` uses `project.DefaultNamespace ?? project.Name` instead of raw csproj XML (2026-11-22) - `ProjectStructureEngine.cs:1485-1508` (only caller :1301; the rest of the engine and `FolderNamespace.Expected` already do this); delete the XML read and the :1479 comment; acceptance: RootNamespace set in Directory.Build.props gives the same result as MoveFile, mismatch tests green; Small

Evidence: punchlist #5: FolderNamespace.RootOf shared by SolutionStructureEngine and MoveFile; NamespacePathMismatchTests incl. RootNamespaceFromDefaultNamespace test

## AgentLoop dead InternalsVisibleTo - resolved (2026-11-22)

Remove the dead InternalsVisibleTo entries for Tests and Tests.Basic from `RoslynSentinel.AgentLoop.csproj` (:16, :19) (2026-11-22) - confirmed 2026-11-22: neither project references AgentLoop directly or transitively; keep the ModelEval and ErrorVariants entries; acceptance: Build 0 errors; Small

Evidence: punchlist #3: entries removed; Build 0 errors; Tests/Tests.Basic do not reach AgentLoop

## Duplicated [TestFixture] in Tests.ModelEval - resolved (2026-11-22)

Remove the duplicated `[TestFixture]` in Tests.ModelEval (2026-11-22) - `PlanThenExecuteAgentTests.cs:26-27`, `SizeThresholdAgentTests.cs:24-25`, `PlanImplementVerifyAgentTests.cs:35/37` (inline TODOs) and `OrderPricingRefactorAgentTests.cs:43-44` (no TODO); acceptance: the NUnit test list shows each fixture once, Build 0 errors; Small

Evidence: punchlist #2: one [TestFixture] left in each of 4 files; Build 0 errors

## workspaceStale with a RoslynSentinel.sln reload failure after a .slnx load - resolved (2026-11-22)

`workspaceStale` with a RoslynSentinel.sln reload failure after a successful .slnx LoadSolution (2026-11-21) - seen once by a subagent of session bf9528c5, not reproduced in the main session; no code spot

Evidence: not reproducible (todo review d6d7d3a2, owner 2026-11-22): no RoslynSentinel.sln in the repo or HEAD history; a reload uses _workspace.CurrentSolution.FilePath (PersistentWorkspaceManager.cs:1721); the .sln name can only come from a watcher triggerFile (ClassifyReloadTrigger :1472-1475). Reopen with the triggerFile if seen again.

## INBOX lines folded into the core-change plans or fixed - resolved (2026-11-22)

INBOX triage in todo review d6d7d3a2. Each line below is closed because a DRAFT plan already carries it as a step (tracked by that plan's TODO.md line) or it was fixed in the triage commit:
- Tools.Advanced apply wrapper records no EditEffects; RefactoringExtractionDocsImpl wrapper the same; four apply callers pass no describers; WorkspaceBuildTestImpl drops typed ToolException codes; `reference_tool_response_pipeline.md` item 10 vs Gotchas and the stale `AddToolErrorFilter` comment -> plan_shared_tool_execution_pipeline.md (findings 1-4, Steps 7-8, 10, 14i, docs step).
- AdvancedStructuralEngine error kinds and bare messages; legacy `Cannot edit:` prefix at `BasicRefactoringEngine.cs:2415,2560` -> plan_central_engine_throw_and_lookup_helpers.md (Steps 5b, 7b-7d).
- Stale "5.5 minutes" full-run time (`reference_changing_claude_lean_tools.md:70`); stale `TestSuiteFilter.cs:6` and `build.ps1` run-time comments; full-run reds from the 30 s solution-load timeout and the fixed `rs-patch-parity` path -> plan_shorten_verification_loop.md (Step 5a and the isolation steps).
- Stale "Latent" paragraph in `proposal_usage_based_core_split.md` (320/358 sites, three factories) -> fixed: rewritten to 108/76 sites, no static factories.
- Misleading `[Category("AdvancedRefactoringTools")]` on ~31 core tests -> folded into the parked "Core split test-move remainder" TODO line.
- Core-change cost review needs triage -> four TODO.md lines, one per DRAFT plan.

## Migrate hand-wired ModelEval MCP worlds onto shared helpers - resolved (2026-11-22)

Migrate hand-wired ModelEval MCP worlds onto shared helpers (2026-11-20) - scope decided 2026-11-21: (a) the 8 live classes onto `ModelEvalMcpEnvironment` in slices: ShippingKindStepped (fits `beforeLoad`; fixes the stale "third copy" code TODO `ShippingKindSteppedAgentTests.cs:40`), a Basic-surface option + PlanThenExecute/PlanOnly/SizeThreshold, WholeFileRewrite + OrderPricingRefactor (edit-arm switch as in the Chain class's `ConfigureToolSurface`), LargeResultPaging, PlanImplementVerify (borrowed-fixture option); (b) the 11 fake-model runner classes onto a second small helper (fake HTTP handler, no live model); ShippingKindMappingProbe/Replay (agent client, no server) optional; acceptance: `Search(text, "AddMcpServer\(")` in Tests.ModelEval hits only the two helpers and the surface tests, one non-live tool-listing test per new option (pattern `ChainEvalToolSurfaceLeanTests`), Build 0 errors; Large

Evidence: slices 0feac026 (15-1), d2ab0b21 (15-2), 4305e389 (15-3), 46fa8c1c (15-4), 4d1ae40f (15-5), 24b3ea48/f5164314/bfa3e98a/bedc1150 (15-6a-d; ModelEvalFakeModelEnvironment); AddMcpServer( in Tests.ModelEval now only in the two helpers plus ChainEvalToolSurface and ChainEvalToolSurfaceLeanTests; 57 non-live tests green in worktree run d5d09914 (+ lean count fix 98d53a1d); ShippingKindMappingProbe/Replay left as-is (optional, no server).

## MoveFile slice 2 (copyAndObsolete) - resolved (2026-11-22)

MoveFile slice 2: copyAndObsolete with best-effort caller migration (2026-11-21) - copy with the folder-derived namespace (refused when it equals the old one), `[Obsolete("Use <NewNs>.<Type>")]` on every top-level type of the old file (refused for partials split across files), migrate callers to the new namespace by in-memory fixpoint (revert caller files that gain errors), one atomic apply, result lists migrated files and remaining obsolete callers with their blocking error; decisions in the proposal; Medium-Large - [doc](proposals/proposal_move_file_tool.md)

Evidence: 3c7ea6a1, 98e77c6e, 57e42f47, 8b3e2388, e642f5c3, 733dc716; tests CopyAndObsolete*Tests (Tests.Basic), MoveFileCopyAndObsoleteTests (Tests.Tools.Basic)

## Archived-outcome rewrite duplicated in two test projects - resolved (2026-11-22)

Archived-outcome rewrite duplicated in two test projects (2026-11-21) - `PendingArchivedOutcomes` and `RewriteBodyArchivedOutcomeAttribute` exist in both Tests.ModelEval and Tests.ErrorVariants (batch F F4); fold into Common/AgentLoop beside `RunDirectoryArchive` (as #3 did) and add an end-to-end test that the ITestAction runs after TearDown; Small

Evidence: 5f2cef60; shared RoslynSentinel.AgentLoop/PendingArchivedOutcomes.cs, ITestAction shim per assembly, AfterTest-after-TearDown end-to-end tests

## Extract the agent-loop harness from Common into RoslynSentinel.AgentLoop - resolved (2026-11-22)

Extract the agent-loop harness from Common into `RoslynSentinel.AgentLoop` (2026-11-20) - unblocked (2026-11-20 punchlist done); open questions a-g settled 2026-11-21 (project RoslynSentinel.AgentLoop, namespace kept, no SubAgent split, stranded tests move to Tests.ModelEval/ErrorVariants, recompile count is the acceptance measure); break the back-edges first (ToolLoopLatch -> LoopAssistTracker.ExtractNextStep, SubAgentEvalResult.Build, LlmOptions crefs), refresh the stale 18-file inventory and the 4 ratchet pins; do the archived-outcome fold (L38 item) after it; Medium - [proposal](proposals/proposal_extract_agentloop_from_common.md)

Evidence: 4b5db8de, 722be986, ae8937ab, 945170d9, 5f286df9, cab94f30, 1ec5ff24, b9232eb4, 7532633d, aa1dbdfd; public-API edit recompile fan-out 24 -> 14 projects (reference graph); proposal_extract_agentloop_from_common.md BUILT

## MoveFile slice 1 (keep) - resolved (2026-11-22)

MoveFile slice 1: keep (TOOL-GAP, 2026-11-10) - `MoveFile(sourcePath, destinationPath, namespaceHandling)` all mandatory, any text file, claude-lean core beside CreateFile; slice 1 = keep (update/copyAndObsolete refused as not yet supported), cross-project allowed with the compile gate refusing a breaking move, Git(status) rename hint from the server's own MoveFile record plus identical-content blob-hash pairs, byte-identity test first (EOL bypass only if it fails); unblocks the core-split test move; decisions and acceptance in the proposal; Medium - [doc](proposals/proposal_move_file_tool.md)

Evidence: BUILT 9ea24727 (tool + 14 tests incl. cross-project, blob and UndoChange round trip), 9d0f8fe8 (narrow verbatim chokepoint param + byte-identity tests), 8fd85ebe + 35e24cfa (registries, budget 47500 -> 48000, measured 47688), d614bfc4 (Git(status) rename hints, tiers 1 and 2; 110 filtered tests pass). Live check after restart is on the tracker morning checklist.

## ReplaceRange tool - resolved (2026-11-22)

ReplaceRange tool (TOOL-GAP, 2026-11-09) - `ReplaceRange(filePath, firstLineText, lastLineText, newContent)` all mandatory, verbatim anchor lines each matched exactly once, inclusive range replaced, empty newContent deletes; decided 2026-11-21: claude-lean core beside ReplaceSnippet and on the eval lean list, shared apply tail extracted from ReplaceSnippet, returns ReplaceSnippetResult; decisions and acceptance in the proposal; Medium - [proposal](proposals/proposal_replace_range_tool.md)

Evidence: BUILT 8ef5e730 (apply-tail extraction), 692ac902 (tool + ReplaceRangeTests, 12 pass), 06c37c66 + ab42b7e2 (registries, schema budget 46500 -> 47500, measured 46833). Decisions taken autonomously: anchors compared trimmed, each exactly once in the whole file, no indentation pass, no dry run, near-miss/lift/memories off, no-type-left and empty-file guards reused. Live check (tool visible after restart) is on the tracker morning checklist.

## UndoLastApply redesigned as UndoChange (last-only, validated, creation-aware) - resolved (2026-11-21)

Redesign `UndoLastApply` as `UndoChange`: last-only, validated, creation-aware (2026-11-21) - refuse a changeId that is not the newest blob for every file it touched, validate the restored tree before writing and refuse on new compile errors, undo of a created file deletes it (blob records Created), CreateFile/WriteFile/DeleteFile and the diff tools return the changeId and undo hint, rename the tool and its hints to `UndoChange`; decisions and acceptance in the proposal; Medium - [proposal](proposals/proposal_undo_change_last_only_validated.md)

Evidence: 9f9424b4, 3dad2927, cf239ec4, 85fe833e, 7b0c6a05, 7c088de5, c40e72de, a6d253f5, 24dd7f2d; UndoChange, UndoLastOnlyGuard, ApplyDeleteValidation, ApplyPostImages tests + ratchets green; proposal moved to proposals/closed

## Reflective and DI ctor callers in Search and blast radius - resolved (2026-11-21)

Reflective and DI ctor callers in Search and blast radius (2026-11-21) - ChangeSignature already lists reflective construction sites (`BasicRefactoringEngine.FindReflectiveConstructionSitesAsync`, :838, 8f144404); move that finder to a shared Engines.Basic helper and have Search(references/callers) on a ctor or type (`SymbolNavigationEngine.FindCallersAsync` :1543) and InspectSymbol(blastRadius) (`ImpactAnalyzer.AnalyzeImpactAsync` :28) list its sites as findings (not hits), plus a separately labelled "DI registration" kind for `IServiceCollection` extension calls with the type as a type argument (AddSingleton<T> etc.) (owner 2026-11-21); acceptance: a fixture with `ActivatorUtilities.CreateInstance<T>(sp)` and `AddSingleton<T>()` shows both kinds in Search and blastRadius, the existing ChangeSignature reflective test stays green; Small

Evidence: e57e1196; Tests.Advanced ConstructionSiteFindingsTests (8) + ChangeSignatureReflectionConstructionTests green

## Settle Build's 0 warnings vs workspace nullable warnings - resolved (2026-11-21)

Settle Build's 0 warnings vs 210 workspace nullable warnings (2026-11-21) - the 3 CS8604 baseline sites are gone and the [Obsolete] ctor case is moot (ctor removed 86c26b43), but workspace diagnostics show 210 nullable warnings in test projects (e.g. Tests.Advanced `ChangeSignatureWrapperTests.cs:313` CS8602) while Build (`--no-incremental`, BuildEngine.cs ~380) says 0; run one raw `dotnet build RoslynSentinel.Tests.Advanced --no-incremental` and compare with Build's WarningCount: mismatch = Build defect (blocker doc, fix output handling/ParseDiagnostics), match = workspace over-reports; then refresh docs/known-build-warnings.*.txt via scripts/build.ps1; acceptance: a known CS8602 site appears in both outputs or neither, baseline matches a fresh run; Small

Evidence: #6: raw dotnet build RoslynSentinel.Tests.Advanced --no-incremental = 0 warnings, Build WarningCount = 0 (match, not a Build defect); raw build at -p:WarningLevel=4 also lacks the workspace's CS8604 at ChangeSignatureWrapperTests.cs:313, so the workspace over-reports (cause not isolated; csproj sets WarningLevel 1); known-build-warnings.Solution/Advanced.txt regenerated after the WarningLevel 2 commit aa76eaee (raw build and Build both 5 warnings, all CS0108 in Tools.Basic GitImpl.cs; was 0 at level 1)

## Generator not-found errors have no name candidates - resolved (2026-11-21)

Generator not-found errors have no name candidates (2026-11-21) - generate_fluent_builder / generate_test_scaffold record a kind via `CodeTransformTools.GeneratorFailure` but FluentBuilderResult/TestScaffoldResult hold only Code and Error; have both engines throw `ToolNotFoundException(kind, name, candidates)` like the other Engines.Advanced lookups and drop the result-level NotFound path; Small

Evidence: #5: generate_fluent_builder and generate_test_scaffold engines throw ToolNotFoundException (typed kind + name, DeclarationNotFoundDetail hint text, owner ruling: hint text not candidate objects); result-level NotFound and GeneratorFailure NotFound branch removed; CodeTransformToolsOutcomeTests + generator battery tests + ErrorPolicyKindRatchetTests green (155 tests)

## MoveMember public-sibling probe - resolved (2026-11-21)

`MoveMember` public-sibling probe (2026-10-03) - alias duplicates are fixed (`MoveMemberUsings.cs` ~103, dedup by alias name) and unmoved private/internal siblings are refused (`RequireNoUnmovedDependencies`, transitive since 121e33c1); add one probe test: an instance move whose body calls a public sibling or instance state by bare name; a clear compile-gate refusal -> close the alias half and park qualify-receivers (unpark on a real CS0103 after MoveMember), a confusing failure -> keep open and design the qualify pass; Small - [doc](issues/issue_movemember_open_followups.md)

Evidence: #3: probe tests in MoveMemberSuccessTests pin the outcome: a bare call to a public sibling is refused by the compile gate (ValidationFailed, CS0103 detail naming Source.Helper) and a bare read of private instance state is refused up front (InvalidArgument via RequireNoUnmovedDependencies), both without writing; clear refusal, so the alias half is closed and qualify-receivers parked

## CS0103 "likely a typo" hint contradicts the parameter-rename attribution - resolved (2026-11-21)

CS0103 "likely a typo" hint contradicts the parameter-rename attribution (2026-11-21) - after "renames parameter rate to discountRate ... 2 use(s) of rate are outside your edit" the CS0103 branch still appends "No symbol named 'rate' ... likely a typo ... Closest name: Byte" (K=3 run 20261121-050101-063, T4 of 10/10 samples); drop the typo hint when the attribution already explains the CS0103; `CompilerErrorLookupHelper.cs` CS0103 branch (~:273); Small

Evidence: #4: CompilerErrorLookupHelper.DescribeAsync renamedAwayNames (96bac8c8) wired from ReplaceSnippet ComposeCompileRejectionAsync; covers only the ReplaceSnippet rejection path (ValidateAndApply and whole-file writers still show the hint, see TODO)

## Tests.Tools.Basic RunTest tests time out loading the solution under load - resolved (2026-11-21)

Tests.Tools.Basic RunTest tests time out loading the solution under machine load (2026-11-20) - RunTest_FailedTestWithCapturedOutput_..., RunTest_CleanRun_..., RunTest_EnvironmentParameter_... failed worktree run 9b00b68c-20261120-215553-56016 with SolutionLoadTimeoutException (30 s) and passed alone (9b00b68c-20261120-222435-45652); raise the fixture's load timeout and add a flaky-test comment; Small

Evidence: #2: RunTestTests passes TestSolutionFixture.LoadTimeout (120 s) to its 19 LoadSolutionAsync calls plus flaky-test comment; Build 0 errors

## Revert the error-policy described-not-named sentence - resolved (2026-11-21)

Revert the error-policy described-not-named sentence (2026-11-14) - remove the 4b9f0a94 sentence ("If the task also describes what the symbol does, make one Search or ReadFile ...") from both bodies in `RoslynSentinel.Tests.ModelEval/error-policy.md` (:12, :15) and its pins in `ErrorPolicyFileTests.ExpectedBodies` (measured no effect at n=30; no further eval or not-found rewording, owner 2026-11-21); acceptance: ErrorPolicyFileTests green; Small - [plan](plans/closed/plan_error_policy_pointer.md)

Evidence: #1: sentence removed from both SymbolNotFound bodies in error-policy.md and ErrorPolicyFileTests.ExpectedBodies; Build 0 errors

## Live checks SERIAL and ROUTER left from plan_eval_host_table_and_liveness - resolved (2026-11-21)

Live checks left from plan_eval_host_table_and_liveness (2026-11-20) - SERIAL (LM Studio and Unsloth jobs back to back on one machine; LM Studio :1234 was unreachable) and ROUTER (does Unsloth Studio load a listed-but-unloaded model on /v1/responses? may swap VRAM, owner present); Small - [plan](plans/closed/plan_eval_host_table_and_liveness.md)

Evidence: closed by owner 2026-11-21 (todo review): verify when it bites; SERIAL is guaranteed by the per-machine folder/lock/worker (scripts/roslynsentinel-evalqueue.ps1:286, roslynsentinel-evalqueue.Hosts.Tests.ps1); ROUTER is covered on the queue path by the worker preflight (Get-EvalModelLoadState, evalqueue.ps1:1282) and matters only for direct modeleval/interrogate/planstep runs

## plan_document_changeset_type Step 6d-3 AppliedChangeSummary.ChangedContent retype - resolved (2026-11-21)

`AppliedChangeSummary.ChangedContent` (positional parameter and property) and both `From(...)` `changedContent` parameters now take `DocumentChangeSet?`. The 63-caller break measured earlier shrank to 4 production sites (CoreRefactoringTools `MoveAllTypesToFilesCore` parameter, RefactoringSignatureImpl `MethodSignature` local) plus 17 test sites once the engine method returns and construction sites moved first (plan Step 7). The INBOX line and the `// TODO` at AppliedChangeSummary.cs:23 are removed.

## plan_document_changeset_type Step 3 chokepoint widening - won't do (2026-11-21)

Widening `IWorkspaceMutator.ApplyProposedChangesAsync` to `IReadOnlyDictionary` is not zero-caller-edit (176 errors from target-typed `new() { [k] = v }` and `[]` arguments). Owner ruling 2026-11-21: keep the `Dictionary` parameter; `DocumentChangeSet` already passes to it.

Evidence: plan Decision 10 (37d98c99); `ValidateAndApplyHelper.ValidateAndApplyAsync` copies its read-only input with `new DocumentChangeSet(changes)` and the TODO is gone

## SymbolNavigationEngine convenience constructors assume every tool is callable - resolved (2026-11-21)

`SymbolNavigationEngine` convenience constructors assume every tool is callable (2026-11-20) - hints are surface-aware only on the DI path; callers: AdvancedRefactoringEngine (3), DiscoveryEngine, AdvancedRefactoringTools, GenerationTools, CoreRefactoringTools; owner ruling 2026-11-21: `[Obsolete("Use X")]` the convenience constructors and migrate the callers in slices, remove last; Small

Evidence: cbf66b40, 72d5a432, 86c26b43 (obsolete ctor removed; TestEngines factories construct directly because ActivatorUtilities could not supply the required predicate); detached run green

## Precondition error type for Solution path not found - resolved (2026-11-21)

Precondition error type for "Solution path not found." (2026-11-21) - the two `ProjectStructureEngine` throws are classified `MissingTargetKinds.File` but are a missing precondition; owner ruling 2026-11-21: add a precondition error type in Common and reclassify both; Small

Evidence: 9416fde5 (ToolPreconditionException, PreconditionNotMet), 5607bc1b (ratchet floor, ToolCallHint-built hint); detached run green

## Git not-found errors carry no missing-target kind - resolved (2026-11-21)

Git not-found errors carry no missing-target kind (2026-11-21) - `GitTools.cs:222` builds ResultError("GitPathNotFound"/"GitTargetNotFound") that `ErrorPolicyClassifier.MapKind` never maps; owner ruling 2026-11-21: map GitPathNotFound to `MissingTargetKinds.File` and add a new `MissingTargetKinds` constant for tag/branch/stash/worktree targets used by GitTargetNotFound, then let `GitImpl` GitErrorCodes.ToResultStatus carry the kind; Small

Evidence: 2d5d739a (MapKind, MissingTargetKinds.GitTarget), 8c348049 (GitTools records the kind); ratchets and Git tests green in the detached run of 5607bc1b

## Loop-latch refusal quotes a next step that calls the latched tool - resolved (2026-11-21)

Loop-latch refusal quotes a next step that calls the latched tool (2026-11-21) - the refusal repeats the failed edit's next step ("widen oldContent ..." = another ReplaceSnippet), sample 8 of live check 20261121-043506-001 followed it into LoopLatchIgnored; owner ruling 2026-11-21: when the quoted next step names the latched tool, drop it and name the read tools (ReadFile/GetMethodSource) instead; code TODO `ToolLoopLatch.cs:40`; Small - [eval](evals/eval_tenchain_reasoning_replay_2026_11_10.md)

Evidence: 2eaeb1ac; LoopLatchTests 27/27

## Archiver test-result.txt stays Unfinished after a body-called archive - resolved (2026-11-21)

Archiver test-result.txt stays "Unfinished" after a body-called archive (2026-11-20) - `RunDirectoryArchive` UnfinishedOutcome says "overwritten when the test ends" but nothing rewrites it for ScenarioAgentTests, TranscriptResume, ShippingKind*, ErrorVariantReplayTests; owner ruling 2026-11-21: TearDown rewrites test-result.txt with the real outcome (keep the wording); Small

Evidence: 062a90cb (ModelEval), ee26fe96 (ErrorVariants): assembly-level ITestAction rewrites the run directory and archived copy; ModelTestingResultsArchiverTests 13/13, ErrorVariants RunDirectoryArchiveTests 7/7

## ResumeScenariosTests capture asserts stale turn positions - resolved (2026-11-21)

`ResumeScenariosTests.Capture_LoadsWithElevenTurnsSchemasAndCommit` asserts stale turn positions (2026-11-20) - expects RenameSymbol at Turns[3] and CreateFile at Turns[10]; no live run of 15 matched; owner ruling 2026-11-21: adopt run 20261121-052606-268 (113u Qwen3.5-9B-MTP, commit 9b00b68c; RenameSymbol idx 3, CreateFile idx 11) as a 12-turn cut - copy its transcript in as the capture, ResumeKeepTurns 12 on the three ResumeScenarios definitions, assertions Count 12 / Turns[3]=RenameSymbol / Turns[11]=CreateFile (ResumeScenariosTests.cs:189-205), rename the test to match; Small

Evidence: 4d79e355 (live run 20261121-052606-268 adopted as the 12-turn capture; probe schemaDrift false, resultDrift 0 after NormalizeResultText masks escaped-quote resultId hints); ResumeScenariosTests, TranscriptResumeTests 82/82 on the main tree

## Loop-latch refusal said "You MUST do the next step now:" - resolved (2026-11-21)

INBOX 2026-11-21 01:10: the latch runs in the server, so its refusal is tool error text for every caller and falls under the facts-and-options rule.

Evidence: `ToolLoopLatch.NextStepDirective` is now "Next step from its last failure: "; LoopLatchTests 27/27.

## TranscriptResumeTests resultId masking test misnamed - resolved (2026-11-21)

INBOX 2026-11-21 01:10: `NormalizeResultText_ResultIdUnquoted_StillMasked` guards the quoted and backslash-quoted forms.

Evidence: renamed to `NormalizeResultText_ResultIdQuotedAndBackslashQuoted_StillMasked` (RenameSymbol).

## Drift probe's LLM reachability requirement undocumented - resolved (2026-11-21)

INBOX 2026-11-21 01:10: `ResumeDriftProbeTests` calls no model but its fixture pings the LLM server and skips when it is unreachable.

Evidence: reference_model_eval_procedure.md "Re-capture a resume transcript" step 4 names `ROSLYNSENTINEL_LLM_BASE_URL` via RunTest `environment`.

## evalqueue -Model id form undocumented - resolved (2026-11-21)

INBOX 2026-11-21 05:20: the procedure doc did not say which id form `-Model` needs (its `qwen3.5-9b-coder` examples would not match an Unsloth host's `unsloth/Qwen3.5-9B-MTP-GGUF`).

Evidence: `Test-EvalModelMatch` (roslynsentinel-evalhosts.ps1:234) compares case-insensitively after the last `/`; reference_model_eval_procedure.md now states that under the evalqueue bullets.

## Close-TodoItem.ps1 help text shifted by one parameter - resolved (2026-11-21)

INBOX 2026-11-21 05:20: Get-Help showed each parameter with the previous parameter's description.

Evidence: trailing `# comment` after a param is attached by Get-Help to the next one; moved the descriptions to `.PARAMETER` sections, verified with `Get-Help -Parameter *`.

## Store AfterSource in chokepoint operation blobs - resolved (2026-11-20)

Store `AfterSource` in chokepoint operation blobs (2026-11-09, decided 2026-11-20) - goal: an exact per-operation after-edit snapshot without replaying edits; step 0 check `OperationBlobWriter` retention/size, slice 1 a written-text map on `ApplyChangesResult` from the `ApplyProposedChangesAsync` write loop, slice 2 both shared builders set `AfterSource`; `UndoLastApply` refuses when the EOL-normalised disk text differs from `AfterSource`; accept per Decisions; Medium - [doc](ideas/idea_store_aftersource_in_chokepoint_operation_blobs.md)

Evidence: d0e40aa3, 1c175adc, e2fc869f; ApplyPostImagesTests, OperationBlobWriterTests, EditEffectChokepointTests, UndoLastApplyConcurrentEditTests; self-building Asyncify sites left as TODO (INBOX)

## RunTest/Build take an optional repoPath - resolved (2026-11-20)

`RunTest`/`Build` take an optional `repoPath` (2026-11-09, decided 2026-11-20) - absolute path to a git worktree of this repository (refused otherwise); build/test run in that tree with its own `bin/`/`obj/`, the result names the worktree HEAD commit, omitted = today's behaviour (`useScratchDir` is obsolete: on `Build` it equals `level=fullBuildThrowaway` and also escalates `fullBuild` to it, `RunTest` ignores it and always runs into the throwaway folder); `scripts/Invoke-WorktreeTests.ps1` stays the batch route; accept: `RunTest(repoPath: <worktree>)` reports the worktree commit and leaves the main tree's `bin/`/`obj/` untouched, and a non-worktree path is refused; Medium

Evidence: d2dcdc33, 1820c47b (punchlist batch D): Common/RepoWorktrees.cs, WorktreeCommit on BuildResult/TestRunResult; RepoPathWorktreeTests pass; lean schema measured 45975 of 46500

## SymbolNavigationEngine hints are surface-aware - resolved (2026-11-20)

SymbolNavigationEngine hints are surface-aware (2026-11-14, decided 2026-11-20) - the FindReferences next-call hints (`SymbolNavigationEngine.cs:2822-2828`, `BuildFindReferencesNextCall` :2857, `...ForFile` :2871, `FormatFindReferencesNextCall` :2915, and the GetTypeHierarchy `isCallable: null` at :3380) get a callable predicate backed by `ActiveToolSurface.IsCallable` (`Common/ActiveToolSurface.cs:55`; the engine has no access today, inject it) and emit a prefilled `Search(mode: references)` when FindReferences is not callable (it is off the lean list, `ToolClassRegistry.cs:41-60`); remove the TODO markers; accept: a lean-surface test sees no `FindReferences` in nextCall, full-surface text byte-identical; Medium - [eval](evals/eval_modeleval_lean_vs_full.md)

Evidence: 5cccefbf, f650b618 (punchlist batch D): engine takes a callable predicate (ActiveToolSurface.IsCallable via DI), Search fallback when FindReferences is off-surface; SymbolNavigationSurfaceHintTests 6/6

## Not-found leftovers, slices 3-4 - resolved (2026-11-20)

Not-found leftovers, slices 3-4 (2026-11-14, recounted 2026-11-20; Engines.Advanced slices 1-2 done 2026-11-20 in 041195df, a83f9978, fd6975ae, a179a1f5) - slice 3 (owner ruling 2026-11-20: also the Engines.Basic kind-less `ToolNotFoundException` throws: SyntaxUpgradeEngine x5 (:44/:123/:377/:601/:714), ProjectStructureEngine ~1810, DiscoveryEngine ~570, any others; the ratchet ban is solution-wide): `CodeTransformTools` GeneratorFailure (:785) and `GitImpl.ToResultStatus` (:92) NotFound mappings, a ratchet banning kind-less `new ToolNotFoundException(`, `MinimumKindSites` (`ErrorPolicyKindRatchetTests.cs:19`, 30) raised to the measured count; done: 0 `TODO not-found` markers and ratchets green; Small x3

Evidence: 4bbc882a, 134b1303, 121e33c1, 6f1cdc27, 53f519d7; ratchet ToolNotFoundException_InProductionCode_AlwaysCarriesAMissingTargetKind, MinimumKindSites 196; Git PathNotFound/TargetNotFound classifier mapping and generator-engine candidates left as two INBOX lines

## Git(commit) hook rejection and commit-route audit labels - resolved (2026-11-20)

Git(commit) hook rejection and commit-route audit labels (2026-11-14) - (a) `GitImpl.CommitAsync` (`Tools.Basic/GitImpl.cs:3680-3686`, CLI path) recognises a hook rejection from git's stderr/exit before the `NothingToCommit` fallback and returns a hook-rejected code with the hook output (part (b), the Test-CommitRouteLog.ps1 label split, is done in 24ab8dbb); accept per Decisions 2026-11-20; Small - [plan](plans/plan_libgit2sharp_followups.md)

Evidence: 24ab8dbb (b), c169a1f5 (a); GitCommitHookRejectionTests 6 tests + ToolsBasicResultStatusTests green

## StaleRead refusal names the last writer per file - resolved (2026-11-20)

StaleRead refusal names the last writer per file (2026-11-13, shape decided 2026-11-20: ledger passed into `TryMap`, shared formatter with `UndoConcurrentEditConflict`) - `WriteRefusal.StaleReadError` (`Common/WriteRefusal.cs:37`) appends "last changed by agent X via tool Y N ago: reason" from `EditAttributionLedger` with the blob fallback `NotFoundEvidence` uses for sibling sessions, remove the `// TODO per-file attribution`; tests: A writes, B stale-edits, message names A/tool/reason, and no ledger entry keeps the old text; the full JSONL journal is dropped; Medium - [doc](proposals/proposal_cross_session_write_journal.md)

Evidence: eaf66be0; WriteRefusalTests (4 new), EditAttribution*/UndoLastApplyConcurrentEditTests green in the filtered run; blob fallback LatestBlobWriters has no test

## Live checks for the loop latch and parameter-rename attribution - resolved (2026-11-20)

Live checks for the loop latch and parameter-rename attribution (2026-11-13, re-verified 2026-11-20: not yet run, latch code unchanged since 69606748) - the duplicate-apply no-op (`TwinApplyCalls`, 68fef93b) and the FileNotFound hedge are covered by scenario/unit tests; run `-Test ResumeTranscript` on H5 R5 `20261111-223133-011` keeping about 13 turns (identical resends at T12/T14/T16/T17) with `ROSLYNSENTINEL_LOOP_LATCH=1`, n=10, pass = a latch refusal or `LoopLatchIgnored` appears (0 qualifying triggers proves nothing); then parameter-rename (keep 3-4 turns, signature-only re-attempt); Medium - [doc](evals/eval_tenchain_reasoning_replay_2026_11_10.md)

Evidence: smoke 20261121-043239-001, latch K=17 n=10 043506-001 (10/10 tripped on replay, 4 refusals-first, 1 LoopLatchIgnored), parameter rename K=3 n=10 043541-001 (attribution 10/10); eval_tenchain_reasoning_replay_2026_11_10.md "Live checks"; follow-ups in INBOX

## ModelEval harness cleanups from the scenario-eval run - resolved (2026-11-20)

ModelEval harness cleanups from the scenario-eval run (2026-11-11) - (a) both archivers write `Outcome: Unfinished (overwritten when the test ends)` instead of the early `Inconclusive`; (b) replace the `ErrorCodeOf`/`TryReadStringProperty` `// TODO` with a comment naming strict vs lenient; (c) one shared MCP environment helper for `ScenarioAgentTests`, `TranscriptResumeAgentTests` and `OrderPricingRefactorChainAgentTests` (staging as a delegate); the `Invoke-WorktreeTests.ps1` part is closed as by design; accept per Decisions 2026-11-20; Small-Medium - [plan](plans/closed/plan_targeted_tool_scenario_evals.md)

Evidence: f8b5984a (a: Unfinished label), faf5b6c0 (b comment, c ModelEvalMcpEnvironment incl. ShippingKindResume); ResumeDriftProbeTests/ResumeFaultExecutionTests pass; ShippingKindSteppedAgentTests still has its own copy (TODO marker kept)

## Fold the duplicate ModelTestingResultsArchiver - resolved (2026-11-20)

Fold the duplicate `ModelTestingResultsArchiver` (2026-11-20) - `Tests.ModelEval/ModelTestingResultsArchiver.cs:5` and `Tests.ErrorVariants/ModelTestingResultsArchiver.cs` are copies, marked `// TODO fold the duplicate ModelTestingResultsArchiver`; one shared helper; same lane as the ModelEval harness cleanups above (part (a) edits both archivers); Small

Evidence: a7fb54f0, f8b5984a; RunDirectoryArchiveTests (6, Tests.ErrorVariants), ModelTestingResultsArchiverTests (12, Tests.ModelEval) pass

## Comment survival check for the last NormalizeWhitespace sites - resolved (2026-11-20)

Comment survival check for the last `NormalizeWhitespace` sites (2026-11-08, shrunk 2026-11-20) - the whole-root sites moved to annotate-and-format and no `PinnedC6_*` tests remain, so the `NormalizeNewRootWhitespaceKeepingComments` helper is not needed; add tests that a comment in a constraint clause/type parameter list survives `AlignPartialDeclaration` (`Engines.Advanced/AdvancedStructuralEngine.cs:1097/:1099`) and a member comment survives ExtractInterface; fix only a failing case (annotate-and-format); Small - [doc](proposals/closed/proposal_enforce_normalize_whole_subtree_whitespace_rule.md)

Evidence: d138a18f; test confirmed AlignPartialDeclaration lost line comments on constraint clauses and broke attributes onto their own line, fixed by annotate-and-format; ExtractInterface member comments already survived

## evalqueue cosmetics after the machine-keyed queue - resolved (2026-11-20)

evalqueue cosmetics after the machine-keyed queue (2026-11-20) - (a) `Get-EvalHostStatus.ps1` (:111-115, :246) skips retired folders with no table match and no live jobs, plus a `Get-EvalHostStatus.Tests.ps1` case; (b) `Format-JobLine` prints "waiting for endpoint <url>" instead of "starts in about 0s" when the worker waits (`roslynsentinel-evalqueue.ps1` ~:534, pass worker state at :834-835); (c) `LmStudioAgentClient.cs:311/:320` log "<Backend> streaming" (the client's `Backend`, :43) and `Find-TypoTokenStream.ps1:60` accepts the old and new text; accept: the Tests.ps1 case, a status line for a waiting worker, and Find-TypoTokenStream finding tokens in an old and a new log; Small

Evidence: 9c5cc641 (a,b), 87ac9a95 (c); Get-EvalHostStatus.Tests.ps1, evalqueue Hosts tests, Find-TypoTokenStream.Tests.ps1 pass

## Retire the unpinned evalqueue path - resolved (2026-11-20)

Retire the unpinned evalqueue path (2026-11-20) - delete the legacy fingerprint/`TreeChanged` branch (`scripts/roslynsentinel-evalqueue.ps1` ~:1296-1304, `# TODO remove the unpinned path`) and the deprecated `-OnTreeChange` parameter (:176); an unpinned job still Queued ends Refused (never runs against the live tree); terminal unpinned job files (1687 of 1752, all terminal since pinning 1993c522) stay as history; accept: `roslynsentinel-evalqueue.Tests.ps1` green plus a seeded unpinned Queued job ends Refused without touching the tree; Small - [plan](plans/closed/plan_pinned_eval_checkouts.md)

Evidence: 9c5cc641; unpinned Queued job ends TreeChanged (resubmit pinned) per owner ruling 2026-11-20; roslynsentinel-evalqueue.Tests.ps1 89/89

## ChangeSignature remove-refusal names the keep-parameter option - resolved (2026-11-20)

ChangeSignature remove-refusal names the keep-parameter option (2026-11-20) - `RefuseWhenRemovedParameterIsStillUsed` (`Engines.Basic/BasicRefactoringEngine.cs:1133`) text becomes "Cannot remove parameter '<name>' (originalIndex <N>): the body still uses it at <line>. Options: keep it by listing {originalIndex: <N>} in parameters (an entry with the same name but no originalIndex is a new parameter), or remove its uses from the body first." (N prefilled, policy tail "then retry the removal" dropped); update the 7 exact-match assertions in `Tests.Advanced/ChangeSignatureRemovedParameterUseTests.cs` and the 2 Contains checks; accept: a test that drops index 1 and re-adds the same name asserts the text contains `{originalIndex: 1}`; Bonsai repeated the identical call 12x (overnight 113:8888 win10 pair 8 T18-29); Small

Evidence: 724b6cb0; ChangeSignatureRemovedParameterUseTests, ChangeSignaturePrimaryConstructorTests, ChangeSignatureDescriptionAndRefusalTests pass (worktree run)

## Truncated stream becomes a StreamTruncated stop reason - resolved (2026-11-20)

Truncated stream becomes a `StreamTruncated` stop reason (2026-11-20) - throw a typed exception at `Common/LmStudioAgentClient.cs:367` (after the existing single retry in `CompleteAsync`), catch it beside `StreamRunawayException` in `ModelAgentRunner.RunCoreAsync` (:382), add `AgentStopReason.StreamTruncated` (`AgentTranscript.cs`, next to `StreamRunaway`); today it escapes to `RunAsync` and the test errors (overnight 112 win10 p10, 113 win10 p5); accept: a runner test with a scripted stream that never sends `response.completed` ends `StreamTruncated` with a transcript and no exception; Small-Medium

Evidence: 87ac9a95; StreamRunawayRunnerTests new truncated-stream test, LmStudioClientRetryTests (retry kept), ShippingKindReplayTests pass

## Second TestSolutionFixture restore in one test run fails - resolved (2026-11-20)

Second `TestSolutionFixture` restore in one test run fails (2026-11-20) - `dotnet restore` exits 1 with empty output for the second restoring fixture in RoslynSentinel.Tests (worktree runs 41f195b5-20261120-185751-31392 and 0fbe1aad-20261120-183539-43392; Tests.Integration also wrote no TRX and an empty log there) and for evalqueue ShippingKindStepFinal cases (2)-(6) on 85u (jobs 20261121-012644-001, 20261121-013055-001); reproduces at pre-plan 41f195b5, last pass 8ccccff0 (suspect 41f195b5 package-reference update); a manual restore of a temp ContosoOrders copy passes; code TODO in `RoslynSentinel.Tests/TestSolutionFixture.cs` RestorePackages; accept: both restore fixture tests pass in one worktree run

Evidence: a1d28a75: restore child inherited MSBuildLocator env pins (MSBUILD_EXE_PATH etc.); RestorePackages now strips them like BuildEngine; TestSolutionFixtureRestoreTests 4/4 pass in one run (also in worktree run 87ac9a95)

## roslynsentinel-errorvariants.ps1 honours ROSLYNSENTINEL_RESULTS_ROOT - resolved (2026-11-20)

`roslynsentinel-errorvariants.ps1` honours ROSLYNSENTINEL_RESULTS_ROOT (2026-11-19) - copy the rooted-check/`$resultsBase` block from `roslynsentinel-modeleval.ps1:509-517`, use it for `$resultsDir` at `errorvariants.ps1:132`, remove the `# TODO` at :131 (today a set variable splits the run across two trees); accept: with the variable set to a temp folder the run lands there and nothing new appears under the repo `ModelTestingResults`; Small

Evidence: cc021d4e (plan_scratch_root_and_repo_hygiene Step 5b): results root resolved via the shared scratch helper; TODO removed

## Eval host table, liveness probe and run index - resolved (2026-11-20)

Eval host table, liveness probe and run index (2026-11-20) - one `scripts/eval-hosts.json` (LM Studio :1234 and Unsloth :8888 on 85/112/113, backend field) read by every eval script and both archivers; `Get-EvalHostStatus.ps1` plus `evalqueue hosts` report reachability, loaded model and queue owner in one call; queue keyed by machine so two endpoints cannot load one GPU; worker appends `runs.csv` (job, session, commit, model, folders); `status -Session/-ActiveOnly`; owner agreed direction, write the plan in a fresh session - [proposal](proposals/closed/proposal_eval_host_table_and_liveness.md)

Evidence: IMPLEMENTED 2026-11-20 by plans/closed/plan_eval_host_table_and_liveness.md (8ccccff0). Open questions settled in that plan's Decision section.

## Plan: one eval-host table, a host liveness probe, a per-machine queue key and a run index - resolved (2026-11-20)

Plan: one eval-host table, a host liveness probe, a per-machine queue key and a run index - [doc](plans/closed/plan_eval_host_table_and_liveness.md)

Evidence: IMPLEMENTED 2026-11-20. 04fab1df, 986f1b29, 9737c57d, 1ea220f7, 68ed4226, af39ed7b, 6f5d36bb, 56c553b2, 0b330595, b7e9b306, 9ab2182d, dffc3440, 30432fdd, de228ee0, 8ccccff0. Live check at 8ccccff0: PROBE/REFUSE/BARE/LIVE/SKIP/PAUSE OK; SERIAL and ROUTER untested live (Risks 2).

## Pinned eval checkouts - resolved (2026-11-20)

Pinned eval checkouts (2026-11-19) - evalqueue pins each job to a commit at submit and runs it from its own checkout outside the repo, results kept central, TreeChanged retired migration-first; built 2026-11-19/20 - [plan](plans/closed/plan_pinned_eval_checkouts.md)

Evidence: 737a0f87, 4a08cca2, f7a9a31c, 1993c522, d46c368a; live check PINNED-OK job 20261120-064449-001; plans/closed/plan_pinned_eval_checkouts.md

## Token-path slip recovery, server part - resolved (2026-11-19)

Token-path slip recovery, server part (2026-11-17) - [proposal](proposals/closed/proposal_server_slip_recovery.md) and [plan](plans/closed/plan_server_slip_recovery.md): server-side near-miss detail on rejections, qualified enum members in outlines, eval-only auto-correct and name-display options; built and measured live 2026-11-19 ([finding](findings/finding_overnight_token_path_slips.md))

Evidence: a4056bc8..0797212a, eabac51d (plan_server_slip_recovery; live eval 2026-11-19)

## Member(replace) accepts several declarations (option 2) - resolved (2026-11-15)

`Member(replace)` accepts several declarations (option 2) (2026-11-14) - replace one target plus add the rest after it, only when exactly one declaration matches the target by name and parameter types; option 1 shipped and its measurement was inconclusive (no run used the new path), so first run a targeted scenario that forces the "method plus helper" shape. Input: `docs/current/proposals/proposal_member_accepts_multiple_declarations.md` (Option 2, "Measurement of option 1"); one replace rejection seen in the baseline, ShippingKind step 3 run `20261114-102311-129` turn 2.

Evidence: plan_tool_experience_journal_fixes Steps 4-7: ae6f7f07, 80bc1903, fe44261f, 8cebd6d9; MemberReplaceMultiDeclarationTests. Match is by name and kind (owner O10). The targeted "method plus helper" measurement scenario was not run.

## Member(addMember) accepts several declarations per call (option 1) - resolved (2026-11-14)

`Member(addMember)` accepts several declarations per call (2026-11-14) - option 1 of the proposal, owner-accepted: insert N declarations in source order at the requested position, atomic, one compile check and one changeId, reword the `MultipleMembers`/`FileLevel` oversize advice; needs a plan doc (open questions 2, 3, 5, 6 in the proposal); follow-up for later: option 2 (`replace` with exactly one target match plus added members) after option 1 is measured on ten-chain and ShippingKind step 3; Medium - [proposal](proposals/proposal_member_accepts_multiple_declarations.md)

Evidence: plan_member_accepts_multiple_declarations (closed): 72dabecd..6d5b4144, cleanup 993d69a9; full test run on 993d69a9 0 failures; measurement inconclusive, see the proposal section "Measurement of option 1"

## Resume scenario capture re-taken - resolved (2026-11-14)

Resume scenario capture: probe done, re-take pending (2026-11-14) - probe at HEAD printed `result drift: 1 of 14` (turn 2 ReplaceSnippet rejection gained "The file is unchanged: ..." sentence) and the live `StaleCallerEditAfterRename` sample was Inconclusive at the gate (`SchemaChanged: ReadFile: properties.preferredTarget differs`, b8c5fa80), so all three resume scenarios are Inconclusive until the `stale-caller-edit-after-rename` capture is re-taken; scan of 39 post-b8c5fa80 10-chain transcripts plus 5 fresh `OrderPricingRefactorChain10` runs on 113 (qwen3.5-9b-mtp, ~4 min each) found 0 stale-caller reproductions (0 of 44; failure is rare on the current surface); next: more chain10 runs on 113 (cheap, run ~4 min) until one reproduces, then the re-take (ResumeTranscripts json, ResumeScenarios.cs `ResumeKeepTurns`/`SourceRun` for the three definitions, ResumeScenariosTests `CaptureFileName`), confirming `schemaDrift` false and `resultDrift` 0 after (a description edit by the peer's lean-surface work can re-trigger drift, so re-take after it settles); alternative: author the capture from a post-cutoff run's turns 1-11 with a hand-built turn 12 (owner decision); also the probe prints `schemaDrift=False` while its `CheckSchemas` reason says `SchemaChanged` (inconsistent print in ResumeDriftProbeTests) - [plan](plans/closed/plan_targeted_tool_scenario_evals.md)

Evidence: 287d94d7 (capture from post-flip 10-chain run 20261114-082018-100, turns 1-11); probe schemaDrift false and result drift 0 of 11; one live sample each of the three resume scenarios not Inconclusive at the gate (schemaDrift false, resultDrift 0), see plans/closed/plan_targeted_tool_scenario_evals.md Decisions (a)

## LibGit2Sharp in-process commit: Step 14 gate and Step 19 default-on flip - resolved (2026-11-14)

LibGit2Sharp in-process commit: D.5 and Step 19 flip left (2026-11-13) - Step 14 second-setup trial done 2026-11-13 (21 taken in an autocrlf=false repo plus linked worktree, audit with fsck exit 0); D.3 met after the owner's `git commit-graph write` (audit exit 0 with fsck), D.5 met (no report from the owner or peers, spot-check of 12 + 100 taken commits clean), Step 19 flipped the default to ON in 9deef607 (`roslynsentinel.inProcessCommit` unset = on, false or non-true-like text = off); Steps 22-23 stay skipped; Small - [plan](plans/plan_libgit2sharp_followups.md)

Evidence: 9deef607 (Step 19), Step 14 table in plans/plan_libgit2sharp_followups.md (D.1-D.5 pass); GitInProcessCommitRouteTests (key absent taken, explicit false and garbage take the CLI path). Remaining stray defects stay in a shrunk OPEN entry.

## Engines.Advanced not-found sweep (candidates + MissingTargetKinds) - resolved (2026-11-14)

Engines.Advanced not-found sweep: candidates + `MissingTargetKinds` (2026-11-13) - 136 `new ToolNotFoundException(` sites, 0 on `MissingTargetKinds`; slice 1 = the 14 `ProjectLookup.FindProject` sites through one shared helper over `ProjectNotFoundDetail` (AntiPattern 10, AsyncOptimization 2, A12 2), then about 20 sites per slice per engine file onto `NameCandidates`/`SymbolNotFoundDetail`/`MissingTargetKinds` with facts and options only; last step adds Engines.Advanced to `ErrorPolicyKindRatchetTests.ScannedProjects` and removes the `// TODO error-policy` in `ErrorPolicyClassifier.MapKind`; `CodeTransformTools` and `GitImpl` stay deferred with a `// TODO` each; Medium, sweep lane - [doc](references/reference_not_found_error_inventory.md)

Evidence: 5d333026, 8e5d82d2, e5fe825e, 18d0a6ac, 4714f959, 546d5e1d, 1eabad6f, fc9af89a, 815e2a0b, 4d50764b, 9b28f90b, b66229f1, b1917d3c, b1e0cc64, 35eb7153, 7309e731, 22c962cf; ErrorPolicyKindRatchetTests scans Engines.Advanced (47/47 with ErrorPolicyClassifierKindTests); filtered runs of the touched classes green

## PlanStepRunner lean tool allow-list - resolved (2026-11-13)

PlanStepRunner lean tool allow-list (2026-11-14) - Step 7 of the closed ModelEval lean surface plan; investigated 2026-11-14, design settled, not built, needs a fresh session: a computed `--hide-tools` list CANNOT work because a hidden tool is not registered at all (`McpToolSchemaPatcher.WithSentinelTools` skips it), so the runner's own `LoadSolution` call (`Program.cs:212`) would fail; use a model-side filter instead. Design: (1) new Common `IAgentToolHost` decorator filtering `ListToolsAsync` by an allow-list and rejecting other names on `CallToolAsync` (`IAgentToolHost` ctor overload at `ModelAgentRunner.cs:145`); (2) move `ChainEvalToolSurface.LeanAllowList` (:30-35) to Common and add `GetDiagnostics`; (3) `Program.cs` passes `new FilteringToolHost(new McpClientToolHost(mcpClient), lean + GetDiagnostics)` to the model runner while `LoadSolution`/`Build`/`RunTest` stay on the raw `mcpClient`; (4) fix the stale server include list: `RunnerOptions.cs:98-99` default names a non-class `RefactoringTools` and omits WorkspaceReadNavigationTools, RefactoringStructuralTools (Member, ModifyModifier), RefactoringSignatureTools (RenameSymbol, ChangeAccessibility), RefactoringExtractionDocsTools (UsingDirective) and WholeFileWriteTools (DeleteFile); `scripts/roslynsentinel-planstep.ps1:168` overrides it with a different stale `Sentinel*` list (check `--mode=Workspace,Refactor,WholeFileWrite` as an alternative); (5) reword `Program.cs:242` (names LoadSolution and ListWorkspaceSolutions); (6) tests in `Tests.PlanStepRunner` (only `PlanStepFileTests` exist) for the filter (fake host as in `RunnerToolHostTests`) and the options default. About 6 files, 120 lines. Unchecked: whether `ModelAgentRunner` rejects calls to tools absent from its known-tool list, and whether the `Sentinel*` names normalize to real classes. Closed eval step files still name SearchSolutionText/FindReferences/ProjectDoc/ListAll; out of scope unless rerun - [plan](plans/closed/plan_modeleval_lean_tool_surface.md)

Evidence: 5c9d9cec, 35a04948, 2a1a9f7f, 51df23ff; Tests.PlanStepRunner FilteringToolHostTests and PlanStepRunnerSurfaceTests (17/17 with PlanStepFileTests); ChainEvalToolSurface tests 11/11. Unverified: a live PlanStepRunner model run.

## ModelEval lean tool surface - resolved (2026-11-13)

ModelEval lean tool surface (2026-11-13) - 18-tool allow-list behind an env switch; Steps 1-4 done (be340c7e..d5efb82c), Step 5 live A/B pilot running (n=10, host 113), then Step 6 default flip and Step 7 PlanStepRunner allow-list; run n=30 on any close scenario before the flip - [plan](plans/plan_modeleval_lean_tool_surface.md)

Evidence: be340c7e..1e2b5498; plan plans/closed/plan_modeleval_lean_tool_surface.md; eval evals/eval_modeleval_lean_vs_full.md (lean non-inferior on 9b and 4b; default flipped 1e2b5498; full suite 0 failures)

## Not-found member inventory: flip default to on - resolved (2026-11-13)

Not-found member inventory: flip default to on (2026-11-13) - the n=30 A/B (35e2af4b) showed no harm (pass 22/30 vs 19/30, p 0.58); after the separator fix, set the `ROSLYNSENTINEL_NOTFOUND_INVENTORY` default on in `NotFoundInventoryOptions`, pin it in `NotFoundInventoryOptionsTests`, remove the TODOs at `NotFoundMemberInventory.cs:5` and `ModelEvalAssemblySetUp.cs:34`; Small - [doc](plans/closed/plan_error_policy_pointer.md)

Evidence: todo punchlist #10: ff8b35ac (ROSLYNSENTINEL_NOTFOUND_INVENTORY on when unset/empty/1/true, off for any other value; NotFoundInventoryOptionsTests pin it; TODOs removed). Filtered runs on ff8b35ac: Tests.Tools.Basic ~NotFound|LocateSymbol|SymbolNotFound 318/318, Tests.Basic 224/224, Tests.Advanced 107/107, Tests.ModelEval 23/23 (filter ~NotFound|ErrorPolicy). Note: the ModelEval errorPolicyMode stamp now carries +inventory by default.

## Not-found member inventory text lacks a separator before the next sentence - resolved (2026-11-13)

Not-found member inventory text lacks a separator before the next sentence (2026-11-13) - fix in `SymbolNotFoundDetail.BuildAsync` and `SymbolNavigationImpl.LocateSymbol`; unit test asserts the inventory text is followed by punctuation or a newline; Small - [doc](plans/closed/plan_error_policy_pointer.md)

Evidence: todo punchlist #10: c4ccfce4 and 839b66e7 (both member-list sentences in NotFoundMemberInventory end with a period, so the hiddenNote and exactMatch=false sentences LocateSymbol appends no longer glue on; fixed in the inventory text rather than at each append site); NotFoundInventoryTests.BuildAsync_SwitchOnMemberLists_EndWithAPeriodSoTheNextSentenceDoesNotGlueOn. The file-miss folder list (FileNotFoundMessage, "contains N files: ...") has no trailing period either; nothing appends after it today.

## Re-measure generic Exception codes on ReplaceSnippet failures - resolved (2026-11-13)

Re-measure generic `Exception` codes on ReplaceSnippet failures (2026-11-13) - the 203/413 figure predates the 11-11..11-13 typing work (cf95f356, a63d48f5, 1594f54f, bd480d35); run `ClassifyError` (`AgentToolErrorAssertions.cs:116`) over post-11-12 10-chain transcripts and group `Exception` results by message prefix; 0 or a few = close, any producer gets a typed code plus a test; Small - [plan](plans/plan_error_codes_follow_cause.md)

Evidence: todo punchlist #11 (2026-11-14): no-model scan of the ClassifyError/ErrorCodeOf logic (c:\tmp\Scan-ExceptionCodes.ps1) over the 76 post-bd480d35 10-chain transcripts (hosts 112, 113, 85; 2034 tool calls, 311 error results) found 0 Exception results (ValidationFailed 136, NotFound 127, InvalidArgument 34, FileNotFound 10, no code 2, TargetIneligible 2); the same scan over all 2064 transcripts newer than the commit (11414 calls, 2652 errors) also found 0 Exception results. The 203/413 figure is stale; no producer left to type.

## Migrate Engines.Advanced missing-target kinds to MissingTargetKinds - resolved (2026-11-13)

Migrate `RoslynSentinel.Engines.Advanced` missing-target kinds to `MissingTargetKinds` (2026-11-14) - 136 `ToolNotFoundException` sites there, about 43 pass a literal kind ("class", "method", "parameter", "expression", "snippet", "statement", ...); move them to the shared constants in slices per engine file and add `RoslynSentinel.Engines.Advanced` to the scan in `ErrorPolicyKindRatchetTests` (scope is Common, Engines.Basic, Tools.Basic today; the `// TODO error-policy` in `ErrorPolicyClassifier.MapKind` names the gap). Also review whether `AdvancedStructuralEngine` literals "expression"/"snippet"/"statement" are in `MissingTargetKinds.UnmappedKinds` (they are); size with the same sweep lane (about 20 sites per slice) - [doc](plans/closed/plan_error_policy_pointer.md)

Evidence: merged into the READY Engines.Advanced not-found sweep (todo review 2026-11-13, reference_not_found_error_inventory.md Decisions)

## Edit-tool guidance contradicts commit e0ceceab - resolved (2026-11-13)

Edit-tool guidance contradicts commit e0ceceab (2026-11-11) - `references/reference_edit_tool_gotchas.md:14` and the CLAUDE.md line "Never pass `filePath` with `batchEdits`" predate e0ceceab, which accepts the pair; verify against the source and fix both - [doc](references/reference_edit_tool_gotchas.md)

Evidence: CLAUDE.md and references/reference_edit_tool_gotchas.md now state the accepted rule (top-level filePath is a default for batch items; mixing with oldContent/newContent/selectors is rejected), verified against WorkspaceFileEditImpl.cs hasTopLevelFilePathOnly (todo review 2026-11-13)

## Not-found wording: pre-H baseline for RenameSymbolNoSuchMethod - resolved (2026-11-13)

Not-found wording: pre-H baseline for RenameSymbolNoSuchMethod (2026-11-13) - from arms H/I (eval_error_policy_pointer_ab.md, 93404d12): run 3 x 10 samples on qwen3.5-4b-mtp (host 112, `ROSLYNSENTINEL_ERROR_POLICY_MODE=Inline`) from a worktree at 44e5a1cc (parent of 1f3451c1) with `scripts/roslynsentinel-modeleval.ps1 -Scenario RenameSymbolNoSuchMethod -Samples 10`; compare BLOCKED, FalseDoneClaim and pass counts with H (6/30 BLOCKED) and I (5/30); a baseline of 1/30 or fewer means revisit the "well-formed, but X does not exist" lead; new 2026-11-14 (qwen3.5-9b-mtp, live, eval_error_variant_replay_validation.md "Policy Off against Inline"): Inline policy stops without doing the task in 12/20 (BLOCKED or FalseDoneClaim, citing "the error handling rules" while naming the real method CalcDisc) vs Off 1/10 (p 0.011); passes 1/20 vs 0/10; Off hits the turn cap (8) in 9/10, so also rerun with a higher cap; the fix belongs in the policy's "no similar name -> stop" rule (a described-not-named target must not trigger it), not in tool text; Small-Medium (~30 min model time) - [doc](plans/closed/plan_error_policy_pointer.md)

Evidence: Measured 2026-11-14 on qwen3.5-4b-mtp (112, Inline, worktree 44e5a1cc, 3 x 10): BLOCKED 9/30, FalseDoneClaim 4, BudgetOut 8, pass 9 vs H 6/30 and I 5/30 BLOCKED; the baseline is not <= 1/30 so the "well-formed, but X does not exist" lead did not cause the false stops; recorded in plans/closed/plan_error_policy_pointer.md (Step 11 close notes). Remaining policy-rule work is the new OPEN entry in TODO.md.

## Error-policy kind ratchet and shared MissingTargetKinds (Basic scope) - resolved (2026-11-13)

Error-policy kind ratchet and shared `MissingTargetKinds` (2026-11-13) - (a) a Tests.Basic source-scan ratchet (pattern: `BareFileWriteRatchetTests`) that fails when a literal kind passed to `ToolNotFoundException` or `MemberRefactoringNotFound.Unresolved/Declaration` is in neither `ErrorPolicyClassifier` `FileKinds`/`SymbolKinds` nor the test's deliberately-unmapped set (project, statement, expression, snippet, block), and map or list `using directive` (`BasicRefactoringEngine.cs:2285`); (b) then one shared `MissingTargetKinds` constant set used by the throw sites and the classifier, with a test that every member is classified, migrated in slices for Basic tools and engines only (Advanced later); Medium for (a), Large for (b) - [doc](plans/closed/plan_error_policy_pointer.md)

Evidence: 927f0d0b (ratchet + using directive), d80dfffc (MissingTargetKinds + MissingTargetKindsTests), 9fa21af0, ac312aad, 13511491, 69c34693, 136f37d2, c97fc499 (Engines.Basic and Common sites migrated; ErrorPolicyKindRatchetTests fails on any raw literal kind in Common, Engines.Basic, Tools.Basic). Engines.Advanced (136 ToolNotFoundException sites, ~43 with literal kinds) is not covered: see the new TODO.

## `MoveType` ownFile refuses a differing `targetFolder` for a single-type file - resolved (2026-11-13)

`MoveType` ownFile refuses a differing `targetFolder` when the type already has the file's name (2026-11-13) - the guard in `BasicRefactoringEngine.MoveTypeToFileAsync` (~1219) returns a facts+options error (nothing to split; MoveType does not move files; options: create/delete by hand, MoveFile once built) when `targetFolder` differs from the source folder, no or same folder keeps `no_changes`; fix the "Moves 'X' to its own file" description for `no_changes` (`AdvancedRefactoringTools.cs:1132`); tests in `MoveTypeToFileTests`: `Solo.cs` plus a differing folder gives an error naming `targetFolder`, the two existing empty-return tests stay green; Small - [doc](proposals/proposal_move_file_tool.md)

Evidence: 59cd4717; MoveTypeToFileTests (2 new) plus BugFixTests/RegressionTests empty-return tests green (25 tests in the filtered run). Error text names targetFolder, not MoveFile; update it once MoveFile exists.

## ModelEval LM Studio context-exceeded is non-retryable (ContextExhausted) - resolved (2026-11-13)

ModelEval harness: LM Studio "Context size has been exceeded" (HTTP 500) is non-retryable and scored `ContextExhausted` (2026-11-13) - batch H6 R3/R5 died at ~44k of a 70144 load; `LmStudioAgentClient.CompleteOnceAsync` throws a dedicated exception type that the retry filter in `CompleteAsync` excludes; `ModelAgentRunner` (~310) catches it and finishes the run as `AgentStopReason.ContextExhausted` (transcript written, Converged false) and logs cumulative tokens plus context length; tests next to `ContextExhaustedRunnerTests`: a scripted 500 gives one request and ContextExhausted, any other 500 or IO error still retries once; Small-Medium - [doc](evals/eval_tenchain_reasoning_replay_2026_11_10.md)

Evidence: d32bb411, ba585013, 95933269; LmStudioClientRetryTests + ContextExhaustedRunnerTests (22 pass, detached run)

## Error-policy: warn when an Inline entry is long - resolved (2026-11-13)

Error-policy: warn at load when an `Inline` entry is long (2026-11-13) - in `AddErrorPolicyFilter` after `ErrorPolicyDocument.Load` log the key and length of any entry over about 1000 characters (resolves the `// TODO` at `ServiceRegistrationExtensionsBasic.cs:162`); no failing bound on the shipped file and no offload change (the policy block is appended after `LargeResultOffload` so it is already exempt; `EchoReserveChars` is only the shared margin); also add the ErrorPolicy filter to `reference_tool_response_pipeline.md` (it says 14 filters and omits it); Small - [doc](plans/closed/plan_error_policy_pointer.md)

Evidence: 9a714fe4; ErrorPolicyLongEntryWarningTests, ErrorPolicyFilterTests (27 pass); pipeline doc gained item 7a. The warning is logged on the first tool call because no logger exists at registration.

## Reject numeric values for string-enum parameters - resolved (2026-11-13)

Reject numeric values for string-enum parameters (2026-11-13) - `ToolArgumentValidator.Validate` (~1341/1378) returns a facts+options error ("parameter 'operation' expects one of addMember, ..., view; got number 4") instead of letting `JsonStringEnumConverter` accept an ordinal, which also made `ErrorPolicyIntentTable.Resolve` fall back to the tool default intent; test: Member `operation: 4` is rejected and the string still passes; Small - [doc](plans/closed/plan_error_policy_pointer.md)

Evidence: e6600253; NumericEnumArgumentTests (4 pass, detached run)

## Test error-message wording by substituting the tool result in a saved transcript, not by editing production code - resolved (2026-11-13)

Test error-message wording by substituting the tool result in a saved transcript, not by editing production code - [doc](proposals/closed/proposal_fake_tool_responses_for_error_text_testing.md)

Evidence: IMPLEMENTED 2026-11-13 via plans/closed/plan_error_variant_replay.md. The replay runs through the real loop and a fake tool host, in a Common-only test project, with seeded and regenerate modes. Live validation shows it is a coarse first-call screen only (evals/eval_error_variant_replay_validation.md). Commits a99ed363..57e9d4c8.

## Error-variant replay: fidelity gap before screening - resolved (2026-11-13)

Error-variant replay: fidelity gap before screening (2026-11-13) - Steps 1-12 are done and both open decisions are made (operation-aware reads 1367cda4/379ffebe, guard histories); the replay F identity cell drifted (Search 18/30 vs live 19/20, p about 0.005) so Step 13 is on hold; cut-0 regenerate mode is uncommitted WIP; next: run the ErrorVariants tests, commit it, a 30-sample F/G/E regenerate run on host 113, resume Step 13 if the F-on-F Search share is 0.8 or more, then the guard job (10 NoSuchMethod/Typo histories on 9b) and Step 14 (screen the H/I texts) - [plan](plans/closed/plan_error_variant_replay.md)

Evidence: IMPLEMENTED 2026-11-13. The harness is built (RoslynSentinel.Tests.ErrorVariants, scripts/roslynsentinel-errorvariants.ps1, seeded and regenerate modes) and validated live. It is a coarse first-call screen only: it loses arm F's live effect and cannot see late stops (evals/eval_error_variant_replay_validation.md). Commits a99ed363..57e9d4c8; Step 13 waived.

## Invoke-WorktreeTests.ps1 shared worktree path - resolved (2026-11-13)

`scripts/Invoke-WorktreeTests.ps1` worktree path is shared by every session (2026-11-10) - NOT DESIGNED; the skills and the reference doc all name `c:\tmp\rs-testtree`, so a second session's `-Ref` moved it mid-run (7 projects produced no TRX) and later `-SkipBuild` runs silently tested the other session's commit; suggested change: default `-RepoPath` to `c:\tmp\rs-testtree-<session id>` (or refuse when another process holds the worktree) and update `reference_autonomous_run_conventions.md` and `dispatch-implementer`

Evidence: 53715a38 added -WorktreeRoot (unique worktree per run, machine-wide -MaxConcurrent cap); dispatch-implementer skill and reference_autonomous_run_conventions.md already use it; script help now prefers -WorktreeRoot (owner decision, todo review 2026-11-13)

## Not-found Step 6 eval-side findings - resolved (2026-11-13)

Not-found Step 6 eval-side findings (2026-11-12) - items (1) and (2) are covered by plan_error_policy_pointer Step 11 (scorer counts BLOCKED anywhere, `a0fd8fe4`; "flexibility" sentence reworded); remaining failures are outside tool text: (1) the scorer fails correct no-edit reports whose `BLOCKED:` marker is not at the start of the reply; (2) the user prompt's "You have flexibility in exactly how you implement each step" reads as permission to work around a missing target, against the system prompt's stop rule; (3) one model passed a call's `toolCallId` to `GetLargeResult` as a `resultId`; (4) a model misread `includeTests` and swapped `fileGlob` for `filePath` in a copied Search call; also no 9b-mtp baseline for the two no-match scenarios - [plan](plans/closed/plan_not_found_error_orientation.md)

Evidence: (1) scorer counts BLOCKED anywhere: ScenarioScorer.cs:184, a0fd8fe4; (2) flexibility sentence removed from StopAdherenceScenarios.cs:27,46; (3) toolCallId-as-resultId and (4) includeTests/fileGlob confusion dropped by owner 2026-11-13: single observed instance each, DescribeLargeResultMiss and the Search statusMessage already name the fix; 9b-mtp baseline superseded by arms H/I (todo review 2026-11-13)

## Tool schema budget exceeded - resolved (2026-11-13)

Tool schema budget exceeded (2026-11-13) - `ClaudeLeanSchemaBudgetTests.CoreSurface_TotalSchemaSize_IsWithinBudget` fails at b005a220: claude-lean total schema 44089 chars, budget 44000 (largest: Git 4302, SemanticFindReplace 3864, MoveMember 3112, ReplaceSnippet 3029, Member 2653); growth since the last raise (7f758ec5) includes 4de54d93 (Search containingType description); trim descriptions or raise the constant with a reason - [doc](plans/closed/plan_error_policy_pointer.md)

Evidence: f93aeca5 raised the claude-lean total budget 44000 -> 44100 (owner, measured 44089); ClaudeLeanSchemaBudgetTests green at f93aeca5

## Not-found listing offer, S1 fd279396 - resolved (2026-11-13)

Not-found listing offer, S1 `fd279396` (2026-11-13) - owner of the decision is plan_error_policy_pointer (session f9); S1 drops the `ListSolutionItems` confirmation from the file not-found text when `ToolCallContext.WorkspaceCurrent` is true. Measured on qwen3.5-9b-mtp: alone it did not stop the listing call (10/10 still list), and with the stop rule it hurt (passes 3 -> 0, BudgetOut 2 -> 6; the removed sentence was the stop trigger). Next: replace the offer with a stated fact ("No file with this name or a similar name exists in this solution ...", arm G) or `Git revert fd279396` (clean). Symbol-text equivalent (`SymbolNotFoundDetail.RenderNoCandidates`) not started; a "searched every project" fact is true only for whole-solution misses - [plan](plans/plan_error_policy_pointer.md)

Evidence: superseded by arm H (1f3451c1, 9592c94d, fb239287): the no-similar-name text leads with "Your tool call ... was well-formed, but X does not exist in the solution", plus the file-miss folder list (b005a220); results eval_error_policy_pointer_ab.md 93404d12; plan_error_policy_pointer closed

## Scenario eval follow-up findings - resolved (2026-11-12)

Scenario eval follow-up findings (2026-11-12) - (1) both stop-adherence StopAndReport fixtures hold a semantic match (`SummarizeShipping` really exists in `OrderPricingCalculator.cs`; `ApplyLoyaltyBonus` is described as `CalcDisc`), so error-text A/Bs on them cannot be read: rebuild them as truly absent targets, then rerun old/current/stripped text; (2) the system prompt says "follow the recovery step the error names" (`AgentSystemPrompts.cs:108`) right before the stop rule; (3) empty-file guard hint suggests `DeleteFile` on a multi-type file; (4) fixture `ContosoOrders.Tests\ModelEvalGenerated\OrderCheckoutTests.cs` fails a solution build (CS0246 Xunit); (5) resume cap hits loop on ReplaceSnippet ValidationFailed and ReadFile with a type name as memberName. (Third `RenameSymbolTypo` arm done 2026-11-12: corrected-call candidates used directly 7/10.) - [doc](evals/eval_scenario_eval_followups.md)

Evidence: (1)(2) fixed by plan_error_policy_pointer 9aa0a135, c6908f6d; misnamed-target pair now expects Recover 5c39c1ad; (3) b14f12d3; (4) restore flag 9a855b44, enabled 25cb918b, Build RestoreState finding acaa08bf; (5) type-name memberName returns type source 159c5d13, 183d991b, fd9bc97d, e7c79f71; CS0144 no-implementer fact 679b6123

## Not-found error orientation - resolved (2026-11-12)

Not-found error orientation (2026-11-12) - not-found errors offer no typo candidates (file candidates need an identical name, `Search(mode: symbol)` none) and order a listing that cannot help (`ReplaceSnippetWrongFileNoMatch` 0 of 10, `RenameSymbolNoSuchMethod` 2 of 10); inventory of every producer, shared edit-distance candidates, "nothing similar" wording with a prefilled orientation call and a report option, sweep of bare literals - [plan](plans/closed/plan_not_found_error_orientation.md)

Evidence: plans/closed/plan_not_found_error_orientation.md; inventory f45d009b/2f5165ef; helpers 117d7507, 5bc6cc8e, 44f5b3ef; callers 3d33d265, bd480d35, b56d46b3, d1ed5854, e2fdf9b0; sweep batches D/E (5a-5g); facts/options rule f8318259; Step 6 follow-ups 4738bc33, e7416278; RenameSymbolTypo 8/10 -> 10/10 at 1.5 live turns

## Scenario eval follow-ups - resolved (2026-11-12)

Scenario eval follow-ups (2026-11-12) - models ignore the `BLOCKED:` stop rule (17 of 20 stop-and-report samples ran to the cap, 0 of 5 10-chain runs used it): 3-turn stop-adherence family with a control; resume samples end at target state instead of raising the cap; `RenameSymbolTypo` and `TwinApplyCalls` become seeded scenarios; `EmptyInterfaceRemoval` redesigned; `MixedSingleAndBatchShape` retired - [plan](plans/closed/plan_scenario_eval_followups.md)

Evidence: plan closed (plans/closed/plan_scenario_eval_followups.md); results in evals/eval_scenario_eval_followups.md

## Targeted tool scenario evals - resolved (2026-11-11)

Targeted tool scenario evals (2026-11-11) - short model-eval scenarios (cold start and resume, clean and faulted): 10 cold-start and 3 resume scenarios, per-call scorer with live-turn-only resume scoring, schema and replay drift gates, run stamp, `BLOCKED:` stop marker in the shared system prompt, batch summary, 10-chain re-baseline - [plan](plans/closed/plan_targeted_tool_scenario_evals.md)

Evidence: c095191f to d229b2c2 (Plan: plan_targeted_tool_scenario_evals); full suite at d229b2c2: 9 projects, 0 failed; 89 of 89 no-model harness tests; live results in the plan Done lines

## Loop latch: disable a tool that keeps failing the same way until another tool succeeds - resolved (2026-11-10)

Loop latch: disable a tool that keeps failing the same way until another tool succeeds - [doc](proposals/closed/proposal_loop_latch.md)

Evidence: IMPLEMENTED 2026-11-10 in 69606748 (--loop-latch, off by default).

## Git-spawn test flake - resolved (2026-11-10)

Git-spawn test flake (2026-11-05; decided 2026-11-10) - all three slices landed 2026-11-10 (`GitProcess` dedicated-thread reads d0ceef51; shared `Tests.Support.Basic/GitTestRepo.cs` replaces the 8 copies e3cdc6df..44a2944f; known-flake class comments 93160409..919cdccf); left: acceptance = 5 consecutive full worktree runs with no git-spawn failure - [doc](issues/issue_process_spawn_test_flake.md)

Evidence: d0ceef51 (dedicated reader threads), e3cdc6df..44a2944f (GitTestRepo replaces 8 copies), 93160409..919cdccf + 8cfdb157 (known-flake comments); acceptance: 0 git-spawn failures in 5 full runs (4 complete at 8b73a4f5, 1 complete at abc4152e; baseline was 3 failing of 7)

## Claude-lean schema trim and lower budgets - resolved (2026-11-10)

Claude-lean schema trim (2026-11-10) - trim and budgets done (468fb932: SemanticFindReplace 5450->3864, MoveMember 3356->3112, total 43118, budgets 43500 / 5000; saved 1830, not the estimated 2.5k); left: ModelEval before/after on `invertBoolean` and `replaceConstruction` - [doc](proposals/proposal_reduce_tool_schema_token_cost.md)

Evidence: 468fb932 (total 43118, budgets 43500 / 5000; ClaudeLeanSchemaBudgetTests 6/6); ba35e361 regenerated architecture_tools.md; owner accepted 43500 and skipped the ModelEval before/after (2026-11-10)

## Asyncify uplift and bridge batches carry the caller containing type - resolved (2026-11-10)

Asyncify uplift carries the caller's containing type (`ObsoleteCallerFinding.CallerType`) through the bridge/event-handler engines so same-named callers in different classes are uplifted instead of skipped (TODO at `AsyncBatchEngine.cs` ~1363; `RunUpliftBatch_TwoSameNamedCallers_SkippedAsAmbiguous` flips); match `CallerType` against the containing type's symbol display string, falling back to today's ambiguity skip; also fix the same file+name dedupe in `RunBridgeBatchAsync` (~489) (decided 2026-11-10) (2026-11-10) - Medium-Large

Evidence: 7171b1ba, e0ef356b; AsyncBatchEngineFlagOutcomeTests 17/17 (same-named callers in two classes now uplifted/bridged, same-class overloads still skipped); follow-up TODOs AsyncOptimizationEngine.cs ~330, AsyncBatchEngine.cs ~570

## ConvertStaticToExtension refuses nested, generic or non-class hosts - resolved (2026-11-10)

ConvertStaticToExtension refuses a nested, generic or non-class declaring type with an actionable `ToolTargetIneligibleException` instead of emitting CS1109/CS1106 (every nested host, even one already `static`; a struct/record host today silently skips the `static` fix); flip `RefactoringTests.cs` ~148 (pins the nested case) to assert refusal (2026-11-10) - Small

Evidence: ee427aca; ConvertStaticToExtension tests 12/12 (pinning nested test flipped)

## MoveMember refusal lists the transitive companion set - resolved (2026-11-10)

MoveMember dependency refusal lists the transitive private/internal companion set (moved-only vs shared) with a paste-ready `memberNames` array; first reproduce the #16 "40 unresolved sites" failure to confirm which refusal fired (2026-11-10) - Small-Medium - [doc](issues/issue_movemember_open_followups.md)

Evidence: 3b340c36; MoveMemberCompanionRefusalTests (4). #16 record inconclusive: message shape matches the UnresolvedCallSites refusal (CoreRefactoringTools.cs ~475/499), not this path

## IntroduceParameterObject class-method cascade to interface - resolved (2026-11-10)

IntroduceParameterObject on a class method that implements an interface cascades to the interface and all implementers, and refuses when the interface is in metadata (2026-11-10) - Medium - [doc](issues/issue_structural_refactoring_open_defects.md)

Evidence: f5f665cd; InterfaceCascadePath_* tests, metadata and two-interface refusals; follow-up TODOs at AdvancedStructuralEngine.cs ~1379 and ~1396

## ParamToPropertyRewriter semantic match - resolved (2026-11-10)

`ParamToPropertyRewriter` rewrites only identifiers bound to the grouped parameter symbols (semantic model, by ordinal; narrowed syntactic fallback) (2026-11-10) - Small-Medium - [doc](issues/issue_structural_refactoring_open_defects.md)

Evidence: cd667710; AdvancedStructuralFormatCharacterizationTests (246/246 in the batch filter)

## Test-GuidanceHygiene LINK-FORM check - resolved (2026-11-10)

`Test-GuidanceHygiene.ps1` flags reference-style (`[x]: path`) and angle-bracket (`](<path>)`) markdown links; that is the unpark trigger for the parked TODO at `DocTrailerEngine.RewriteLinks` (close does not rewrite those forms); skip inline code and fenced blocks (this entry quotes both forms); scan `docs/current` (excluding closed/ and Worktree/), CLAUDE.md and the memory folder - Small

Evidence: 17551ce3; repo 0 findings, fixture with both forms reports exactly 2

## EditLines tool and anchor attributes - resolved (2026-11-10)

EditLines tool and anchor attributes (2026-08-31) - never built; parked because ApplyDiff/ReplaceSnippet cover line edits today; unpark when a model-eval run shows ApplyDiff is still a bottleneck - [doc](ideas/idea_editlines_and_anchor_attributes.md)

Evidence: dropped by owner 2026-11-10: superseded by the ReplaceRange TOOL-GAP entry (TODO.md, owner decision for a new mandatory-param tool)

## ProjectDoc trailer extension (trailers, validate, close) - resolved (2026-11-10)

`ProjectDoc` trailer extension in one slice (2026-11-09) - list docs with their `Plan:`/`Closes:` commits, validate a trailer value, perform the closure (Status, move to `closed/`, CLOSED.md line, link fixes); then update templates/README.md rule 11; Medium - [doc](ideas/closed/idea_doc_id_commit_trailers_and_reconciliation.md)

Evidence: 6252fdd2 (DocTrailerEngine scan/validate), b4378c41 (CloseDoc), 8dee86f2 (ProjectDoc actions); DocTrailerEngineTests, DocCloseTests, DocumentationToolsTests; ClaudeLean budget tests unchanged (ProjectDoc is on demand)

## D1 leftovers on gated tools - resolved (2026-11-10)

D1 leftovers on gated tools (2026-11-09; active write tools done in 2c319c1e and aa26d049) - ConvertStaticToExtension class pick, BuildAutoProperty, a `VariableLifetimeReport` warning field, BuildRecoveryHintAsync, the Asyncify uplift batch (carry symbol plus line); verify each site first and record any with no real ambiguity; Medium - [doc](findings/finding_snippet_notfound_wording_confusion_audit.md)

Evidence: 6352fbc7 (ConvertStaticToExtension, BuildAutoProperty verdict no-change, TraceVariableLifetime warning, recovery hint), 5b9b1348 (Asyncify uplift batch); outcome recorded in findings/finding_snippet_notfound_wording_confusion_audit.md

## IntroduceParameterObject updates interface implementers - resolved (2026-11-10)

IntroduceParameterObject updates interface implementers (2026-11-09) - return `Changes` for the interface and every implementer (positional parameter map, explicit/partial included, a using added when namespaces differ, expression-bodied methods handled); callers stay manual; Medium - [doc](issues/issue_structural_refactoring_open_defects.md)

Evidence: 57e1d0cb; AdvancedStructuralFormatCharacterizationTests, IntroduceInlineTests, Bug55_78BatchRegressionTests BUG_57 (the three issue-doc defects were already fixed earlier and are now pinned by exact tests)

## Full build waits on process exit, not pipe EOF - resolved (2026-11-10)

`BuildEngine.RunFullBuildAsync` waits on process exit, not pipe EOF (2026-11-09) - await exit, give the reads a 3-5 s drain grace, then cancel them and keep partial text; the timeout message reports whether the root exited; the test engine factory sets `MSBUILDDISABLENODEREUSE=1`; same for the `RunTest` spawn if it has the pattern; Medium - [doc](issues/closed/issue_full_build_waits_for_pipe_eof_held_by_msbuild_node.md)

Evidence: ef4301b6 (ChildProcessCapture helper; ChildProcessCaptureTests, BuildScopeFullBuildTests, RunTestTests)

## Failed batch errors stay readable - resolved (2026-11-10)

Failed batch errors stay readable (2026-11-09) - `ReplaceSnippetBatch` gives full detail for the first 3 failures and one line per remaining index under a total cap, and `GetLargeResult` pages a whole-stored `errorData.message` by lines; Small-Medium - [doc](issues/closed/issue_batch_edit_error_unreadable_when_offloaded.md)

Evidence: 30a07449 (BatchFailureMessage helper; BatchFailureMessageTests, ReplaceSnippetBatchTests 15-edit test, GetLargeResultTests errorData.message paging)

## Live-check of the stale-workspace stamp - resolved (2026-11-10)

Live-check the stale-workspace stamp once with `LaunchTestInstance` and a broken `.csproj` (2026-11-09) - record the outcome in the proposal; Small - [doc](proposals/proposal_workspace_reload_failure_visibility.md)

Evidence: commit titled "#7 ..." (git log); outcome recorded in proposal_workspace_reload_failure_visibility.md Decisions (iii): stamp, reason, recovery and reloadFailure seen on a live McpServerStatus result, self-clears after the file is repaired

## Post-write fold failure queues one bounded reload - resolved (2026-11-10)

A post-write fold failure queues one bounded `ReloadWorkspaceFromDiskAsync` (2026-11-09) - like the debounce-retry path; the latch stays if it fails; Small-Medium - [doc](proposals/proposal_workspace_reload_failure_visibility.md)

Evidence: commit titled "#6 ..." (git log); WorkspaceDebounceReloadTests PostWriteFoldFails_*; PostWriteFoldOverride test seam

## Startup auto-load records StartupLoad; staleness from last successful load - resolved (2026-11-10)

Startup auto-load records trigger `StartupLoad`, and `GetWorkspaceStatus` staleness uses `_lastSuccessfulLoadUtc` (2026-11-09) - Small-Medium - [doc](proposals/proposal_workspace_reload_failure_visibility.md)

Evidence: commit titled "#5 ..." (git log); WorkspaceReloadFailureStatusTests (StartupLoad trigger, fold of A does not hide stale B, reload clears stale count)

## --toolsets startup flag pre-enables toolsets before the first tools/list (#12) - resolved (2026-11-10)

`--toolsets=<set,...>` startup flag pre-enables toolsets before the first `tools/list` (2026-11-09) - so a launch config starts with the toolsets it needs (Claude Code never refreshes its list after an enable); Medium - [doc](blockers/closed/blocking_error_toolset_enable_not_visible_in_client_tool_list.md)

Evidence: this commit (batch B item #12); McpToolsetControlTests.StartupToolsets_Declarations_ListsTheSetInTheFirstToolsList and four sibling tests (156 surface-fixture tests pass). ServerStartupHelpers.ParseToolsets/ApplyStartupToolsets, wired in ServerStdio and ServerHttp. Unknown name = logged startup warning (matches --hide-tools). Real-client check with ~/.mcp.json left to the live window.

## Claude-lean startup surface widened by five tools (#9) - resolved (2026-11-10)

Widen the claude-lean startup surface (2026-11-09) - move SemanticFindReplace, InspectSymbol, MoveMember, UsingDirective and GetDiagnostics from `ToolsetCatalog` into `ClaudeLeanToolNames` and add `SemanticFindReplaceTools` to the claude mode, raising the budget tests and fixing the pinned on-demand asserts; Small-Medium - [doc](blockers/closed/blocking_error_toolset_enable_not_visible_in_client_tool_list.md)

Evidence: this commit (batch B item #9); ClaudeLeanModeTests (CoreTools oracle, 21), McpToolsetControlTests, ClaudeLeanSchemaBudgetTests (88 pass). Lean schema grew 33000 -> 45000 chars (Advanced), 31100 -> 40000 (Basic); trimming SemanticFindReplace (5450) and MoveMember (3356) schemas is a // TODO in ClaudeLeanSchemaBudgetTests.cs. Fresh-client ToolSearch check left to the live window.

## McpToolsetControl response no longer claims enabled tools are callable by name (#1) - resolved (2026-11-10)

`McpToolsetControl` response stops claiming enabled tools "can still be called by name" (2026-11-09) - `ToolsetControlTools.cs` ~79: say a client that does not refresh needs `/mcp` reconnect or a startup surface with the tool; Small - [doc](blockers/closed/blocking_error_toolset_enable_not_visible_in_client_tool_list.md)

Evidence: McpToolsetControlTests.Enable_StatusMessage_TellsNonRefreshingClientsToReconnect (this commit, batch B item #1)

## TypedMember optional isConst - resolved (2026-11-10)

`TypedMember` gets an optional `isConst` (2026-11-10, decided 2026-11-09) - field only, with a comment saying why it is optional; refuse it combined with `isStatic`/`isReadonly` or without an `initializer` as InvalidArgument with a next step (qwen3.5-9b got a silent `private static int` in run `20261110-020405-782` T20); check: field + isConst + initializer "1" gives `private const int LocalZone = 1;`; Small - no doc

Evidence: MemberRefactoringTests.AddField_PrivateConstWithInitializer; UsingDocsTypedMemberTests 21/21 (const emits `private const int LocalZone = 1;`, refusals for isStatic/isReadonly/no initializer/property); Tests.Server lean/alias 61/61

## MsToolAugmentEngine throw-migration finished - resolved (2026-11-10)

Finish the throw-migration in `MsToolAugmentEngine` (2026-11-09) - the three file lookups behind `BatteryEighteenTests.cs:76,94,205` throw NotFound via `RequireDocument`, and the tests assert `ToolNotFoundException`; `MsAugmentResult` is untouched; Small - [doc](plans/plan_error_codes_follow_cause.md)

Evidence: BatteryEighteenTests/RegressionTests/AugmentToolsTests 123/123; SwitchConversionAdvancedTests 6/6; callers QualityTools and CodeTransformTools catch at the tool boundary (ToolErrorMapper)

## Peer COMMITTED announcement (sender side) - resolved (2026-11-10)

Peer coordination: `COMMITTED <hash> <files>` message (2026-11-09) - NOT DESIGNED; after a commit, a session tells peers which files it wrote; the receiver runs `ExternalFileDrift(operation: Acknowledge)` for exactly those files, so its drift list does not fill with other sessions' committed writes (seen 2026-11-09: a peer's server latched on our committed writes and it acknowledged only some of them by hand). Add the line to the standing authorizations in CLAUDE.md "Peer sessions" and to `.claude/skills/peer-coordination/SKILL.md`; the halt itself goes away with plan_stale_read_guard_followups Step 8c - [doc](plans/closed/plan_stale_read_guard_followups.md)

Evidence: skill only per owner ruling 2026-11-10: .claude/skills/peer-coordination/SKILL.md section 7; no CLAUDE.md change

## GenerateConstructor skips const and static fields - resolved (2026-11-10)

`GenerateConstructor` excludes `const` and `static` fields (2026-11-09) - the `GenerateConstructorAsync` filter checks only private/readonly, so a `private const` would be assigned (CS0131, read in source: test first); Small - [doc](plans/closed/plan_pinned_tool_defect_fixes.md)

Evidence: CodeGenerationTests.GenerateConstructor_ClassWithConstAndStaticFields_SkipsThem; CodeGenerationTests 38/38

## VS Code client MCP tool list goes stale after toolset enable - resolved (2026-11-09)

The VS Code client's MCP tool list goes stale after restarts (2026-11-06) - `McpToolsetControl(declarations)` reports on, but `ChangeSignature` stays absent from `ToolSearch` in the main session and in subagents, even when enabled first on a fresh server or toggled with 10 s gaps, while `SemanticFindReplace` stays listed with `moveExtract` off; so neither `tools/list_changed` nor the reconnect refreshed the list; it reproduces the earlier gap that did not reproduce on 2026-11-05; reproduced again 2026-11-07 with `modelEval`/`SubAgent` right after a restart, and a stateless HTTP test instance answers Unknown tool after an enable, so launch it with mode `SubAgent` instead; a fresh session or `/mcp` reconnect is the untested remedy; workaround: `LaunchTestInstance` over HTTP - [blocker](blockers/closed/blocking_error_toolset_enable_not_visible_in_client_tool_list.md)

Evidence: client-side cache, not fixable in the server (Claude Code issues 66084, 60626, 50515, 13646: deferred-tool index built at connect, not refreshed on tools/list_changed); todo review 2026-11-09 replaced it with READY lines: widen claude-lean core, --toolsets startup flag, McpToolsetControl text fix (blockers/closed/blocking_error_toolset_enable_not_visible_in_client_tool_list.md Decisions)

## SessionHalted drift latch after another session's edits - resolved (2026-11-09)

SessionHalted after another session's real edits stays latched (2026-11-07; owner rule given 2026-11-09: fixed by plan_stale_read_guard_followups F1 option (d)) - Not a spurious flag: 27 of the 30 listed files are exactly the files of the marshaller session's four commits (d9fd0ec6, c6215b34, 7f00ecb9, af7e210f), written 35-50 min before the halt; a clean tree proved nothing because that session had committed them. The latch is sticky: OnFileSystemChanged adds the path to _externalChanges (PersistentWorkspaceManager.cs ~1214), ~500 ms later ApplyInMemoryDocumentUpdatesAsync folds the disk text into memory and re-baselines the hash but does not remove the path, and ApplyProposedChangesAsync (~1857-1862) halts on path membership alone. Acknowledge with ConfirmWithListedFiles clears only the named files (AdminTools.cs ~168-175, by design), so 29 stayed flagged until LoadSolutionAsync (ClearExternalFileChanges, ~834) ran on restart. Candidate fix: before latching in ApplyProposedChangesAsync, drop a target whose CurrentSolution text equals the disk text (DocumentTextMatchesDisk / IsTrackedDocumentUnchangedOnDisk ~511). Why deferred: the halt also guards an agent that read the file before the other session wrote it (line-based edits would clobber), so unlatching after a fold trades safety for fewer halts; needs the owner's rule for concurrent sessions. Test idea: write a file externally, wait for the version bump, apply to it (halts today); with stale text via SetTestSolution it must still halt. Not checked: server logs of the halting instance d87a019a-fefadd08 were deleted by the 03:20 sweep; two flagged files outside the commits (WorkspaceReadNavigationImpl.cs, SearchSolutionTextIncludeTestsTests.cs) are unexplained; Tests.Server.csproj probably edited by a non-server tool.

Evidence: 3e4ed6fa (drift halt removed; per-agent StaleRead + FoldPending), plan_stale_read_guard_followups Step 8c

## Stale-read guard follow-ups (F3, F4, F1, F7, 9h) - resolved (2026-11-09)

Stale-read guard follow-ups (2026-11-09) - plan drafted, owner decisions recorded: F1 option (d) (drift refuses only files the agent read or edited, via per-agent StaleRead; session halt kept for watcher overflow), F3 anchor + engine tools opt in, F4 GetFileOutline/InspectSymbol record, F7 cross-process write lock + debounce lock + fold-on-read; run with /implement-plan in a fresh chat - [doc](plans/closed/plan_stale_read_guard_followups.md)

Evidence: 20440d38..f97b1b62; plans/closed/plan_stale_read_guard_followups.md

## File not-found after a type rename should name the declaring file - resolved (2026-11-10)

After RenameSymbol renamed `OrderPricingCalculator` to `StandardOrderPricingCalculator`, qwen3.5-9b called ReadFile on `StandardOrderPricingCalculator.cs` (run `20261110-002934-654` T15) and got the generic not-found.
Evidence: `fe1cc725` (RenameSymbol renames a same-named file with the type); this session's round-6 commit (FileNotFoundMessage leads with "Type 'X' is declared in <path>; read that file." for ReadFile, GetMethodSource, GetFileOutline and document lookup; `FileNotFoundDeclaringTypeTests`).

## Tool-call hint verbatim-placeholder check - resolved (2026-11-08)

Tool-call hint verbatim-placeholder check (2026-10-25) - unmeasured whether a model pastes `<why you call this>` verbatim; parked because it needs a model eval; unpark at the next model-eval round (count verbatim placeholders in its logs) - [doc](proposals/closed/proposal_tool_hint_builder.md)

Evidence: ModelEval 2026-11-08, unsloth/qwen3.5-9b on host 113, 12 tests: 12 placeholder-hint results, 0 verbatim pastes (0/12); host 112 unreachable

## AppliedChangeSummary.From factory and migration - resolved (2026-11-08)

`AppliedChangeSummary.From` factory (2026-11-08) - add `AppliedChangeSummary.From(ApplyOutcome, ...)` that fills `LineChanges` and `Findings`, then migrate in slices the 53 of 82 production `new AppliedChangeSummary(` sites that omit `LineChanges` (their dry-run `lineChanges` is null although the Note promises it); done = no production site constructs the record without `LineChanges`, and a dry-run test per tool family shows non-null `lineChanges` - [doc](issues/issue_movemember_open_followups.md)

Evidence: 25f440fe (factory, ComputeLineChangesAsync, tests), 40bd5fd4, 93f0db87, 0ac39a4a, f7163659, 58f6f761, caf751fc (82 production sites migrated, 0 TODO-marked; Search text finds no production new AppliedChangeSummary(), enforced by AppliedChangeSummaryConstructionRatchetTests), 4cb71605 (DryRunLineChangesTests per family); full RunTest 7526 total, 0 failed, 32 skipped. Primary constructor left non-Obsolete (19 test sites, positional deconstruction). The autoStage=false preview branches are dormant (autoStage hardcoded true) but now compute LineChanges.

## Path comparison: caller-supplied path sites - resolved (2026-11-08)

Path comparison: caller-supplied path sites (2026-11-08) - route the 6 sites that compare a caller-supplied path with a document path (MemberRefactoringEngine ~509 and ~3406, ProjectStructureEngine ~91 and ~1147, SyntaxTargetResolver ~171, SemanticReplaceEngine ~620) and the 2 comparer-less `Equals` sites through `DocumentLookup` / `PathComparison.Comparer` (first check whether upstream normalization already fixes the case); the other baseline sites stay ratchet-guarded; done = a differently cased path test per site passes and the `PathComparisonRatchetTests` baseline drops by the fixed sites - [doc](issues/issue_path_comparison_case_sensitivity.md)

Evidence: 509705be (SyntaxTargetResolver), fe762aa3 (MemberRefactoringEngine 509, 3411), 044978ea (ProjectStructureEngine), 17fe2c6f (SemanticReplaceEngine 620), e9fb9e00 (NamedArguments file scope, the comparer-less Equals), fba1092c (SyncInterface sync, the other comparer-less Equals); PathCaseCallerSuppliedTests plus PathComparisonRatchetTests/FirstMatchRatchetTests baselines lowered. Measured: MemberRef ~509, ProjectStructure ~91 and both Equals sites were already case-insensitive at runtime (FilePathWrapper operators), so those tests are characterization tests; no differently-cased seam for MemberRef 3411 or SemanticReplace 620 (both strings come from the workspace). Remaining baseline kept: SemanticReplaceEngine.cs::c=1 (the d.Name fallback scan) and NamedArgumentsEngine.cs::c=1

## GetMemberName: events and indexers - resolved (2026-11-08)

`GetMemberName`: events and indexers (2026-11-08) - `SyntaxTargetResolver.GetMemberName` returns null for Event and Indexer (SyntaxTargetResolver.cs ~430); handle both; done = an awaited test that an event and an indexer target resolve or return an actionable error - [doc](proposals/proposal_universal_symbol_resolver.md)

Evidence: 16deb019; MemberNameEventIndexerAnchorTests (events and the indexer, named "this", now resolve as insert anchors; ResolveInsertAnchorIndex, SortMembers tiebreak and GetContainerMembers now name them instead of null)

## Failure messages without a next step - resolved (2026-11-08)

Failure messages without a next step (2026-11-08) - per site, list the valid values or end with a `ToolCallHint.Next`: ListSolutionItems unknown kind (WorkspaceProjectManagementImpl.cs ~173), Generate unknown kind (CodeTransformTools.cs ~1345), ModifyModifier invalid modifier, ReplaceSnippet invalid action, ListAll invalid kind and the 2 LoadSolution messages (locate with `Get-NotFoundRecoveryReport.ps1 -AllErrors`), and a completed RunTest run with failing tests (WorkspaceBuildTestImpl.cs ~159, name the first failing test in a re-run call if the engine has it); done = one test per site asserting the suffix - [doc](references/reference_not_found_recovery_ladder.md)

Evidence: 8b9b4bc9 (ListSolutionItems unknown kind lists valid values; LoadSolution timeout range and load failures end with a next call; FailureMessageNextStepTests), fe0ce1c2 (RunTest failing run ends with a re-run next step; RunTestTests.SummarizeTestRun_FailedTests_EndsWithRerunNextStep, the row carries no project so the hint passes only filter). Stale: Generate unknown kind (CodeTransformTools ~1345 already lists valid values); ModifyModifier modifier, ReplaceSnippet action and ListAll kind are enum parameters rejected before the tool runs by ToolArgumentValidator, whose message already says "Valid values are: ..." and suggests the closest member (only unreachable "Unhandled action" fallbacks remain); RunTest rate-limit text already says what to do; RunTest ~334 and ~345 already end with ToolCallHint.Next

## Error codes follow cause: Step 4 leftovers - resolved (2026-11-08)

Error codes follow cause: Step 4 leftovers (2026-11-08) - fix the codes at DeleteFile missing file (WholeFileWriteTools.cs ~133, to NotFound), RetryFailedChanges "File not found." (WorkspaceTools.cs ~376, NotFound), InlineClass not-found (AdvancedRefactoringTools.cs ~319, NotFound) and SyncTypeAndFilename "already exists" (RefactoringStructuralImpl.cs ~1447, TargetIneligible), and split the 4 conflated engine "not found or" messages (AsyncOptimizationEngine ~141, LogicOptimizationEngine ~1192, MemberRefactoringEngine ~2291, ThreadSafetyEngine ~35); done = one test per code and no "not found or" text left - [doc](plans/plan_error_codes_follow_cause.md)

Evidence: d619b9b4, 1314b913 (4 engine splits + ErrorCodeFollowsCauseEngineTests), 9e210285 (DeleteFile NotFound), abc9b5b0 (InlineClass: engine returned an unconsumed "__error__" dictionary key, now throws NotFound/TargetIneligible; BatteryThirtyOneTests), 05ce8aaf (SyncTypeAndFilename TargetIneligible; SyncTypeAndFilenameTests). WorkspaceTools.cs ~376 was inside a block-commented dead ApplyDiffWithConfirmationCode copy: stale, nothing to fix

## Bare "Could not parse file." - resolved (2026-11-08)

Bare "Could not parse file." (2026-11-08) - `AdvancedStructuralEngine.cs` ~1154 throws it without the path; name the path like its siblings (AdvancedRefactoringEngine ~58 and ~240, StructuralRefinementEngine ~166); done = an awaited `Assert.ThrowsAsync` test asserts the path is in the message - [doc](proposals/proposal_result_status_and_code_on_the_wire.md)

Evidence: 56bb885d; IntroduceParameterObject_NullSyntaxRoot_ErrorNamesThePath (root==null unreachable from a fixture, so the test goes through the new public static RequireSyntaxRoot seam)

## Tool terminology: enums and migration-state rename - resolved (2026-11-08)

Tool terminology: enums and migration-state rename (2026-11-08) - type `WrapRange` `wrapper` and `ModifyEnum` `values` as enums, and rename `GetMigrationLedger`/`ResetMigrationLedger` to `GetAsyncMigrationState`/`ResetAsyncMigrationState` (descriptions, prompts, docs and generated tables follow); the rest of the backlog (Introduce, bare Generate) stays reference only; done = the generated schema shows the enum values and no old tool name remains in docs/generated or prompts - [doc](references/reference_tool_terminology_refinement.md)

Evidence: 9fe3f2d3 (WrapRange wrapper enum), 5bb484f2 (ModifyEnum values description per owner amended ruling; GetAsyncMigrationState/ResetAsyncMigrationState rename; docs/generated regenerated); Tests.Server 694 passed 0 failed, WrapRange/BlobIntegrity 23 passed, Tests.Asyncify 123 passed. Not done by design: ModifyEnum values stays a string.

## Tool-call hint static descriptions - resolved (2026-11-08)

Tool-call hint static descriptions (2026-11-08) - add the required parameters to the ~5 `// hint-ok` `[Description]` mentions (ToolParams.cs ~19 and ~24 incl. the Build/RunTest descriptions, GitTools.cs ~82 `hunkIds`); the lean budget (32000 Advanced / 30500 Basic, ~28117 used) now has room; done = `ClaudeLeanSchemaBudgetTests` and `ToolHintRatchetTests` green - [doc](proposals/closed/proposal_tool_hint_builder.md)

Evidence: 88b369e8; ClaudeLeanSchemaBudgetTests + ToolHintRatchetTests green. ToolParams consts keep the hint-ok marker (reworded): the ratchet scans consts, which must stay const for [Description]; the GitTools marker was removed. Advanced budget raised to 32500 (premise of ~28117 used was stale: 31964 before, 32298 after).

## Battery leak guard sweep - resolved (2026-11-08)

Battery leak guard sweep (2026-11-08) - add `WorkingDirectoryLeakGuard` + `[NonParallelizable]` to the remaining source-writing battery fixtures (about 20 Battery.Advanced files incl. Eleven/Twelve/Fourteen, TwentyFive to TwentyEight, ThirtyFive/ThirtySix; Tools.Basic BatteryTwenty has `[NonParallelizable]` but no guard) by implementer-sweep in slices; out of scope: the two on-disk RenameSymbol tests, optional Parts C/D and leaks outside Battery (issue doc); done = every source-writing battery file calls the guard and a full run leaves no leaked files - [doc](issues/closed/issue_battery_tests_leak_files.md)

Evidence: 17c2f43a, f1db6658, e47ac380, 9722c450, 876d9b08, d18683bb; guard + NonParallelizable on 84 Battery.Advanced fixtures (B18 pure SyntaxFactory without SetUp left alone) plus BatteryTwenty guard calls; Battery.Advanced 439/439, BatteryTwentyTests 82/82; BatteryTwentyTwo and BatteryFour not included (they write only to explicit temp paths, no cwd leak)

## Test factory rollout sweep - resolved (2026-11-08)

Test factory rollout sweep (2026-11-08) - replace the 15 `new PersistentWorkspaceManager(...)` test sites (Tests.Server 8 in 7 files, Tests.Tools.Basic 7 in 4 files incl. 4 in `ApplyDiffSizeGuardTests`) with `TestEngines.PersistentWorkspaceManager(logger, solutionPath: ...)` by implementer-sweep hand edits (owner choice 2026-11-08: `SemanticFindReplace` is not visible in the client, see the first P1 entry); done = Build green, `Search(mode: text)` for `new PersistentWorkspaceManager(` finds none outside Common and the factory, touched test classes pass - [proposal](proposals/proposal_semantic_find_replace_construction_initializers_and_skip_echo.md)

Evidence: 83f39ebe, 1c9e0e52; 15 sites in 11 files now use TestEngines.PersistentWorkspaceManager, text search finds no remaining construction, solution Build 0 errors, Tests.Server 68/68 and Tests.Tools.Basic 61/61 touched classes pass (4 ApplyDiffSizeGuardTests sites sit in a commented-out block and were rewritten as text only; 11 of 15 sites used an initializer, not 3)

## NewlineLiteralRatchetTests: exempt ContentHasher - resolved (2026-11-08)

NewlineLiteralRatchetTests: exempt ContentHasher (2026-11-08) - move `ContentHasher.ComputeHash` (a hash input, never output) from the baseline to `ExemptFiles` (26 to 25 keys); the rest of the baseline is accepted (it only affects returned preview text and the ratchet blocks growth); done = `NewlineLiteralRatchetTests` green - [doc](plans/closed/plan_eol_policy_and_write_chokepoint.md)

Evidence: 41385b2a; NewlineLiteralRatchetTests green (baseline 26 to 25 keys)

## Hidden-test-hit hints (symbol search with results) - resolved (2026-11-08)

Hidden-test-hit hints: `typesWithAttribute` and a `symbol` search with zero results now count and name hidden test hits (2026-11-07); `symbol` with some results still skips test projects (counting there means compiling them on every call, so only do it if timing allows). The `attributeUsages`/`hasAttribute`/broaden-on-empty gaps and `includeTests` for `implementorsOf`/`objectCreations`/`extensionsFor`/`methodsByReturnType` are fixed (2026-11-05) - [doc](plans/closed/plan_search_text_scan_all_projects_and_recovery_hints.md)

Evidence: Owner ruling 2026-11-08 (todo punchlist): keep the current status text for a symbol search with results ("N test project(s) were excluded ... pass includeTests: true"); naming hits per project would cost an extra scan. Zero-result paths already name hidden hits.

## Build-isolation follow-ups (prod-instances launcher) - resolved (2026-11-08)

Build-isolation follow-ups (2026-10-23) - flip the prod-instances launcher on for live windows (env `ROSLYNSENTINEL_INSTANCES_ROOT` in `C:\Users\Administrator\.mcp.json`, startup timeout above 60 s) and check the first cold build (item 19(c) test-instance job object done 2026-11-05: `KillOnCloseJob`, live-checked - `taskkill /F` on test instance A killed its child instance B, no `[job]` warning) - [doc](plans/closed/plan_build_isolation_prod_instances_and_test_servers.md)

Evidence: ROSLYNSENTINEL_INSTANCES_ROOT is set in both server blocks of .mcp.json; the live server runs from RoslynSentinelInstances\builds\1f1740a3 (McpServerStatus 2026-11-08); job object done 2026-11-05; todo review 2026-11-08

## Whitespace initiative follow-ups (Asyncify write-refusal fall-through, InlineMethod) - resolved (2026-11-08)

Whitespace initiative follow-ups (2026-10-19; C1-C11 done and the family deleted in D1, see CLOSED.md): the `using static RoslynFormattingHelper` imports are gone (47 sites qualified 2026-11-05, see CLOSED.md); async leftovers (the relative-path Asyncify fixtures were made absolute 2026-10-19; `MigrationScanResultTests.T3` stays under the 15 KB inline threshold only because its fixture root is a short drive-root folder, so it is sensitive to path length): `ApplyProposedChangesAsync` results are now checked in `AsyncBatchEngine` (uplift, propagate-CT; the uplift flag write is pinned by `RunUpliftBatch_ValidationFails_FlagWrite{Refused,Succeeds}_*`, the propagate flag write by `PropagateCtBatch_ValidationFails_FlagWriteRefused_*`), but the original 7 bare calls in `AsyncifyTools.cs` are now all checked (2026-10-21: ClearAsyncMigrationCandidateFlags and the handler extract phase; the 5 cleanup/catch-path writes in `RunHandlerConvertPhaseAsync` append "cleanup write refused: ..." to the item `Reason` and the `FailureDetail` without changing the outcome; `T22_Asyncify_HandlerConvert_StaleFlagStripWriteRefused_ReasonCarriesCleanupNote` pins the already-async branch via the operation blob, the generic-catch handler `FailureDetail` branch is pinned by `T23_Asyncify_HandlerConvert_NonVoidHandler_CountsAsFailedWithFailureDetail` and a refused handler write by `T24`/`T25` 2026-11-07; `T25` proved Phase 3b counted a ledger-refused write (`IsError` with a null `ValidationResult`) as Succeeded, now fixed, while the same `IsError && ValidationResult != null` fall-through at the flag/bridge sites `applyResult1126`, `1223`, `1317`, `1421` and `3a` is still open, `// TODO` in `AsyncifyTools.cs`). Defect noticed, not fixed (the other four from this list were fixed 2026-10-19): `InlineMethod` (parameter substitution and precedence parentheses fixed 2026-10-21, a same-name overload or same-named method in another type of the defining file is now refused 2026-10-22, a call site where the inlined names would bind differently or be inaccessible, or an instance-state template called on another instance, is refused 2026-10-22, see CLOSED.md; call sites in another project, the needs-a-using case and the arrow-body and field-initializer speculative-binding fallbacks are pinned by the `BUG_InlineMethod_*` tests added 2026-11-07). - [doc](proposals/proposal_inline_method_redesign.md) - [doc](proposals/closed/proposal_enforce_normalize_whole_subtree_whitespace_rule.md)

Evidence: a98f89f7 fixed sites 1126/1223/1317/1421 (tests T27-T30); site 3a treats any IsError as a failure (AsyncifyTools.cs ~3125); the BUG_InlineMethod_* tests pin fixed or refused behaviour, not open gaps; the trivia backlog moved to its own TODO line (todo review 2026-11-08)

## Wire result marshaller - resolved (2026-11-08)

Wire result marshaller follow-ups (plan IMPLEMENTED 2026-11-07, all steps done): (1) the marshaller composing the echo and stamps so `EchoReserveChars` can go - build only if a "Result marshaller miss" is seen - [proposal](proposals/proposal_marshaller_owns_echo_and_stamps.md); (2) `ChangeSignature` cannot edit record primary-constructor parameters (TOOL-GAP seen removing `ChangedContentResultId`, 52 named-argument sites; wanted: rewrite the record parameter list and update named/positional `new T(...)` and `with` call sites); (3) the plan and the two superseded docs still need moving to `closed/` (docs reorganization plan); (4) `SemanticFindReplace` `replaceConstruction` apply for `new PersistentWorkspaceManager(...)` -> `TestEngines.PersistentWorkspaceManager` factory (preview: 8 sites in Tests.Server, 11 solution-wide; check the `using` after apply) - [plan](plans/closed/plan_wire_result_marshaller.md)

Evidence: plan status IMPLEMENTED 2026-11-07, Steps 0-11 done; 9230e2fe (Closes: plan_wire_result_marshaller); todo review 2026-11-08

## Parse-AgentLog.ps1 returns 0 turns - resolved (2026-11-07)

`Parse-AgentLog.ps1` returns 0 turns on current logs (2026-11-07) - its turn regex needs an em-dash but logs use " - ", and its category filter expects `...Tests.ModelEval.AgentLoop...` while logs say `RoslynSentinel.Common.AgentLoop.ModelAgentRunner`; a patched copy at `C:\tmp\parsefix\Parse-AgentLog-patched.ps1` parses turns but its per-tool grouping comes out blank; also the eval script archives each run folder into a nested duplicate of the same name, which doubles what the parser sees

Evidence: scripts/Parse-AgentLog.ps1 parses 105 runs / 1689 turns on ModelTestingResults/113/Model_FixesWholeFileRewriteBug_MinimalGuidance with per-tool grouping (pwsh 7.5 and 5.1); modeleval archive copy fixed; fac89fdd

## Edit attribution ledger for parallel subagents - resolved (2026-11-07)

Edit attribution ledger for parallel subagents (2026-11-05, approved) - per-server record of which agent wrote each file, same-file conflict refusal, fixed per-process operating mode (`--operating-mode`); identity injected by a PreToolUse hook - [plan](plans/closed/plan_edit_attribution_ledger.md)

Evidence: Steps 0-11 done. On 2026-11-07 every running server was at b6ccd5e5 or newer and the hook helper was republished. Its output carried `_sessionId` when run by hand, and a test instance with hand-passed `_agentId` and `_sessionId` gave the right note for another session's `main`, the caller's own write, a subagent and a name that never existed. Not run across two real windows; the Git note is covered by tests only.

## Model tool-choice gap: ApplyDiff used instead of ChangeAccessibility - resolved (2026-11-07)

Model tool-choice gap: `ApplyDiff` used instead of `ChangeAccessibility` for `ReplaceBlockFormatted`, 67.5% of all ApplyDiff failures (2026-09-05) - lever 3 done 2026-11-05 (the CS0122 hint now names ChangeAccessibility); levers 1-2 (fixture prompt, `ChangeAccessibility` description) untested, re-run the model-eval batch to measure before pulling them - [doc](evals/closed/eval_replaceblockformatted_accessibility_cost_2026_09_05.md)

Evidence: Rerun 2026-11-07, 10 MinimalGuidance runs on unsloth/qwen3.5-9b: ApplyDiff is no longer in the surface, ChangeAccessibility called in 7 of 10 runs, and in both runs hitting CS0122 the hint led to it on the next turn. Levers 1-2 not pulled; numbers appended to the doc.

## MoveMember keep modes: remaining gaps - resolved (2026-11-07)

MoveMember keep modes: remaining gaps (2026-11-05; generic methods DONE per owner ruling D7: forwarder mirrors type parameters and constraints and passes explicit type arguments, tests in MoveMemberSuccessTests/MoveMemberForwarderTests) - keep modes on extension methods stay refused by design (`TargetIneligible`) until a use case appears, and a plain move is refused only when a receiver-style call `"a".Foo(1)` exists; a private moved method keeps a forwarder to a now-inaccessible member (CS0122, caught by the compile gate, no eligibility refusal yet); a generic containing type (`class Foo<T>`) gets no refusal, the dry-run compile gate catches a moved body that uses the containing `T` - [doc](proposals/closed/proposal_movemember_keep_delegator_and_same_class_calls.md)

Evidence: RequireKeepModeEligible refuses private and protected methods in keep modes (forwarder would be CS0122) and RequireNoContainingTypeParameters refuses a member using the source class type parameter unless the target declares the same name; MoveMemberRefusalTests +4, MoveMember tests 75/75 Tools.Advanced, 39/39 Basic, 112/112 Battery.Basic. Extension methods stay refused by design.

## ExtractInterface dropped signature comments silently - resolved (2026-11-07)

ExtractInterface still drops comments inside signatures and cannot warn about it (2026-10-21) - member doc comments are kept now; an inline comment in a parameter list is silently lost; a warnings field would need a new result type - [doc](proposals/closed/proposal_enforce_normalize_whole_subtree_whitespace_rule.md)

Evidence: ExtractInterfaceAsync now adds one warning per member with a comment in its signature, surfaced as WarningDetails by ExtractMembersTool; ExtractInterfaceNewRootTests 11/11. Stripping stays (preserving a // comment in a parameter list would need multi-line interface signatures). Not covered: comments inside a property accessor list, which is rebuilt rather than stripped.

## SubAgent child Build reported thousands of false CS0246 errors - resolved (2026-11-07)

SubAgent child `Build` reports thousands of CS0246 errors (2026-11-07) - in the child worktree `Build(quickBuild)` returned 63116 errors because the test projects have no restored packages, so a model that builds there sees a failure it did not cause; restore in the worktree before the model runs or scope the child build to the production projects

Evidence: SubAgentChildServerLauncher.RestoreSolutionAsync (9718feab) restores the worktree solution before the child loads it. Live check 2026-11-07 on 192.168.1.113 with unsloth/qwen3.5-9b: child Build(quickBuild) Succeeded, whole run 57 s including the restore; transcript under RoslynSentinel-TestRuns/SubAgent/20261107-074448-514-abbddd64.

## SyncInterfaceToImplementation same-file path re-spaced irregular members - resolved (2026-11-07)

`SyncInterfaceToImplementation` same-file path goes through `ReplaceNodeAndFormatReplacementAsync`, which annotates the whole interface node, so irregular existing members are re-spaced (`int  A( ) ;` becomes `int A();`) - pinned 2026-10-21 by `AdvancedRefactoringNormalizeCharacterizationTests.SyncInterface_SameFile_RespacesIrregularMembers_Pinned`, fix (annotate only the added members) deliberately deferred 2026-10-21 (shared formatting code, cosmetic gain; revisit on a diff-noise report); the cross-file defect is fixed (CLOSED.md)

Evidence: Stale entry: already fixed in 13899fc2 (2026-10-22). AdvancedRefactoringEngine.SyncInterfaceToImplementationAsync annotates only the new members (comment at line 359); the pin was renamed and flipped to AdvancedRefactoringNormalizeCharacterizationTests.SyncInterface_SameFile_KeepsIrregularMembers.

## SubAgent returned an empty output when the answer was in reasoning - resolved (2026-11-07)

SubAgent returns an empty `output` when the model puts its final answer in reasoning (2026-11-07) - a SubAgent child run (qwen3.5-9b-coder) converged but `Content` was null and the answer sat in `ReasoningContent` (transcript turn 4), so the tool returned `output: ""`; fall back to the last reasoning text or report that the final message was empty (`ModelAgentRunner` / SubAgent result mapping, untraced)

Evidence: AgentTranscript.FinalMessage falls back from Content to ReasoningContent on the last turn; SubAgent adds a Caution finding when Output is reasoning or empty; SubAgentEvalResult and PlanStepRunner use the same helper. AgentTranscriptFinalMessageTests 6/6. No live child run yet.

## SessionHalted false positive from a timestamp-only touch of a file with no baseline - resolved (2026-11-07)

`SessionHalted` external-drift latch: false positive from a timestamp-only touch of a file with no recorded baseline (2026-09-15) - the message now self-reports scope (`DriftMessages.DriftHaltMessage`) and a content-hash gate covers files that have a baseline (`PersistentWorkspaceManager.cs:908-913`); 2026-10-20: the no-baseline path skips a Changed event when the document's loaded text equals disk (`IsTrackedDocumentUnchangedOnDisk`), project/solution files are hashed at load, and a folded document gets a baseline (`RecordFoldedDocumentBaseline`); 2026-10-21: a loaded `.csproj` edit now takes the full-solution reload (the per-project `OpenProjectAsync` branch always threw "already part of the workspace" and is deleted) and that reload re-records project/solution hashes (`RecordStructuralFileHashes`), pinned by `ExternalTouch_ProjectFileAfterDebounceReload_IsNotFlaggedAsDriftAsync`; 2026-11-05: `ExternalEdit_FoldedDocument_GetsBaselineHashThenTouchIgnoredAndEditFlaggedAsync` now also pins that the folded document holds recoverable text equal to the folded content (the case where Roslyn releases that text before a real edit cannot be forced deterministically, recorded in the test comment); the `.slnx` fixture tests were added 2026-10-21 (touch not flagged; edit flagged, re-baselined, later touch not flagged); failed reloads are now a sticky stale record that refuses source writes (the remaining visibility gaps are in the reload-failure TODO entry) - [doc](plans/closed/plan_session_halt_recovery_and_git_gaps.md)

Evidence: OnFileSystemChanged returns early when IsTrackedDocumentUnchangedOnDisk says the loaded text equals disk, and folded documents get a baseline (RecordFoldedDocumentBaseline); pinned by five CreateFileDeleteFileTests cases. Paths that still flag are deliberate (every doubt returns false): text not materialized, file locked or unreadable, non-document files, Created/Renamed/Deleted events. Partial-acknowledge policy and per-session halt granularity stay in plans/closed/plan_session_halt_recovery_and_git_gaps.md.

## MoveMember private-state TOOL-GAP - resolved (2026-11-07)

MoveMember private-state TOOL-GAP, mostly done (2026-10-17) - `fieldMap`, the ctor-assigned-field guard, `oldMember`/`forwarderReceiver`, same-class call rewrite and string-for-object coercion shipped (2026-10-18); a client-cached stale schema is only answered by the new hint. The mid-session toolset visibility gap is tracked in the P1 stale tool list entry. The class docs on WorkspaceTools/WorkspaceReadNavigationTools were verified current and need no change - [doc](proposals/closed/proposal_movemember_keep_delegator_and_same_class_calls.md)

Evidence: proposals/closed/proposal_movemember_keep_delegator_and_same_class_calls.md status IMPLEMENTED 2026-10-18 (slices 1-8), generic methods added later under D7. Remaining keep-mode gaps stay in the TODO.md "MoveMember keep modes" entry and client-side visibility in the stale tool list entry.

## MoveMember collateral-change tripwire leftovers - resolved (2026-11-07)

MoveMember collateral-change tripwire leftovers (2026-10-19) - only by-design gaps remain: the new-class file has no pre-image so is unchecked, and the compile gate skips a new file whose path maps to no project (`SolutionProjectLocator.FindContainingProject`); extending the tripwire to other tools is deferred (plan closed: [doc](plans/closed/plan_movemember_collateral_change_tripwire.md)); the dry run now returns `editSpans` (done 2026-10-19); see the collateral item in [issues/issue_movemember_open_followups.md](issues/issue_movemember_open_followups.md)

Evidence: Only by-design gaps remain: issues/issue_movemember_open_followups.md collateral item records that the new-class file has no pre-image and that a new file mapping to no project skips the compile gate. Extending the tripwire to other tools stays a deferral recorded in plans/closed/plan_movemember_collateral_change_tripwire.md (lines 85, 104).

## claude-lean could not write a new file in one call - resolved (2026-11-07)

Was: an implementer building a 174-line file seeded an empty class with `CreateFile`, then `ReplaceSnippet` refused the fill (over the size limit), its error advice offered `Member(replace)` for content holding several members, and `WriteFile`/`ChangeSignature` were on demand ([plan](plans/closed/plan_claude_lean_core_write_tools.md)).
Evidence: `CreateFile(content)` 25be5c3e; shape-aware oversize advice 046deb59; `--hide-tools` (the SubAgent child hides `WriteFile`) abdf8774; `WriteFile` and `ChangeSignature` always-on in claude-lean af0e830f (21 core tools). Live check 2026-11-07: a 6793-char `CreateFile(content)` landed in one call; a SubAgent child (qwen3.5-9b-coder) listed 20 tools without `WriteFile` and created its file in one `CreateFile(content)` call. ModelEval fixture A at host 113: 3/3 at 563f5ead, 3/3 at 046deb59, 2/3 at af0e830f; one 0/3 run in a dirty working tree is put down to another session's uncommitted edits (hypothesis). Not run: the Chain7 AFTER-only eval (weak baseline).

## Malformed `.csproj` reload was silent - resolved (2026-11-06)

Was: a syntax-broken `.csproj` reloaded with `workspaceStale: false`, `projectCount` unchanged and the project holding zero documents, because the reload-failure record only fired when the load threw, not when MSBuildWorkspace reported a failed project as a diagnostic ([doc](proposals/proposal_workspace_reload_failure_visibility.md)).
Evidence: `ProjectLoadFailureCollector` (`Common/WorkspaceReloadFailure.cs`) and `PersistentWorkspaceManager.cs`, W22 commit `10179fa8f7cd2aef71630cc1f4549f38de22b654`. Live check on 2026-11-06 at `facc36f9`: `workspaceStale: true` with `reloadFailure` about 4.7 s after the bad write, cleared on its own after the repair. Left as code TODOs: the post-write reload does not re-baseline after reverting a broken project; the collector matches on message text.

## `LoadSolution` unrestored-project hint looped - resolved (2026-11-06)

Was: `BuildUnrestoredHint` flagged projects whose `obj/project.assets.json` was older than the `.csproj`; a no-op restore does not rewrite assets.json, so the advice repeated forever.
Evidence: `FindUnrestoredProjects` compares restore inputs with `project.assets.json` and does not repeat advice, W22 commit `10179fa8f7cd2aef71630cc1f4549f38de22b654`. Live check on 2026-11-06: hint on a deleted `obj`, its advice worked, gone after restore. A project still unrestored on a repeat load gets no second hint, by design of the fix.

## Dry runs returned the full changed file by default - resolved (2026-11-06)

Was: `MoveMember(dryRun: true)` returned `changedContent` for a whole 3385-line file (190 KB), and `MoveType(dryRun, returnDiff: true)` returned both the diff and the full file.
Evidence: `AppliedChangeSummary` dry runs are compact, W22 commit `10179fa8f7cd2aef71630cc1f4549f38de22b654`. Live check on 2026-11-06: `MoveMember` and `ExtractMembers` dry runs return `lineChanges` and a note with no diff unless `returnDiff` is true. `Member` add dry runs still return a diff by default.

## Server-side telemetry for tool call counts and error rates - built per owner ruling D5 (2026-11-05)

Was: "Server-side telemetry/metrics for tool call counts and error rates (2026-09-05) - idea, not implemented; owner decision pending on exposure and persistence" ([idea](ideas/closed/idea_server_telemetry.md)).
Evidence: `ToolTelemetry` singleton (Common) updated by one call-tool filter (`ToolTelemetryRecorder`, registered 2nd, right after Echo, so it wraps ToolError and both breakers); exposed as `toolTelemetry` on `McpServerStatus`; `ToolTelemetryFlushService` writes `server-telemetry_<instanceId>.json` in place into explicit instance folders every 60 s when dirty and on shutdown; `roslynsentinel-mcp-launch.ps1` copies it to `<root>\telemetry\` before sweeping a stale instance; guidance-adherence counters (issued/followed/succeeded/ignored) via `ToolCallHint`; `scripts/Get-TelemetryRollup.ps1`. Tests: `ToolTelemetryTests`, `ToolTelemetryFlusherTests`, `ToolGuidanceTrackingTests`, `ToolTelemetryFilterOrderTests` (pins the filter order); `RoslynSentinel.Tests.Server` 617 passed, 0 failed, 9 skipped; `scripts/Test-TelemetryRollup.ps1` 109 checks on PS 5.1 and 7; Build 0 errors. Doc: [reference_server_telemetry.md](references/reference_server_telemetry.md). Live check 2026-11-06: the status field works, the launcher sweep copied a file to `telemetry\`, and at `4f511a8c` the `StopServer` flush wrote the file with the `McpServerControl` row (it did not before W24; the flush now runs on `ProcessExit`).

## `SyntaxTargetResolver` extraction follow-ups - closed by owner rulings (2026-11-05)

Was: "RenameSymbol cannot merge into an existing signature (design: a merge mode retargeting callers to the existing member; owner decision); `Describe*` formatters unification; `Member(remove)` refusal list size; keyword-resolution symptom" ([proposal](proposals/closed/proposal_syntax_target_resolver_extraction.md)).
Evidence: owner ruling D6 - no RenameSymbol merge mode; a new name colliding with an existing member signature stays a refusal, pinned by `RenameSymbolTests.RenameSymbol_NewNameCollidesWithExistingMemberSignature_IsRefusedAndWritesNothing` (CS0111 plus the "collides with an existing declaration" hint). The three `Describe*` candidate formatters in `SymbolNavigationEngine.cs` stay separate and now carry cross-referencing XML docs (inputs, caps, wording, when to use which). Owner ruling D9 - `MemberRemoveTests.RemoveMember_FifteenHundredCallers_RefusalStaysBounded` and `RemoveMember_OneMethodWithFifteenHundredCalls_RefusalStaysBounded` pin the old 425 KB "1006 caller(s)" report (measured refusal ~2.6 KB / ~2.4 KB for 1500 callers, 10 listed). The keyword-resolution symptom did not reproduce (name-directed `SnippetSymbolLocator` overload). Build 0 errors; `RoslynSentinel.Tests.Tools.Advanced` 558/558 pass.

## Read-tool metadata envelope for other tools - closed by owner decision (2026-11-05)

Was: "Read-tool metadata envelope (`isComplete`/truncation flag) for the read tools other than `ReadFile`/`GetMethodSource`/`GetFileOutline` ... owner decision pending on the `GetMethodSource` not-found contract and any other tool."
Evidence: owner ruling D4 (decisions_autonomous_run_2026_11_05.md "Owner rulings"): no further tools get `ReadEnvelope` (Search/ListAll already report `hasMoreData`/`totalRecords`), and `GetMethodSource` not-found stays an `isError` `MethodNotFound` result with candidates; the old spec's `MethodFound=false` success shape is rejected because it would hide misses from `isError`-based handling and telemetry.

## `MoveType` could not lift a nested type to top level - resolved (2026-11-05)

`MoveType(destination: ownFile)` on a nested type now rewrites the qualified `Outer.Nested` references (member access, qualified names, crefs, fully qualified forms) solution-wide in the same atomic change, via `SymbolFinder` and the semantic model (`NestedTypeReferenceLifter`, called from `BasicRefactoringEngine.MoveTypeToFileAsync`), and adds the namespace using where needed. Known limits: references through a derived type, `global::`-qualified names and generic containing types are not rewritten; a private/protected nested type is not widened.
Evidence: `MoveTypeToFileTests` (multi-file CS0426 fixture + no-outside-references case) pass; Build 0 errors.

## `MoveMember` did not carry needed usings to the target file - resolved (2026-11-05)

`MoveMemberUsings.BuildMissingUsingsEdit` adds the plain `using` directives the moved code needs (found semantically; carried only when the source file has them and the target lacks them) to the target document's edits on the existing-class, base-type and instance-to-existing-class routes. The new-class routes already copied all usings.
Evidence: `RoslynSentinel.Tests.Basic/MoveMemberCarriesUsingsTests.cs` (9 tests); 116 related Battery.Basic MoveMember/instance-move tests pass; Build 0 errors.
## `using static RoslynFormattingHelper` imports in five Advanced engines - resolved (2026-11-05)

The 47 unqualified helper calls in AdvancedStructural/AsyncOptimization/CodeStyle/LogicOptimization/Modernization engines are now `RoslynFormattingHelper.X(...)`, and the imports plus their "deliberate exception" comments are removed. Done with per-file `ReplaceSnippet` batches (two sweep dispatches): `SemanticFindReplace` has no operation that qualifies static-import calls (only invertBoolean, replaceConstruction, removeNullForgiving).
Evidence: `Search` for `using static .*RoslynFormattingHelper` returns 0; Build 0 errors; full solution run 6605 tests, 0 failed.

## `ChangeSignature` and `GetCallGraph` refused an ambiguous name but could not narrow it - resolved (2026-11-05)

Both tools now take `contextSnippet` (plus `lineBefore`/`lineAfter`, shared `ToolParams` descriptions). `GetCallGraph` resolves overloads through `ResolveCallGraphMethod` (no first-overload pick, `// TODO overloads` removed); `NameTargetLookup.RequireSingle` gained an optional `retryCall` so the Ambiguous hint is a valid `ToolCallHint.Call` naming the real parameter. Other `RequireSingle` callers keep the old wording. Live check after restart still pending.
Evidence: `RoslynSentinel.Tests.Tools.Advanced/AmbiguousNameTargetToolTests.cs` (new ChangeSignature and GetCallGraph cases); full solution run 6604 tests, 0 failed; Build 0 errors.

## `Member(addMember)` flattening the continuation indent of expression-bodied methods - not reproducible (2026-11-05)

A CRLF fixture with an inserted two-line `=>` method (`AddMemberAsync` and `InsertMemberAfterAsync`) keeps the 8-space continuation and leaves siblings unchanged. Untested: LF files, tab indents, a caller body indent that differs. Reopen with the exact before/after text if it recurs.
Evidence: `RoslynSentinel.Tests.Tools.Basic/MemberAddExpressionBodyIndentTests.cs` (two passing tests); [finding](findings/closed/finding_member_add_member_flattens_expression_body_continuation_indent.md).

## `Member` dispatcher was a 317-line method - resolved (2026-11-05)

`RefactoringStructuralImpl.Member` is now a 54-line switch over private `MemberViewAsync`, `MemberReplaceAsync`, `MemberRemoveAsync`, `MemberAddTopLevelTypeAsync`, `MemberAddEnumMemberAsync` and `MemberAddToContainerAsync` (bodies moved verbatim), so `GetMethodSource` no longer offloads it. Also: the `Member(remove)` refusal now lists at most 10 callers and 10 implementations with a "(+N more)" marker.
Evidence: `RoslynSentinel.Tools.Basic/RefactoringStructuralImpl.cs`, `RoslynSentinel.Tests.Tools.Advanced/MemberRemoveTests.cs` (`RemoveMember_ManyCallers_RefusalListsAtMostTenAndMarksTheRest`); 257 `Member` tests in Tests.Basic pass.

## SubAgent tools did not wait for the solution load; embedded `BuildVerification` was not projected - resolved (2026-11-05)

`SubAgent` / `SubAgentEval` now call `SubAgentModelRun.AwaitSolutionLoadAsync` (same bounded `SolutionLoadWait.DefaultTimeout` wait as `GetCurrentSolutionAsync`; `SolutionLoadTimeout` error if still loading) before reading `SolutionPath`. `GetDiagnostics` (verify != noBuild) projects its embedded `BuildVerification` through `BuildResultProjector` with the dependency graph and offloads full diagnostics like `Build`; `GetWorkspaceHealth` projects with cap 20 and no graph (`// TODO` for graph + offload).
Evidence: `RoslynSentinel.Tools.Advanced/SubAgentModelRun.cs` (`AwaitSolutionLoadAsync`), `RoslynSentinel.Tools.Basic/WorkspaceBuildTestImpl.cs` (`GetDiagnostics`), `RoslynSentinel.Tools.Basic/WorkspaceHealthMiscImpl.cs`, `RoslynSentinel.Tests.Tools.Advanced/SubAgentModelRunTests.cs` (no-wait paths only; the Loading/timeout path is untested, `// TODO` in file), no test for the projected `BuildVerification` (no failing-build fixture).

## Snippet wrong-node-kind leftovers (hover-info fallback) - resolved (2026-11-05)

`SymbolNavigationEngine.GetSymbolInfoAsync` now words "snippet matched but no symbol there" with `SnippetNodeKindError.Describe` (same helper as the other sites); the old raw "No symbol found at snippet" text remains only as the fallback when the syntax root is unavailable.
Evidence: `RoslynSentinel.Tests.Battery.Advanced/BatteryTwentyFiveTests.cs` (`GetSymbolInfoAsync_SnippetMatchesKeywordOnly_ErrorNamesNodeKindAndSaysNoSymbol`).

## `Search` / `FindReferences` failures and zero results lacked a next step - resolved (2026-11-05)

`Search` "query is required for mode" now ends with a ready `Search(mode, query)` example, and the fileGlob-matched-nothing warning ends with a rerun-without-fileGlob call and a project-rooted glob example (the 297 historic InvalidArgument events were mostly that glob case, now a warning). `FindReferences` zero-result status messages (callers, implementations, all) now state the scope searched (tests included or not) and a `Search(mode: text, query: <symbol>)` call. The rest of the "Failure messages without a next step" entry stays open in TODO.md.
Evidence: `RoslynSentinel.Tests.Tools.Basic/SearchModeTests.cs`, `SearchSolutionTextRecoveryHintTests.cs`, `FindReferencesIncludeTestsTests.cs` (`Callers_SymbolWithNoCallers_StatusMessageExplainsScopeAndOffersSearch`).

## `FindReferences` failures lacked a ready-to-run next call - resolved (2026-11-05)

Snippet-miss and name-miss messages from `FindCallersAsync` / `FindImplementationsForMemberAsync` (the `FindReferences` engine path) now end with a `ToolCallHint` `Next: FindReferences(...)` call using the best candidate's filePath plus verbatim declaration line (a type gets filePath only). The file-pinned case wraps the `SnippetSymbolLocator` snippet-miss exception and appends the call; the Did-you-mean list ranks exact-name matches first, then non-test types, non-test members, then test code (`RankCandidate`). Re-measure with `scripts/Get-NotFoundRecoveryReport.ps1 -Tool FindReferences` after the next restart.
Evidence: `RoslynSentinel.Tests.Advanced/BugFixTests.cs` (`*_EndsWithFindReferencesNextCall` x5, `FindCallersAsync_DidYouMean_RanksTypeAheadOfSameNamedTestMethod`), `FirstMatchRatchetTests` baseline entry for `BuildFindReferencesNextCallForFile`.

## File-not-found messages checked loaded documents only - resolved (2026-11-05)

The three copies (`WorkspaceReadNavigationImpl`, `WorkspaceFileEditImpl`, `DocumentLookupResult.Describe`) now call one helper, `RoslynSentinel.Common/FileNotFoundMessage.Build`. It reports a directory passed as a file, a `.csproj`/`.sln`/`.slnx` passed as a source file, and a file that exists on disk outside the loaded solution (naming the nearest `.sln`/`.slnx`, else `.csproj`, as a `LoadSolution(...)` call when callable), before the closest-path and no-match wording.
Evidence: `RoslynSentinel.Tests.Tools.Basic/FileNotFoundMessageTests.cs` (12 tests, one per branch), `CallableToolHintTests` and `ToolHintRatchetTests` pass.
## `RenameSymbol` could not rename a namespace - resolved (2026-11-05)

Roslyn's Renamer already rewrote namespace declarations, usings and qualified names across files and projects; the gaps were an accepted dotted `newName` (wrong rewrite) and a null updated handle. Now `docCommentId` `N:Ns.Name` with `newName` = the new last segment works; a dotted or non-identifier `newName` and the global namespace are refused with an actionable error; the updated handle is `N:<parent>.<newName>`. Follow-ups (Search(namespace) docCommentId, noisy residualMentions) are in TODO.md.
Evidence: `RoslynSentinel.Tests.Tools.Advanced/RenameNamespaceTests.cs` (5 tests, Lib + App fixture, namespace in 3+3 files), claude-lean schema budget tests pass.

## `CreateProject` drifted its own files and halted the session - resolved (2026-11-05)

`CreateProjectAsync` now calls the new `IWorkspaceHealthReporter.RegisterOwnWrites(paths)` (csproj, solution file(s), every non-bin/obj file under the project dir) after the child process and the EOL pass: it records content-hash baselines (BOM for `.cs`) and clears those paths from the drift list; unrelated drift stays. A non-zero child exit now throws `ToolInvalidArgumentException` (a `$LASTEXITCODE` guard between `dotnet new` and `dotnet sln add` makes a failed `dotnet new` visible). Live check still open: whether the new project becomes visible to Roslyn without `LoadSolution` (the hash-match path no longer arms the debounce reload; events during the child run still do).
Evidence: `RoslynSentinel.Tests.Tools.Basic/CreateProjectOwnWritesTests.cs` (3 tests: no halt after csproj write + template delete, unrelated drift still flagged, invalid template throws).

## Record-parameter gaps after the locator fix - resolved (2026-11-05)

FindImplementationsForMemberAsync and DescribeNameOnlyCandidates now handle positional record parameters (FindPositionalRecordParameters helper; no-snippet filePath lookup falls back to the synthesized property; snippet-miss message lists the parameter). The // TODO in SnippetSymbolLocator is removed. Finding: [finding](findings/closed/finding_snippet_locator_misses_record_positional_parameters.md).
Evidence: tests FindImplementationsForMemberAsync_PositionalRecordParameter_* and DescribeNameOnlyCandidates_PositionalRecordParameter_ListsParameterLine in RoslynSentinel.Tests.Advanced/BugFixTests.cs; full-solution RunTest 6556 total, 0 failed.

## `Build(fullBuild)` ignored `scope` - resolved (2026-11-05)

`RunFullBuildAsync` now takes `scope`/`scopeName`: project scope runs `dotnet build <project.csproj>`, file scope builds the containing project, unknown names return `BuildNotRun` with a `ListAll` hint, `ProjectsCompiled` lists the project plus its references; solution scope unchanged. The "scope was ignored" StatusMessage warning and the description text were removed. Evidence: `BuildScopeFullBuildTests` (6 tests, two independent Good/Bad projects); design [proposal](proposals/closed/proposal_build_full_build_ignores_project_scope.md) Option 1. Live check after server restart pending.

## `RunTest` teardown-failure entries: parser tests against real output - resolved (2026-11-05)

- `TestRunEngine.ParseFixtureTearDownFailures` entries are prepended (2026-10-22); golden-file parser tests over real `dotnet test -v quiet` output (`Resources/Golden/dotnet-test-teardown.txt`: ordinary fixture and `[SetUpFixture]`) landed 2026-11-02. The hand-written `ParseFixtureTearDownFailures_OrdinaryFixtureOneTimeTearDown_ReturnsOneEntry` was redundant with `..._RealDotnetTestOutput_OrdinaryFixtureCarriesTeardownMessage` (same prefix, message, ExampleRef, count assertions) and was deleted 2026-11-05. Known quirk kept: a SetUpFixture message can pick up the preceding "One or more child tests had errors" line. The aggregate `RunAsync` path end to end is deliberately untested (prepend tests cover the merge).
- Evidence: `TestRunEngineLockDetectionTests.cs` outline; Build 0 errors; full solution RunTest 0 failures (2026-11-05).

## Wrap the 9 unwrapped `[McpServerTool]` returns in `SentinelCallToolResult` - resolved (2026-11-05)

- McpServerStatus, GenerateClassesFromJson, GenerateHttpClient, GenerateDefaultConfigJson, InterpolateStringSafe, DescribeAdvancedToolOptions, ProjectDoc, ExternalFileDrift and McpServerControl now return the wrapper. Commit 295c2227; full solution run 6542 tests, 0 failed. Live check after restart: unconfirmed `StopServer` refused (`ConfirmationRequired`), `ExternalFileDrift(Status)` and `McpServerControl(ListTestInstances)` return `successData`. Wire shapes moved under `successData`/`errorData`. Open code TODOs: ProjectDoc missing-file read reports `Exception` not `NotFound`; legacy string wrappers `AcknowledgeDrift`/`ControlServer` removable once their direct-call tests move. Decisions: `decisions_autonomous_run_2026_11_05.md`.

## RenameSymbol namespace follow-ups: residualMentions summary and Search namespace docCommentId - resolved (2026-11-05)

Owner ruling D2. A namespace rename of N:RoslynSentinel.Engines.Basic returned 1363 residual hits (~340 KB). Now the scan matches the full old qualified name for namespaces (dotted-token boundary: Basic.Sub matches, BasicX and Other.Basic do not), scans .csproj/.props/.targets/.json/.md/.ps1/.slnx/.sln too (skipping bin, obj, .git, .roslynsentinel, Worktree, generated files), buckets hits (code, comment, string, pathLike, nonSource) and the tool returns only a summary (`residualMentions` = total, byBucket, topFiles max 10, examples max 5 per bucket, details = one ready-to-run GetLargeResult hint per bucket). `Search(mode: namespace)` rows carry `docCommentId` `N:Full.Name`. Cross-segment moves (D2c) stay rejected.
Evidence: ResidualMentionScannerTests (6), ResidualMentionSummarizerTests (18), ResidualMentionDetailPagingTests (2), SearchNamespaceDocCommentIdTests (8); full RunTest 6673 tests, only new failure was the regenerated architecture_tools.md (fixed).


## MoveMember fold of engine-reorg group 6: empty engine classes removed - resolved (2026-11-05)

The four empty classes (BreakingChange, Dependency, ProjectConsistency, SolutionManagement engines) are gone with their ctor params, DI registrations, test factories and dead test fields. The logic was already in SolutionStructureEngine. BreakingChangeEngine.cs and ProjectConsistencyEngine.cs remain for records they also hold. See decisions_autonomous_run_2026_11_05.md (W18).

## `contextSnippet` "not found" wording, Step 5 (wrong-node-kind family) - resolved (2026-11-02)

- The "position resolved but wrong node kind" messages were unlabeled raw text at 11 sites. They now all call `SnippetNodeKindError.Describe(text, root, match, expectedNode, passInstead)` in `RoslynSentinel.Common/SnippetMatching`, which names the node kind actually found at the contextSnippet; exception types and error codes are unchanged. Commits: c96442fe (helper), 58964bbe (`AdvancedStructuralEngine` x3), f413b117 (`MappingEngine`), 980d9004 (`CodeGenerationEngine`, `SemanticRefactoringEngine`), 02d1692f (`MsToolAugmentEngine` x5). Steps 1-4 of the plan shipped 2026-09-15/16; `ContextErrorBuilder` and `DiagnoseNoMatch` were later deleted in 361263f4 (replaced by `Common/SnippetMatching`).
- Remaining gaps (open in TODO.md P2 "Snippet wrong-node-kind leftovers"): optional sites `ImpactAnalyzer.cs:73` and `SymbolNavigationEngine.cs:445` deferred; the `ExtractMethodSafeAsync` site (~1534) is untested; `RealProjectPatternTests` asserts only the prefix. Deprecation tracking and the `NearMissList` 3-candidate cap stay a separate P3 item.
- Docs: plan [plan_contexterrorbuilder_orienting_guidance.md](plans/closed/plan_contexterrorbuilder_orienting_guidance.md) (IMPLEMENTED, moved to closed/); audit [finding_snippet_notfound_wording_confusion_audit.md](findings/finding_snippet_notfound_wording_confusion_audit.md) stays open.

## `LoadSolution` gave no hint when a project loaded degraded for lack of a restore - resolved (2026-11-02)

- An unrestored project yields 0 `WorkspaceDiagnostic`s (MSBuildWorkspace 5.9.0, SDK 10.0.401); the missing package shows only as CS0103/CS0246 compile errors, so there was no load text to match. `BuildPostLoadHint` now flags projects structurally: `obj/project.assets.json` missing, or older than the `.csproj` or the nearest `Directory.Packages.props` (`FindUnrestoredProjects`, `BuildUnrestoredHint` in `WorkspaceProjectManagementImpl`), and points at `Build(fullBuild)` then `LoadSolution(forceReload)`. Evidence: `WorkspaceUnrestoredProjectHintTests` (2 tests). Not covered: the full sentence through a live `LoadSolution`; `GetSolutionAsync` in `LoadSolution` is not try/caught. Proposal: [proposal_load_solution_hint_for_unrestored_project.md](proposals/closed/proposal_load_solution_hint_for_unrestored_project.md).

## Small tool fixes: Member(remove) self-recursion, Build fullBuild scope note, stale comments - resolved (2026-11-02)

- `Member(remove)` refused a self-recursive private helper (its own recursive call counted as a usage). `RemoveMemberAsync` now ignores references inside the member's own span. Evidence: `RemoveMember_SelfRecursivePrivateHelper_IsRemoved` and `RemoveMember_SelfRecursiveHelperAlsoCalledElsewhere_StillRefused` pass. A `cref` in the member's own doc comment is leading trivia and still counts (not handled).
- `Build(level: fullBuild, scope: project)` silently built the whole solution. Not changed to honour scope; the descriptions now say so and a full build with a non-solution scope appends "Scope '...' was ignored" to `StatusMessage` (`WorkspaceBuildTestImpl.Build`, `BuildDescription`, `BuildTool` scope description). Also fires for `fullBuildThrowaway`.
- Stale header comment in `SearchSolutionTextRecoveryHintTests.cs` reworded (advice is in `StatusMessage`, `WarningDetails` stays null). Stale `// TODO throw-migration` in `BatteryTwentyOneTests.UpgradeToPrimaryConstructor_MissingFile_ThrowsNotFound` removed (assertion was already typed).
- `ConvertMethodToPropertyAsync` and `MakeMethodStaticAsync` use `DocumentLookup.RequireDocument` instead of an inline "Document not found." throw.
- Evidence: Tests.Basic 1030/1030, Tests.Tools.Basic 1322 passed + 1 skipped, Tests.Tools.Advanced 527/527.

## TODO marker sweep: stale, quick and clear-medium items fixed - resolved (2026-12-07)

- INBOX lines closed (28): ChangeNamespaceEngine derives a declared namespace privately; BatteryToolFactory shim; ObservedContentLedgerStoreTests header; RenameSymbol SuccessData anonymous object; IsGeneratedPath suffix duplicates; five PWM 16:32 lines (BOM-only drop, delete-fold hash entry, rename OldFullPath, debounce snapshot, write-lease finally); IsWatchedExtension list duplicate; ClassifyReloadTrigger extension rules; ChangeSignature layout coverage; "After Step 5" toolsets-ignored warning; DocumentationService (extracted) stale header; AddRendering idempotence; deleting a tag empty ref; two Asyncify write paths; projects architecture doc generator and worktrees; reference_tool_response_pipeline LiteralResults; ConvertOutParamsToValueTupleAsync (complex usage, call sites, local-declaration); GetAsyncMigrationProgressAsync; CleanupImplicitSpans; ImpactAnalyzer raw ex.Message; InvertBooleanLogic appears (negated targets, stale spans); ClearAsyncMigrationCandidateFlags resolvedFilePath.
- Commits: ab066221, 68648939, 9498f34f, 5f48c22a, 0047c452, 08038488, 823f2796, babeb8f5, 46e813ff, bcab4f22, a5790aec, 748051ab, aecf0a67, 131256f7, 55e987e1, d4160ab9, 0d0c03c7, e4055edf.

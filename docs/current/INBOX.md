# INBOX - untriaged issues

Rules: (1) append one line the moment an issue is noticed, before continuing:
`- YYYY-MM-DD HH:mm <symptom> - <evidence: file:line, quoted error, run/turn id> - <code TODO location, or "no code spot">`;
(2) append only - never edit or reorder another line, so concurrent sessions do not collide; (3) an issue with
a code location also gets its inline `// TODO:` (CLAUDE.md, Deferred issues) - the code stays the source of truth,
this line is the pointer; (4) do not judge size or cause when adding - triage does that; (5) `todo-review` and
`todo-punchlist` triage every line: move it to [TODO.md](./TODO.md) (with a doc if it needs design), fix it, or
close it with a reason in [CLOSED.md](./CLOSED.md), then delete the line here. Code TODO markers are listed in
[todo_markers.md](../generated/todo_markers.md) (regenerate with `pwsh -NoProfile -File scripts/Get-TodoMarkers.ps1`).

## Untriaged
- 2026-12-25 04:36 A test instance built from a commit older than the toolset flags does not start, the child only gets --toolset/--tools - plan_toolset_legacy_flag_removal Step 8, accepted low-likelihood edge - RoslynSentinel.Engines.BuildTest/TestInstanceModels.cs ForLaunch
- 2026-12-25 07:19 The type-and-constructor ambiguity sentence (preferredTarget) and the ambiguous type name sentence (containerName, projectName) stay in message text because candidate calls never carry those selectors - side_channel_batch_2026_12_25 - MemberEditEngine.cs BuildRemovalHint, SummaryCommentEditor.cs BuildSummaryTargetHint, TypeNameLookup.cs AmbiguousMessage
- 2026-12-25 07:19 Two server texts still name a call instead of a hint (no fact renders McpToolSearch; the ListTestInstances payload carries no facts) - side_channel_batch_2026_12_25 - ToolArgumentValidator.cs toolListingMoved, ServerControlTools.cs empty instance note
- 2026-12-25 18:10 MoveFile edge analysis gives no grant for an internal property accessor on a public property, the compile gate refuses - noticed during batch H6 - RoslynSentinel.Engines.Basic/MemberMove/MoveSetEdgeAnalyzer.cs AnalyzeCoreAsync (TODO:)
- 2026-12-25 18:10 MoveFile edge analysis does not search C# 14 extension block members or protected internal members, the compile gate refuses - noticed during batch H6 - RoslynSentinel.Engines.Basic/MemberMove/MoveSetEdgeAnalyzer.cs NeedsOwnReferenceSearch (TODO:)
- 2026-12-25 18:15 Forwarder retarget counts old holders by exact type, so a subclass-typed second holder does not make a lone candidate ambiguous (from the implementer's read, not reproduced) - noticed during batch H1 - no code spot (RoslynSentinel.Engines.Basic/ForwarderSiteRetargeter.cs ResolveInstanceReceiver)
- 2026-12-25 21:37 A read path passed on as a string (no resolver) loses Relative, so an ambiguous bare name can still report NotFound, not audited per tool - noticed during batch J1 - RoslynSentinel.Common/Lookup/DocumentLookup.cs GetBareFileName (TODO:)
- 2026-12-25 22:15 ChangeSignature leaves a cref with the old parameter list in a project that sees a retargeted copy of the symbol - noticed during batch J3 - RoslynSentinel.Engines.Basic/SignatureEdit/ChangeSignatureEngine.cs PlanCref (TODO:)
- 2026-12-25 22:15 SIGNAL-GAP a call/type binding refusal carries its location only in message text - batch J3, CallBindingCheck DescribeDiscrepancy - no code spot
- 2026-12-25 22:59 AsyncBatchEngine batch methods write flag strips and NeedsManualReview flags that no undo record holds, so UndoChange cannot revert them and may refuse on drift - noticed during batch J5 - RoslynSentinel.Engines.Advanced/AsyncBatchEngine.cs (TODO:)
- 2026-12-25 23:24 MoveMember instance route and base-type pull-up do not qualify staying static names (the compile check refuses) - noticed during batch J6 - RoslynSentinel.Engines.Basic/MemberMove/MemberMoveEngine.cs CollectStayingStaticQualifyEditsAsync (TODO:)
- 2026-12-26 00:22 MoveMember/ExtractMembers memberNames signatures still compare nullable reference annotations as written (separate matcher, needs symbols) - batch K1 - RoslynSentinel.Engines.Core/Resolution/MemberSelection.cs (TODO:)
- 2026-12-26 02:00 RenameSymbol's compile-check refusal offers the same RenameSymbol call as its retry ("rename the symbol and all its uses instead"), which fails the same way - dry run on SummaryComment in an unrestored solution, CS1061 at RefactoringExtractionDocsTools.cs:72 - no code spot
- 2026-12-26 02:20 ChangeSignature still loses comments in comma-first lists and in a call whose only line break is a comment before the closing parenthesis - fix 255a0e87a - RoslynSentinel.Engines.Basic/SignatureEdit/ChangeSignatureEngine.cs RebuildListKeepingLayout (TODO:)
- 2026-12-26 02:20 After a failed restore, reference searches can still miss uses without a warning (the writes that rely on one refuse since fc419df72) - fix c47c16d25 - RoslynSentinel.Server.Advanced/PostStartupActions.cs RestoreAfterAsync (TODO:)
- 2026-12-26 04:00 MoveMember between two same-named types in different namespaces is not refused on an unrestored solution, because equal simple names are taken for parts of one type - fix fc419df72 - RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs MoveMemberTool (TODO:)
- 2026-12-26 04:00 A restore run outside the server after the load clears the unrestored flag although the loaded solution still lacks the references - fix fc419df72 - RoslynSentinel.Services.Core/WorkspaceManagement/SolutionRestoreAdvisor.cs RequireRestoredAsync (TODO:)
- 2026-12-26 01:40 InlineParameter refuses methods with overrides, interface members or partial parts and type-parameter-typed parameters, and cannot see reflection or string invocation - batch K4 - RoslynSentinel.Engines.Basic/SignatureEdit/ChangeSignatureEngine.InlineParameter.cs (TODO:)
- 2026-12-26 01:44 EolFileWriter keeps its own UTF-8 BOM probe although DiskFileSystem.HasUtf8Bom is meant to be the only one - found by the plan review panel validation on plan_pwm_test_double_real_hub - RoslynSentinel.Engines.Core/LineEndings/EolFileWriter.cs HasUtf8Bom (TODO:)
- 2026-12-26 02:31 SubAgentTools and SubAgentEvalTools still build their *Service in the constructor, register and inject them like the Basic and Advanced tool classes - batch K6 - RoslynSentinel.Tools.SubAgent/SubAgentTools.cs (TODO:)
- 2026-12-26 05:29 DeclarationNotFound.Describe/NotFound still take an unused paramName, two callers are in ChangeSignatureEngine (owned by another session in batch L) - batch L7 - RoslynSentinel.Engines.Core/NotFound/DeclarationNotFound.cs (TODO:)

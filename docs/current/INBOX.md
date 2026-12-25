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
- 2026-12-25 04:11 MoveMember of static members that use a constant staying in the source class is refused with CS0103 instead of qualifying the constant or naming it as a companion - dry run, ValidationEngine [FindUncheckedPaths, BuildUncheckedFindings, FindUncheckedTargets] to a new static class: 'UncheckedFindingSource' does not exist; adding the constant to memberNames works - no code spot
- 2026-12-25 04:18 MoveMember createStaticTarget writes the new file with no class doc, an unused using and a blank line before the closing brace - creating RoslynSentinel.Server.Advanced/ShippedToolsets.cs (57cfc191d), tidied by hand in the same step - no code spot
- 2026-12-25 04:36 A test instance built from a commit older than the toolset flags does not start, the child only gets --toolset/--tools - plan_toolset_legacy_flag_removal Step 8, accepted low-likelihood edge - RoslynSentinel.Engines.BuildTest/TestInstanceModels.cs ForLaunch
- 2026-12-25 05:00 A removed flag passed to the PlanStepRunner is ignored silently, the runner drops UnknownFlag problems as pass-through - plan_toolset_legacy_flag_removal Step 10 - RoslynSentinel.Utilities.PlanStepRunner/Program.cs Main
- 2026-12-25 05:52 MoveAllTypesToFiles refuses a solution-relative `target` as NotFound while its message suggests that same path; the absolute path works - scope `file`, target RoslynSentinel.Common/ToolEnums.cs, Phase 6e probe (journal 2026-12-25_831d7a04, 04:35) - no code spot
- 2026-12-25 06:55 The snippet ambiguity tie note still orders the caller ("Use matchLine ...", "Widen ... or use a different tool") - outside the snippet refusal wording entry closed 2026-12-25 - RoslynSentinel.Engines.Core/SnippetMatching/SnippetErrorFormatter.cs AppendTieNote
- 2026-12-25 07:19 The type-and-constructor ambiguity sentence (preferredTarget) and the ambiguous type name sentence (containerName, projectName) stay in message text because candidate calls never carry those selectors - side_channel_batch_2026_12_25 - MemberEditEngine.cs BuildRemovalHint, SummaryCommentEditor.cs BuildSummaryTargetHint, TypeNameLookup.cs AmbiguousMessage
- 2026-12-25 07:19 The insert anchor miss and the variable miss still say "Retry with" and report no retry fact - side_channel_batch_2026_12_25 - MemberRefactoringNotFound.cs BuildInsertAnchorNotFoundMessage, SymbolNavigationEngine.cs DescribeVariableMiss
- 2026-12-25 07:19 Two server texts still name a call instead of a hint (no fact renders McpToolSearch; the ListTestInstances payload carries no facts) - side_channel_batch_2026_12_25 - ToolArgumentValidator.cs toolListingMoved, ServerControlTools.cs empty instance note
- 2026-12-25 07:19 ReplaceSnippet already-applied texts still order the caller ("Do not send it again", "send the batch again without batchEdits[i]") and the file-not-found directory branch says "Pass the path of a source file inside it" - outside the side-channel shortlist - no code spot
- 2026-12-25 07:20 Member(replace) silently drops a plain `//` comment line placed above the member in newMemberSource - side_channel_batch_2026_12_25, NoEffectMessage in MemberRefactoringNotFound.cs, added afterwards with ReplaceSnippet (journal 2026-12-24_0a6fa18d, 07:20) - no code spot
- 2026-12-25 08:33 Direct File.* / Directory.CreateDirectory calls in the two file-edit services bypass IFileSystem, so they do not see the test double's in-memory files - plan_pwm_test_double_real_hub Step 3, implementer default - RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs and WorkspaceFileEditService.cs (TODO: comments)
- 2026-12-25 08:42 Leftover of the same step: `Directory.Delete` in RemoveFolders also bypasses IFileSystem and has no TODO - plan_pwm_test_double_real_hub batch report - RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs:565
- 2026-12-25 15:00 Compile rejections of WriteFile, ApplyDiff, ApplyUnifiedDiff and ReplaceSnippet offer no validateOnApply:false retry hint (DeleteFile now does) - the DeleteFile brief assumed WriteFile named it - RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs WriteFileTool (TODO:)
- 2026-12-25 16:00 A DeleteFile compile refusal for a stale-read referenced file offers validateOnApply:false, which is then refused with StaleRead (same gate-before-stale order as WriteFile) - F3 finish, DeleteFile compile gate - RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs DeleteFileTool (TODO:)

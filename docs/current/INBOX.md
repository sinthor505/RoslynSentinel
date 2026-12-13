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
- 2026-12-12 20:00 friction-cases hook test FC3 fails (want=DENY got=allow): ReplaceSnippet now accepts filePath beside batchEdits, case looks stale; suite 16 pass 1 fail - found taking baselines for plan_worktree_location_check - .claude/hooks/friction-cases.Tests.ps1:79
- 2026-12-12 18:30 dogfood hook has no rule for a shell delete (rm/Remove-Item) of a tracked file - plan-design grounding, Grep of enforce-dogfood.ps1 finds only the advice text - .claude/hooks/enforce-dogfood.ps1:65
- 2026-12-12 18:34 RunTest zero-match sentence appears in successData.detail, in projectSummaries[].detail and again in the zero-match hint - plan_build_runtest_result_dtos D11 - RoslynSentinel.Engines.Basic/TestRunEngine.cs RunAsync TODO
- 2026-12-12 19:05 Tests.Asyncify test host crashed after 62/62 passed (ObjectDisposedException: CancellationTokenSource disposed, in NUnit CancelAfterCommand) - c:\tmp\rs-testtrees\_results\66acd3e8-20261212-175642-56324; next fast run at cbb9689e was clean - no code spot
- 2026-12-12 21:10 dogfood hook blocks a non-git command whose single-quoted argument holds a backtick and the words of a git command (Close-TodoItem.ps1 -Prefix) - worktree drill landing step 4, BLOCKED by dog-fooding policy: git via shell - .claude/hooks/enforce-dogfood.ps1 Remove-QuotedProse
- 2026-12-12 21:15 McpServerStatus has no narrow form: the worktree run check needs only solutionPath but gets a few thousand tokens before every dispatch and commit - plan_worktree_location_check drill - no code spot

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
- 2026-12-14 14:11 BuildServerArguments takes four replaceSnippet* parameters that it never emits - SubAgentChildServerLauncher.cs BuildServerArguments signature (call sites :150, SubAgentLaunchTests.cs, KnownArgSetsTests.cs:104) - SubAgentChildServerLauncher.cs, TODO above BuildServerArguments
- 2026-12-14 14:11 a child built from a pre-toolset ref does not know --toolset - SubAgentChildServerLauncher.cs BuildServerArguments "--toolset=" argument - SubAgentChildServerLauncher.cs, TODO at the --toolset argument
- 2026-12-14 LaunchTestInstance does not check the names in tools; an unknown name makes the child exit at startup and the launch reports that exit - TestInstanceLauncher.cs BuildServerArguments - TestInstanceLauncher.cs, TODO above the surface flag
- 2026-12-14 a test instance of a parent started with --mode still gets --mode (LegacyMode), to remove with the legacy flags (JSON toolsets P4) - TestInstanceSurface.ForLaunch - TestInstanceModels.cs, TODO in ForLaunch
- 2026-12-14 IKnownToolClassNames has no reader since the includeTools parameter was removed; kept for JSON toolsets P4 - TestInstanceLauncher._knownToolClasses - TestInstanceLauncher.cs, TODO on the field
- 2026-12-14 15:03 a PlanStepRunner step built from a pre-P1 worktree ref does not know --toolset, so its child cannot start (Q14) - RunnerServerLaunch.BuildServerArguments surface flag - RunnerServerLaunch.cs, TODO above BuildServerArguments
- 2026-12-14 15:26 the read-only block lists of three ModelEval.Live fixtures miss ReplaceSnippet, Member and eval-lean's other write tools - BlockedToolNames in PlanOnly, PlanImplementVerify, LargeResultPaging - PlanOnlyAgentTests.cs, PlanImplementVerifyAgentTests.cs, LargeResultPagingAgentTests.cs, TODO at each block list
- 2026-12-14 15:26 MinimalToolNames has no ReplaceSnippet or Member and names three tools the surface does not serve, so a MinimalToolSchema implement phase has no general edit tool - PlanImplementVerifyAgentTests.MinimalToolNames - PlanImplementVerifyAgentTests.cs, TODO on the field
- 2026-12-14 15:26 SizeThreshold counts ApplyDiff errors but the Basic surface does not serve ApplyDiff, so the metric is always 0 - SizeThresholdAgentTests.Model_SizeThresholdSweep applyDiffErrorCount - SizeThresholdAgentTests.cs, TODO above the count

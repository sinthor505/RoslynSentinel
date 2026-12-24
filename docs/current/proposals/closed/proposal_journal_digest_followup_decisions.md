# Decisions on the deferred items from the 2026-10-08 journal-digest work

**Status:** CLOSED (closed in the 2026-12-24 doc cleanup). A decision record whose items are built or moot (the drift halt it covered was removed). The one live item is the TODO.md line "ChangeSignature all-or-nothing refusal on virtual/override/abstract/interface members" (PARKED), which links here.

Earlier status: DECISION 2026-10-09. Owner decisions recorded for the items deferred at the end of the journal-digest implementation; none of the changes below is built yet unless marked.

## Motivation

The journal-digest session (handoff `.claude/handoff/2026-10-09_4f9f5991.md`) implemented eight plans and
deferred the items that needed an owner decision. This doc records each decision so planners and
implementers do not re-ask. Plans for the build work live in `docs/current/plans/`.

## Proposal

### Decided

| # | Item | Decision |
| --- | --- | --- |
| 1 | Halt wording and recovery tools | Reword the halt message to name the cause, the recovery call, and that read-only tools still work. Merge `ListExternalDiskChanges`, `AcknowledgeExternalFileChanges` and `IsSessionHalted` into one tool `ExternalFileDrift(operation: status \| list \| acknowledge, files?)`. Additionally the request filter stamps `isSessionHalted` and `sessionHaltReason` (plus the recovery guidance) onto responses while a breaker is tripped, so recovery does not need a separate discovery call. |
| 2 | Partial acknowledge | Acknowledging some drifted files clears the session-halt latch. Files not acknowledged stay flagged, so the next write that touches one re-trips the halt. Behaviour to be documented in the tool description and `reference_architecture_map.md`; revisit after real use. |
| 3 | Built-in `Read` on in-repo `.cs` | Blocked by `enforce-dogfood.ps1`, with the existing bypass routes. Agents that have no MCP tools but need to read C# (for example `failure-root-cause-analyst`) get the read-only MCP tools (`ReadFile`, `GetMethodSource`, `Search`) in their frontmatter first. |
| 4 | Enum case | Argument validation repairs a wrong-case enum value when exactly one case-insensitive match exists and says so in the result (`'nunit' -> 'NUnit'`). The pinned test `Call_WithWrongCaseName_IsRejectedWithClosestSuggestion` is changed to match. Rationale: case does not change tool behaviour, so rejecting it only costs the model a turn. |
| 5 | CLAUDE.md "Out of scope" | Add "no Write/Edit/shell writes on .cs files" to the slice-contract Out of scope line. |
| 6 | `build.ps1` HTTP copy | Delete the dead path. Add a separate `Launch-RoslynSentinelHttpServer.ps1` (optional mode, tools, port) that builds a fresh server into its own directory. |
| 7 | Orientation breaker threshold | Keep 10 until the journals show false trips. |
| 9 | Offload stub | Add `solutionRoot` to the offload stub so its paths have a base. |
| 10 | `.roslynsentinel/largeresults` retention | Sweep at server startup; auto-delete files older than 7 days (by mtime, that folder only). |
| 12 | Scoped operation ledger | Active but opened only by `MoveMember`; review and extend to more tools. Tracked in `TODO.md`. |
| 13 | RenameSymbol merge | Not building. The CS0111/CS0121 refusal is correct; add a code comment at the refusal pointing here so it is not re-investigated. |

| 1b | Halt stamping scope (2026-10-09) | Stamp ALL breakers (unrecoverable, mutation, orientation) and drift, not only the first two. |
| 11b | Multi-file refactoring gaps (2026-10-09) | `ChangeSignature` with an unrelocatable call site REFUSES (no partial apply, no ledger entry); stateful members moved into a static class stay refused. Longer-term answer is `proposal_bridge_migration_workflow.md`. `RunTest` failed-test output cap stays 2000 characters. |
| 15b | Usage warning (2026-10-09) | The usage snapshot is written only by the CLI `statusLine`, so the VS Code extension never refreshes it. `usage-nudge.ps1` now warns once per session that limit warnings are inactive (8ca5a5c). A real data source needs an approved credential use; not done. |
| 11-16 | Larger items | Each gets a plan under `docs/current/plans/`; ship order comes from the plans. |
| 14 | Build result shape | Redesign what `Build` returns (owner questions in "Open questions"); no unconditional stdout/full-output offload. |

### Decided in round 3 (2026-10-09, owner answers to the plan questions)

| # | Item | Decision |
| --- | --- | --- |
| D-1 | Acknowledge during an unrecoverable halt | Accept: `ExternalFileDrift` is allowed during that halt (it clears only drift state; the write chokepoint still refuses writes). |
| D-2 | `acknowledge` confirmation | `ExternalFileDrift` gets a second enum parameter (name chosen by the planner, for example `scope`) with values `ConfirmWithListedFiles` (default) and `ConfirmAll`. `acknowledge` with `files` clears those files; clearing everything requires `ConfirmAll` explicitly. Improve the descriptions. |
| D-3 | Stamping the mutation and orientation breakers | The mutation breaker (`MutationCircuitBreaker`) trips only from batch-outcome recording (Asyncify batch tools: 8 consecutive zero-success batches, >30% failures over >=20 attempts, or weighted rollback score >20) and is reset by `ResetMutationBreaker`, which lives in `AsyncifyTools` (not in claude-lean). The stamp names that tool if active, else says to stop and report. The orientation breaker reuses its existing text. |
| D-4 | Solution load wait | Amend plan steps A1, A2, A4, A6 to the owner's design: enum `SolutionLoadStatus {NotLoaded, Loading, Loaded, Failed}`, a lock-safe `SolutionLoadStatus` property, and the wait inside `GetCurrentSolutionAsync` (poll or await) while `Loading`. The 30 s timeout applies BOTH to waiting on a running load and to a load this call starts itself, so a stuck load cannot deadlock callers. |
| D-5 | Timeout behaviour | On timeout CANCEL the load and throw/return a clear error (replaces the earlier wait-only recommendation). Add a `timeoutSeconds` parameter, default 30, to `LoadSolution`; internal callers stay on the 30 s default (no wiring if blast radius is high). |
| D-6 | Launcher auto-load | Keep as is. |
| D-7 | `Build` `maxDetails` | Default 50 -> 20. |
| D-8 | `BuildResult` | Extend additively; no new response type. |
| D-9 | Project-by-project re-run | Not planned. |
| D-10 | `model-eval-log-analyst` tools | Add `ReadFile`, `GetFileOutline`, `GetMethodSource`, `Search`. |
| D-11 | Control-script HTTP verbs | Keep, and make `restart` also perform a build. |
| D-12 | Large-results sweep hook | Inside `PersistentWorkspaceManager.LoadSolutionAsync`. |
| D-13/14 | ReadFile `lineEndings` / `hasBom` | DROPPED. Models should not deal with BOM or line endings at all: `WriteFile`, `ReplaceSnippet`, `ReplaceSnippetBatch` and `ApplyDiff` already normalise model-supplied text to the file's dominant EOL, and `EolChangeGuard` is only a tripwire for tool bugs. The one gap found is `ChangeSignatureAsync` (no normalisation; fixed in a separate slice). Remove steps 14-15 and the `FileFormatProbe` idea from the read plan. If an enum is ever needed, avoid nullable fields. |
| D-15 | Git tool shape | One shared `action` parameter. |
| D-16 | Tag push | Out of scope. |
| D-17 | `stash drop` | Do not ship. |
| D-18 | Conflicted `stash pop/apply` | `git reset --merge`, keep the stash entry, return `GitStashConflict`. |
| D-19 | Shell-git hook | Fix the stale wording; move only tag/stash/worktree to covered. |
| D-20 | Worktree remove on a dirty tree | Allowed with an explicit flag. |
| D-21 | Halt wording | Lands after the `ExternalFileDrift` merge. |
| D-22 | `ChangeAccessibility(symbolName)` alias live check | Skip, or check via the new HTTP launcher; not a blocker. |
| D-23 | `permissions.allow` retired `SearchSolutionText` | Removed from `.claude/settings.json` (note: `Search` itself is not in the allow list). |
| D-24 | `ChangeSignature` cleanup | Remove the unreachable "could not be reordered" notes; add EOL normalisation in `ChangeSignatureAsync`. |

### Still open

- **#8 Solution auto-load.** The launcher appends `--solution=<repoRoot>\RoslynSentinel.slnx` when the cwd is
  inside the repo (`scripts/roslynsentinel-mcp-launch.ps1:327`). The server's startup load is fire-and-forget
  (`WarmupAndAutoLoad*`, "unawaited" per `Utilities.PlanStepRunner/Program.cs:191`), so tool calls made during the
  load get "load in progress, retry". The manual `LoadSolution` tool does await its load
  (`WorkspaceProjectManagementService.LoadSolution`) but has no timeout beyond the request token. Owner direction: make
  the load blocking for callers, with a 30-second cancellation timeout, i.e. a call that arrives mid-load waits for
  it instead of returning "retry". The plan must cover the timeout message and the launcher heuristic review. The
  `loadInProgress` status field waits on that.

## Alternatives considered, not pursued

- Fold the drift tools into `McpServerStatus`: it is a read-only snapshot and acknowledging changes halt state.
- Fold them into `McpServerControl`: that tool is process lifecycle.
- Keep case-sensitive enums: pinned by a test, but the pin protects nothing, because case never affects behaviour.

## Open questions

- **Build result shape.** What an agent needs from 1, 10, 100 or 1000 errors across files and projects: for a green
  build, probably only the projects built; for a failed one, an error summary (counts by project/file/code, first N
  details). Is stdout needed at all? Should a failed solution build re-run project by project in dependency order
  (for example `RoslynSentinel.Common` first) so the error list is the upstream root cause and not thousands of
  downstream test-project errors? Owner leaning yes on the focused-list idea; the plan must measure real outputs.
- Which of the larger items (same-file call-site relocation, `MoveMember` to static, `RunTest` output, `ReadFile`
  `lineEndings`/`hasBom`, Git tag/stash/worktree/hunk staging) ship first is decided by the planner output, not here.

## Cost / risk

- Merging the drift tools renames three tools: docs, hooks, tests, prompts and the generated architecture docs all
  reference the old names.
- Blocking `Read` can strand an agent that lacks MCP tools; the frontmatter change must land first.

## Related

- `docs/current/plans/closed/plan_session_halt_recovery_and_git_gaps.md`, `docs/current/plans/closed/plan_agent_tooling_hooks_and_small_ergonomics.md`
- `docs/current/plans/closed/plan_scoped_operation_ledger.md`

## Moved from TODO.md (2026-10-17)

### Review and extend the scoped operation ledger / non-validated edits to more tools (2026-10-09) - not started

**Found:** 2026-10-09, owner question in the journal-digest follow-up. The scoped operation ledger
(`IScopedOperationLedger`, enforced in `PersistentWorkspaceManager.ApplyProposedChangesAsync`) is active, but
only `MoveMember` opens an entry (`AdvancedRefactoringTools.cs` `MoveMember`). Other multi-step changes that can
leave the tree intentionally non-compiling (MethodSignature/ParameterEdit remove with unrelated call sites,
ChangeSignature, RenameSymbol conflicts) do not use it.

**Not fixed:** review which tools should open ledger entries, how a model resolves one, and how the non-validated
(compile-gate-skipping) edit path relates. Decision context: `proposals/proposal_journal_digest_followup_decisions.md`.

### Ledger review (2026-11-05, source reading only, no tests run)

**What it records.** `IScopedOperationLedger` / `ScopedOperationLedgerEngine` (`Common`/engine, in-memory, one open ledger at a time). An entry (`LedgerEntryBase`, `CallSiteLedgerEntry`) holds `EntryId`, `FilePath`, `Line`, `IsFixed`, `ChangeId`, plus `BrokenExpression`, `OldStaticType`, `Status`, `BlockReason`, `SuggestedFix`. No timestamp, so no expiry. It is opened only by `MoveMemberTool` (`AdvancedRefactoringTools.cs` ~541-550) after a successful, non-dry-run apply with unresolved call-site rows. `PersistentWorkspaceManager.ApplyProposedChangesAsync` (~1758-1772) then refuses writes to any file that is not one of the open entries' files (unconditional on `validateChanges`).

**Gaps verified in source.**
1. Nothing in production resolves an entry: `RecordFix` and `TryRelease` are called only from tests (`ScopedOperationLedgerBlockingTests.cs`). The plan's "resolving the last entry releases the block" (`plan_scoped_operation_ledger.md` Decision 5) is not implemented, so an open ledger blocks unrelated writes until the server restarts.
2. The refusal text ("Resolve the open ledger's entries", `ScopedOperationLedgerEngine.cs` ~52) names no tool, because no tool exists for it.
3. The refusal carries no `RefusalCode` (`ValidateAndApplyHelper.cs` ~126), so the caller gets generic `Exception` / "apply failed".
4. `UndoChange` goes through the same check; a refused revert still reaches `RecordUndo` and reports `IsError=false` with "Reverted 0 files ... Failures".
5. Pending entries are visible only inside the `MoveMember` summary and the refusal text; no read tool lists them (`GetOpenEntries` has no production caller beyond a pass-through).
6. Writes outside `ApplyProposedChangesAsync` skip the ledger (`MsToolAugmentEngine.cs` ~782 for files outside the solution; `DocumentationTools.cs` ~361/458, targets not verified).
7. The `validateOnApply:false` path still hits the ledger check (it is not a bypass), but `ChangeSignature` on interface members tells the model to hand-edit each side with `validateOnApply:false`; under an open ledger those edits are refused.
8. Untested: undo under an open ledger, the refusal error code, behaviour after restart, production resolution.

**Other tools checked.** `ChangeSignature` refuses the whole change when a call site cannot be relocated ("Nothing was changed"); `MethodSignature` / `ParameterEdit` (method) and `RenameSymbol` are compile-gated; `ParameterEdit` constructor-add refuses with `UnresolvedCallSites` and edits nothing. So no other tool currently produces an intentionally non-compiling interim state that a ledger would track.

**Recommendation.** Do not extend to another tool yet. First add production resolution (a read of open entries plus a way to mark an entry fixed or release the ledger, with a named tool in the refusal text and a `RefusalCode`), because every new opener otherwise adds another block that only a restart clears. The next candidate is `ChangeSignature` (its skipped sites already carry per-site reasons, `BasicRefactoringEngine.cs` ~337/344/437): replace the all-or-nothing refusal (~476-502) with a partial apply plus pending rows, open the ledger in `ChangeSignatureTool` like `MoveMember` does, estimated 3 files plus a new test file. The proposal does not name a tool, so this is an owner decision (see `decisions_autonomous_run_2026_11_05.md`, Needs owner).

## Decisions (todo review 2026-11-08)

- Scoped ledger part (c), writes outside `ApplyProposedChangesAsync`: closed. Why: every solution C# write (WriteFile, DeleteFile, CreateFile, ReplaceSnippet, ApplyDiff, ApplyUnifiedDiff, UndoChange, FormatDocumentSafe) routes through it; the bypasses (MsToolAugmentEngine ~782 without a solution, DocumentationTools ~361/~458, ProjectStructureEngine ~1839) write files the ledger does not track. Part (a) stays open.

## Decisions (todo review 2026-11-09)

- Part (a), ChangeSignature as a ledger opener: the partial-apply premise is superseded. Since ce901063
  (W19) and 8f144404, `oldSignature: auto` keeps an `[Obsolete("Use <newSig>")]` forwarding wrapper when
  some callers cannot migrate (`ChangeSignatureWrapper.BuildWrapperText` ~132-153), so no broken interim
  state needs a ledger. The remaining all-or-nothing refusal (`BasicRefactoringEngine.cs` ~652-678, via
  `wrapperRefusal` ~337-352) covers virtual, override, abstract and interface members, partial or extern
  constructors, a new parameter without a default, and signature collisions. Narrowed to those members
  and PARKED: no wrapper is possible there, and no usage needs it yet. Unpark when a real session hits that
  refusal.

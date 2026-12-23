# Idea: lock-free solution reads, and a per-call token for the concurrent-edit check

**Status:** NOT DESIGNED 2026-12-20. Parked out of `plans/closed/plan_pwm_p3_workspace_kernel_and_lock_api.md` (the kernel plan) because no stall from locked reads has ever been observed; do it only when the slow-read log or a user report shows one.

## What happened
Designing phase P3 of `proposals/proposal_pwm_composition_facade.md` (2026-12-20) raised making `GetCurrentSolutionAsync` lock-free. Grounding showed:

- `GetCurrentSolutionAsync` waits on `SolutionLoadStatus.Loading` (bounded), then takes `_solutionLock` to copy one immutable `Solution` reference. About 444 `GetSolutionAsync` text hits in 97 production files go through it; about 467 `ReadSource.Committed` references in 101 files.
- Writers hold the same lock for long: the chokepoint across an OS-lock wait (up to 10 s), pre-image reads, writes with 500 ms retries and the fold; the debounce handler across a full MSBuild reload (unbounded) or an OS-lock wait of up to 2 s; fold-on-read for up to 1 s. The lock wait has no timeout, only cancellation.
- No timing or stall report exists. The motivation is inferred from the code. No deadlock was found (no inversion or re-entry in PWM). With one or two active slices and mostly sequential calls, stalls are expected to be rare.
- Lock-free reads would not help writers, reads of a file with a pending fold (they still take the lock in `SyncFileFromDiskIfStaleAsync`), or reads waiting on `Loading`.

## The actual gap
Three hazards that the lock hides today and lock-free reads would expose:

1. **Half-folded batch.** `ApplyInMemoryDocumentUpdatesAsync` assigns `CurrentSolution` once per file. Fix: build the final solution and publish once (changes failure semantics: all-or-nothing).
2. **Lost update.** Call C reads the old solution while writer A is between its disk write and its fold, then writes an unobserved target from stale text. Today C blocks until A releases the lock. The observed-content ledger covers files read as whole files, not edits by symbol.
3. **Read after dispose** returns a stale solution instead of throwing. Fix: a disposed flag.

A race of the same kind exists today without any lock-free read: call C reads, writer A writes and folds, C then writes from its stale base. `WriteChokepoint.RefuseIfConcurrentEdit` (rules in `EditAttributionState.FindForeignWritesSince`, `ToolCallContext.AgentId`-based) refuses only when `latest.Seq > ctx.StartSeq` and the latest writer's `AgentId` is non-null and differs from the caller's. So it protects the main session (`_agentId` = `main`, added by the `PreToolUse` hook) from a subagent and the reverse; two parallel calls with the same id, or with no id, are not protected. The chokepoint input is full new text per file with no base text or hash, and tool calls run concurrently (no dispatch gate), so parallel calls on one file are possible.

## Possible fixes (not decided)
**For the race (also closes hazard 2).** A per-call token. Compare the latest write on a target against `ctx.StartSeq` and the call's token instead of `AgentId`; a call's own earlier writes carry its own token and are not flagged. Sequential calls never conflict (`StartSeq` is taken at the start of each call). A refusal names the other call and gives one retry (re-read and repeat). It can refuse a call that did read the new text when the call started before the writer's attribution; that errs on the safe side.
- The token can be the existing `ToolCallContext.ToolCallId` (12 hex chars of a v4 GUID from `ToolCallEcho.NewToolCallId`, assigned by the echo filter; whether it is assigned before the tool body runs is unverified). `EditAttribution` would gain the field. No sequential part is needed: ordering comes from the ledger `Seq` (instance-local, in memory, one ledger per `PersistentWorkspaceManager`) and equality is all the check needs. Effect records already pair the id with `ServerInstanceIdentity.Id` for cross-instance uniqueness.
- Owner suggestion 2026-12-20 for the id format: a prefix drawn once at server start plus a per-call sequence counter
  (instead of 12 random hex chars per call). It would keep ids unique across restarts through the prefix and make them
  ordered within an instance. The conflict check does not need it (the ledger `Seq` already orders writes), so it is a
  diagnostics improvement: readable order in logs and transcripts, a wire-text change to `toolCall.toolCallId`.
  Not required by anything here; do it separately if wanted.
- Needs the attribution to be recorded after the in-memory publish (after the fold's try/catch, before `BuildSummary`; the effects commit, `EditAttributionState.CommitEffects` called from `WriteChokepoint.RecordWrite`, stays), with a publish that has release semantics. Investigation 2026-12-20: nothing pins the current order; `HashAfter` becomes the post-fold hash.
- Cost: M (`ToolCallContext`/`EditAttribution` in Common, the check, `WriteChokepoint.RefuseIfForeignWriteBreaksBuildAsync`, the attribution tests).

**For lock-free reads, who gets them:**
- **A. Service-set read-intent scope** (recommended if the token is not enough). A new ambient `using` scope in Common, set by a read-only service operation on entry; mixed operations open it from a shared attribute on the mode-enum members (`MemberAction.View`, `GitOperation.Status`); `dryRun == true` opens it too; a chokepoint check refuses a write made under read intent. Works for a consumer of the services without MCP. About 60 one-line additions in Services.Basic and Services.Advanced. Effort M. Precedent for ambient scopes: `OversizeUnitSignal.Open`, `NearMissRecorder.Begin`.
- **B. Filter sets the intent from tool attributes** (`ReadOnly = true` is on 42 of 128 tools and read by nothing but the wire annotation; about 15 mixed tools and about 45 `dryRun` tools need per-mode data). A consumer without MCP loses the information. Rejected by the owner.
- **C. A parameter or a new `ReadSource` value on the read API.** About 400 sweep sites, and engines serve both read and write paths, so a call site cannot tell. It also clashes with `proposals/proposal_staged_writes.md`, which gives `ReadSource.IncludeStaged` a different meaning (committed disk snapshot versus working copy).
- With the per-call token in place, lock-free reads for all calls become safe on their own and A is not needed. A is only needed if the token is not built.

**Kernel-side prerequisites for any variant:** volatile publish of `Solution`, a single publish per fold, a disposed check. These are the P3 kernel's natural shape.

**Trigger.** The kernel plan adds a log line when a wait on `_solutionLock` in `GetCurrentSolutionAsync` exceeds 250 ms. If it fires in a real run, start here.

## Related
- `plans/closed/plan_pwm_p3_workspace_kernel_and_lock_api.md` (its Decision log holds the dated investigation results)
- `proposals/proposal_pwm_composition_facade.md`
- `proposals/proposal_staged_writes.md`, `design/design_read_chokepoint.md` (the `ReadSource` meaning)
- `findings/finding_test_suite_degradation_under_load.md` (debounce holding `_solutionLock` while waiting for the OS lock)

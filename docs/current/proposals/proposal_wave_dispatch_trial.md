# Trial wave dispatch: foundation first, then more than two implementers fanned out

**Status:** PROPOSED 2026-12-10. Awaiting a suitable add- or move-heavy plan to trial on.

## Motivation

Runs are sequenced step by step, with at most two implementing agents. Much of that order is not a real
dependency:

- `plan_parameter_rename` (2026-12-10): Step 9 depended only on Step 1 but waited behind Batch B, because
  one orchestrator runs per batch and batches are consecutive steps.
- Adds and moves are small, individually validated writes. They mostly collide only by landing in the same
  large file or touching the same source type.

Writes through the server are compile-validated. A concurrent write is refused (`ConcurrentEditRefused`,
`StaleRead`) rather than corrupting a file, and drift no longer halts a session (since 2026-11-09). The
pair rule was relaxed on 2026-12-10 to allow a shared file for different members.

## Proposal

Trial on one plan; no standing rule changes until it is measured.

1. **Foundation wave, sequential:** signature changes, renames, and a compile-green skeleton for new types
   and members.
2. **Fan-out wave:** every add, move and method body whose dependencies are met, overlapping files allowed.
   Start with 3 implementing agents.
3. **Close:** one `Build`, the filtered tests of the touched classes, one commit per wave.

The plan lists waves instead of batches: each step names its real prerequisites, and a wave is the set of
steps whose prerequisites are committed.

**Measure** from `.claude/journal/implementer-ledger.md`, the run tracker and the subagent reports:

- wall-clock against the plan's step estimates;
- refused writes (`ConcurrentEditRefused`, `StaleRead`) per agent, and turns lost retrying;
- `MULTI-AGENT:` reports and `RESCOPE:` replies;
- time agents spent queued behind another agent's `Build`.

**Decide:** keep it if wall-clock drops clearly and refusals cost less than the time saved; try 4 agents
only if 3 shows few refusals and short build queues.

## Alternatives considered, not pursued

- **Raise the cap in the standing rules now:** no data on refusal or build-queue cost above two agents.
- **A worktree per agent:** each needs its own loaded solution and a merge step, which loses the shared
  server's validation across slices.
- **Relaxing only the disjoint-files rule:** done on 2026-12-10; it does not raise throughput past two agents.

## Open questions

- Does a long run of queued `Build` calls hit a tool timeout with 3 or more agents? Not measured.
- Per-wave commit or per-slice hunk staging? Per-wave is simpler but makes a bad slice harder to isolate.
- Can one orchestrator track 3 or more foreground children reliably? Untested.

## Cost / risk

Touches `dispatch-implementer` ("Concurrent C# dispatches"), `orchestrator.md` and
`reference_autonomous_run_conventions.md` for the trial plan only (as run rules in the plan doc). Risk:
retry churn in weaker implementers, and a coarser rollback unit.

## Related

- `reference_autonomous_run_conventions.md` ("Dispatch modes")
- `.claude/skills/dispatch-implementer/SKILL.md` ("Concurrent C# dispatches")

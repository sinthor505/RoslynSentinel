# Have every session confirm it is in the expected checkout before it writes or commits

**Status:** PROPOSED 2026-12-12. Awaiting review; nothing built.

## Motivation

Running each implementation session in its own git worktree is under consideration, to stop sessions
colliding in one tree. It adds a new way to fail: working in the wrong checkout without noticing.

Three things decide where work lands, and they can disagree:

| What | Decides | Read it with |
| --- | --- | --- |
| Expected checkout | Where the run is meant to happen | A record on disk (does not exist yet) |
| Session folder | Built-in file tools and shell | `(Get-Location).Path` |
| Server's loaded solution | MCP reads, writes, builds, tests and git | `McpServerStatus`, field `solutionPath` |

The server restarts in normal use: idle restart (enabled here at 15 minutes), `StopServer`, `/mcp`
reconnect, tab close and reopen, VS Code restart. On start the launcher adds the main checkout's
solution when its folder is inside the main checkout
([roslynsentinel-mcp-launch.ps1:801](../../../scripts/roslynsentinel-mcp-launch.ps1#L801-L813)). So a
restarted server may load main while the session is in a worktree. Hypothesis: it depends on which
folder the client starts the new server in, which is untested.

## Proposal

Instruction changes only. No server or launcher change.

### 1. Record the expected checkout

A `Worktree: <absolute path>` line (or `Worktree: main`) in the run tracker and in the handoff entry.
Both live in the **main** checkout's `.claude/handoff/`: the folder is git-ignored, so a worktree does
not have it, and a reopened session starts in main. No record means main.

### 2. The check

1. Read `solutionPath` from `McpServerStatus` and the shell's current folder.
2. Both must be in the expected checkout.
3. On a mismatch, repair before doing anything else: `LoadSolution` with the expected checkout's
   `.slnx`, `EnterWorktree` with its path (or `ExitWorktree` for main), then check again.
4. If the expected worktree no longer exists, stop and report. Never carry on in main.

### 3. When to run it

- At session start and after a resume or compaction.
- Before the first write or dispatch of a run.
- Before every commit (the server's git tools act on the loaded solution's repository).
- After any sign of a restart: `isFreshStartup`, a "no solution loaded" error, a reconnect notice.

### 4. Where the text goes

| File | Change |
| --- | --- |
| `CLAUDE.md` | The short rule below |
| `docs/current/references/reference_autonomous_run_conventions.md` | `Worktree:` line in the tracker layout; the full procedure |
| `implement-plan` | Write the line at tracker creation; check before the first dispatch and each commit |
| `dispatch-implementer` | The brief names the expected checkout; the subagent checks before its first edit |
| `wrapup` | The handoff entry carries the line |
| `todo-punchlist`, `commit`, `peer-coordination` | One-line pointer to the rule |

Draft for `CLAUDE.md`, which is at 14.4 KB of its 15 KB budget, so it cannot grow much beyond this:

```markdown
## Checkout check

At session start, after resume, compaction or a server restart, and before committing, confirm that
`McpServerStatus` `solutionPath` and the shell folder are both in the expected checkout (the
`Worktree:` line of your tracker or handoff, else main). Fix a mismatch before writing
(`LoadSolution`, `EnterWorktree`); if the worktree is gone, stop and report.
```

### 5. Optional: have the SessionStart hook show it

The hook already lists open handoffs. It could also print the session folder and each entry's
`Worktree:` value, so a reopened or compacted session sees them without remembering to look. The hook
cannot see the server's loaded solution, so step 1 of the check still applies.

## What this does not cover

A restart the agent does not notice. An idle restart between a check and the next write gives no
reliable signal, and checking before every write would add a round trip to each one. The fix for that
is on the server: save the loaded solution per tab, as toolsets already are
([plan_tab_scoped_toolset_persistence.md](../plans/closed/plan_tab_scoped_toolset_persistence.md), which
names the solution path as something the same folder could hold), and let it override the launcher's
automatic `--solution`. Recommended as a follow-up; this proposal stands without it.

## Alternatives considered, not pursued

- **A worktree path parameter on the `McpServerControl` restart.** Covers only requested restarts, not
  idle restarts, reconnects, tab reopen or VS Code restart.
- **The launcher creates and selects the worktree.** It runs on every server start, not once per
  session, and it cannot move the session, so built-in tools would stay in main.
- **An `OpenWorktree` tool** (create or reuse, copy ignored files, load, return the `EnterWorktree`
  call). Useful for setup, separate from this check.
- **Check before every write.** A round trip per write.

## Open questions

- Which folder does a respawned server start in after `EnterWorktree`?
- Does a session stay in an entered worktree across tab reopen and VS Code restart?
- Do write tool responses carry `solutionRoot`, as `Search` responses do? If so, an agent can spot a
  wrong checkout at no cost.
- Are worktrees adopted at all? They also need a way to land work (the server has no merge or rebase),
  ignored files copied in, and `enforce-dogfood.ps1` covering sibling checkouts. None is in this
  proposal.

## Cost / risk

- Documentation and skill text, plus an optional hook change.
- One status call and one shell call per trigger, in every session, with or without worktrees.
- Instructions can be skipped, and weaker models are the likeliest to skip them.

## Related

- [proposal_peer_session_conflict_resolution.md](./proposal_peer_session_conflict_resolution.md) --
  considered a worktree per session and did not pursue it.
- [plan_tab_scoped_toolset_persistence.md](../plans/closed/plan_tab_scoped_toolset_persistence.md)

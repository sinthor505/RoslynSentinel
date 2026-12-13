# Record a run's worktree in its plan and tracker, and check the checkout at the steps that write

**Status:** PROPOSED 2026-12-12. Rewritten after a live probe; nothing built.

## Motivation

Running each implementation session in its own git worktree is under consideration, to stop sessions
colliding in one tree. It adds a new way to fail: writing to the wrong checkout without any error.

Two things decide where work lands, and a probe showed they move independently:

| What | Decides | Read it with |
| --- | --- | --- |
| Session folder | Built-in file tools and shell | `(Get-Location).Path` |
| Server's loaded solution | MCP reads, writes, builds, tests and git | `McpServerStatus`, field `solutionPath` |

The worst case seen: after a tab close and reopen the session was still in the worktree, but the new
server had loaded main. It reported `Loaded` with `isFreshStartup: false`, so every MCP write, build,
test and commit would have acted on main with nothing to say so.

## Proposal

Instruction changes only. The expected checkout is written down once, and the check is written next to
the steps that write, so it works whatever caused the mismatch and needs no restart detection.

### 1. Record the checkout

- **Plan:** a `Worktree: ..\RoslynSentinel-wt-<slug>` line (or `Worktree: main`), relative to the main
  checkout. Commit it on master **before** creating the worktree, so both checkouts have it and a fresh
  session in main can find it.
- **Tracker:** the same line at the top. This is the working source of truth during the run.
- **Tracker location:** the **worktree's** `.claude/handoff/`, because a session inside a worktree
  cannot edit main's files with the built-in tools. Before entering, add one line to main's
  `.claude/handoff/INDEX.md` pointing to it.
- **Closing:** the folder is git-ignored, so removing the worktree deletes the tracker silently. Copy it
  to main first.

### 2. Create and enter the worktree

A sibling folder of the main checkout, never inside it (the launcher loads main's solution for any
folder inside). Then `EnterWorktree(path)`, then `LoadSolution` on the worktree's `.slnx`. The skill
states the `EnterWorktree` call outright, because that tool is used only on an explicit request or
project instruction.

### 3. The check

1. Compare `solutionPath` and the session folder with the tracker's `Worktree:` line.
2. On a mismatch, repair before anything else: `LoadSolution` for the server, `EnterWorktree` (or
   `ExitWorktree` for main) for the session, then check again.
3. If the worktree no longer exists, stop and report. Never carry on in main.

Run it **when resuming a run, before each dispatch and before each commit**. A dispatched
implementer runs it before its first edit.

### 4. Where the text goes

Each instruction sits at the step it guards, not in a general section.

| File | Change |
| --- | --- |
| `docs/current/templates/plan.md` | The `Worktree:` line |
| `docs/current/references/reference_autonomous_run_conventions.md` | The line and location in the tracker layout; the check, written once |
| `implement-plan` | Section 4: create, record, enter, load. Section 5: the check before each dispatch and commit. Section 6: copy the tracker out, remove the worktree |
| `dispatch-implementer` | The brief names the expected checkout; the check is its first step |
| `wrapup` | The handoff entry carries the line |

`CLAUDE.md` gets no new section. It is at 14.4 KB of its 15 KB budget.

## Probe results (2026-12-12)

Sibling worktree `..\RoslynSentinel-wt-probe`, entered with `EnterWorktree(path)`.

| Observed | Result |
| --- | --- |
| Server after `EnterWorktree` | Still has main loaded. |
| Server after `ExitWorktree` | Still has the worktree loaded. |
| Server after `StopServer` in the worktree | Starts in the worktree folder; `NotLoaded`; `eolMode: auto`, not `crlf`. |
| Tab close and reopen | No keep-or-remove prompt. Session still in the worktree. New server loaded **main**, with no sign of a mismatch. |
| Enabled tools after a restart | `GitRemote` was off again. No file in the tab state folder. |
| Transcript | Moves to a project folder named after the worktree, and back on `ExitWorktree`. |
| Built-in `Edit` of a main file from the worktree | Refused, also after the reopen. |
| Dogfood hook, built-in `Read` of a main `.cs` | Blocked. |
| Dogfood hook, built-in `Read` of a worktree `.cs` | **Allowed.** |
| Gitignored files in the worktree | `agent-identity-hook.exe` and `settings.local.json` absent; MCP calls still ran. |

Not tested: VS Code restart (the check does not depend on the answer).

## Required before worktrees are used, not covered here

- **Landing the branch.** The server's git tools have no merge or rebase.
- **The dogfood hook.** `enforce-dogfood.ps1` treats only its own checkout as the repo.
- **Line endings.** A server restarted in a worktree writes with `eolMode: auto`.

## Alternatives considered, not pursued

Deferred until the written check proves to be skipped in practice:

- **Hooks** that record moves (`PostToolUse` on `EnterWorktree`, `LoadSolution`), advise on
  `SessionStart` and warn on writes or commits from the wrong folder. A hook cannot ask the server
  what it has loaded, and no hook fires when the server restarts.
- **The server saving its loaded solution per tab**, as toolsets are
  ([plan_tab_scoped_toolset_persistence.md](../plans/closed/plan_tab_scoped_toolset_persistence.md)).
  It would have to be found by session id too: a reopened tab gets a new tab key.

Not pursued:

- **A worktree path on the `McpServerControl` restart.** Covers only requested restarts.
- **The launcher creates the worktree.** It runs on every server start and cannot move the session.
- **A general rule in `CLAUDE.md`** triggered "after a restart". The reopen gave no sign of one.
- **Check before every write.** A round trip per write.

## Open questions

- Does a dispatched subagent start in the worktree the session entered? Untested.

## Cost / risk

- Documentation and skill text only.
- One status call and one shell call per check, in worktree runs.
- An instruction can be skipped, and weaker models are the likeliest to skip it.
- A stale record sends work to the wrong place with confidence; closing a run must update it.

## Related

- [proposal_peer_session_conflict_resolution.md](./proposal_peer_session_conflict_resolution.md) --
  considered a worktree per session and did not pursue it.

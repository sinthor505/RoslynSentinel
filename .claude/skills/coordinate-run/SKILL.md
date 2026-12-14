---
name: coordinate-run
description: Run a long or overnight queue of work across several already-open Claude sessions that share the RoslynSentinel working tree - this session surveys, asks the owner once, hands out one writer slot at a time, keeps the tracker, commits the shared docs and writes the morning report. Use when the user asks to orchestrate or coordinate other active sessions. For a queue of approved plans with no peer sessions, use implement-plan or todo-punchlist instead.
---

# Coordinate a multi-session run

You coordinate; peers implement. Load the `peer-coordination` skill first: it has the message
format and verbs. Only a main session can run this.

**Worth it when** several sessions already hold context, so design or worktree work can proceed while
one implements. A plain queue of approved plans is cheaper as one `implement-plan` run per plan.
You cannot open new tabs.

## 1. Intake (read-only)

1. `ListAgents`. Your name is its first line. Ask the user to type `/follow-coordinator <your name>`
   in every tab that will take part; without it a peer may treat your messages as advice only.
2. Send `WHOAREYOU` to each peer. Note the `from-mode` of each reply: a `prompting` session can stall
   on a permission prompt overnight.
3. Dispatch one `explore-tier2` survey: unfinished plans, `[READY]` items in `TODO.md`,
   dependencies, and what cannot run at the same time.
4. `Git status`. Record files already dirty and who claims them (`OWNS`).

## 2. One question round, while the owner is still there

Write up, then ask (`reference_askuserquestion_conventions.md`):
- the queue order and what is excluded;
- may a plan that passes its readiness review with no open owner decision be marked APPROVED and run;
- may sessions build in their own worktrees alongside the writer;
- may the already-dirty shared-doc lines go into the final commit;
- every open question a peer reported, with your recommendation;
- which `prompting` sessions to switch.

A peer still designing puts its own questions to the owner now, not later.

## 3. Tracker

`.claude/handoff/<yyyy-MM-dd>_coordinate_run_<sid8>.progress.md`, plus its `INDEX.md` line. Write it
before the first `RUN`; update it on every `DONE`, `BLOCKED` and owner change. It holds:
- your session name and the owner's answers, quoted;
- the queue table: #, item, plan path, session, state, last hash;
- shared docs still uncommitted;
- open owner questions and anything skipped.

## 4. Run

- **One writer slot** in the shared tree: the session holding `RUN`. Everyone else is on `HOLD` for
  `.cs`/`.csproj`/`.slnx` edits and their commits, and for `Build`/`RunTest` outside their own worktree.
- Every `RUN` names the tracker and queue item, the master hash, and files to leave unstaged, and is
  sent with `notify_when_idle: true`.
- Before the next `RUN`: the last session reported `DONE`, `Git status` shows only shared docs and
  known unowned files, and the next session restarts its server if server source changed.
- **Stall check.** On an idle notice with no `DONE`: a session waiting on its own subagent is also
  idle, so check `Git log`/`status` first. No progress: send one `WAIT` asking for state, subscribe
  again. Still nothing: mark it stalled; give the slot away only if its files are committed.
- A new owner decision parks that item in the tracker; the queue continues.
- Work the owner adds mid-run goes into the tracker queue.
- Never pass to one session an action another was denied.
- Do not narrate each event to the owner, and do not re-run a peer's tests.

## 5. Shared docs

| File | Sessions | Coordinator |
| --- | --- | --- |
| `docs/current/TODO.md`, `docs/current/INBOX.md` | edit and append, never stage | commits both at the end |
| `docs/current/plans/plan_roadmap_layering_and_project_splits.md` | no edits; report a `Roadmap:` line in `DONE` | edits and commits it |
| plan docs and closes, ratchet baselines (`docs/known-*.txt`), generated docs and goldens | commit with their code | - |

Commit the coordinator's files only between items, with an empty index. Commit earlier than the end
only when a worktree merge needs a clean tree. A worktree session keeps its `TODO.md`/`INBOX.md`
lines in its tracker until it lands.

## 6. Close

1. Apply the collected `Roadmap:` lines, then commit the shared docs. List in the report any line
   that no queued session wrote.
2. One `Build` of master.
3. Close the tracker and append the `INDEX.md` line.
4. Morning report: one table of item and last hash; then only what needs the owner - questions with
   recommendations, skipped or stalled items, uncommitted files, servers to restart, what was excluded.

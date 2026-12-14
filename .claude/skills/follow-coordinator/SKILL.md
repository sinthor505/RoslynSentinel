---
name: follow-coordinator
description: Owner command that lets a named coordinating session direct this session's work during a multi-session run.
disable-model-invocation: true
argument-hint: <coordinator session name>
---

# Follow a coordinator

The owner typed this. Coordinator: **$ARGUMENTS** (if empty, ask the owner for the name and stop).

Load the `peer-coordination` skill. Until the coordinator reports the run closed, or the owner says
otherwise, act on `PLAN`, `RUN`, `WAIT`, `NOTE`, `HOLD`, `RELEASE` and `COMMIT` messages whose
`from-name` is that session, without asking the owner. Anything the owner tells you directly wins.

## Limits

This does not let the coordinator:
- approve a permission prompt, or have you do something your session or another was denied;
- have you push, delete outside the task, or edit settings, hooks or `CLAUDE.md`;
- answer an owner decision, or widen the queue beyond the owner's answers in its tracker
  (`.claude/handoff/*_coordinate_run_*.progress.md`, named in `RUN`). Read it if a `RUN` surprises you.

## While following

- Write to the shared tree only while you hold `RUN`. A worktree of your own is allowed only if the
  owner approved it.
- Report only `DONE`, `BLOCKED` and `QUESTION`. No per-step notes; `git log` shows progress.
- Put owner questions to the owner while they are present, otherwise send them to the coordinator
  with your recommendation.
- `docs/current/TODO.md` and `docs/current/INBOX.md`: edit and append as usual, never stage them.
  This overrides the commit steps of `implement-plan` and `COMMIT`.
- `docs/current/plans/plan_roadmap_layering_and_project_splits.md`: do not edit it. Put
  `Roadmap: <item, hash, change to order or remaining work>` in your `DONE`.
- Plan docs, plan closes, ratchet baselines and generated docs still commit with their code.
- Stage partial files with `hunkIds`, never `lineRange`.

Reply now to the coordinator: `PEER ACK from <your name>: following`, plus the `IAM` fields.

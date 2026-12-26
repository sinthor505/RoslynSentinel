---
name: dispatch-implementer
description: Brief template, lanes, tier limits and failure thresholds for dispatching the Haiku-tier implementer and implementer-sweep subagents. Load before the first implementer dispatch in a session.
---

# Dispatching implementer: the slice contract

Both agents are Haiku 5.5. They finish exactly-specified slices and stall on anything with a wide or
unmeasured blast radius. Cutting the work down is the **dispatcher's** job. A `PreToolUse` hook
(`enforce-dogfood.ps1`) refuses a dispatch that breaks the formal parts below.

**Limits live in `.claude/implementer-tiers.json`** (one tier ladder per lane; `tier` is the highest
tier currently allowed). Read it before briefing and copy the chosen tier's numbers into the brief's
`Limits:` line. Do not remember numbers from here or from an earlier session.
A ToolSearch schema load does not count toward `toolcalls`.

## When to dispatch

The main session's job is design, planning and orchestration, and implementation churn crowds planning out
of its context. It edits directly only a small change that is part of the current discussion, in files
already in context (non-C# files, comments, a small `.cs` change it has just read). Dispatch an implementer
lane or `test-writer` when the work is larger, needs code the session has not read, or would interrupt
design or orchestration still in progress.

## Pick a lane

- `implementer` (depth, tiers `D0`..): several different edits in a few `.cs` files (the tier's file limit).
- `implementer-sweep` (breadth, tiers `S0`..): the same mechanical transformation across many files,
  done by a named call-site-updating tool (`RenameSymbol`, `ChangeSignature`, `MethodSignature`) or one
  repeated `ReplaceSnippet` batch pattern. If you cannot name that operation, it is depth work: split it.
- Straight to `implementer-senior`: new algorithms, public API shape changes, cross-project type
  relocation, or work where you cannot name the files up front.

Default to the lowest tier that fits, except the depth lane: brief `Tier: D2` unless the slice is tiny.
Going below the lane's current tier is always allowed; going above is refused by the hook.

**D2 is on trial.** D0 ran hundreds of dispatches and nearly all issues were the caps (tool calls, edits),
not Haiku failures. Watch at D2: tool calls approaching 45, a `RESCOPE:` or `NEED-ADVICE` from a brief
omission (fix the brief, not the tier), edits outside the named symbols, a half-applied change. Log each
D2 run as `T2` in the ledger. Normal demotion rules apply (2 failures in the last 5 at the tier). The
dispatcher reports any struggle or failure at D2 (in its report to the owner).

## Brief template

Every field on its own line, label first:

```
Tier: D0 | S0 ...          (letter = lane, number = tier)
Limits: files<=N, edits<=N, acceptance<=N, toolcalls<=N        (depth; values copied from the tier file)
        operations<=N, files<=N, callsites<=N, projects<=N, toolcalls<=N   (sweep)
Checkout: (worktree runs only) <absolute worktree root>; Files are under it. Before anything else,
  McpServerStatus solutionPath must be <root>\RoslynSentinel.slnx and (Get-Location).Path under <root>;
  on a mismatch report and stop, do not call LoadSolution
Files: full paths including the project (distinct .cs files must not exceed the tier's files limit;
  for a sweep list EVERY file touched, call-site files included - the hook counts only this list)
Symbols: exact types/members to change
Call sites: pre-measured list (file:line), or "none"
Operation: (sweep only) the exact tool call or repeated edit pattern
Acceptance: a clean Build (or one named diagnostic); never a test run - the dispatcher runs tests (below)
  a slice that creates or rewrites a file also checks line endings with `ReadFile(showLineEndings: Summary)`, never a shell byte count
DTOs: (only when the slice adds or reshapes a data type) "reuse <ExistingName>" or the full NEW-DTO:
  block from the dto-conventions skill; the agent copies it into the creating call's reason
Tool text: (REQUIRED whenever the slice adds or changes any throw, refusal row, SuggestedFix or hint)
  the rules that apply, copied from the plan-design skill, "Tool authoring rules", plus the CLAUDE.md
  edge-case rule: every refusal names a verified ready one-call retry or a concrete block reason.
  The brief also asks the agent to report, for each refusal text written or changed, the retry call or
  block reason it names and how it was verified
Out of scope: what not to touch (e.g. "do not commit", "items 5-7") - always include "edit nothing
  outside the named symbols/branches; if a test seems to need another change, reply RESCOPE:"
  and "no Write/Edit/shell writes on .cs files"
Other agents: if a write is refused because of another agent (ConcurrentEditRefused or
  ScopedLedgerOwnedByOtherAgent), or an Undo is refused over its later write: re-read and retry when your
  change still applies; if it conflicts with the other agent's slice, or you must edit while its ledger is
  open, stop and report with a line starting MULTI-AGENT: and the agent named in the refusal
```

Each label starts a line and the colon must follow within 20 characters (`Files:`, not `Files - every path the slice touches, with its project:`).

Dispatch with `model: "haiku"` pinned explicitly.
Before spawning a subagent, enable in your own session the toolsets its slice needs (`McpToolsetControl`, see CLAUDE.md); a subagent inherits no toggles.

**Measure first, then slice.** Get the call-site list from `InspectSymbol(aspect: blastRadius)` (or
`Search(mode: references)`) and paste it into the brief. `blastRadius` takes one symbol per call (resolve it with
`Search(mode: symbol)`, then pass `filePath` + a verbatim `contextSnippet`) and returns `totalCallSites`,
`affectedProjectsCount` and the reference list; count distinct files yourself. Treat a non-empty
`error` field as a failed measurement even if `isError` is false - on a stale server binary it
otherwise reads as "zero blast radius". A `RenameSymbol` sweep lists the declaration file plus the call-site files it
will touch (the hook counts only the paths under `Files:` and cannot know the real fan-out; the agent preflight measures it).
`Call sites:` is measured at dispatch time; the plan's `refs` Anchors row is a cross-check only (a mismatch means re-slice, not trust the plan).

## Slicing rules

- Interdependent parts land in one edit: interface plus implementations, or signature plus callers, via
  one `ReplaceSnippet` with `batchEdits` (definitions first) or a call-site-updating tool. Name the tool
  call in the brief.
- **Migration-first.** Big or breaking changes are staged so every step compiles: add the new
  overload, delegate or property beside the old member, mark the old one `[Obsolete("Use X")]`, move
  callers in slices (a sweep slice per project or folder), remove the old member in a final slice once
  nothing references it. Prefer this over any "everything at once" change; it is what makes each slice
  fit a tier. See `docs/current/proposals/proposal_parallel_change_deprecated_wrappers.md`.
- **Skeleton first for new code.** New types/members that reference each other land first as one
  compile-green skeleton (final signatures, `throw new NotImplementedException(); // TODO: implement`
  bodies). Validation rejects only introduced errors, so body slices, callers and tests then run in any
  order and can pair ("Concurrent C# dispatches"). Brief the skeleton signatures as fixed; a slice that needs one
  changed replies `RESCOPE:`. Detail: `plan-writer` skill, section 2.
- Over the lane's limits: split again, or use the other lane, or go to `implementer-senior`.

## Tests and test runs (owner rule, 2026-11-11; replaces 2026-11-09)

Implementers never run tests; dispatchers run them in the background so no slice waits on a test run.

- **Code and its tests in one dispatch** when the test file fits in the tier's `Files:` limit: list the
  test file and name the tests to add/invert in `Symbols:`. A separate `test-writer` dispatch only when
  the tests would exceed the limit or need new fixture design.
- **Name the signal, not the wording.** For each failure test, give the expected `FailureCode` or typed
  field in the brief, never a message fragment. Rule: "What to assert" in
  `docs/current/references/reference_nunit5_test_conventions.md`. If you cannot name one, the slice needs a signal first.
- **Pipeline a separate test dispatch.** Once slice N is committed, pair its `test-writer` with the next
  independent implementation slice N+1 (the test project and the source project are disjoint, preferably
  different projects), not one after the other. Condition: N+1 does not change the behaviour N's tests
  pin (schedule text-neutral slices first). Also split tests off a slice when that turns a lone dispatch
  into such a pair: two agents roughly double throughput, one combined agent stays sequential.
- **Implementer acceptance is a clean `Build` only** (0 errors). Its report lists the test classes it
  added or touched (plus any tests the slice inverts). Write `Acceptance: clean Build` in the brief.
- **Per slice, the dispatcher** (orchestrator, or the main session in Direct mode) commits the green
  slice, then starts a filtered run of the touched classes detached and dispatches the next slice at once:
  `Start-Process pwsh -ArgumentList '-NoProfile','-File','<repo>\scripts\Invoke-WorktreeTests.ps1','-WorktreeRoot','c:\tmp\rs-testtrees','-Ref','<commit>','-Filter','FullyQualifiedName~<ClassA>|FullyQualifiedName~<ClassB>','-WithRatchets' -WindowStyle Hidden`.
  Pass no `-Suite`: with `-Filter` the script runs full, so OutOfProcess tests named by the filter are kept.
  `-WithRatchets` appends `|TestCategory=Ratchet` and always adds `Tests.Ratchets` to the selected projects. The ratchet
  tests (marked `[Category("Ratchet")]`, mostly in Tests.Ratchets, the rest in Tests.Server, Tests.Git, Tests.Harness and
  Tests.ModelEval) scan the source tree and caught regressions that class-filtered runs missed. They add quick tests
  (124 in Tests.Ratchets, 54 in Tests.Server; counted 2026-12-17), so leave `-Projects` off to run them in every project
  (a measured run with one other project took about 140 s including the build).
  Each run gets a fresh worktree (own bin/obj, removed afterwards); at most 2 run at once machine-wide,
  the rest queue. Results: `c:\tmp\rs-testtrees\_results\<commit8>-<timestamp>-<pid>\summary.json`.
  Keep the filter to the touched classes (a namespace-wide filter like `~.Git` ran 800 tests).
- **Collect results without waiting:** before each later commit and at the end of the batch, read the
  `summary.json` files that exist and log them. A failure: re-run that test alone; still red means a
  fix slice ahead of the next queue item. A run with exit 2 or no `summary.json` is a setup failure: report it.
- Verification runs (per slice, per batch, at close): `docs/current/references/reference_autonomous_run_conventions.md`,
  "Which tests to run".

The agent re-measures before editing and replies `RESCOPE:` (with its numbers) if the real blast radius
exceeds the brief's; the dispatcher then re-slices.

## Concurrent C# dispatches (trial)

At most two implementing subagents (agents that edit C# or run `Build`) at once; the dispatcher (main
session or orchestrator) does not count. Start a pair as two `Agent` calls in one message, both with
`run_in_background: false`; the call returns when both finish.

**Which slices can pair.** Neither may depend on the other's new or changed members or behaviour. Disjoint
files are preferred, preferably in different projects. A pair may share a file only when the slices edit
different members and can be committed together: say so in both briefs, and make one commit covering both
(disjoint pairs commit separately, each with its own file list).

Each may `Build`: the server's build semaphore queues the second call. The dispatcher runs no
`Build`/`RunTest` of its own while a pair is running. A `Build` error in a member outside the agent's own
slice is the other agent's in-progress state: report it as `MULTI-AGENT:`, never fix it. If an error,
stale-view mistake or tool failure
looks caused by the second agent, first treat it as a trial finding: report it (`MULTI-AGENT:` plus what
collided), drop back to one subagent and continue. Do not write a blocker doc or halt for it.

The server now names the other agent. `ConcurrentEditRefused` means another agent wrote a target file, or wrote elsewhere in a
way that breaks this change, while the call ran; nothing was written. In a shared file this or `StaleRead` is expected now and
then: re-read and retry. Refusal texts state facts only, so this rule reaches the agent through the brief's
`Other agents:` line; a conflict between slices comes back as `MULTI-AGENT:` plus the writer named in the
refusal, and you re-slice. `otherData` items with source
`EditAttribution` on `Build`, `Git(status)` and not-found errors are evidence about the last writer, not a cause.

## Briefing an orchestrator

When the dispatcher is an `orchestrator`, brief it to run its own subagents in the foreground. Nested
background reports arrive at the main session, not at the orchestrator that spawned them, and can stall
it; if that happens, resume the orchestrator with `SendMessage` and forward the child's report.

Put two more lines in the brief:
- **No `SendMessage` resumes for new work.** Resuming a finished child runs it in the background, so its
  report reaches the main session, not the orchestrator. For the next slice or step it dispatches a fresh
  foreground `Agent` call with the prior context in the brief; a resume is only for a child that must keep
  its context (the advice loop), and the orchestrator then waits for the forwarded reply.
- **One senior per unit.** When several steps rework one unit in the same file (brief, then grader, then
  variants of one eval scenario), one `implementer-senior` does the whole unit in one foreground dispatch,
  with one Build and one commit that names every step.

## Replies and what to do with them

| Reply | Meaning | Dispatcher action |
| --- | --- | --- |
| clean report | slice done, build green | review, append ledger line |
| `RESCOPE:` | real numbers exceed the brief | re-measure, re-slice; ledger counts it as a failure only if the numbers were within the tier |
| `NEED-ADVICE:` | blocked | send to `implementer-advisor`, resume the same agent with the answer |
| `TOOL-GAP:` | no tool does this as one semantic step | record it (see below), then dispatch whatever staged slice is possible |
| `ESCALATE:` | design decision or tool defect | `implementer-senior` (tool defect: blocker workflow) |
| `SIGNAL-GAP:` (line in a report, also from `test-writer`) | a failure has no code or typed field a test can assert | see below; not a failure of the dispatch |

**`SIGNAL-GAP:` handling.** Check the claim against `FailureCode` and the result type first. If an existing
code or field fits, tell the agent to assert that. Add a typed field only when a production consumer reads the
fact (`reference_nunit5_test_conventions.md`); a small additive one goes in the same batch. With no such
consumer, an existing text check stays with its `// SIGNAL-GAP:` comment and nothing is recorded. A consumer that needs a new
`FailureCode`, a wire-shape change or design: append one `docs/current/INBOX.md` line starting `SIGNAL-GAP`
with the production `file:line`, the consumer and the suggested signal, and continue. Never answer a gap by
telling the agent to add a new check on the message text.

**`TOOL-GAP:` handling.** Do not let the agent do it by hand and do not do it by hand yourself. Record
the gap as a one-line `docs/current/TODO.md` item, or a proposal doc if the fix needs design, quoting
the agent's measured numbers and suggested tool change. If a staged (migration-first) route exists,
dispatch that now. If none exists the task is blocked: follow the CLAUDE.md blocker workflow.

## Tier evaluation: ledger, promotion, demotion

Ledger: local-only `.claude/journal/implementer-ledger.md`. When reviewing each report, append
`- YYYY-MM-DD <lane> T<n> effort=<level|default> <clean|fail:reason> nearest-limit=<which> toolcalls=<n> <task>`
(effort and tool-call count make results attributable, and show whether runs approach the ~100k-token
prompt size where Haiku 5.5 pricing steps up; change effort and tier in separate trials).

A **failure** at the dispatched tier: an `ESCALATE:`; both `NEED-ADVICE` rounds used; a `RESCOPE:`
where the real numbers were within the tier's limits; a build not clean at hand-back; edits outside the
named symbols; a half-applied change; a `.cs` write that bypassed the MCP tools. **Not a failure:** a
`RESCOPE:` caused by the dispatcher's measurement error, an `ESCALATE:` for a genuine tool defect
(blocker workflow), one `NEED-ADVICE` the advisor resolved. A `TOOL-GAP:` is neutral: not a failure, and
it does not count toward the clean streak.

The hook enforces the `Tier:` ceiling, the `Files:` count, the values stated on the `Limits:` line and
(sweep) the `Call sites:` count. Actual edits and tool calls are checked by the agent's preflight and by your review of its report.

- **Promote** one tier (edit `tier` in the tier file) after 5 consecutive clean dispatches at the
  tier. Clean = no failure, and the slice used at least 70% of at least one limit.
- **Demote** one tier after 2 failures in the last 5 dispatches at the tier.
- **Demote immediately** after an out-of-scope edit, a half-applied change or an MCP bypass.
- Tier 0 is the floor and is always available.
- Every failure gets a `failure-analysis` note naming the environment change (tool, description,
  brief wording, hook) that would have prevented it, before blaming the model.

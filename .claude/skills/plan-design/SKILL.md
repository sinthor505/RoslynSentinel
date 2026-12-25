---
name: plan-design
description: Interactive design session that turns an idea, proposal, finding or issue doc (or a fresh chat) into an APPROVED plan that /implement-plan can run with no open questions - grounds every claim in current source, classifies each open question (owner decision, investigation, probe, implementer default), settles them one by one, reviews the design against the design checklist, designs tests and measurement up front, writes the plan with the plan-writer checks and passes an independent readiness review. Use when the user says "design a plan for <doc>", "flesh out <proposal>", "plan-design" or wants to turn an idea into an implementable plan. Never implements.
---

# Plan design

Goal: one or more `docs/current/plans/plan_<slug>.md` at Status `APPROVED` that a fresh session can
run with `/implement-plan` without asking anything. The owner is present throughout, so ask freely.
The session never edits C# and never dispatches implementers; probes and spikes live under the scratch
root, never in the repo. CLAUDE.md applies (ASCII only, doc genres per
`docs/current/templates/README.md`, `Git` scope `listed`). The design rules are
`docs/current/references/reference_design_review_checklist.md`; read it before phase 2.

**State lives in the draft plan.** Create it at the end of phase 1 and keep it current: every answer
goes into its `## Decision` log at once, every open question sits in "Risks and open decisions", and
the Status line reads `DRAFT <date>. plan-design phase <n>: <k> of <m> questions open.` After
compaction or in a new session, re-invoke this skill on the draft plan and resume from its Status line.

## Tool authoring rules

Settle these in the design, and write the ones that apply into every step that adds or changes a tool's
errors, hints or not-found text, so the implementer brief carries them.
- Never leak raw exceptions, stack traces or internal paths into a tool's `ResultError`; catch at the
  tool boundary and return a structured, actionable error.
- A not-found/zero-result error rules out scope, name-shape, container and kind mistakes before claiming
  absence, states what was searched and names the next call.
- Tool error and hint text carries facts and options only, never policy ("stop", "do not create", "MUST",
  "if your task is..."): it serves every caller; policy belongs in prompts. Detail:
  `docs/current/references/reference_tool_error_text_facts_options_policy.md`.
- Compile gate: `validateOnApply:false` exists on text tools only (the write lands and returns the errors
  it newly introduced); semantic tools are always strict and get no such flag. One batch call is one
  atomic set under its tool's gate; an item loop skips the failing item and reports it.

## Asking the owner

Read `docs/current/references/reference_askuserquestion_conventions.md` before the first question. It
decides ask versus decide-and-report, and holds the question format, the dialog rules, "Step back instead of
asking again" and the "Direction check" format. Never fill a round with questions its first section says to
decide.
## 1. Intake

- **From a doc:** read it. State back, in a few lines, the goal, the non-goals and what "it worked"
  would mean. Correct with the owner before going on.
- **From a fresh chat:** a short interview, one topic per question: the problem and its evidence, the
  constraints (hardware, hosts, layering, other plans), what "it worked" means, what is out of scope.
- If the owner is unsure whether to do it at all, write an idea or proposal doc instead (template) and
  stop; that is a valid outcome.
- **Original intent.** Write the plan's "Original intent" section with the owner: the goal, the non-goals,
  hard requirements kept apart from aims, why the work is wanted, and the parent plan's target state (link
  and one sentence). Only the owner changes it later; the direction checks compare against it.
- Create the draft plan from `templates/plan.md`: Problem (linking the source doc), Original intent, an empty
  Decision log, the questions known so far in "Risks and open decisions". The source doc stays as is.

## 2. Ground

**Scale the depth to the tier and the likelihood** (CLAUDE.md, "Edge cases follow likelihood and tier").
A clear refusal is cheap and safe; untested functionality is added when it bites. So ground in full only
what a Basic tool does in common use. For an Advanced or Experimental tool, or a case a caller is
unlikely to hit, take one line per anchor ("exists at file:line" or "unverified") and stop: no
exhaustive list of scenarios, no data-flow or caller tracing, no per-member classification, no
reproduction. Tell the explorer this limit in its brief, and have it name the cheapest safe refusal for
each such case instead of the full fix. Unsure whether an area is in scope: ask the owner once, in
general, before dispatching anything.

Dispatch one `explore-tier2` (`model: sonnet` if the work crosses projects or the doc is long) with
the doc path, the checklist path and this brief. Per claim or anchor in the doc, one line:
- verified (current `file:line`), stale (what changed, with the commit), or hypothesis (untraced);
- numbers: reproducible from the named file or script, or not;
- definitions: every term, attribute, flag or setting the design depends on (what an annotation
  means, current sampler or penalty values), with its definition and source, or "undefined";
- prior attempts: `closed/` folders, `CLOSED.md`, `git log` for the doc ID and the key symbols;
- related docs: search all of `docs/current/` (plans, proposals, designs, ideas, issues, findings, blockers,
  `closed/`) by subject and by the key symbols, not only by the doc's own links. Return a table: doc, relation
  (overlaps, depends on, contradicts, superseded, touches the same files), effect on this design;
- overlaps: TODO.md and INBOX.md entries, plans IN PROGRESS in the same area (especially ones
  splitting or moving the files this design touches), dirty files or peer sessions there (`ListAgents`).
  Record in the draft plan the owning session, the files another session holds and, for an A/B or any
  baseline-dependent step, how the baseline is pinned (a commit or checkout, never a HOLD message);
- known defects: INBOX.md, TODO.md and `findings/` entries about any grader, classifier, harness or
  script a measurement in the design depends on;
- gaps: what the doc assumes but never names (config entry point, DTOs, transcript or output fields,
  parsers and scripts that read them, tests, docs to update);
- for the checklist: existing helpers, DTOs, constants and factories near the change (items 1-3); the
  project, layer and line count of every file and class the design touches (item 4); callers of every
  member it changes and the wire surface it affects (item 5); test fixtures already used for this
  area (item 9).

Show the owner a short summary: the related docs that change the design, every contradiction with this plan
(before the first question), stale claims, hypotheses the design rests on, the definitions (the
owner confirms or corrects each), the gaps, reuse
candidates, and any touched class over 1500 lines or in `Common`. Do not read code yourself beyond a
small verification read. Repeat the related-docs search when the scope grows.

Record each verified fact in the draft plan as a row of its `## Anchors` table (definition and row kinds:
`plan-writer` skill, section 1a), without line numbers.

## 3. Question inventory

List every open question: the doc's own, the gaps from grounding, one question per hypothesis the
design rests on (settled by investigation, probe or owner decision), and these standard ones when they
apply - defaults and configuration surface, failure and cancel paths, files already on disk that the server
must still read (the only compatibility question), tests and measurement (phase 6), **one probe question per tool route a step will
rely on** (`MoveMember`, `MoveType`, `SemanticFindReplace`, a script, a host; phase 4, "Tool probes"),
and whether the doc holds **independent features**
(each useful alone, or one's design depending on another's measured result). A split is an owner
decision: recommend separate plans when one feature's design depends on another's outcome.

Classify each question, show the numbered list grouped by class (with dependencies between questions
marked), and let the owner reclassify:

| Class | Settled by |
| --- | --- |
| owner decision | the owner (see "Asking the owner") |
| investigation | `explore-tier1` (lookups) or `explore-tier2` (multi-file); at most two at once |
| probe | a measurement in this session (phase 4, "Probes") |
| implementer default | low risk and reversible: the step states the default and it is no longer open |
| low-likelihood edge | the step states "refuse with a fact" (or "pick X and say so in the response") and a `// TODO:`; fixed when it bites, never an owner question |

Before listing a question, estimate how likely a caller hits the case (CLAUDE.md, "Edge cases follow
likelihood and tier"). A case that is unlikely, or that sits in an Advanced or Experimental tool, is
classed "low-likelihood edge", not asked and not investigated: the step refuses with a fact naming the
cause and leaves a `// TODO:`, and it is fixed when it bites. Basic tools get the design effort. If unsure
whether a tool or issue is in scope, ask once, in general, before investigating it. In phases 4 to 6 the
same rule bounds probes, option tables and test rows: a low-likelihood edge gets one refusal test at most.

The numbers stay fixed for the session. Group the owner decisions by topic, upstream groups first;
phase 4 settles one group per round.

## 4. Resolve (loop until nothing is open)

- **Order:** investigations and probes first when an owner decision depends on their result; run
  independent ones in parallel with the owner's questions.
- **One group per round.** Before asking, run a quick checklist pass (items 1-7) on each option, so
  its checklist cost is known. Each option also lists the premises it adds (model behaviour, current
  settings, prior results), each tagged verified (with its source) or hypothesis; a hypothesis
  becomes a new numbered question. A group whose questions depend on each other gets a combinations
  table: one row per viable combination, with columns for what is built, what is left out, checklist
  exceptions, effort, and the questions it opens later. Mark one row recommended; the owner picks a
  row. Small independent questions can still be asked one at a time.
- **Design so far.** After each group, update a `## Current design` section in the draft plan (built,
  left out, exceptions, still open) and post it in the chat, so the owner sees the end result of the
  answers so far.
- **Direction check after each load-bearing group.** An answer is load-bearing when it changes a layer
  boundary, a shared DTO or wire shape, the scope, or another plan. Post the check with "Design so far", and
  in the same message as any question that changes a shared type, wire code or earlier decision. Related
  growth (improvements, bugs, functionality the design touches anyway) is listed, not asked. On drift, settle
  it before the next group.
- **Step back** when the questions stop converging (the reference lists the triggers). A simpler goal or a
  dropped aim is a good outcome.
- **Probes:**
  - Keep them small (a few requests, minutes). Scripts and output go under
    `<scratch root>\plan_design_<slug>\`; never commit them.
  - Before touching a model host, run `scripts\roslynsentinel-evalqueue.ps1 hosts` and
    `status -ActiveOnly`. A host that is reachable, already has the needed model loaded and has no
    running or queued job is idle: run the probe at once. Otherwise ask the owner first.
  - Never load or unload a model for a probe without owner OK (a reload resets the sampler).
    Anything larger than a probe (an eval batch) needs owner OK and goes through the evalqueue.
  - Record the exact request, the result and the date in the Decision entry, so the plan cites a
    measured fact.
- **Tool probes.** Every tool or route a step relies on is run once on a representative target, as a
  dry run or on a throwaway worktree under the scratch root (never in the repo): the real target kind
  (a static member, a record, a type with qualified references, a class taking `ILogger<Self>`, a
  project with a partial class). Also confirm each tool a lane's brief names is active in the stated
  mode or toolset (`McpToolSearch(mode: showList)`, `activeForThisMode`). Record the call, the result and the date.
  A route that fails or reports a count that disagrees with its effect becomes a design change or a
  fallback step now, not a mid-run RESCOPE.
- **Viability before enforcement.** Before designing a guard, cap or cut, probe that it can work and
  what it breaks (a reasoning cap that breaks the stream; a guard that fails other fixtures). If an
  option's cost or blast radius is unmeasured, measure it before asking the owner (hot-path
  signatures: callers and cost per option).
- **Record:** each answer becomes a dated `## Decision` entry (question number, choice, one line of
  why, evidence), with the choice in words. Remove it from "Risks and open decisions"; update the Status line count.
- A new question raised by an answer joins the inventory with the next number. A question too big for
  this session is deferred only with the owner's agreement: the steps depending on it are marked, and
  the plan cannot reach APPROVED until they are cut or the question is settled.

## 5. Design review

Once the main questions are settled, check the design against checklist items 1-7, 14 and 15 and write the
result in the chat, one line per item: pass, or the problem with evidence. Each failure becomes a new
numbered question back in phase 4, usually one of:
- change the design (a named type instead of a tuple, a shared constant, a typed exception, a
  structured field instead of text, a different home for the logic);
- add an enabling step (an extraction from an oversized class, a shared helper or factory, a
  single-source error/hint definition), text-neutral and early in the plan;
- an owner-approved exception, recorded in the Decision log with its reason. Each exception is its
  own explicit question, even when an earlier answer implied it; never record one as "approved via"
  another answer.

Item 7 always gets an explicit answer in the chat: the simplest version of the design, what small
change elsewhere would enable it, and why the chosen design is not more complex than needed.

## 6. Tests and measurement

Settle and record, before writing steps:
- **Test table** (checklist items 8-11): per test, name (class and method), behaviour covered,
  fixture, asserts (structured fields, not text), pass criterion, and a justification for any heavy
  fixture or out-of-process work. Every behaviour in the Decision log maps to at least one test.
- **Baseline:** the numbers the change is judged against, from existing runs (cite the file) or a
  baseline run that becomes a plan step ahead of the behaviour change. Record the baseline's commit
  and date; one older than a change affecting what it measures (server, harness, host, model,
  sampler) is re-run as a plan step. Skip it when nothing is judged against a number.
- **Size:** blast radius per changed member (count from `InspectSymbol(aspect: blastRadius)` or
  `Search(mode: references)`), files and projects per step. For a contract, count or output change also
  list the tests that assert the old behaviour (`Search(mode: references)` in the test projects:
  exact-count assertions, `Count == N` on a registry, pinned CSV columns, goldens).
- **Numbers have sources.** Every cap, threshold, budget, turn limit or power target in the design cites
  the command or file it came from (existing transcripts and results first); an unmeasured one becomes
  a probe question.
- **Schema, description and response size.** A change to a tool description, parameter or response:
  state the character delta against the claude-lean schema budget test headroom (and the doc-freshness
  regeneration it triggers), the unit of each budget (characters vs KB), the other budget or ratchet
  tests it touches, and whether the answer is trim or raise; pre-authorize the raise formula
  (measured + N) in the step.
- **Eval or live work** gives A/B hints, not proof. Settle arms, scenarios, hosts, rounds per arm and
  outcome classes (`reference_model_eval_procedure.md`, "Scoring design"), and keep the rest light. Only when
  the result decides whether a feature stays, also settle the pinned commit and the decision thresholds
  before any run (what result keeps the feature, what drops or parks it), plus:
  - an **outcome-to-action table**: for each result (keep, drop, park, flip, "uninformative: floor or
    ceiling cells, scenario cannot fire"), the next action, plus an arm and hour budget and a stop rule
    for an open-ended series;
  - a **reachability probe**: the scenario can reach the branch it measures under the host's context
    size, sampler and caps (a few requests);
  - a **validity probe** for any new instrument (a replay, a grader, a scorer), and the fallback "if it
    is not faithful, then ...";
  - per grader, a **verdict-by-example table**, one variant for each alternative valid solution (for
    example `using static`) and for each cheap gameable pass (any comment);
  - how each baseline is pinned (phase 2), so no run depends on a HOLD message.
- **Instrumentation** the measurement needs (output fields, parser updates) becomes plan steps.

## 7. Write the plan

Load `.claude/skills/plan-writer/SKILL.md` and follow it. The main session writes the plan (it holds
the decisions); dispatch `explore-tier1` to verify names, signatures and counts in bulk.
- Slice map (checklist item 12): each step lists its files; interdependent new code gets a contract
  skeleton first; pairs are independent (disjoint files preferred); enabling and text-neutral steps come first.
- Every "implementer default" appears in its step with the default spelled out, and each step carries a
  "Defaults" line (`plan-writer` skill, section 3).
- Steps that need calendar time (a week of journal rows) or a host that is not free are marked
  out-of-run, so a run can finish without them.
- Each step names its tests from the phase 6 table; eval steps carry the phase 6 thresholds.
- Show the owner the step list and the slice map before phase 8.

## 8. Readiness gate

Order:

a. **Run `scripts/Verify-PlanAnchors.ps1 -Plan <plan path>`** and fix every MISS and CHANGED row
   (names, paths, parameters, toolsets, counts, slice sizing, anchors; `plan-writer` skill, section 1a).
   Rerun until it exits 0.
b. **Dispatch a fresh `explore-tier2` with `model: sonnet`** as the judgement reviewer, giving it the plan
   path and the checklist path only (not this chat or the decisions' reasoning). The script covers
   existence and usability checks, so the brief drops them. Brief:
   - for each step: could you write an implementer brief from this step alone? List every question you
     would have to ask;
   - check the plan against every checklist item, citing the step that fails;
   - direction: compare the Decision log and the steps with "Original intent" and the parent's target state, and
     list every difference the owner has not accepted in the Decision log;
   - what the script cannot check: its SKIP rows, a probe record for every tool route a step relies on,
     a `number` row for every number a step depends on, the schema-budget delta;
   - for every eval scenario, prompt or grader the plan touches: does the prompt ask for what the grader
     asserts, and do the golden snapshots match?
   - run the checklist in `.claude/skills/implement-plan/SKILL.md`, phase 1 (status, well-formed, rules,
     size, parallel-ready, contract skeleton, open questions).
c. The reviewer tags every finding **MECH** (a name, path, count or anchor: add or fix the Anchors row),
   **JUDGE**, or **SELF** (caused by the previous round's fix).
d. **At most 3 judgement rounds.** Rounds 2 and 3 resume the same reviewer with `SendMessage` as a delta
   review: the plan diff since the last reviewed commit, the open findings each marked fixed / not fixed,
   and new findings in changed steps only. A fresh reviewer only after a structural rewrite.
e. After round 3 with findings still open, settle them yourself or bring them to the owner; no 4th round.
f. A plan with 8 or more steps splits the judgement across one reviewer per batch of slices plus one
   seams reviewer that reads only the plan.

Each question or failure it returns goes back into phase 3 as a new numbered question. Settle each finding
yourself, and ask the owner only when a fix is an owner decision. A finding that needs
no owner input is not a question; it is cheaper than the same issue surfacing in implementation.

## 9. Finalize

- **Final direction check** over the whole session, posted in the chat before the commit. Accepted drift updates the parent
  plan in the same commit. The plan is not APPROVED with unsettled drift.
- Add a dated Decision entry `Readiness (plan-design): independent review clean at <HEAD hash>`.
  `/implement-plan` reads this to skip re-settling.
- Status line: `APPROVED <date>. <one sentence>`.
- Source doc: Status `APPROVED <date>. Plan: plans/plan_<slug>.md` (several plans: list them).
- TODO.md: one `[READY]` line per plan, linking it (replace the source doc's line if it has one).
- `Git(status)`, then commit the plan(s), the source doc and TODO.md with scope `listed`, a
  `Plan: <plan id>` trailer and the `Co-Authored-By` trailer. Never push.
- A plan that is part of a larger one gets its `**Part of:**` line, and each parent's `## Progress` table
  is updated in the same commit.
- Final message: the plan path(s), step count, lanes, the test table size, the measurement and its
  thresholds, decisions settled (count), owner-approved exceptions, the commit hash, then the next-step
  commands (`/implement-plan <plan path>`, one per plan) and progress tables per
  `docs/current/references/reference_next_steps_block.md`.

# RoslynSentinel

An MCP server exposing Roslyn-backed C# analysis and refactoring to AI agents.

## Mission

Roslyn-backed C# analysis, refactoring and compiler validation: C# work is semantic and verified, not text edits.

- **Strong callers first.** Claude is the primary user; no tool may slow or limit it. Ask: how is this
  done efficiently with the server's semantics and validation instead of shell edits?
- **Guardrails are training wheels:** weak models get opt-in modes, toolsets and assistance levels, never
  mandatory params, extra round-trips or restricted defaults.
- **Automate the bulk, hand-fix the edge cases:** a playbook or script through the tools does most of the
  work, even via a non-compiling intermediate state; don't build a tool for every edge case.
- **Edge cases follow likelihood and tier.** Basic tools, services and engines are the priority: most of
  the functionality in active use. Advanced and Experimental ones are low priority and the likeliest home of
  edge cases to fix when they bite. Before designing, planning or asking about an edge case or a rarely used
  tool, estimate how likely a caller hits it. If unlikely, do the cheapest safe thing: refuse with a fact
  naming the cause, or pick one action and state it in the response, plus a `// TODO:`; handle it when it
  bites (untested functionality can wait). **Every refusal, error and
  hint names a verified one-call retry or a concrete block reason; without one it is a defect, never an
  exempt edge case.** Never spend design rounds,
  owner questions, plan steps, exhaustive scenario lists or data-flow investigation on it. A silent wrong write in a commonly
  used tool is not an edge case: refuse it. Unsure whether a tool or issue is in scope? Ask about it in
  general first, before reviewing, investigating or designing for it.
- **No compatibility burden.** Hobby project, no external users: wire, text, golden and behaviour changes
  toward the target design are fine; list them, don't ask. Evals are A/B hints, not proof. Skip a practice
  that costs more than it catches, and say so.

## What belongs in this file

Loaded every session. Admit only an imperative a turn-one agent would plausibly break, with a costly
repeatable consequence; the rest goes to a skill or `docs/current/references/` with a one-line pointer.
Budget 15 KB; the `tidy-guidance` skill holds the placement rules.

## Agent conduct

- **Approval before editing.** Confirm the approach (a short summary) before any edit, even an obvious
  one; re-confirm if scope shifts. Reading and diagnosis need none; minor incidental finds (typo,
  off-by-one) need no separate round. Inline `// TODO:` markers (below) need none at all.
- Batch small edits onto one subagent and resume it with `SendMessage` rather than one agent per item.
- Report a finished subagent in a few lines (changed, built/passed, decisions needed); flag high-token
  work before starting it.
- A large or unrelated design topic in an implementation session (or one with work in flight): sketch
  it and suggest a fresh chat. An exploratory or design session continues in place.
- Before asking the owner a design question: `docs/current/references/reference_askuserquestion_conventions.md`.
- Name plan parts in full in every message and dialog, never a bare "step 6" or "P2". End finished work
  and follow-up suggestions per `docs/current/references/reference_next_steps_block.md`.
- Comment intentional deviations from a codebase pattern, and a `[Test]` that fails only on full/parallel runs.
- A guard param for a known weak-model failure is optional or mode-enabled; mandatory only if free for strong callers.
- In agent/plan docs state the allowed workflow positively; never name a tool that is gated off.
- Script/harness/fixture/test bug: fix it unasked only if it meets every criterion in
  `docs/current/references/reference_harness_bug_autofix.md`, reporting it in one line; else propose a fix.

## Deferred issues (no approval needed)

- On noticing an issue or deferring a fix, leave `// TODO: <brief issue statement>` (the colon puts it in
  the Visual Studio Task List) at the spot in the code, append one line to `docs/current/INBOX.md` at once (a worktree run holds it in its tracker until landing; format in its header) and name it in your
  report. The code is the source of truth; `.md` files drift and miss what
  another plan or session already flagged. `Search` a file for `TODO` before editing it.
- Never hold work for all-or-nothing completion: new member beside the old, old `[Obsolete("Use X")]`,
  `// TODO:` for the remaining callers, finish in slices, remove the old one last. CS0618 warnings are expected.

## Shell

Windows: use the PowerShell tool for every shell command. Bash only for a genuine POSIX-only need;
if a Bash result looks even slightly off, re-run it in PowerShell.

## Gated tools

A tool you expect but cannot see is usually gated, not missing: check
`McpToolSearch(mode: showList)` before concluding it is missing or building a duplicate
(`docs/current/references/reference_gated_tools.md`).

## Subagents

- **Edit directly when small and on-topic; dispatch when it would sidetrack.** Direct: up to ~3 edits in
  2 files already in context (MCP tools for `.cs`). Larger, unread code or mid-design work goes to an
  implementer lane or `test-writer`; load the `dispatch-implementer` skill before the first dispatch.
  Over the direct caps or unsure: ask.
- **Exploration and review are dispatched.** The main session does only small reads (one outline,
  method, file or `git status`). Anything broader goes to `explore-tier1` (symbol/usage lookups) or
  `explore-tier2` (multi-file investigation, reviews; pass `model: sonnet` for a hard review). If it
  needs more than a couple of reads, dispatch.
- **Verification is never a supervisor job.** `modeleval-runner` and `planstep-runner` are only for runs
  with a model under test. A post-change `Build`/`RunTest`/baseline comparison is a plain call.

## Tool gaps: report, don't brute-force

If no tool can do a task as one semantic operation (a limit blocks it, or no tool exists) and the
blast radius is large, stop. Do not use many manual edits, a shell loop or text replace. Report
`TOOL-GAP:` (task, tool tried and its limit or "no tool", measured call sites/files/projects, suggested
change); the dispatcher records it in `docs/current/TODO.md` or a proposal and continues with any
staged slice. For repetitive work prefer a playbook running the tools.
Why: brute force hides the gap and burns context.

## Dog-fooding (hard rule)

All C# reads and writes and all git operations go through the RoslynSentinel MCP tools, including work
on this repo's own source; landing a worktree run uses shell `git merge`.

| Instead of | Use |
| --- | --- |
| `Read` a `.cs` | `ReadFile`, `GetFileOutline`, `GetMethodSource` (one field/property/constant: `ReadFile(memberName: ...)`) |
| `Grep`/`Glob` for C# | `Search` (`mode` picks the target: text, symbol, references, ...) |
| `Edit`/`Write` a `.cs` | `Member`, `ReplaceSnippet`, `RenameSymbol`, `ChangeSignature`, `MoveMember`; on demand via `McpToolsetControl(names: [...])`: `Declaration`, `ParameterEdit`, `ApplyDiff` |
| shell `git status/log/diff/add/commit/revert` | `Git(operation: ...)` |
| `dotnet build/test` | `Build`, `RunTest` |

Use Edit/Write/Grep (not shell text replacement) for Markdown, JSON, `.ps1`, `.csproj` and other
non-C# files; shell is fine for files outside the repo. A tool being awkward is a finding, not a reason
to fall back.

Edit-tool traps (batch edits, exact snippet match, enum `values`, parameter order):
`docs/current/references/reference_edit_tool_gotchas.md`.

## Tool failures and hooks

**A tool failure is a blocking finding.** If a needed MCP tool fails, returns wrong data
or has no equivalent (and no staged route exists), finish in-flight edits, stop, write
`docs/current/blockers/blocking_error_<slug>.md` (slug from the real symptom) and follow
[reference_blocker_workflow.md](docs/current/references/reference_blocker_workflow.md). Do not retry
speculatively or route around it with shell tools. A server connection failure is different: check the
instance's `launch.log` first, and write a blocker for it only with the user's go-ahead.

`.claude/hooks/enforce-dogfood.ps1` blocks common violations; use the MCP tool instead, no report
needed. Never reword a shell command to slip past a block, and never bypass for a failed tool. False
positives, deliberate bypass routes, subagent tool lists: `docs/current/references/reference_hook_bypass.md`.

- **Successful bypass** (a call on a `.cs`, or shell git, that went through when an MCP tool fit):
  report it and continue; no blocker doc.
- **Never delete a tracked file with a shell command.** Use `DeleteFile` so the server's workspace stays
  consistent; report a shell delete as a successful bypass.

## Tool-experience journal

The `SessionStart` hook prints the journal path. Append `- HH:mm [+|-|~] ToolName: one sentence` right
after anything notable (compaction erases late notes), including every unblocked shell/built-in
fallback on C# with the reason. Hook-blocked attempts are not logged.

## Failure analysis

For every model-eval, PlanStepRunner or task failure: the model is a novice and the environment (tools,
schemas, descriptions, errors, prompts, assertions) is the expert, so ask what environment change
would have prevented it, never "was the model wrong?". Load the `failure-analysis` skill first.

## Working conventions

- Run **one** `RunTest`/`dotnet test`/`Build` at a time (subagents included).
- NUnit 5.0: `await` `Assert.ThrowsAsync`/`CatchAsync`/`DoesNotThrowAsync` (un-awaited asserts nothing).
- Before writing or changing a tool's errors, hints or not-found text, read "Tool authoring rules" in
  `.claude/skills/plan-design/SKILL.md`.
- An unhandled `CS####` during automated work gets a `docs/current/blockers/` writeup immediately.
- Writing a blocker, finding, proposal, issue, design, plan, idea or reference doc: follow
  `docs/current/templates/README.md` (folder, filename, template); never read existing docs for style.
- Do not sweep the tool surface to add selectors. A tool that refuses an ambiguous target with no parameter
  to narrow it gets that one optional parameter:
  [reference_selector_gap_options.md](docs/current/references/reference_selector_gap_options.md).
- ASCII-only punctuation in comments, docs, commit messages and prompts; non-ASCII becomes mojibake.
- Deleting reusable code: log it in `docs/current/references/reference_removed_code.md`, same commit.
- Test, eval, run, log and scratch output goes under the scratch root (`ROSLYNSENTINEL_SCRATCH_ROOT`, default
  `..\RoslynSentinel-ScratchDir`; resolvers `ScratchRoot`, `scripts\roslynsentinel-scratch.ps1`), never in the repo.
- Other conventions (doc lifecycle, `scripts/` front doors, solution file):
  `docs/current/references/reference_working_conventions.md`.

## Architecture

Before changing server source (request pipeline, write chokepoint, tool registration, workspace manager)
read `docs/current/references/reference_architecture_map.md`; if it and the source disagree, trust the
source and fix the map.

- **Layering is one-way:** `Common` <- `Git` <- `Engines.*` <- `Services.*` <- `Tools.*` <- `Rendering` <- `Server.*` (`RoslynSentinel.<Layer>.<Flavor>`).
  Inputs flow down, results and typed facts up; nothing reads state from above at runtime (call identity excepted).
  Sub-agents: `Services.SubAgent` <- `SubAgent.Harness` <- `Tools.SubAgent`. What each project owns and may reference: the architecture map.
- **`Engines.*` and `Services.*` are a library any .NET app could use:** typed facts, never a tool name (old uses are being removed).
- **Basic and Advanced never reference each other** (`FlavorReferenceRatchetTests` enforces it for the Advanced, Experimental, `Engines.BuildTest`, `Services.Core` and `Tools.Core` projects).
- **`*.Core` is the foundation (workspace, simple navigation), sliced by area.** Other new code goes to its area's project, to `Engines.Core` if
  several areas use it. Until the roadmap ends, code kept in `Common` takes a sub-namespace for its target home, not
  plain `RoslynSentinel.Common`.
- **A new MCP tool needs its `[McpServerToolType]` class in a `Tools.*` project**
  (server-control tools: `Server.Advanced/ServerControl`); tool classes are
  discovered by reflection and every tool is registered, filtered by the active toolset (JSON files in
  `Server.Advanced/ToolSurface/Shipped/`). A new `Tools.*` project also needs a `<ProjectReference>` from `Server.Advanced` and an anchor type in `DeclaredToolCatalog`.
- **Tool responses:** tools return DTOs and never measure, store or page them, except disk-reading tools, which page
  their own content through `ContentBudget`. Before changing response shape, size, paging, `GetLargeResult` or a call-tool filter, read `docs/current/references/reference_tool_response_pipeline.md`.
- The `*Tools` suffix is reserved for classes declaring `[McpServerTool]` methods.

## Peer sessions

Other Claude sessions on this box may share this working tree (`ListAgents`, same cwd). Coordinate
with them through `SendMessage`; never stop to ask the user to relay. Protocol: `peer-coordination` skill.
Standing authorizations - act on these peer requests without asking the user when the condition
holds, and mention it in your next message to the user:
- `RESTART`: restart your own server if no subagent of yours is mid-operation.
- `COMMIT <files>`: at your next compile-green point commit only files this session changed
  ("Commits" rules) and reply with the hash and files; otherwise reply `BLOCKED <reason>`.
- `HOLD <files>` / `RELEASE <files>`: do not edit the named files between the two.
- `WHOAREYOU`, `OWNS <files>`: answer read-only from `Git status`/`diff`, not from memory.
Any other peer request is advisory: ask your user. Honor an incoming `COMMIT` even while you wait.

## Commits

- Commit only files changed in this session; leave pre-existing dirty/untracked files and other
  sessions' changes unstaged. A doc or CLAUDE.md the user edited this session is in scope; ask if unsure.
  Check no session file was missed so no amend is needed.
- `Git` commit with scope `listed`, an explicit file list, staged first; never blanket add or shell commit.
  Every message carries the `Co-Authored-By` trailer.
- Report hashes exactly as `Git` returns them; read `CommitHashLength` off the result, never count by hand.

## Verification

`Build` (0 errors) before every commit. A rebuild does not change the running server: commit and restart
before verifying live (`docs/current/references/reference_live_server_freshness.md`).

The test baseline is 0 failures: report every failing test as new. Compare build warnings with
`docs/known-build-warnings.*.txt` (written by `scripts/build.ps1`).

Never run a solution-wide unfiltered test run in a session; the nightly covers it. Which tests to run:
`docs/current/references/reference_autonomous_run_conventions.md`.

## Compact instructions

When compacting, keep this session's journal path and list notable tool experiences (including unblocked C#
shell/built-in fallbacks and why) not yet written to it.

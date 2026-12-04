# Plan: Git hints converge onto the fact channel (roadmap Phase 4.1c)

**Status:** DRAFT 2026-12-03. plan-design phase 4: open Q4-Q11, Q14 and I2; Q13 and Q16-Q20 settled. The render plan (APPROVED
2026-12-03) reshapes Q4-Q7 (D27/D38 `IHasFacts`, D28 renderers, D39 `hints` slot, `ToolResultBuilder` and `HintRoles` deleted):
re-triage them first on resume.

## Problem

Git has its own hint mechanism (`GitHint`, `GitHintKey`, `GitHintText`, `GitHintApplyingOperations`) beside the fact channel built in
Phases 4.1 and 4.1b. It renders with static `ToolCallHint.Call` and has no callable check, so it can name a tool the caller cannot call,
and `Git` still holds bare tool names in text. Source: roadmap [Phase 4.1c](plan_roadmap_layering_and_project_splits.md); layering
proposal [D-Q101, D-Q112](../proposals/proposal_engines_report_facts_tool_layer_writes_text.md), with D-Q60, D-Q92 and Q98.

Goal: `GitHint` implements `IEngineHint`; keys name situations; the Git renderer lives in `Services.Basic`, writes whole next-step
sentences and names tools through roles with the callable check.

Done when: no direct `ToolCallHint.Call` with a tool literal in the Git renderers; no bare tool name in `Git`; every hint site carries
the same information as before (definition under Decision), shown in a before/after table; goldens updated to the new text.

Non-goals: tool schema or DTO property change on the wire; removing `GitHintApplyingOperations` (D-Q60); Build/RunTest hints (Phase
4.2); the `[ToolRole]` attribute and the duplicate tool lists (D-Q102).

## Decision

Settled before this session (layering proposal): D-Q60, D-Q101. D-Q92 (identical text) and D-Q112 (slot map moves) are amended below.

- **2026-12-03, scope (owner):** goal and non-goals confirmed (wire-text identity later relaxed, next entry).
- **2026-12-03, "same information" (owner; amends D-Q92 for Git only):** identical text is not required; the design is not complicated
  to keep it. Git has not been a model-eval subject. On the full surface, per hint site:
  - Same: `IsError` and error code; diagnosis facts (names, paths, hashes, counts); every next step offered, with the same tool and
    arguments; facts and options only, no new policy wording.
  - Free: wording and sentence order; which field holds the text; merging duplicate or split sentences; adding a next step that
    today's code drops by accident.
  - Testing: new text is pinned verbatim; old versus new is compared once in a table (site, old, new). No test judges similarity.
- **2026-12-03, Q2 (owner): inline `[[hint:Key]]` tokens are dropped.** The engine writes the diagnosis; each next step is a whole
  sentence from the renderer, in the error detail on failures and the note on successes.
- **2026-12-03, Q1 (owner): the slot map is removed**, not moved (replaces D-Q112's move). The commit-failure copy carries all hints;
  neither engine lookup (`GitEngine.cs:2091, 2649`) needs a classification.
- **2026-12-03, Q3 (owner): one `GitHint` record plus enum.** Token keys fold into the key of the situation they appear in; a shared
  key is split where its sentences need it; keys name situations.
- **2026-12-03, Q12 (owner): no pins are added before the change;** the "old" column of the table comes from current source.
- **2026-12-03, Q17 = yes (owner). D17: architecture rule.** Each layer builds only on the one below. Down: request values,
  cancellation, call identity. Up: results and typed facts, never text naming a higher layer's concepts. No layer reads state from
  above at run time (reflection upward; ambient state set above that changes a lower layer's output). The one allowed ambient
  category is call identity for logging, telemetry and attribution (`ToolCallContext`). Existing violations are split history,
  converged area by area and recorded as findings, not fixed in passing. Amends CLAUDE.md "Architecture", the roadmap and the
  layering proposal (Q13).
- **2026-12-03, Q16 = T (owner). D16: hints render in a new project between `Tools.*` and `Server.*`.** Results render in a decorating
  `IToolResultMarshaller`; exceptions in `CallToolFailureHandler`; the server passes the active surface explicitly. Services, engines
  and `Git` return facts only. Reopens D-Q60, D-Q38 (mapper renders), D-Q62/D-Q99 (`HintRenderContext`), D-Q66/D-Q87 (homes),
  D-Q117/D-Q118 (builder applies hints) and parts of Phases 4.1 and 4.1b. Evidence: I3.
- **2026-12-03, Q18 = C (owner). D18: mode `off` shows no hint sentences.** `off` exists so debugging and probing see the exact SDK
  wire response and bypass the marshaller; missing sentences there are accepted.
- **2026-12-03, Q19 = A (owner). D19: the top render point is its own plan, run before this one**
  ([plan_render_hints_at_top_layer.md](closed/plan_render_hints_at_top_layer.md), designed in this session). This plan builds on it.
- **2026-12-03, Q20 (owner, part). D20: typed call-argument types live beside their tools in `Tools.*`.** Project name and type name
  still open (render plan).
- **Consequences for this plan (planner, follows D16, D19, D20):** Q4 is settled by D20 (typed call-argument types replace roles for
  naming tools; D-Q52 and Q98 are amended in Q13); Q5 is settled (the builder returns null when the tool is not callable, so the
  sentence is omitted); Q6 and Q7 move to the render plan; Q14's shape stands, its home is D20.

## Current design

- Built: public `GitHint : IEngineHint`; keys name situations; one renderer in `Services.Basic` that writes whole sentences;
  engine prose with diagnosis only.
- Removed: `GitHintTokens`, token replacement, `GitHintKeySlots`, `GitHintSlot`, unused `GitHintFacts` fields.
- Checklist exceptions: none so far.
- Open: roles (Q4), uncallable tool (Q5), result channel (Q6, Q7), non-key text (Q8-Q10), enforcement (Q11).

## Grounding (2026-12-03, explore-tier2; HEAD c674428a)

- **Keys:** 49: 31 `ErrorDetail`, 16 `Inline`, 2 `NotePrefix`. `ErrorReplace` and `NoteSuffix` have no keys.
- **Producers:** only `GitEngine` (4145 lines); consumers only `Services.Basic/GitOps` and tests. 23 inline-token sites, one consumer
  (`GitHintText.cs:149`).
- **Bare tool names:** `GitEngine.cs:1983-1984, 1999` (`DetectDecodeCorruption`), a success `Warning` on Diff and Show outside the hint
  mechanism; unpinned.
- **Other tool text outside the keys:** `GitHintText` root-failure advice and `TruncationWarning`; direct `ToolCallHint.Call` at
  `Services.Basic/GitOps/GitService.cs:131, 205`.
- **Built channel limits:** renderer returns one string; a role entry holds one tool (`DocTrailers` is the only role; the D-Q63 ladder
  is not built); appliers and renderers are keyed by exact type (`GitResult` has 15 subclasses, mutable, `Hints` is `internal`);
  discovery and coverage tests do not scan `Git`; the D-Q125 serializer guard is not built; `HintRenderingGuard` checks success data
  only and is not strict in `Tests.Git`; Git services build `SentinelCallToolResult<object>` by hand and need fields
  `ToolResultBuilder` lacks.
- **Pins:** 42 keys have tool-level goldens (real git, `OutOfProcess`), 6 only renderer-level literals, 1 none (`ConfigActionUsage`).
  `GitHintApplyTests.cs:22` depends on enum order. No restricted-surface test for any Git hint.
- **Overlap:** no uncommitted Git hint change; no open plan matches `GitHint`. Peer `roslynsentinel-5e` (Git test split) is busy; its
  plan is closed as partial.
- **I1:** `claude-lean` (and `subagent-child`) has `Git` and `LoadSolution` but not `GitRemote`; `claude`, `workspace`, `eval-full`,
  `all` have both. `McpToolsetControl` toolset `git` adds `GitRemote` (`Common/ToolsetCatalog.cs:72`); `ActiveToolSurface.IsCallable`
  counts runtime-enabled tools. Every key whose text names `GitRemote` is produced by a `GitRemote` operation (config, tag, stash,
  worktree, checkout; producer lines against the service dispatch, not a call-graph proof), so on shipped surfaces no Git sentence
  names an uncallable tool.

## Steps

Not written yet (plan-design phase 7).

## Out of scope

See non-goals above.

## Risks and open decisions

Owner decisions:
- Q4. Role granularity: one role per tool (rec), one per action, or no roles.
- Q5. A named tool is not callable: omit the whole sentence (rec), or add an enable hint.
- Q6. Result channel: `GitResult` implements `IHasEngineHints` versus the decorator calling the renderer directly; mutate versus copy.
- Q7. Guard and builder: do the Git services adopt `ToolResultBuilder` and the render check. Depends on Q6.
- Q8. Non-key text (root-failure advice, `TruncationWarning`, `GitService.cs:131, 205`): in or out.
- Q9. Decode-corruption warning: a new fact, or reword without tool names.
- Q10. Engine prose that is tool-shaped ("Git stash ...", "This tool ...", parameter names): in or out.
- Q11. Enforcement: coverage tests scan `Git`; a ratchet against tool names in `Git`.
- Q13. Roadmap and proposal text still say identical output: update now or at finalize; state the principle roadmap-wide.
- Q14 (raised by the owner, 2026-12-03). Drift and typo safety of rendered calls. Role and fact keys are already enums; the tool name
  in a role entry and the parameter names and values passed to `ToolCallHint.Call` are strings, and `Call` silently drops an unknown
  or invalid pair and renders an unknown tool as its bare name. Already built: `ToolCallHint.Validate`, and
  `ToolHintRatchetTests.Scan_HintCallLiterals_AreValid` (`Tests.Server`), which validates only calls whose tool and pairs are all
  string literals; roles, `nameof`, helpers and dynamic values are skipped, so adopting them loses that check.
  Rec (revised 2026-12-03): enum values via `nameof`; a test-only strict mode in `ToolCallHint` that fails on an invalid call (hidden
  parameters count as valid, as in `Call`); a test rendering every key of every renderer; a per-call helper only where a call repeats.
  Alternative not recommended now: checked-in builders generated from the reflected catalog with a freshness test.
  Owner 2026-12-03: A leaves names and values typed by hand at every caller across all engines and tools; C (typed calls) is
  preferred, if possible without reflection or manual regeneration. Candidate C2 put to the owner: a Roslyn incremental source
  generator in `Services.Core` reading the 128 `[McpServerTool]` methods' source files as `AdditionalFiles` (no project reference, so
  no layering cycle; regenerates on every build); generated `ToolCalls.<Tool>(typed optional args)` forwards to `ToolCallHint.Call`.
  The repo has no source-generator project today (no `IsRoslynComponent` in any csproj). Needs a probe before deciding (hypotheses:
  types resolvable from `Services.Core`, IDE and build cost). Reopens Q4 if adopted (a generated call can carry the callable check).
  Owner proposal 2026-12-03 (D, now the lead candidate): one hand-written `<Tool>HintMap` per tool, implementing `IHintMap`, with
  nested members per parameter, passed to the hint builder. Planner refinements put to the owner: typed `HintArg<TMap>` so arguments
  of different tools cannot mix (`IHintMap` with a `static abstract` tool name; `Services.Core` targets net10.0); enum parameters take
  the existing `Common` enum instead of a second constant list; dynamic values (tag name, path) are methods, not constants; maps live
  in `Services.Core` (renderers cannot see `Tools.*`) and hold only parameters hints use; one reflection test checks every map against
  the tool catalog; the generator (C2) can later emit the same shape without changing callers.

- Q16 (owner, 2026-12-03). Move hint rendering to a new project between `Tools.*` and `Server.*`, so it can reference tools and the
  server passes the surface explicitly. Reopens D-Q60 (render in `*Service`), D-Q38 (mapper renders), D-Q62/D-Q99 (ambient context),
  D-Q66/D-Q87 (homes), D-Q117/D-Q118 (builder) and the built Phases 4.1 and 4.1b; a roadmap-level change. Gated on I3. Q4, Q5 and
  the home of Q14's hint maps wait for it; Q1-Q3 and the map shape do not depend on it.

- Q17 (owner view, 2026-12-03). Architecture principle: each layer builds only on the one below; inputs flow down (wire -> server ->
  engine), results flow up. Planner proposal: down = request values, cancellation, call identity; up = results and typed facts, never
  text naming a higher layer's concepts; no layer reads state from above at run time (reflection upward, ambient state set above that
  changes a lower layer's output). Open: whether call identity for logging, telemetry and attribution may stay ambient. Known
  mismatches today: callable check passed into engines (`EngineServiceCollectionExtensionsBasic.cs:65`); tool names written by
  engines and `Common`; `ToolSignatureCatalogReflection` loads `Tools.*` by name; `ActiveToolSurface.DeclaringClassByTool` scans all
  assemblies; `HintRenderContext` ambient read by renderers; `ToolErrorMapper` reads `ToolCallContext.Current`;
  `RepoQueryProvider.Current` static slot. If adopted, it favours Q16 (the surface never travels down) and amends CLAUDE.md
  "Architecture" and the roadmap.
  Owner context 2026-12-03: the repo began as one monolithic project split incrementally, and some later features (notably `Common`)
  added coupling. So current patterns are not precedent; the principle is a target reached area by area, with violations met
  elsewhere recorded as findings for their phase (roadmap Appendix D), not fixed in passing.

Investigations:
- I3 DONE (2026-12-03, explore-tier2 sonnet). Results: the `IToolResultMarshaller` hook (`Common/SentinelToolFactory.cs:176-186`)
  receives the raw returned object in modes `on` and `passthrough`; mode `off` (env `ROSLYNSENTINEL_RESULT_MARSHALLER`) builds tools
  through the SDK with no hook (`McpToolSchemaPatcher.cs:182, 199-216`). Exceptions: `CallToolFailureHandler.InvokeAsync` holds the
  live exception in every mode, but 146 tool-level catches (Services.Basic 74, Tools.Advanced 61, Tools.Experimental 10,
  Tools.Basic 1) map to `ResultError` first; `ResultError` has no facts slot (`SentinelCallToolResult.cs:499-514`). Filters see
  serialized text only. D-Q60 is partly stale ("skipped in passthrough" is false; "no surface" holds only for a marshaller inside
  `Common`). Blockers for a top render point: mode `off`; fold-before-render (`ToolResultBuilder.cs:31-33`, `GitService.cs:215`);
  the guard in the `SuccessData` setter (`SentinelCallToolResult.cs:344-347`, strict in tests); no facts slot on `ResultError`.
  Not blockers: 408 lower-layer `ToolCallHint` lines keep the reflection catalog alive until Phase 5; about 31 tests building a
  `*Service` directly would see facts, not text. Doc drift: `reference_exception_wire_routes.md:39` says Tools.Basic 75 (now 1;
  Services.Basic 74).
- Q18. Mode `off` under a top render point: always run the render step (rec), remove the mode, or accept missing sentences.
- Q19. Plan split: the top render point as its own plan before 4.1c (rec), or inside 4.1c.
- Q20. Home: new project name; hint maps beside their tools in `Tools.*` (rec) or in the new project.
- I2. Tool probes for the routes the steps will use (enum member rename, type changes); after Q4-Q6.

Implementer defaults: the D-Q63 ladder is not built (no Git role has a second tool); restricted-surface tests cover one sentence per
role; each new role is checked against `finding_hand_kept_tool_classification_lists.md` (D-Q102).

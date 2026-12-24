# Idea: warm project compilations in the background after LoadSolution

**Status:** IMPLEMENTED 2026-12-07 (closed in the 2026-12-23 doc cleanup). Plan: [plan_background_compilation_warmup](../../plans/closed/plan_background_compilation_warmup.md). Note: the premise that the server's compilation cache could be warmed is wrong (it had zero readers); the plan warms the Roslyn `Solution` instead.

Earlier status: APPROVED 2026-11-30. Plan: plans/closed/plan_background_compilation_warmup.md. Note: the premise that the server's compilation cache could be warmed is wrong (it has zero readers); the plan warms the Roslyn `Solution` instead.

The first live TypeConsumers call took 44.5 s cold against 20.0 s warm, which raised whether the server should build compilations ahead of the first call.

## What happened
- Step 19 of `plan_type_consumers_tool` (commit `ddabfa65`, live solution of 27 projects):
  `TypeConsumers(RoslynSentinel.Common)` took 44.5 s on the first call after a server restart and
  20.0 s on the second (tool telemetry in `McpServerStatus`, `totalDurationMs` 64568 for both calls).
  The cold call used `kinds: ["enum"]` and the warm call all five kinds; the tool description says
  planning always covers every kind, so this is believed not to change the work (unverified).
- The difference, about 24 s, is the cost of building compilations on demand. The remaining 20 s is the
  type walk plus placement planning.
- `PersistentWorkspaceManager.GetCompilationAsync` (`RoslynSentinel.Common/PersistentWorkspaceManager.cs:3947`)
  builds a project's compilation on first request and caches the build task per `ProjectId`. Its doc comment
  says the cache is invalidated only by `ApplyProposedChangesAsync` for exactly the projects a successful
  write touched (`docs/current/proposals/closed/proposal_compilation_cache.md`). A search of that file for
  `GetCompilationAsync|WarmUp|Warmup|Prewarm|PreWarm` found no pre-build after `LoadSolution`.
- Not checked: whether `TypeConsumersEngine` reads compilations through this cache or straight from the
  Roslyn `Solution` (it takes a `Solution` in `AnalyzeSolutionAsync`), and whether other server code warms
  compilations elsewhere.

## The actual gap
The first tool call that needs compilations after a load or restart pays for building all of them. The
cache already handles the "after a write" half (targeted invalidation, lazy rebuild on the next read); what
is missing is only the "before the first read" half. Callers see this as one slow first call per session
for `TypeConsumers`, and likely for `Search` (references, callers), `GetDiagnostics` and `Build`.

## Possible fixes (not decided)
1. **One background pass after `LoadSolution`** that requests the compilation of every project through
   `GetCompilationAsync`, fire and forget, low priority. Smallest change, general benefit. Trade-offs:
   CPU and memory spent for sessions that never need compilations; contention with a `Build` or
   `RunTest` started right after load (the plan's one-build-at-a-time rule is about `bin/obj`, not CPU,
   but wall times of those calls could rise); needs cancellation when the workspace reloads.
2. **Debounced rebuild after a write** (same pass, triggered by `ApplyProposedChangesAsync` plus a timer).
   Probably poor value: invalidation is already targeted and Roslyn recompiles incrementally, but Common
   sits at the bottom of the project graph, so most edits there invalidate nearly every downstream
   compilation and the background rebuild would repeat the cost of option 1 after each edit burst. It also
   races with peer sessions editing the same tree. Only worth it if a measurement shows the first call after
   a write is slow in practice.
3. **Do nothing for TypeConsumers.** 44.5 s is under the plan's 90 s keep-D6 threshold; the 20 s warm
   cost is the walk, which no compilation warm-up reduces. A faster walk (per-document result caching) is
   a separate idea and is only needed if a cold call ever exceeds 90 s (plan Step 19 action table).

Measure before building: time the first `Search` references call cold and warm on the live solution, and
the first `GetDiagnostics`; if the cold penalty is under about 5 s there, option 1 buys little.

## Related
- `docs/current/plans/plan_type_consumers_tool.md` (Step 19 timing row and action table)
- `docs/current/proposals/closed/proposal_compilation_cache.md` (the per-project cache, since removed)

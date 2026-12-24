# The server depends on the eval harness through the SubAgent tools - OPEN

**Status:** APPROVED 2026-12-24. Plan: [plan_subagent_layering_phase6f](../plans/plan_subagent_layering_phase6f.md). Opened 2026-12-14; decided 2026-12-20 (slice 6f): the interface is owned by the sub-agent logic in `Services.SubAgent` - see [the roadmap](../plans/plan_roadmap_layering_and_project_splits.md).

## Summary

`RoslynSentinel.AgentLoop` is its own project and references only Common, but both `Services.Advanced` (SubAgent
runner) and `Tools.Advanced` reference it, so the shipped server includes the eval harness. Its namespace is
`RoslynSentinel.Common.AgentLoop`. The owner asked whether it should be truly standalone, as a client.

## Why it matters

Harness changes stay coupled to the server, and the `Common` namespace misstates the layering. No runtime bug is
known.

## What is known

Read from source 2026-12-14, nothing run.

- `Services.Advanced` (SubAgent folder only) uses `ModelAgentRunner`, `LmStudioAgentClient`,
  `FlushingFileLoggerProvider`, `AgentRunResult`, `AgentTranscript`, `AgentSystemPrompts`, `EvalHost`,
  `EvalHostTable`, `LlamaServerModels`, `SubAgentEvalResult`; `Tools.Advanced` uses `SubAgentEvalResult` only.
- Option: move SubAgent into `Services.SubAgent` and `Tools.SubAgent` (M, low risk). Both Advanced references go;
  the server still ships AgentLoop.
- Option: run the loop as a separate exe (L, medium to high risk). The exe must own the worktree, child server,
  loop and final Build/RunTest; cancellation needs a graceful stop plus parent cleanup.
- Option: keep it as a leaf library below Services and document that (S).
- Inverting with an interface in `Services.Advanced` would make AgentLoop reference Services, which
  `PlacementGraphTests` rejects.
- Renaming the namespace to `RoslynSentinel.AgentLoop` is mostly `using` lines in about 175 files (M).
- The architecture map omits the `Tools.Advanced` reference.

## What would resolve it

A design session that picks the shape and the namespace rename, then a plan.
Command: `/plan-design docs/current/issues/issue_agentloop_layering.md`

# Idea: tool schema text and messages loaded from JSON at runtime

**Status:** NOT DESIGNED 2026-12-01. Owner idea, to pick up after `plan_roadmap_layering_and_project_splits` is finished: make all tool wording editable without recompiling.

## What happened

Tool names, descriptions, parameter descriptions and result/error/hint messages are C# attributes and string literals (`[McpServerTool]`, `[Description]`, error text in tools). Changing any wording means editing `.cs`, rebuilding and restarting the server. Attribute arguments must be compile-time constants, so they cannot be read from a file.

## Goal: the wire surface as localization-style data

The whole wire surface is configurable without touching C#, the way localization files change a program's text: **toolset layouts, engine text and tool text all live in JSON**, and a "surface revision" is the set of those files. A/B evals then cost one pointer edit plus a restart.

**Prerequisite (comes from the layering work):** engines and tools return language-agnostic codes or statuses, never prose. Text is attached only at the tool/server boundary by looking up the code in the active revision. Until every engine and tool returns codes, messages cannot be keyed; this is the same separation of layers and domains the roadmap plan is already pursuing, so it should be tracked as a dependency there, not as separate work.

## The actual gap

Wording is the main lever for tool usability (see the failure-analysis doctrine: the environment is the expert), but it is welded to the build. Iterating on a description, trying an A/B wording in a model eval, or giving a weak-model mode different text all need a rebuild cycle and a server restart.

## Possible fixes (not decided)

- **Build tools with `McpServerTool.Create()` instead of relying on attributes.** Grounding: the server already does this. `CreateSentinelTool` in `RoslynSentinel.Common/McpToolSchemaPatcher.cs` (called from `ToolSurfaceController.BuildStartupTools` and the runtime toolset service) builds tools through `McpServerTool.Create(MethodInfo, ...)` / `SentinelToolFactory` (`RoslynSentinel.Common/SentinelToolFactory.cs`) so it can pass `SchemaCreateOptions`. The hook point for overriding name, description and parameter descriptions (`McpServerToolCreateOptions.Name/Description`, `TransformSchemaNode` for per-parameter text) exists; the idea is to feed it from JSON rather than from the attributes. The attributes would stay as the compiled default/fallback.
- **Three JSON layers per revision:** (1) toolset layout (already JSON in `Common/ToolSurface/Shipped/`), (2) tool text keyed by tool name then parameter name (descriptions), (3) engine/result text keyed by code (below). A revision bundles one of each; engine text is shared by every tool that surfaces the code.
- **Messages keyed to engine codes, with slots:** each engine code gets 2-3 text slots per category (success, warning, error), so a code can carry alternative phrasings (e.g. terse vs explanatory) and a revision picks which slot is used. Open: how slots are selected (revision-wide default, per-mode, or explicit slot index) and whether codes are stable enough today (see `project_tool_error_code_taxonomy_proposal`; numeric scheme unbuilt).
- **A/B by revision, selected from the toolset definition:** keep several catalog revisions side by side; the toolset JSON (`Common/ToolSurface/Shipped/` or an override) names the revision in use; switching is edit the pointer and restart the server. Parallel evals can each point at their own revision without touching the commit or each other. Eval transcripts/results record the catalog file path (and ideally a content hash) used for the run, so a result is reproducible and attributable to its wording.
- **Restart-based, no live reload needed.** Hot reload (`tools/list_changed`) is optional and a lesser concern: clients caching schemas matters little when the revision is fixed at server start.
- **Layering (optional):** shipped revision, then a scratch-root override, then per-mode variants; fits the "guardrails are opt-in modes" mission rule.
- **Test impact:** schema/description tests and eval baselines would need a pinned catalog; add a check that every tool/parameter in code has a catalog entry (or falls back) and no catalog key is orphaned. Eval harness change: record the catalog path/hash in run metadata.

## Related

- `docs/current/plans/plan_roadmap_layering_and_project_splits.md` (prerequisite; the layering must settle first)
- `RoslynSentinel.Common/McpToolSchemaPatcher.cs`, `RoslynSentinel.Common/SentinelToolFactory.cs`
- `docs/current/references/reference_tool_error_text_facts_options_policy.md` (message text rules the catalog must keep)
- `docs/current/references/reference_tool_response_pipeline.md`

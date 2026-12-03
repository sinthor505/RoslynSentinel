# Reference: changing the claude-lean tool surface (and the tests that pin it)

**Status:** CURRENT 2026-12-01. Rewritten for the JSON toolset files (plan_json_toolset_definitions, P1); the claude-lean surface is data in `claude-lean.json`.

## Purpose
Consult this before adding, removing, renaming or re-describing a tool in `--mode claude-lean` (or `--toolset=claude-lean`), or changing a tool's schema or behaviour. It lists the edit points, the tests that fail when they are missed, and the fast loop to run them.

## How it works

### 1. First, which surface are you changing?
Every tool is registered; the exposed surface is the registry filtered by a name set. claude-lean is the shipped file `RoslynSentinel.Common/ToolSurface/Shipped/claude-lean.json`.

| Question | Where to look |
| --- | --- |
| Is the tool in claude-lean at all? | `McpServerStatus(toolListing: inactive, toolNameFilter: <name>)`. `enabledBy` says why it is gated. |
| Core (always on) | The `tools` list of `claude-lean.json`. Do not trust counts written in prose; the tests derive them. |
| On demand (hidden until `McpToolsetControl(names: [...], enabled: true)`) | Any registered tool, class or shipped toolset name; nothing to declare. |
| Merged replacements | In claude-lean `MethodSignature` and `ConstructorParameter` are not listed. `ParameterEdit` (`Tools.Basic/ParameterEditTools.cs`) replaces them, `Declaration` likewise replaces ModifyModifier, ChangeAccessibility, ModifyAttribute and ModifyBaseType; the originals stay reachable by name. |

Behaviour changes go in the shared impl or engine (for MethodSignature: `Services.Basic/Refactoring/RefactoringSignatureService.cs`), and every mode sees them. `ParameterEditTools` delegates to the same impl.

### 2. Edit points by kind of change

**A. Change a tool's behaviour (all modes).** Edit the impl or engine. No surface edits. Run the behaviour tests (section 3, rows marked B).

**B. Change a tool's description or parameter schema.**
- Text duplicated between a merged tool and its source tools lives in shared constants in `RoslynSentinel.Common/ToolParams.cs` (the "Merged-tool shared text" block). Edit the constant once; both tools change.
- Wrapper text that differs on purpose (per-tool examples) stays on each tool.
- `MergedToolDescriptionSyncTests` fails if a listed parameter description or shared clause differs between a merged tool and a source tool. Its failure message names the `ToolParams` constant.
- `ClaudeLeanSchemaBudgetTests` fails if the core surface grows past its absolute budget (see Gotchas).
- Regenerate the goldens and docs (step 4 below); a schema change shows as a hash line in the `ToolSurfaceGolden` cases that serve the tool.

**C. Add an existing tool to claude-lean (core).**
1. Add the tool name (or its class name, for all its tools) to `claude-lean.json`.
2. Add the same name to `ClaudeLeanModeTests.CoreTools`, the one explicit oracle list. Counts are derived from it.
3. The legacy `--mode claude-lean` path still reads `ToolClassRegistry.ClaudeLeanToolNames` until plan P4; keep it equal to the JSON file (the parity tests in `ToolsetSurfaceParityTests` fail when they differ).
4. Regenerate the goldens and `docs/generated/toolsets/claude-lean.txt` (step 4), check `ClaudeLeanSchemaBudgetTests`.

**D. Add a brand-new tool.** Add the `[McpServerToolType]` class in a `Tools.*` project (reflection discovers it; no registry entry), then C above.

**E. Move a tool to or from on-demand.** Remove it from or add it to `claude-lean.json`; no other edit. `McpToolsetControl` needs no description change (it takes names).

### 3. Tests that pin the surface

All are in `RoslynSentinel.Tests.Server` unless noted. Rows marked B pin behaviour, not the surface.

| Test | Pins | Typical edit |
| --- | --- | --- |
| `ClaudeLeanModeTests`: `ClaudeLean_ExposesExactlyTheCoreTools` | The exposed tool set and count, derived from `CoreTools` | Edit `CoreTools` |
| `ClaudeLeanModeTests`: `Registry_ListsClaudeLean_AndCoreSetMatches` | Registry list equals `CoreTools` | Add the name to both. The message says so. |
| `ToolsetSurfaceParityTests` (`Tests.Harness`) | Each shipped toolset's resolved names equal its golden case | Fix the JSON file, never a golden |
| `McpToolsetControlTests`: `LeanHost_StartsWithNoDynamicToolsAndTheExactCoreSurface` | Host-start surface equals `CoreTools` | None beyond `CoreTools` |
| `MergedToolDescriptionSyncTests` | Shared text between merged tools and sources | Edit the `ToolParams` constant |
| `ClaudeLeanSchemaBudgetTests` | Absolute serialized schema size of the core surface, total and per tool, per flavour | Raise the constants if growth is intended; say why in the commit message |
| `ArchitectureDocFreshnessTests` | `docs/generated/architecture_*.md` and `docs/generated/toolsets/*.txt` equal fresh output. On failure the message lists the first differing lines and the regen command. | Regenerate (step 4) |
| `ArchitectureDocFreshnessTests` `*_RegeneratesFile` twins | Regeneration only | Skipped unless `ROSLYNSENTINEL_UPDATE_GENERATED_DOCS` is set |
| `McpServerStatusToolListingTests.ClaudeLeanAllowList...` (`Tests.Tools.Basic`) | Inactive-tool hints | Rarely |
| `ParameterEditToolTests`, `BatteryTwentyFourTests` (B) | MethodSignature/ParameterEdit behaviour | Behaviour changes only |
| `SchemaLeanProfileTests` | `--schema-profile=lean` stripping. Not the claude-lean mode. | Usually none |

### 4. Procedure
1. Identify the surface (section 1) and the kind of change (section 2).
2. Make the edit. In this repo implementation is dispatched to `implementer`/`implementer-senior`; the brief must name the JSON file and test files.
3. Run the fast loop: `.\scripts\Test-ClaudeLeanSurface.ps1`. Expect any first failure to name what to edit.
4. Regenerate: `.\scripts\Test-ClaudeLeanSurface.ps1 -Regenerate` (docs) and the golden cases with `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Harness, filter: "FullyQualifiedName~ToolSurface", environment: {ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN: "1"})` (the run writes, then fails by design; re-run without the variable). Review each diff against the change you made.
5. `Build(fullBuild)` with 0 errors, then `RunTest` on `RoslynSentinel.Tests.Server`. Add `Tests.Tools.Basic` / `Tests.Tools.Advanced` for behaviour or description changes. A whole-solution full run takes a median of 1,328 s; a fast run took 567 s once (measured 2026-11-22; source: `scripts/Get-TestRunTimings.ps1`). Run one only for wide changes.
6. Compare failures with the baseline (no known failures per `reference_known_failing_tests`). Before blaming your change, check `Git(status)` for uncommitted work from another session.
7. A live check needs a server restart: `McpServerControl(StopServer)`, then `LoadSolution`. `Build(fullBuild)` makes the running binary stale.
8. Commit only the files you changed, including `docs/generated/*` and the golden files.

## Usage
Fast loop for any claude-lean surface change:

```
.\scripts\Test-ClaudeLeanSurface.ps1 [-Regenerate] [-NoBuild]
```

It runs `RoslynSentinel.Tests.Server` filtered to ClaudeLean, ToolsetControl, ArchitectureDocFreshness, MergedToolDescriptionSync and ClaudeLeanSchemaBudget (about 20 s), and exits non-zero on failure. `-Regenerate` sets `ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1` for the run.

Live surface check: `McpServerStatus(toolListing: inactive, toolNameFilter: <tool>)`.

## Gotchas
- A tool can be declared and registered yet invisible: the filter hides it. `enabledBy` in `McpServerStatus` says which switch is missing.
- `ClaudeLeanSchemaBudgetTests` budgets are the measured size rounded up to the next 500 characters; a small `Git` description edit can trip the per-tool limit. Raise the constant and say why in the commit message. The ceiling cannot fail on a shrink.
- The `*_RegeneratesFile` tests are skipped unless the env var is set, so a green run does not mean docs were regenerated. The freshness test is the check.
- The freshness diff is positional. An inserted or removed row shifts every later line; read the first differing line.
- `--schema-profile=lean` is unrelated to `--mode claude-lean`.
- `tools/list` is ordered by declaring class name, then tool name (ordinal), so adding a tool moves later names in every golden case that serves its class.
- Editing a `.cs` file outside the server (for example `git restore` in a shell) does not halt the session; the drifted path is listed by `ExternalFileDrift(List)`, and a file the agent had read or edited is refused with `StaleRead` until it is re-read.

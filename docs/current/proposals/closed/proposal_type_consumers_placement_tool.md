# A TypeConsumers tool: per-type consumer summary for architecture cleanup

**Status:** IMPLEMENTED 2026-11-30 (closed in the 2026-12-23 doc cleanup). Plan: [plan_type_consumers_tool](../../plans/closed/plan_type_consumers_tool.md) (Steps 1-20 done). Motivated by a manual audit of Common DTOs (results below; table in scratch file `common_dto_placement_audit.md`).

Earlier status: APPROVED 2026-11-30. Plan: plans/plan_type_consumers_tool.md. Motivated by a manual audit of Common DTOs (results below; table in scratch file `common_dto_placement_audit.md`).

## Motivation
Architecture cleanup repeatedly asks "which types declared in project X can move to a lower-visibility
project?" (first case: DTOs in `RoslynSentinel.Common`; see the "Common is not a junk drawer" memory).
Answering it today needs one reference query per type, then manual grouping by project and layer.

- `Search` (references mode) returns every reference site for one symbol. Across hundreds of types that is
  the large, repetitive output the question does not need: the answer is the set of consuming projects,
  not the sites.
- `ListAll` enumerates declarations but carries no usage data.
- `QuerySymbolRelationships` answers fact questions by name (implementors, attribute usages, creation
  sites), not per-type project aggregates.
  (Tool roles taken from `docs/generated/architecture_tools.md`; the call-count cost is a hypothesis until
  the audit reports how many calls it needed.)

### Measured: the manual audit (2026-11-29)
One `explore-tier2` agent (Sonnet) audited all 316 DTO-like types in Common (158 records, 111 enums,
39 classes, 8 structs). Cost: 68 tool calls, about 14 minutes, about 260k tokens. Result was heuristic:

- Classification came from lexical `Search(mode: text)` scans, not per-symbol semantic references. 1,022
  of 19,246 hits had no resolvable name (previews truncate at about 120 characters) and were dropped.
- Declaration-kind search modes (`record`, `class`, ...) cap at 30 rows with no paging, so types were
  enumerated by regex text scan.
- `QuerySymbolRelationships` was gated off (`enabledBy: McpToolsetControl(toolSet: projectAdmin)`) and
  the agent could not enable it.
- Reflection and by-name uses were not checked.
- `Search(references)` on a record with an explicit constructor returned `Ambiguous` and needed a
  `contextSnippet`.

Outcome (so the tool has a ground truth to reproduce): 177 stay in Common (7 used by Git, 170 pinned by
Common plumbing, of which 60 have no consumer outside Common), about 134 can move (Engines.Basic 36,
Engines.Advanced 28, Tools.Basic 43, Tools.Advanced 23, Tools.Experimental 1, Server.Advanced 3), 4 are
unreferenced and can be deleted, 1 is test-only, and none belong in Engines.Core. There are 18 connected
groups that must move together; edges to Common hub types (`FilePathWrapper`, `Finding`, `ResultError`,
...) do not force a move, and counting them would merge 133 types into one meaningless component.

The task recurs (each cleanup pass, each new layer split), so a tool that returns a compact answer in one
call pays back every time.

## Proposal
A read-only MCP tool, working name `TypeConsumers`.

### Inputs
- `project`: the declaring project to audit (e.g. `RoslynSentinel.Common`).
- `kinds`: optional filter (`class`, `record`, `struct`, `enum`, `interface`); default is all named types.
- `direction`: `above` (default; consumers in projects that reference `project`, which is the "can this move
  out" question) or `below` (consumers within `project` and the projects it references).
- `includeTests`: default false. Test projects otherwise pin every type to the lowest layer.
- `groupBy`: `consumerSet` (default) or `type`.

### Output (compact, deduped)
Default is grouped by identical consumer set, so 40 types used only by `Engines.Core` are one group:

- `consumers`: the set of consuming projects (names only, no sites).
- `lowestVisibleProject`: the lowest project in the layering that can see every consumer (null when the
  only consumer is the declaring project; `unused` when there are none).
- `types`: type names with file path for each member of the group.
- Per type, flags: `usedByDeclaringProject` (some other type in `project` uses it, so it cannot move
  alone) and `heldByStayingType` (a member, base or interface of a type that stays).
- `connectedGroups`: types that reference each other and so must move together.
- Counts only for sites if requested; never the sites themselves.

### Decided
- Aggregation is by project, using the project reference graph to compute `lowestVisibleProject`.
- Output is grouped and counted; sites are never listed.
- Tests excluded by default.

### Placement rule the output supports
Lowest project that can see every consumer, computed from the real `ProjectReference` graph
(`docs/generated/architecture_projects.md`), not from the layer names. Verified 2026-11-29: Advanced is
additive over Basic, so `Engines.Advanced` references `Engines.Basic` (and `Tools.Advanced`,
`Tools.Experimental` and `Server.Advanced` reference `Engines.Basic`), while `Engines.Basic` cannot see
`Engines.Advanced` and `Tools.Advanced` cannot see `Tools.Basic`. So:
- a type used by both engine flavors resolves to `Engines.Basic`, the lowest project both see (not
  `Engines.Core`); `Engines.Core` is the answer only when a consumer outside the Basic lineage, or a
  design reason (logic shared by both flavors), requires it;
- Tools.Basic and Tools.Advanced have no common Tools project, so a type used by both resolves to an
  Engines project (or stays in Common).

### Layering
Engine logic in `Engines.Core` (no MCP types); the `[McpServerToolType]` class in a `Tools.*` project; a
`Server.Advanced/ToolClassRegistry.cs` entry in tools/list order. The tool's own result DTOs follow
`dto-conventions` (reuse-first; NEW-DTO justification).

## Alternatives considered, not pursued
- **Enhance `Search` references mode with a project-summary option.** It is per-symbol, so a project-wide
  audit would still be N calls; the aggregation belongs in a project-scoped tool.
- **A PowerShell script over the workspace.** Violates the dog-fooding rule and would not resolve symbols
  semantically (textual name matches, no overload or namespace resolution).
- **Keep dispatching an explore agent per audit.** Works, but costs tokens each pass, and the result is
  not reproducible; fine as the first run that proves the need, wrong as the standing mechanism.

## Open questions
- CLAUDE.md says "sibling projects cannot see each other (`Engines.Basic` not `Engines.Advanced`)". The
  graph shows the dependency is one-way (Advanced sees Basic). The tool follows the graph; whether the
  CLAUDE.md wording should say "Basic cannot see Advanced" is a separate wording fix.
- Does `Search`/`QuerySymbolRelationships` already expose enough to build this from existing engine code,
  or does it need a new Roslyn `SymbolFinder` pass? Unverified.
- Cost on a full-solution scan: references per type via `SymbolFinder` may be slow for hundreds of types;
  a single syntax-walk collecting resolved type symbols per document may be cheaper. Needs a measurement.
- How to detect `heldByStayingType` cheaply (member, base list, generic argument, attribute argument)
  without re-implementing a full dependency graph.
- Whether wire-sensitivity flags (output-schema membership, `JsonDerivedType`/`JsonPropertyName`) belong
  in this tool or stay a separate check. Leaning separate, first slice excludes them.
- Whether `direction: below` is needed at all in the first slice.

## Cost / risk
- New `Tools.*` class plus `ToolClassRegistry.cs` entry; needs a server restart and a fresh chat session
  to see the new tool.
- Roslyn reference scans over a large solution can be slow; may need paging or a project-scoped cache.
- Reports consumers only; it does not move anything. Moving still goes through `MoveType`/`MoveMember`,
  where cross-project `MoveType` is a known open bug (see the engine reorg closeout memory).
- Risk of false "unused" for types reached only by reflection, serializers or generated docs; the output
  should label `unused` as "no compile-time consumers".

## Related
- Memory: Common is not a junk drawer; Engine reorg leftovers (cross-project `MoveType`).
- Skill: `dto-conventions`.
- `docs/generated/architecture_tools.md` (existing `Search`, `ListAll`, `QuerySymbolRelationships` roles).
- `docs/current/references/reference_architecture_map.md`.

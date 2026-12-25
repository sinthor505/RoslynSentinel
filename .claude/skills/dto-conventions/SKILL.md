---
name: dto-conventions
description: Reuse-first rule, NEW-DTO justification format, suffix table and wire-safety rules for DTOs (records/classes/structs that carry data) in RoslynSentinel. Load when designing, planning or implementing anything that adds or changes a DTO, request/result type or tool output shape, or when the dto-justification hook blocks a call.
---

# DTO conventions

The repo has 400+ DTOs with overlapping shapes and inconsistent suffixes. Survey, measurements and the
phased plan: `docs/current/proposals/proposal_dto_ownership_role_lineage.md`. Engine result shape decision:
`docs/current/findings/closed/finding_engine_result_shapes_primitives_and_wrapper_usage.md`.

## 1. Reuse before creating

- Use an existing DTO as-is, or extend it (one added property), when it fits.
- A layer that can see an upstream type reuses it. Layering is
  `Common <- Git <- Engines.* <- Services.* <- Tools.* <- Server.*`, so a layer can use any DTO from the
  layers below it directly. Never mirror an upstream DTO field-for-field.
- Schema tags are not a reason to mirror: `[Produces]` and `[Consumes]` (`Tools.Core/Metadata`) go on the tool
  method, not on a DTO.
- Where to look: `Search(mode: record)` / `Search(mode: class)` with a name fragment, and
  `Search(mode: symbol)` for a candidate. Until the generated DTO catalog lands (proposal Phase 1), there is
  no shape search; check the 2-3 most likely names by role and domain (e.g. for a git result, the
  `Git*Result` family in `RoslynSentinel.Git/GitResult.cs`).
- Known gap: `Search(mode: references)` on a type name without `filePath` returns NotFound
  (`docs/current/blockers/blocking_error_search_references_by_name_excludes_types.md`). Pass the declaring
  file's `filePath` to list a type's usages.

## 1a. No tuples or anonymous types across boundaries

They cannot be searched for, renamed or refactored as one type. A tuple or anonymous type used as a
return, parameter, field or DTO property is forbidden unless unavoidable and approved by the owner
(record the approval in the plan's Decision log or the brief); use a named type (reuse first, then
section 2). A local deconstruction or a LINQ projection that stays inside one method is fine.

## 2. A new DTO needs a justification

Report it in the brief, the agent report, the commit message, and the `reason` of the tool call that
creates the type, in this form:

```
NEW-DTO: <Name> (<role>, <layer>.<domain>)
Evaluated: <Existing1> - <why not>; <Existing2> - <why not>
Wire impact: none | new tool output field(s)
```

- `role` is one of `Request`, `Options`, `Result`, `Item`, `View`.
- `Evaluated` names at least one real existing type and a concrete reason: wrong role, wrong shape,
  not visible from this layer, or a deliberate wire projection (e.g. token trimming).
- No justification, no new DTO. "Nothing similar exists" without naming what was checked is not a
  justification.

Example:

```
NEW-DTO: StashListResult (Result, Tools.Basic.Git)
Evaluated: GitLogResult - commit-shaped, no stash index; GitStatusResult - working-tree entries only
Wire impact: new tool output field(s)
```

## 3. Suffix shows role (new types only)

| Role | Suffix | Example (illustrative name) |
| --- | --- | --- |
| Input to an engine or tool | `*Request` | `MoveTypeRequest` |
| Optional knobs on an input | `*Options` | `SearchOptions` |
| Output of an operation | `*Result` | `RenameResult` |
| Engine output that proposes a change, not yet written | `*Change` | `ProposedChange`, `ExtractVariableChange` |
| Element inside a result or request | plain noun | `SymbolLocation`, `Finding` |
| Deliberate Tools-side wire projection | `*View` | `CompactDiagnosticView` |

Do not add new `*Info`, `*Data`, `*Entry`, `*Report`, `*Outcome`, `*Summary` or `*Response` types. Existing
ones are not renamed for this rule alone (see section 5).

## 4. Result shape

The rules are in `docs/current/design/design_result_taxonomy.md` (the kinds of result, what each layer
returns, where extra information goes). In short:

- Every operation result implements the root contract `IOperationSuccess` (`RoslynSentinel.Common.ResultContract`), whose only
  member is `Facts`. A returned result succeeded, so it has no status, error flag or code. Never implement `IOperationResult`
  on a new type: it is obsolete and its implementer count may only go down.
- A public operation returns a named record, never `object`, a tuple, a bare primitive or a bare
  collection. An engine returns the payload type itself.
- An `*Engine` holds operations; a helper or state holder another project calls lives in a class named for its job.
- An engine that proposes a change to one or more files and has not written it returns `ProposedChange`
  (`RoslynSentinel.Engines.Core.EditApplication`) or a record derived from it, not a new multi-file result type.
- `LayerReturnShapeRatchetTests` enforces this on `*Engine` and `*Service` classes; baselines
  `docs/known-engine-return-shapes.txt` and `docs/known-service-return-shapes.txt` (they may only shrink).
- An operation that could not run throws a typed `SentinelException` (for example `BuildNotRunException`,
  `NotFoundException`), never a failure result. One that ran and failed throws with its typed result on the exception
  (`BuildFailedException`, `CarriedResult`), so a failed response may carry `successData` beside `errorData`.
- New information on a result is a typed property (code reads it), a fact (advice for the caller) or an
  `otherData` item (a note); never a new free-text member.

## 5. Wire safety

- Property names are the JSON contract (System.Text.Json, camelCase). Renaming a property changes tool output.
- `LargeResultInfo(resultType: typeof(X).Name)` emits the type's short name, so renaming a type can change
  output too.
- Moving a DTO to another namespace or assembly is wire-safe (no `$type`, no polymorphic metadata).
- Size and paging are not the DTO's job: return the whole payload and the result marshaller cuts it. Add `[ResultRecords]`
  only when the default sequence would page the wrong list. Detail: `docs/current/references/reference_tool_response_pipeline.md`.

## 6. Build a DTO from another in one place

Repeated field copies (e.g. `ApplyOutcome` -> `AppliedChangeSummary`, 83 inline sites today) belong in a
factory or `From(...)` method on the target type, not inline at each call site. If you need a copy that
does not exist yet, add the factory and use it.

## 7. The dto-justification hook

A `PreToolUse` hook (`.claude/hooks/enforce-dto-justification.ps1`) inspects type-creating MCP calls
(`Member` addTopLevelType/addMember/replace, `CreateFile`, `ReplaceSnippet` including each
`batchEdits[]` entry, `ApplyDiff` in both formats) on production `.cs` files. A type counts as new only if
its name is not already declared in that file on disk and not in the same edit's removed text; a type moved
into another file is new there. When the call declares a new record, or a non-static class/struct whose name does not look like a service (Engine,
Tools, Impl, Helper, Extensions, ...), it requires the call's `reason` to contain either a `NEW-DTO:` block
or `DTO-EXEMPT: <one-line why>`.

If it blocks you:

1. **It is a DTO:** do section 1 first, then retry the same call with the `NEW-DTO:` block in `reason`.
2. **It is not a DTO** (a service, helper, exception, test double, enum-like holder): retry the same call
   with `DTO-EXEMPT: <why>` in `reason`. That is the intended escape, not a workaround.
3. **The hook misfired** (wrong type detected, an edit that adds no type, a test project path): retry with
   `DTO-EXEMPT: hook false positive - <what it got wrong>`, append a journal line
   (`- HH:mm - dto-hook: <what it got wrong>`), and put a `HOOK-FALSE-POSITIVE:` line in your report.

Never work around the hook: do not switch tools, split the declaration across edits, or rename it to dodge the suffix check. Every trigger is logged to
`.claude/journal/dto-hook.jsonl`, so misfires get fixed from the log.

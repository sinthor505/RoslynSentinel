# Finding: TODO marker review 2026-12-23: 54 of 234 markers closed, 180 left, nearly all owner decisions or planned

**Status:** RESOLVED 2026-12-24 for the owner decisions. Plan (done): [plan_todo_marker_owner_decisions](../plans/closed/plan_todo_marker_owner_decisions.md). It covers "Other decisions" and "Unclear"; the typed-facts family is owned by the `otherData` design.

## Context
Overnight run of the `todo-markers` skill (Haiku staleness checks, Haiku `implementer`, `implementer-senior` for MEDIUM items, Haiku diff review per batch).
Markers in `Engines.Core.Workspace` and any naming P7 / PersistentWorkspaceManager / WriteChokepoint were skipped on purpose (plan_pwm_p7_write_chokepoint_pipeline is active).
Start 234 markers, end 180 (`docs/generated/todo_markers.md`). Progress tracker: `.claude/handoff/2026-12-23_todo_markers_advanced_projects_bf40de52.progress.md`.

## What was done (commits on master)
- Script and skill: `797e3842d` (`Get-TodoMarkers.ps1` grouped output and signals), `de6d6bc1f`, `a531ce2ee` (skill: Haiku lanes).
- Markers: `12ec61006`, `4729e4c57`, `5bf256dfc`, `4e384fbf7`, `2e85a9c5c`, `341505576`, `1893603d9` (batch C), `1c890df83`, `b8a718f08` (batch E), `7a2db491f` (batch D), `8890343aa` (T84, T85, T1).
- Fixed (code or text): T30, T36, T76, T84, T85, T89, T92, T95, T100, T102, T111, T129, T146, T156, T158 (scoped half), T167/T168, T195, T199-T201, T204. Stale markers removed: T97, T98, T110, T114, T118(Services.Basic), T133, T163, T192. Converted to NOTE: T1, T49, T121, T158 (batch half), 13 in Tests.Tools, T125/T126. T7-T9 reworded to name Phase 6d.
- Behaviour changes to know about: `InspectSymbol` with no solution loaded now returns `SolutionNotLoaded` (was `InvalidArgument`, T111); scoped near-name misses (enum member, constructor parameter, attribute) now carry a `RetryTargetHint` per candidate (T156); the extension-lookup hint matches `int` for `Int32` (T92).

## Needs your judgement (DECISION)
1. **Typed-facts family (about 25 SIGNAL-GAP markers, one design).** Hidden-test counts, member inventories, declared-type lists, node kind, end line, line-ending counts, undo counts and the health-report timeout flag exist only as message text because `OtherDataItem` is `(Source, Message, Severity)` and `FileNotFoundHint`, `EnvelopePageResult`, `UndoChangeResult`, `RetryTargetHint` have no slot. Markers: T116-T119, T128-T132, T136-T140, T144, T145, T147-T155, T157, T159-T166, T169-T172, T181-T189, T35. `TODO.md:105` already says a typed field is added only when a production consumer reads it; deciding that rule per family would close most of these (or convert them to NOTE). Effort: one design session.
2. **Other decisions:** T4, T10, T17, T18, T25-T28 (cancellation: propagate or StopReason), T29, T32, T34, T72, T73, T75, T77, T80 (69 callers in 28 files), T82, T83, T86-T88, T96, T101, T105-T107, T196, T90, T134, T135, T175, T198, T202. T79 would drop the one-call retry from the Ambiguous refusal; T81 is an error-text design question; T74 points at a helper that does not exist; T89's remaining Git `RejoinLines` item.
3. **Unclear, needs a test:** T112 and T91 (Haiku says the rows now exist).

## Planned (owned elsewhere, left as TODO)
T5, T6, T19 (proposal S1a), T7-T9, T11, T15, T16, T20-T23 (phase 6d plan on hold, `TODO.md:47`), T33, T99, T190, T191, T194, T113, T51. Recorded deferrals: Q21 migration flags (T24, T103, T104), T71, T203.

## Deferred because another session has the file dirty
- T78 (remove unused `paramName` of `DeclarationNotFound.Describe`; one caller in `MemberRefactoringNotFound.cs`) and its INBOX line.
- T193 (`Tools.Basic/ToolServiceCollectionExtensionsBasic.cs:44`, NOTE).
Retry both after the workspace-management move commits.

## P7 exclusions
All `Engines.Core.Workspace` markers (18), Tests.Services.Basic T141-T143, Common T12-T14, Common T2/T3 (rename `toolName` to `operationName`; implementers sit in the workspace project).

## Findings about the tooling
- `Get-TodoMarkers.ps1` `CHECK-STALE` hint over-flags (a closed plan does not make a marker stale); the real stale markers carried no hint. A `-Path` parameter collided with the script's own `$path` variable (renamed `-PathFilter`).
- Implementers never write the `CLOSED.md` bullet for INBOX lines they close; the main session added them.
- `ExtractMembersToPartialWithSourceAsync` has the same dead `if (root == null) return new DocumentChangeSet();` guard T36 removed from its sibling.
- INBOX lines citing stale paths or destinations: about lines 84, 87, 102, 139, 140, 141 at the time of the check.
- `GoldenSolutionPathHint` is built with the same `ToolCallHint.Call` it checks, so it cannot catch a regression in that helper.
- T167/T168 fix (early return on zero budget) is reasoned from the code; the flake was never reproduced, so it is unproven.
- A half-edited Services.Basic file from another session blocked every dependent test build for a while; builds were green again by the time batch C ran.
- Haiku agents with 13 or more deep-read markers reach about 119k tokens; keep checks to about 12 markers per agent.

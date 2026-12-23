# `MoveMember` refuses a fieldMap (and same-name field) whose source and target types are the same `IWorkspaceManager`, across projects

**Status:** OPEN 2026-12-23. Refusal site traced to source (two type-compatibility checks); the reason the comparison says "not equal" is still a hypothesis (cross-project symbols compared via one compilation).

## What was being attempted
Plan `docs/current/plans/plan_services_core_tools_core_workspace.md` Step 1: move two instance methods,
`GetProjectDependenciesAsync` and `GetProjectFrameworkSummaryAsync`, from
`RoslynSentinel.Engines.Basic/ProjectStructure/ProjectSetupEngine.cs` (class `ProjectSetupEngine`, project
Engines.Basic) to the new class `RoslynSentinel.Engines.Core.ProjectStructure.ProjectStructureReader`
(`RoslynSentinel.Engines.Core/ProjectStructure/ProjectStructureReader.cs`, project Engines.Core), which declares
`private readonly IWorkspaceManager _workspaceManager`. Call: `MoveMember(dryRun: true)` with
`fieldMap: {"_workspaceManager": "_workspaceManager"}`. Earlier in the same session `MoveFile` had moved
`ProjectFrameworkSummary.cs` and `SolutionProjectPaths.cs` from Engines.Basic to Engines.Core, so a stale
compilation is also possible. `IWorkspaceManager` is declared once (Common,
`RoslynSentinel.Common.WorkspaceManagement`); the target file has 0 diagnostics.

## The exact symptom
With fieldMap:
```
fieldMap maps '_workspaceManager' (type 'RoslynSentinel.Common.WorkspaceManagement.IWorkspaceManager') to '_workspaceManager' of 'ProjectStructureReader' (type 'RoslynSentinel.Common.WorkspaceManagement.IWorkspaceManager'), which is neither the same type nor implicitly convertible. Map it to a target field of a compatible type.
```
Without fieldMap (error is InvalidArgument; the message ends as follows, the middle elided in the original report):
```
... already declares its own field named '_workspaceManager' of an incompatible type ('...IWorkspaceManager'). Rename one of the two fields first so they no longer collide, then retry.
```
Both messages print the identical fully qualified type name on each side.

## Source trace
All in `RoslynSentinel.Engines.Basic/MemberMove/MemberMoveEngine.cs`:
- `MoveMemberAsync` line 442-463: `targetClassSymbol` is taken from the target document's own semantic model
  (`candidateModel.GetDeclaredSymbol(matchedTargetNode)`, `candidateModel` from `matchedTargetDoc`, i.e. the
  Engines.Core project's compilation). The source `semanticModel`/`classSymbol` come from the Engines.Basic
  compilation.
- `ValidateFieldMap` (line 1201-1284, called at line 518), the fieldMap refusal at ~line 1256:
  `sameType = SymbolEqualityComparer.Default.Equals(sourceField.Type, targetField.Type)`, then
  `semanticModel.Compilation.ClassifyConversion(sourceField.Type, targetField.Type).IsImplicit`
  (source compilation only). Both false -> throw.
- `RequireNoUnmovedDependencies` (same-name field path, ~lines 1020-1033, throw at line 1049): the same
  `SymbolEqualityComparer.Default` + `semanticModel.Compilation.ClassifyConversion` pair, setting
  `incompatibleFieldName` -> the "already declares its own field ... incompatible type" error.

So both messages come from one repeated pattern: type symbols from two different projects' compilations
compared with `SymbolEqualityComparer.Default`, with the conversion fallback classified in the source
compilation only.

## What is and is not confirmed
Confirmed: the two throw sites and that the compared symbols originate from different projects' semantic models
(read from source above); the message text matches the reported text; the printed types are textually identical.

Not confirmed (hypothesis): why the comparison fails. Candidates: (a) Engines.Basic and Engines.Core each see
`IWorkspaceManager` through a different reference form (project reference compilation vs metadata/PE reference, or
different compilation snapshot after the MoveFile), so the `INamedTypeSymbol` instances are not equal under
`SymbolEqualityComparer.Default` and `ClassifyConversion` of a foreign-compilation type returns a non-implicit
conversion; (b) stale compilation after the MoveFile in the same session. Not yet ruled out: a live repro after
`LoadSolution(forceReload: true)` (would separate (a) from (b)); no debugger attach was done. No C# was edited.

## Update 2026-12-23 (main session)
Ruled out (b): after `LoadSolution(forceReload: true)` (restore + full reload, workspaceVersion 37) the same dry run
(`fieldMap: {"_workspaceManager":"_workspaceManager"}`) is refused with the same text. So it is not a stale
compilation after the MoveFile; the cross-project symbol comparison in `ValidateFieldMap` is the cause.

## Fix 2026-12-23 (implementer-senior), pending live confirmation
`MemberMoveEngine.AreFieldTypesCompatible` now serves both `ValidateFieldMap` and `RequireNoUnmovedDependencies`: equal under
`SymbolEqualityComparer.Default`, or same definition display string + containing assembly name (recursive over type
arguments and arrays), else the implicit-conversion check on both types re-resolved by metadata name in the source
compilation. Refusal texts are unchanged. Tests: `MoveMemberCallBindingTests.CrossProjectMove_SharedInterfaceFieldInBothClasses_SucceedsAsync`
(fieldMap and same-name) and `CrossProjectMove_IncompatibleFieldTypes_StillRefusedAsync`. The in-memory fixture may not
reproduce the original symbol inequality, so close this only after the live dry run passes on the restarted server.

## Why this matters
Blocks the plan's Step 1 `MoveMember` (the `ProjectStructureReader` route), and with it the chained Steps 1-8 of
`plan_services_core_tools_core_workspace.md`. The refusal is a false positive: its "Map it to a target field of a
compatible type" / "Rename one of the two fields" advice cannot be followed, since the types are identical, so the
error names no working retry (a defect per the CLAUDE.md refusal rule). Any cross-project instance move that
carries a shared DI field (the normal Basic -> Core layering move) is likely to hit it.

## Suggested direction (not implemented)
- Extract one helper used by both sites (`ValidateFieldMap` and `RequireNoUnmovedDependencies`) that decides
  compatibility robustly across projects: compare with `SymbolEqualityComparer.Default` first, then by
  `ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)` / metadata name plus containing assembly name when
  both are `INamedTypeSymbol`, and only for the remaining case do the implicit-conversion check; for the
  conversion, re-resolve the source type in the target's compilation (`targetModel.Compilation.GetTypeByMetadataName`)
  and classify there, or resolve both types within one compilation.
- Add a test: instance move between two projects where a shared Common interface field exists on both sides, with
  and without fieldMap.
- Check the stale-compilation angle first by reproducing after a force reload.

Verified one-call retry once fixed (not verifiable today; the call that failed, to be re-run unchanged):
`MoveMember(dryRun: true, memberNames: ["GetProjectDependenciesAsync","GetProjectFrameworkSummaryAsync"], className: "ProjectSetupEngine", targetClassName: "ProjectStructureReader", fieldMap: {"_workspaceManager":"_workspaceManager"})`
(parameter names as in the Step 1 call; expect a successful dry-run preview rather than InvalidArgument).

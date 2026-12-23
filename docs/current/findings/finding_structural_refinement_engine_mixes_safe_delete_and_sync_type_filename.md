# Finding: StructuralRefinementEngine is a safe-delete engine with an unrelated SyncTypeAndFilename method attached

**Status:** OPEN 2026-12-22. Fix not scheduled; a tidy-up, not a layering defect.

## Context

Found while designing the Phase 5.5 workspace slice
([plan_services_core_tools_core_workspace.md](../plans/closed/plan_services_core_tools_core_workspace.md)): `DeleteUnusedSymbol` moves from
`WorkspaceProjectManagementService` to `CoreRefactoringService` and keeps using this engine. The owner asked whether the engine method
should move too: it does not need to (both services are in `Services.Basic`, which references `Engines.Basic`).

## What is broken

`RoslynSentinel.Engines.Basic/DeclarationEdit/StructuralRefinementEngine.cs` (624 lines) holds two unrelated features:
- safe delete: four `SafeDeleteSymbolAsync` overloads and about 14 private helpers (about 530 lines); production users
  `DeleteUnusedSymbol` (service) and `MemberEditEngine.TryDeleteTypeAsync` (`Member` remove of a type);
- `SyncTypeAndFilenameAsync` (about 85 lines); production user `RefactoringStructuralService.SyncTypeAndFilename`.

The class name says neither.

## Root cause

Not traced; likely monolith history (two "structural" operations grouped by kind, not by feature).

## Why it matters

Low: readers looking for safe delete do not find it by name, and services that need one feature take the other's dependencies.

## Recommendation

Move `SyncTypeAndFilenameAsync` to its own engine (or next to its only service user's other engine) and rename the rest to a
safe-delete name (for example `SafeDeleteEngine`). Cost: the rename touches about 45 test references in 10 test files
(`RemoveNodeCharacterizationTests`, `SafeDeleteTargetTests`, `BugFixTests`, `DeepFunctionalVerificationTests`, ...); `RenameSymbol` follows them.
Open: the new homes and names.

## Out of scope

Behaviour of safe delete; the Phase 5.5 split (its own plan).

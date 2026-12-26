# Plan: the solution targets .NET 11 and our own tools handle C# 15 union declarations

**Status:** DRAFT 2026-12-25. Starting material for a separate plan-design session: probes done, the intent below is not confirmed by the owner.

**Worktree:** ..\RoslynSentinel-wt-net11-unions. Rules: references/reference_autonomous_run_conventions.md, "Worktree runs".

## Problem

After [plan_declared_result_types](plan_declared_result_types.md), a tool that covers several operations still cannot name its exact results;
C# 15 unions can ([proposal](../proposals/proposal_csharp15_union_types_for_tool_payloads.md)). The solution targets `net10.0`, and some of our
tools do not see a `union` declaration.

## Original intent

Proposed, to be confirmed by the owner.

- Goal: a `union` can be declared, edited and returned from a tool in this repo with our own tools.
- Hard requirements: the Basic tools handle a union declaration like any other type, or refuse with the cause; a union returned by a
  tool serializes exactly as the object it holds.
- Non-goals: using unions for tool results (a later plan does that); union support in Advanced and Experimental tools
  beyond a clear refusal; other C# 15 features.
- It worked when: the solution builds and tests on `net11.0` with 0 failures, and the tool calls that fail today (Decision, probe) work.
- Why: unions let a multi-shape method name its exact results without changing what it returns.
- Parent target: rule 2 of [design_result_taxonomy](../design/design_result_taxonomy.md).

## Decision

- 2026-12-25, owner: this work gets its own design session; `plan_declared_result_types` splits the service methods and does not wait for it.
- 2026-12-25, owner: the work runs in a parallel worktree beside the overnight run and is merged into master, or replayed there as a recipe.
- 2026-12-25, probe (throwaway worktree of 7c6151e13, SDK 11.0.101): 57 project files retargeted, no package or C# change, build 0
  errors. New warnings: NU1510, and CA2016 twice in `AsyncifyService`. `Tests.Server` 2184 passed, `Tests.Tools.Basic.BuildRunTest` 241
  passed, `Tests.Services.Basic` 2391 passed and 3 failed, all in the `MoveFile` project-edge tests, whose fixture project is hard-coded
  to `net10.0`. The other test projects were not run.
- 2026-12-25, probe (union language features, SDK 11.0.101): a union can implement an interface, converts implicitly from its cases, also
  in an `async Task<TUnion>` method, and a `switch` over it is checked. Two traps: a boxed union is not `is` its case, and it serializes
  by the declared case type, so a derived record held by a base-typed case loses its own members (`DerivedEdit` lost `extra`). The
  boundary (`PlainReturn.Wrap`) has to unwrap `IUnion.Value` before anything reads or serializes the result.
- 2026-12-25, probe (our tools on a net11.0 fixture with a union, live server at 7c6151e13, still built for net10.0): the solution loads
  with 0 diagnostics. Work: `Search` symbol, references and implementations, `RenameSymbol` of the union and of a case, `InspectSymbol`,
  `ReplaceSnippet`, `Member(addTopLevelType)`. Do not work: `GetFileOutline` leaves the union out without a notice; `Search(mode: all)`,
  `ReadFile(memberName)` and `Member` replace, remove and addMember answer NotFound.

## Grounding (2026-12-25, explore-tier2 at 7c6151e13, from source, not run)

- **Two root causes.** `OutlineWalker.ExtractDeclarations` (outline, `Search(mode: all)`) and `SyntaxTargetResolver.ResolveCandidates`
  (`ReadFile(memberName)`, `Member` replace, remove, addMember) switch over class, interface, struct, record and enum, and skip a union.
- **Kind choice.** Mapping a union to `CandidateKind.Struct` takes three edits in the resolver but prints "struct". A new
  `CandidateKind.Union` also touches the copies of the five-kind list in `SyntaxTargetResolver`, `MemberEditEngine`,
  `SymbolNavigationEngine`, `MemberEditEffectFacts` and `SyntaxTargetMessages`.
- **Wrong kind text for a union:** `EditImpactSymbolDiff.CollectFrom` ("enum"), `TypeReplaceMemberDiff.TypeKindName` ("class"),
  `DiscoveryEngine.GetPublicApiSurfaceAsync` ("Class"), `CopyAndObsoleteChecks.KindOf` ("UnionDeclaration").
- **Not reported:** `TypeReplaceMemberDiff.Describe` does not list a union case that a replace drops.
- **Possible wrong write (hypothesis, probe it):** `ChangeSignaturePrimaryConstructor.FindTypeWithPrimaryConstructor` may take the case
  list for a primary constructor.
- **Schema.** `Search.mode` (`SearchMode`), `GetFileOutline.kind` (`ListAllKind`) and `CreateFile.typeKind` (`NewTypeKind`) would gain a
  value. `ClaudeLeanSchemaBudgetTests` has 200 characters of headroom in total.
- **Boundary.** With `PlainReturn.Wrap` unwrapping first, only `WorkspaceReadNavigationService.AddZeroHitEvidence` and
  `DocumentationService.Fold` would still see the union.
- **Ratchets.** `ReturnShapeClassifier` calls a union without the root interface a violation; `OperationResultFactsTests` skips structs.
- **Outside C#:** the type regexes of `.claude/hooks/enforce-dto-justification.ps1` and `scripts/Get-TestRunTimings.ps1`.
- **Retarget, besides the project files:** `global.json` (its `rollForward` does not reach SDK 11), `scripts/Measure-ToolSchemaCost.ps1`,
  `scripts/install.ps1`, `scripts/remote-hosts.json` (its note says host 112 has SDK 10), three reference docs, and the fixtures
  `MoveFileProjectEdgeTests` and `FunctionalFixVerifier`, which break when `Samples` is retargeted.
- **Overlap with the overnight queue:** items 5 to 8 edit `WorkspaceFileEditService`, `MemberMoveEngine` and `SearchService`; no item
  edits a project file.

## Risks and open decisions

1. Not checked: the remote test host's SDK, and the live server built for `net11.0`.
2. `global.json` is not tracked by git, so every checkout needs its own edit.

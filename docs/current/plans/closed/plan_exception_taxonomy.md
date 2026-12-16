# Plan: Exception taxonomy for the engine, service and tool layers

**Status:** IMPLEMENTED 2026-12-16. Steps 1-14 done, 1e0ae8267..5ea22c018 (see each step's Done line); the errors passed on from another result (187 sites) wait for Phase 5. One neutral exception family by kind of failure, 14 steps; errors passed on from another result wait for Phase 5.

**Part of:** [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md), Phase 5.3
(scope review, then design; it replaces Phase 7).

## Problem

Failures below the tool layer travel on exceptions whose family is named after the server (`ToolException`), and
`ResultErrorException` carries a ready-made tool error out of services and a few engines. Both contradict the roadmap's
target state. Source docs:
[proposal_throw_typed_exceptions_not_failure_results.md](../../proposals/proposal_throw_typed_exceptions_not_failure_results.md)
and [plan_central_engine_throw_and_lookup_helpers.md](../plan_central_engine_throw_and_lookup_helpers.md).

### Scope review numbers (2026-12-15, at 15b443ade)

Text counts with `Search(mode: text)` over production code, one line per match, so multi-line statements are undercounted.

| What | Count |
| --- | --- |
| Types deriving from `ToolException` | 25, plus the abstract base; 16 declared in `Common`, 1 in `Engines.Core`, 8 in three other engine projects |
| Of those, names starting with `Tool` | 9, plus the base; `ResultErrorException` names a wire type |
| Places that construct one | 1050: engines 600, services 417, tools 19, `Common` 14, `Git` 0 |
| Places that catch one (text count; 123 by reading each) | 124: services 69, engines 46, tools 8, `Common` 1 |
| References in tests | about 1030 |
| `new ResultErrorException` (exact, by syntax tree) | 428 in services, tools and `Engines.Basic` |
| - builds its own error inline | 252: 174 simple, 18 with an extra argument, 60 with a computed code or a code without a type |
| - passes on an error another call returned | 176 |
| .NET exceptions thrown | 204: about 92 in `Git` (mostly internal fallback signals), about 112 in engines and services (mostly guards) |
| Re-throws that wrap another exception | 26; most of them drop some typed detail |
| `new EngineError` | 3, all in `Common` |
| Engines that return a `ResultError` instead of throwing | 59 constructions, plus 36 `MsAugmentResult.Fail` calls in one file |

Overlap with the rest of Phase 5: 745 of the 1017 engine and service construction sites (73%) are in a file that still uses
`ToolCallHint`, but only about 72 throw or construction lines contain one (11 in services). The files overlap; the statements
mostly do not.

Facts for the design:
- The wire path reads `IOperationError` and `IHasFacts`, not concrete types, except in `ToolErrorDetail`, `ToolErrorMapper` and
  `CallToolFailureHandler`. The wire never carries a type name.
- `ResultUnwrapEngine` writes `ResultErrorException` into user code and matches the base by string; `ErrorPolicyKindRatchetTests`
  matches `ToolNotFoundException` by string. A rename must edit both.
- `AsyncifyService` and `CommentingService` use a second set of codes, `MigrationErrorCode`.
- No tool rewrites `throw new ResultErrorException(new ResultError(code, text))` into a typed throw in bulk:
  `SemanticFindReplace(replaceConstruction)` only redirects to a static factory with the arguments unchanged.
- Earlier owner decision (layering proposal D-Q48, 2026-11-27): one exception family, no second hierarchy; general types in
  `Common`, area types with their area. Reopened and confirmed by the owner 2026-12-15 (Q2).

## Original intent

Confirmed by the owner 2026-12-15.

- **Goal of the scope review:** the owner can decide when the exception work runs relative to the rest of Phase 5
  (before, inside or after), from measured numbers: exception types, throw and catch sites per layer,
  `ResultErrorException` sites, effort.
- **Why:** engines and services are a library any .NET application could use.
- **Parent's target state** ([roadmap](../plan_roadmap_layering_and_project_splits.md), "Target state"): an engine throws a
  typed exception (code, typed details, facts), services let it through, and only `Rendering` and `Server` turn it into
  hints and JSON.
- **Hard requirements:** nothing at or below `Services.*` throws a `ResultErrorException`; exception names do not mention
  tools; typed details survive every layer boundary.
- **Aims:** fold `EngineError` into the same family; replace plain .NET exceptions that report caller-facing failures.
- **Non-goals:** where the response is built (Phase 5.4), numeric error codes, removing `ToolCallHint` (rest of Phase 5),
  splitting projects.
- **It worked when:** the owner has set the order and the roadmap records it with the numbers behind it.
- **Stop point:** the design continues in the same session only if the owner places the exception work first; otherwise
  this draft holds the review for a later session.

## Decision

- **2026-12-15, intake (owner):** the goal, requirements, aims, non-goals and stop point above are right as written.
- **2026-12-15, Q2 (owner): the hierarchy is by kind of failure.** One neutral base, then kinds (not found, invalid argument,
  ...) that any layer throws, then area-specific types under a kind, declared in their area's project. Why: callers act on the
  cause, engines and services fail in the same ways, and code that moves between layers keeps its exception type. Confirms
  D-Q48 (one family). Rules that go with it: exceptions pass through by default; catch only to recover or to throw a more
  specific type with the original as inner exception (the base gains that constructor); a broad `catch (Exception)` that
  converts errors skips the family.
- **2026-12-15, Q1 (owner): the exception work runs mostly before the rest of Phase 5.** The design, the rename and the 252
  services errors that are built inline come first; the 176 passed-on errors convert inside Phase 5, each with the
  engine area that produces them. Why: Phase 5 then writes its facts onto the final types, and the two jobs share files but
  rarely lines.
- **2026-12-15, Q3 (owner): no slot for "what threw this"; log it.** .NET fills in `Exception.Source` (the throwing project)
  and `TargetSite` (type and method). Probe 2026-12-15, two assemblies and async methods: both survive pass-through and
  `throw;`; a wrapping throw reports the wrapper and keeps the original on the inner exception; unthrown, it is empty. Limit:
  a shared lookup that throws itself reports the lookup's project; the stack trace has the caller. Correction found after the
  decision: `ToolCall.RunAsync` already logs every thrown exception with its stack trace except `ResultErrorException`, so
  the conversion adds the missing logs by itself. Left to add: the source, and a lower level than Error for expected failures.
- **2026-12-15, planner:** folding `EngineError` into the family belongs to this plan (3 construction sites; owner did not
  object).

- **2026-12-15, Q4 (owner): most catch sites are deleted, not shared.** `ToolCall.RunAsync` and `CallToolFailureHandler` are
  already the central handler. Of 123 family catches, the 29 that only translate and the 24 that only re-throw go; the 29 that
  recover, 18 that add information, 17 that record one failed item and 6 others stay. A non-throwing `TryGetSolutionAsync` (new)
  on `IWorkspaceReader` serves the 10 sites that catch `SolutionNotLoadedException` to get null. No batch helper here: the
  typed per-item failure is its own TODO.md item.
- **2026-12-15, Q6 (owner): the kinds.** Base `SentinelException`, derived from `System.Exception`, with nine kinds in `Common`:
  `NotFoundException`, `InvalidArgumentException`, `AmbiguousTargetException`, `TargetIneligibleException`,
  `PreconditionNotMetException`, `TimedOutException`, `OperationNotImplementedException`, and two that take their code from the
  thrower: `EditRefusedException` (checked, refused, nothing written) and `OperationBlockedException` (may not run now). Names
  avoid `System.NotImplementedException` and `System.Reflection.AmbiguousMatchException`. Specific types go under a kind, or
  directly under the base when none fits.
- **2026-12-15, Q7 (owner): one code per kind.** `FileNotFound`, `MethodNotFound`, `NoOperationBlobFound` become `NotFound`;
  `SyntaxRootNotFound`, `NoReversibleItems` become `TargetIneligible`. The message still says what was missing.
- **2026-12-15, Q8 (owner): `ToolErrorCode` is renamed `FailureCode` and stays in `Common`.** Library exceptions need the codes.
  Replaces the part of envelope proposal D26 that moves it up in Phase 6; `ResultError` still moves.
- **2026-12-15, Q9 (owner asked; planner answer): the base requires an error code.** `ErrorCode` stays abstract on the base, as
  on `ToolException` today: a kind fixes it, a specific type may override it, and the two new kinds take it in the constructor.
  Not optional, because a missing code would reach the caller as the generic `Exception`.

## Settled by probe or by the planner (2026-12-15)

- **Q5, bulk conversion route: a syntax-tree script writes the diff, `ApplyDiff` applies it.** Probe: `gen-diff.ps1` and
  `sites.csv` in the scratch folder `plan_design_exception_taxonomy`. Exact counts by syntax tree: 428
  `new ResultErrorException`, 252 inline and 176 passed on. Of the 252: 174 in 25 files convert by script,
  18 carry an extra argument (16 of them in the Git services), 60 have a computed code or a code without a type (14 of those use
  the code `Exception`). `ApplyDiff(action: validate)` accepted two generated hunks and refused a hunk with an unknown type.
  `ApplyDiff` takes one file per call and is off by default: `McpToolsetControl(names: ["ApplyDiff"])`.
- **`MigrationErrorCode` is deleted;** its three strings equal those of `ToolErrorCode` (28 matches in 5 files with its declaration).
- **The error mapper stops adding "<tool> failed: " to family errors.** Today it adds that to typed errors but not to a
  `ResultErrorException`, so the converted messages would read "ReadFile failed: ReadFile: ...". The caller knows which tool it
  called. A label that carries more than the tool name (a file path) is checked per site.
- **The 14 errors with code `Exception`:** 5 are "unhandled value" guards and become plain .NET exceptions (same wire code); 7
  wrap an unexpected exception and let it through instead; 2 need a better kind, chosen in the step.
- **Order inside the first slice:** broad catches learn to skip the family before any error is converted; otherwise they
  would swallow the new types that `catch (ResultErrorException) { throw; }` protects today.
- **Broad catches, measured 2026-12-15:** 270 in engines, services and tools; 70 turn the failure into an error for the whole
  call (engines 25, services 29, tools 16). None of the 70 filters the family. 21 rely on a `catch (ResultErrorException) { throw; }`
  above them, which does not protect the other family types: those 21 get `when (ex is not SentinelException)` and the rethrow
  clause goes. The engine sites mostly return a "check failed" answer on purpose and stay; the three catches in `ToolCall` are the
  tool boundary and stay. `CodeTransformTools` (10 sites) and `GenerationTools.cs:100` have no `ToolCall.RunAsync` above them: they are
  their own tool boundary, return the mapped error with its code, details and facts, and stay too.
- **Rename route probed 2026-12-15 (`RenameSymbol(dryRun: true)`, no writes):** `ToolNotFoundException` to `NotFoundException`
  changes 187 files in one call; `ToolErrorCode` to `FailureCode` changes 460, although `CommentingResult` and a class in
  `TestingEngine.cs` have a `FailureCode` property. Comments, strings and docs are not reached. No new name is taken.
- **Final direction check:** two planner choices narrow the aims, not the hard requirements: three of the plain .NET exceptions convert,
  and catches that add information gain the inner exception only when next edited. The hard requirement on `ResultErrorException`
  is met at the end of Phase 5 (follows from Q1).
- **2026-12-15, Readiness (plan-design): independent review clean at 15b443ade** (four rounds, 15 blocking findings fixed).
- **Catch classification, read site by site 2026-12-15 (explorer, two passes; totals under Q4).** The lists that steps act on are in
  Steps 6, 7 and 8 by method. The 18 that add information keep the code and facts today; they gain the original as inner exception
  when their file is next edited, because nothing on the wire depends on it.
  Of the 29 that translate, 25 go (4 in Step 7 slice b, 1 in slice e, 20 in Step 8) and 4 stay (`ToolCall` x3, `EngineResultGuards`).
- **Plain .NET exceptions (aim, narrowed by the planner 2026-12-15):** of nine candidates three reach a caller and convert (Step 13).
  `DocTrailerEngine` stays: `CloseDocCore` catches its `IOException` to report a half-finished close. `StaticConversionEdits`,
  `ExtractionSolutionOps`, `MemberExtractionEngine` and `MemberEditEngine` line 696 are guards behind earlier checks. The other
  throws were sampled, not all read; one that turns out to reach a caller is converted when it bites.
- **`SubAgentLaunchException` joins the family** and keeps its detail (the build log's tail) as `StructuredDetail`.

## Current design

One family in `RoslynSentinel.Common.ErrorVocabulary`, by kind. `(new)` marks what this plan adds.

| Type after the plan | Today | Base | Code |
| --- | --- | --- | --- |
| `SentinelException` (abstract) | `ToolException` | `System.Exception` | abstract `ErrorCode` |
| `NotFoundException` | `ToolNotFoundException` | base | `NotFound` |
| `InvalidArgumentException` | `ToolInvalidArgumentException` | base | `InvalidArgument` |
| `AmbiguousTargetException` | `ToolAmbiguousMatchException` | base | `Ambiguous` |
| `TargetIneligibleException` | `ToolTargetIneligibleException` | base | `TargetIneligible` |
| `PreconditionNotMetException` | `ToolPreconditionException` | base | `PreconditionNotMet` |
| `TimedOutException` | `ToolTimedOutException` | base | `TimedOut` |
| `OperationNotImplementedException` | `ToolNotImplementedException` | base | `NotImplemented` |
| `EditRefusedException` (new) | - | base | from the thrower |
| `OperationBlockedException` (new) | - | base | from the thrower |
| `GlobSyntaxException` | same | `InvalidArgumentException` | inherited |
| `ExtractionRefusedException`, `AsyncBridgePreconditionException` | same | `TargetIneligibleException` | inherited |
| `SolutionNotLoadedException`, `NoProjectsException` | same | `PreconditionNotMetException` | own |
| `SolutionLoadTimeoutException` | same | `TimedOutException` | own |
| `UnresolvedCallSitesException`, `MoveSetRefusedException`, `DiffApplyException` | same | `EditRefusedException` | own |
| `BatchEditException` | `ToolBatchEditException` | `EditRefusedException` | own |
| `SessionHaltedException`, `MutationBreakerOpenException`, `BuildGateBusyException` | same | `OperationBlockedException` | own |
| `MatchedLooserTierException` | `ToolMatchedLooserTierException` | base | own |
| `BuildNotRunException`, `TestRunNotRunException`, `TestInstanceException` | same | base | own |
| `SubAgentLaunchException` | same (a plain `Exception`) | base | from the thrower |
| `ResultErrorException` | same | base | interim, until Phase 5 converts the passed-on errors |

The base has `ErrorCode` (required), `Category`, `StructuredDetail`, `Facts` and (new) an inner exception. `StructuredDetail`
becomes settable at construction (`init`) on the base, so a kind without its own payload can still carry typed details.

Left out: a type per write-refusal code, a slot for the throwing layer, a batch helper, any change to where the response is built.

Simplest version considered: rename only, and leave the kinds flat and sealed. It is cheaper by Steps 3 and 4, but area types
could not be caught by kind and about ten codes would each need a type or stay on `ResultErrorException`.

**Direction check 2026-12-15:** no change of direction. Interim, replaced by Phase 5: `ResultErrorException` for errors passed
on from another call.

## Execution rules

Run mode: Batched - 14 steps over many files, with tool routes that need a supervisor.

- `Build` 0 errors before every commit; one `Build` or `RunTest` at a time. Test baseline: 0 failures.
- Order is part of the design: Steps 7 and 8 (broad catches skip the family) land before Step 9 (conversion).
- Every new `NotFoundException` passes a `MissingTargetKinds` constant. `ErrorPolicyKindRatchetTests` fails without one, so Steps 9 to 13
  run it. A new kind goes into exactly one of `FileKinds`, `SymbolKinds`, `UnmappedKinds`.
- A converted error keeps its code, message text and facts unless the step's Effect line says otherwise. Wire changes, complete list:
  the prefix (Step 5); a real code instead of `Exception` (Steps 7, 10, 13); some message text (Steps 7, 8); `detail` and `otherData`
  content that moves to `structuredDetail` or the message (Steps 7, 10); a policy key for misses that had no target kind (Step 9);
  five folded codes (Step 11).
- A service message that names a tool stays as it is; Phase 5 removes tool names. Do not fix it in passing.
- Line numbers below are from 15b443ade; find a site by method and text, not by line.
- Site list for Steps 9 to 11: `sites.csv`, written by `gen-diff.ps1` (Step 9 says how to recreate it).
- Ready-made calls: `RenameSymbol(docCommentId, projectName, newName)` (it also renames a file named after the type) and
  `ApplyDiff(changesetFormat: diff, action: apply, filePath, unifiedDiff)`, enabled with
  `McpToolsetControl(names: ["ApplyDiff"], enabled: true)`. Probe records: "Settled by probe".
- Overlap: `plan_unknown_parameter_rejection_reduction`, `plan_parameter_rename` and `plan_ambiguity_selected_hash` quote old type
  names. They are not running; Step 14 updates their names.

Limits in force (`.claude/implementer-tiers.json`): `implementer` 3 files and 10 edits per slice; `implementer-senior` has none.

| Step | Files | Sites | Projects | Lane | Effort |
| --- | --- | --- | --- | --- | --- |
| 1 rename the code class | 460 | one call + literals in 4 files | 29 | `implementer-senior` (over the sweep tier) | S |
| 2 rename the family | about 200 | ten type calls + literals in 4 files | many | `implementer-senior` | M |
| 3 kinds in `Common` | 3 | 16 types | 1 | `implementer-senior` | S |
| 4 subtypes in engines | 5 | 5 types | 3 | `implementer`, slices a (3 files), b (2) | S |
| 5 prefix and logging | 4 + 6 test + 2 golden | - | 4 | `implementer`, slices a, b (2 files each); `test-writer` | M |
| 6 solution getter | 1 + 6 | 10 | 6 | `implementer`, slices a (3), b (2), c (2) | M |
| 7 broad catches | 14 | 19 in services, 2 in tools, 2 SubAgent | 3 | `implementer`, slices a to e; `implementer-senior` for f | M |
| 8 translating catches | 7 + 2 test | 20 + 2 broad | 4 | `implementer-senior` for a, `implementer` for b, c | M |
| 9 script conversion | 27 | at most 190 | 3 | `implementer-senior`, three slices | M |
| 10 hand conversion | 10 | 25 | 3 | `implementer-senior`, four slices | M |
| 11 fold five codes | 7 + 17 test + 9 golden | 6 + 4 builders | 2 | `implementer-senior`, then `test-writer` | M |
| 12 fold `EngineError` | 8 + 7 test | 3 producers, 3 readers | 4 | `implementer-senior` | S |
| 13 .NET exceptions | 3 + 3 test | 3 | 2 | `implementer`, then `test-writer` | S |
| 14 ratchet and docs | 1 test + docs | - | 1 | `test-writer`, then the dispatcher | M |

## Test table

No test needs a loaded solution on disk unless stated. No test asserts message text except where the text is the subject (T3).

| # | Test (class: methods) | Layer, project | Behaviour | Asserts / pass |
| --- | --- | --- | --- | --- |
| T1 | `SentinelExceptionTests` (new): `Kind_HasItsCode`, `Subtype_IsCaughtByItsKind_AndKeepsItsCode`, `RefusedAndBlocked_TakeTheirCode`, `InnerException_IsKept`, `StructuredDetail_SetAtConstruction_IsReturned` | engine, `Tests.Engines.Basic` | Q6, Q9 | one case per `Common` row of the design table: base type, `ErrorCode`, `InnerException`, detail object |
| T2 | `ExceptionFamilyShapeTests` (new): `EveryFamilyType_HasANeutralName`, `EveryFamilyType_HangsUnderAKindOrIsListed` | server, `Tests.Server` (its reference to `Server.Advanced` reaches every product project). Loads each `RoslynSentinel.*` assembly in that reference closure by name, so it does not depend on what is already loaded | names do not mention tools; one family by kind; the engine and service types have the parent in the design table | no name contains `Tool`, `Mcp` or `Wire`; direct children of the base equal the listed set |
| T3 | `ToolErrorDetailTests`, `ResultStatusTests` (existing), + `ToResultError_FamilyError_KeepsTheMessageUnprefixed` | engine, `Tests.Engines.Basic` | mapper prefix dropped | `Message` equals the exception's own message; a plain exception still gets its label |
| T4 | `ToolCallTests` (existing), + `FamilyError_LogsBelowErrorWithItsSource`, `UnexpectedException_LogsAtError`, each with one case per entry point | tool, recording `ILogger`, `Tests.Tools.Basic` | Q3 | log level; the logged state has key `Source` with the throwing assembly's name |
| T5 | `TryGetSolutionTests` (new): `NoSolution_ReturnsNull`, `Loaded_ReturnsTheSolution`, `LoadTimeout_StillThrows` | engine, `FakeWorkspaceManager`, `Tests.Engines.Basic` | Q4 getter | null; same instance; `SolutionLoadTimeoutException` escapes |
| T6 | `BroadCatchFamilyFilterTests` (new): `BroadCatchThatThrows_SkipsTheFamily` | source scan with `RepoSourceScan`, `Tests.Engines.Basic` | Q2 rule for broad catches | in `Services.*` and `Tools.*`, every `catch (Exception)` whose block contains `throw new` has the family filter, or a filter that names only .NET types (as in `SubAgentChildServerLauncher`). A bare `throw;` and a catch that returns a result do not count |
| T7 | `ResultErrorExceptionRatchetTests` (new): `Uses_DoNotGrow` | source scan, copy of `ExceptionCodeUseRatchetTests`, `Tests.Engines.Basic` | passed-on errors only shrink | per-file counts at most `docs/known-result-error-exceptions.txt` (new) |
| T8 | `ErrorPolicyClassifierKindTests`, `MissingTargetKindsTests` (existing, `Tests.Engines.Basic`); `GetMethodSourceTests`, `UndoChangeTests` (existing, `Tests.Tools.Basic`) | engine, tool | Q7 | `NotFound` plus target kind gives the same policy key as the old code; old code strings map to nothing |
| T9 | `ErrorPolicySymbolWireResolverRouteTests` (rewritten): `ResolveAsync_UnknownId_ThrowsNotFoundWithSymbolKind`, `ResolveAsync_SeveralOverloads_ThrowsInvalidArgument` | engine, in-memory solution, `Tests.Engines.Basic` | `EngineError` folded | exception type, `MissingTargetKind` |
| T10 | `WholeFileWriteServiceRefusalTests` (new): `ApplyDiff_ValidateFails_KeepsDiagnosticsAsDetail`, `ApplyDiff_LargeShrink_IsEditRefusedWithItsCode` | service, `Tests.Services.Basic`, `FakeWorkspaceManager` | typed details survive | `EditRefusedException`, `ErrorCode`, `StructuredDetail` not empty |
| T11 | one case per site of Step 13 in `CsprojEdgeWriterTests`, `AddMembersAsyncTests` (`Tests.Engines.Basic`) and `SolutionPathResolverTests` (`RoslynSentinel.Tests`), all existing | engine | .NET exceptions that callers see become typed | exception type and `ErrorCode` |
| T12 | `SubAgentLaunchTests` (existing, `Tests.Harness`), + `LaunchException_IsInTheFamily_AndKeepsItsDetail` | service | the launch error is in the family and loses nothing (the services themselves need a live model host, so the pass-through is checked by review) | `SentinelException`, `ErrorCode`, `StructuredDetail[0]` equals the detail text, also after `EnvelopeWire.Serialize` |

No heavy fixture, no out-of-process test, no eval run: nothing here is judged against a number except the ratchet, whose
baseline is measured in Step 14.

## Steps

### Step 1 - Rename `ToolErrorCode` to `FailureCode`
- Files: `RoslynSentinel.Common/SentinelCallToolResult.cs` and every reference (dry run: 460 files); string literals in
  `ExceptionCodeUseRatchetTests.cs` (`ReceiverName`, advice, header), `LiteralErrorCodeRatchetTests.cs` and `MessageTextRatchetTests.cs`
  (all in `RoslynSentinel.Tests.Engines.Basic`); headers of `docs/known-exception-code-uses.txt` and
  `docs/known-literal-error-codes.txt`.
- Depends on: none
- Effect: text-neutral; code strings do not change.
- Change: one `RenameSymbol` call on `T:RoslynSentinel.Common.ToolErrorCode`, then the literals. Two classes already have a property
  named `FailureCode`: `CommentingResult` (`CommentingEngine.cs`) and the result class in `TestingEngine.cs`. Where
  `FailureCode.X` inside them binds to the property, write `RoslynSentinel.Common.FailureCode.X`. Update `.claude/agents/test-writer.md`
  and `.claude/skills/dispatch-implementer/SKILL.md`.
- Done when: `Build` 0 errors; the three ratchet fixtures pass and `ExceptionCodeUseRatchetTests` counts above 0; no string literal names
  `ToolErrorCode`.
- Defaults: at most 115 lines of plain comment text keep the old name after the rename (doc `cref`s follow it). Fix those in product
  code; a comment in a test file is fixed when that file is next edited. Closed and archived docs keep the old name.
- Lane: `implementer-senior`. Effort: S
- Done: 1e0ae8267

### Step 2 - Rename the exception family
- Files: the declaring files (`ToolException.cs`, `ToolBatchEditException.cs`, `ToolMatchedLooserTierException.cs`) and every
  reference; the literal `".ToolException"` in `RoslynSentinel.Engines.Advanced/ResultUnwrapEngine.cs`, and the stubs it matches by name
  in `RoslynSentinel.Tests.Engines.Advanced/ResultUnwrapEngineTests.cs` and `RoslynSentinel.Tests.Server/CodeTransformUnwrapTests.cs`;
  identifier literals and one message in `RoslynSentinel.Tests.Engines.Basic/ErrorPolicyKindRatchetTests.cs`.
- Depends on: none
- Effect: text-neutral; the wire never carries a type name.
- Change: one `RenameSymbol` call per row of the design table that changes name (the base, seven kinds, `BatchEditException`,
  `MatchedLooserTierException`), then the literals and stubs.
- Done when: `Build` 0 errors; `ResultUnwrapEngineTests`, `CodeTransformUnwrapTests` and `ErrorPolicyKindRatchetTests` pass; no string
  literal names an old type.
- Defaults: comments as in Step 1 (at most 119 lines). The eval scenario `NotFoundToTypedThrowScenario` keeps its own stub named
  `ToolNotFoundException` (fixture text). If a rename reports a conflict, stop and report it; do not edit by hand.
- Lane: `implementer-senior`. Effort: M
- Done: 8285ac50e

### Step 3 - Give the family its kinds (`Common`)
- Files: `RoslynSentinel.Common/ErrorVocabulary/SentinelException.cs` (the base and 13 types, renamed in Step 2),
  `RoslynSentinel.Common/Snippets/DiffApplyException.cs`, `RoslynSentinel.Common/EditApplication/BatchEditException.cs`.
- Depends on: Step 2
- Effect: text-neutral.
- Change: the base gains `SentinelException(string message, Exception? innerException)`; `StructuredDetail` becomes
  `virtual ... { get; init; }`, default null. `NotFoundException` and `AmbiguousTargetException` compute theirs from candidates and
  snippet: their override returns that, and the value set at construction when there is neither. The nine kinds are not sealed and take
  an optional last parameter `Exception? innerException = null`. Add `EditRefusedException(string errorCode, string message,
  Exception? innerException = null)` and `OperationBlockedException` with the same signature (both new). Set the bases of the
  `Common` types as in the design table.
- Done when: `Build` 0 errors; T1 passes.
- Defaults: existing constructor parameters keep their order. An unreachable `catch` or `switch` arm is fixed by putting the more
  specific one first. Existing catches that now also take a subtype, to check one by one: `InvalidArgument` in
  `DeclarationModifierEngine` (2), `SignatureEditEngine` (1), `AsyncifyService` (2); `TargetIneligible` in `WholeFileWriteService` (2),
  `SymbolRelationshipService` (1); `TimedOut` in `TestRunEngine` (1). If one should not take the subtype, add the subtype's clause above. No existing catch
  names `PreconditionNotMet`.
- Lane: `implementer-senior`. Effort: S
- Done: 19ff88a0d (T1 tests 557523e84). `BatchEditException` passes `FailureCode.InvalidArgument` to its base as a placeholder and keeps its computed `ErrorCode` (its code depends on `Failures`, set after the base constructor).

### Step 4 - Put the engine types under their kinds
- Files: slice a: `RoslynSentinel.Engines.Basic/ConstructorCallSiteFinder.cs`, `MemberExtractionTypes.cs`, `MoveSetPlanResult.cs`;
  slice b: `RoslynSentinel.Engines.Advanced/AsyncBridgePreconditionException.cs`,
  `RoslynSentinel.Engines.BuildTest/BuildGateBusyException.cs`.
- Depends on: Step 3. Slices a and b can pair; the dispatcher builds once.
- Effect: text-neutral.
- Change: bases as in the design table; codes unchanged.
- Done when: `Build` 0 errors; T2 passes, with `SubAgentLaunchException` not yet in its list.
- Defaults: a type whose code is computed (`MoveSetRefusedException`) keeps computing it in its override.
- Lane: `implementer`, then `test-writer` for T2. Effort: S
- Done: f4c3ef503, T2 df02fa9ca

### Step 5 - Drop the mapper's prefix and log expected failures below Error
- Files: slice a: `RoslynSentinel.Common/ToolErrorDetail.cs`, `RoslynSentinel.Services.Core/ToolErrorMapper.cs`; slice b:
  `RoslynSentinel.Tools.Core/ToolCall.cs`, `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs`; tests: `ResultStatusTests`,
  `ToolErrorDetailTests` (`Tests.Engines.Basic`), `ToolCallTests`, `SymbolNavigationMissTests` (`Tests.Tools.Basic`),
  `BatteryTwentyTwoTests`, `ProjectStructureMissAdvancedTests` (`Tests.Tools.Advanced`; its two `...KeepsTheToolPrefixAsync` methods are
  renamed); goldens `A.ReplaceSnippet.notFound.txt`, `A.Thrown.RenderFactProbe.txt`.
- Depends on: Step 2. Slices a and b are independent.
- Effect: behaviour-changing. Before: `"GetPublicApiSurface failed: Project 'X' ..."`. After: `"Project 'X' ..."`. Unexpected
  exceptions keep "`<tool>` failed unexpectedly (...)".
- Change: slice a: `ToCodeAndMessage` returns the family error's own message. Slice b: new
  `public static void ToolCall.LogFailure(ILogger logger, string toolName, Exception exception)`: a `SentinelException` at Information,
  anything else at Error, template `"{Tool} failed in {Source}"` with `exception.Source`. The three entry points (`RunAsync`, `Run`,
  `RunPagedAsync`) call it in place of their `LogError`; `CallToolFailureHandler.ToFailureResult` calls it when it can get an
  `ILoggerFactory`, for everything except its invalid-arguments and unknown-tool branches.
- Done when: `Build` 0 errors; T3 and T4 pass; the two goldens are regenerated and differ only by the prefix.
- Defaults: `ResultErrorException` stays unlogged (interim). A label that carries a path is dropped too, because the caller sent that
  path. Exception: a label naming one item of several (`AsyncifyLoop iteration {n}`): there the catch site builds the text itself.
- Lane: `implementer`, then `test-writer`. Effort: M
- Done: a508e142c, follow-up ef05826ab. `ScanService.GetPublicApiSurfaceTool` built its own "GetPublicApiSurface failed: " prefix inline (not in the plan); dropped at that site with a `// TODO:` (Step 8 deletes the catch). `A.ReplaceSnippet.notFound.txt` also lost its `solutionRoot` field (the removed label carried an absolute path; likely cause, not traced).

### Step 6 - Add `TryGetSolutionAsync` and use it
- Files: slice a: `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceReader.cs`, `RoslynSentinel.Engines.Advanced/AsyncBatchEngine.cs`
  (2 sites), `RoslynSentinel.Engines.Core/Resolution/WriteTargetResolver.cs` (1); slice b:
  `RoslynSentinel.Engines.Basic/MsToolAugmentEngine.cs` (3), `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceHealthMiscService.cs` (1); slice c: `WholeFileWriteService.cs`
  (2), `GenerationService.cs` (1).
- Depends on: Step 2. Slice a lands first; b and c can pair.
- Effect: text-neutral.
- Change: new default interface member `async Task<Solution?> TryGetSolutionAsync(ReadSource source, CancellationToken
  cancellationToken)` that returns null when `GetSolutionAsync` throws `SolutionNotLoadedException` and lets everything else
  through. It sits on `IWorkspaceReader`, which declares `GetSolutionAsync`. Replace the 10 sites that catch
  `SolutionNotLoadedException` only to get null.
- Done when: `Build` 0 errors; T5 passes; none of the 10 sites catches `SolutionNotLoadedException`.
- Defaults: a site whose catch does more than set null or false stays, and is listed in the report.
- Lane: `implementer`. Effort: M
- Done: 006aa19c4, c71c52c6e, e95fb695b, T5 a10a3be44. Seven of the 10 sites use it. `WholeFileWriteService.MoveFileTool`, `GenerationService.GenerateHttpClientTool` and `InterpolateStringSafeTool` stay (their catch builds an error). Also catching `SolutionNotLoadedException`, outside the plan's 10, and left: `AdvancedRefactoringService`, `CoreRefactoringService`, `CommentingService`, `TestRunEngine`.

### Step 7 - Broad catches skip the family
- Files and sites (each is one edit: filter the `catch (Exception)`, delete the `catch (ResultErrorException) { throw; }` above it):
  - slice a: `WholeFileWriteService.cs`: `WriteFileTool`, `DeleteFileTool`, `MoveFileTool`, `ApplyDiffTool` (2), `ApplyUnifiedDiffTool`
  - slice b: `WorkspaceFileEditService.cs`: `ReplaceSnippet`, `ReplaceRange`, `ReplaceSnippetBatch`; `WorkspaceBuildTestService.cs`:
    `Build`, `RunTest`, where the two clauses per method that translate a family error go in the same edit (left alone, they would catch
    the errors the deleted rethrow protected and drop their detail)
  - slice c: `WorkspaceProjectManagementService.cs`: `ListSolutionItems`, `ListWorkspaceSolutions` (`LoadSolution` is in Step 8);
    `RefactoringStructuralService.cs`: `SyncTypeAndFilename`; `SymbolNavigationService.cs`: `InspectSymbol`
  - slice d: `AdvancedRefactoringService.cs`: `ExtractMembersTool`, `InlineSymbolTool`; `ScanService.cs`: `RunScanDetectorCoreAsync`;
    `IntelligenceService.cs`: `TraceVariableLifetimeTool`
  - slice e: `LargeResultReader.cs`: `ReadStoredPageAsync`; `AdminTools.cs`:
    `ControlTestInstancesValueAsync`, where the family clause that translates goes too
  - slice f: `RoslynSentinel.Services.Advanced/SubAgent/SubAgentRunNaming.cs`, `SubAgentService.cs`, `SubAgentEvalService.cs`
- Depends on: Steps 3 and 5. Slices are independent of each other.
- Effect: behaviour-changing only where a broad catch turned a typed error into the code `Exception`; it now keeps its code. In slice f
  the launch error's `detail` moves to `structuredDetail`.
- Change: slices a to e: `when (ex is not SentinelException)`, added to an existing filter with `and`. In `Build`, `RunTest` and
  `ListWorkspaceSolutions` the broad catch only rebuilds an unexpected exception as code `Exception`, as the tool boundary does: delete
  it instead. Slice f: `SubAgentLaunchException` derives from `SentinelException`, keeps its constructor, gets
  `override ErrorCode`, and returns `Detail` as the single `StructuredDetail` item. Both services log and rethrow it with `throw;`; their
  broad catch gets the filter and throws `SubAgentLaunchException(FailureCode.Exception, <same message>, <same detail>, ex)`, because
  its run id and log path are worth keeping.
- Done when: `Build` 0 errors; T12 passes and T2's list has `SubAgentLaunchException`; the tests of each touched service pass.
- Defaults: a catch body with its own branch for a family type keeps that branch as a separate typed clause: `MoveFileTool`
  (`MoveSetRefusedException`, adds a search option) and `InspectSymbol` (`NotFoundException` for two aspects, adds a ready option). These stay as they
  are: the returning catches in `CodeTransformTools` and `GenerationTools`, engine catches that return a "check failed" answer, `DocumentationService`, `RunRestoreAsync`, `ToolCall`, `EngineResultGuards`,
  catches that return a result (`QualifyCrefsService`, `WorkspaceHealthMiscService`, `RefactoringSignatureService`), and catches already
  filtered to named .NET types.
- Lane: `implementer` for a to e, `implementer-senior` for f. Effort: M
- Done: a aed12018a; b 988c3f077, 567569070; c 7027a430c; d cc9995569; e 3e497f45c; f d1d18a401; T12 and T2 list 679fce458. Deviations: the dead `if (ex is SentinelException)` branch was dropped in the `WorkspaceFileEditService` broad catches and `TraceVariableLifetimeTool`; `TraceVariableLifetimeTool` and `InspectSymbol` keep their ready-option text as a typed `NotFoundException` clause; where a whole catch ladder went (`Build`, `RunTest`, `ListWorkspaceSolutions`, 2 sites in `AsyncifyService`) a bare `{ }` block is left (INBOX line).

### Step 8 - Delete the catches that only translate, and `MigrationErrorCode`
- Files and sites:
  - slice a: `AsyncifyService.cs` (14 translating catches, and the broad catch near line 862 gets the Step 7 filter),
    `CommentingService.cs` (1), `RoslynSentinel.Common/Migration/MigrationEnvelope.cs` (declares `MigrationErrorCode`); tests
    `SentinelAsyncifyToolsTests.cs`, `MigrationScanResultTests.cs`
  - slice b: `WholeFileWriteService.cs`: `ApplyDiffTool`, `ApplyUnifiedDiffTool`; `TestRunEngine.cs` (the
    `SolutionNotLoadedException` built from another one, near line 231)
  - slice c: `ScanService.cs`: `GetPublicApiSurfaceTool`; `WorkspaceProjectManagementService.cs`: `LoadSolution`
- Depends on: Step 7
- Effect: text may change where a service replaced the engine's message with its own; codes do not.
- Change: let the original error through. `LoadSolution` is special, because its catches add a next step for the caller. Delete its
  rethrow and timeout clauses; add `catch (NotFoundException ex)` that throws a `NotFoundException` with today's text (path and the
  `ListWorkspaceSolutions` advice), the same kind, name and facts, and `ex` as inner exception; give the broad catch the Step 7 filter and
  keep its body without the branch for family errors, with a `// TODO:` for Phase 5 to turn the advice into facts. Other family errors
  pass through without that advice. Replace `MigrationErrorCode.X` with `FailureCode.X` (28 matches in 5 files) and delete the class.
- Done when: `Build` 0 errors; text search for `MigrationErrorCode` finds nothing; T6 (written here) passes; the Asyncify and
  build/run-test fixtures pass.
- Defaults: the catches in `ToolCall` (3) and `EngineResultGuards` (1) stay until `ResultErrorException` is gone. A translation that
  adds a fact the original lacks is kept, throwing the same kind with the original as inner exception.
- Lane: `implementer-senior` for a, `implementer` for b and c, then `test-writer` for T6. Effort: M
- Done: a 85b09e9d6; b f0d7c340f; c cb1108fbe; T6 a5fa42ce6 (passes with no allow-list; not mutation-tested). `MessageTextRatchetTests.LongMessagePins_NeverExceedTheBaseline` failed after the Step 5 follow-up; fixed in 497982d72 (prefix assertion split into a `[Category("MessageTextSubject")]` test, `ResultStatusTests` pin 14 to 13 in `docs/known-long-message-pins.txt`). `LoadSolution` keeps a `// TODO:` for Phase 5 (advice into facts). Message text changed where a service replaced the engine's message (`TestRunEngine`, `LoadSolution` timeout, Asyncify sites); codes did not.

### Step 9 - Convert the inline errors by script
- Files: slice a: `Services.Advanced` (8 files, 50 sites); slice b: `Services.Basic/Refactoring` (4 files, 64 sites); slice c: the
  rest of `Services.Basic` (10 files, 65 sites, 16 of them in `GitService.cs` and `GitRemoteService.cs`) and `Tools.Basic` (5 files,
  11 sites). Counted at 15b443ade; Steps 7 and 8 remove some, mostly in `AsyncifyService`.
- Depends on: Steps 3, 7, 8
- Effect: text-neutral, except that these eight `NotFound` sites now name what is missing, so the error policy can apply to them. These
  errors are now logged.
- Change: update the type names in `gen-diff.ps1`, let it treat a third argument that is the literal `null` as absent and skip
  `NotFound`, and rerun it (line numbers moved). Apply its diff per file with `ApplyDiff(action: apply)`. If the script is gone, it is
  this: parse each file with Roslyn, find `new ResultErrorException(new ResultError(code, message))` under a throw, map the code to its
  kind (design table), and write one hunk per statement, keeping an initializer that sets only `Facts`. Convert the `NotFound` sites by
  hand, with these kinds: `GenerateDefaultConfigJsonTool` and `ListSolutionItems`: `Project`; `ConvertAnonymousToNamedTool`:
  `Expression`; `InlineSymbolTool`: `Variable`; `DeleteFileTool`: `File`; `LargeResultReader` (3): `StoredResult` (new, in
  `UnmappedKinds`).
- Done when: `Build` 0 errors; a rerun of the script reports 0 convertible sites; `ErrorPolicyKindRatchetTests` and
  `MissingTargetKindsTests` pass; the test projects of the touched services pass.
- Defaults: a site the script does not recognise is left for Step 10. A test that asserts `ResultErrorException` by type
  (`ErrorPolicyGuardRouteTests`, `RefactoringToolHelpersTests`) is changed only if its site was converted.
- Lane: `implementer-senior`. Effort: M
- Done: a d2b8a1bc5; b 1bb138d8f; c b8fae8ac9 (31 + 64 + 71 sites by script, 8 `NotFound` sites by hand; `StoredResult` added to `UnmappedKinds`; rerun of `gen-diff.ps1` reports 0 convertible sites). `ConstructorParameterCallSiteFixupTests` now asserts the site and line on `StructuredDetail` instead of the removed one-line `Detail` copy (not weaker).

### Step 10 - Convert the errors that need a decision per site
- Files and mapping (25 sites):
  - slice a: `WholeFileWriteService.cs` (7): `ConfirmationRequired` and the three `ValidationFailed` to `EditRefusedException` with the
    diagnostics in `StructuredDetail`; the two "Unhandled" guards to `UnreachableException`; the file lookup that picks between two
    codes to two throws. `WorkspaceFileEditService.cs` (4): the two `ConcurrentEditRefused` to `EditRefusedException`; one guard; one
    two-code site.
  - slice b: `WorkspaceBuildTestService.cs` (3): two `RateLimited` to `OperationBlockedException`, one guard.
    `WorkspaceProjectManagementService.cs` (3): one `ValidationFailed`, one guard, one two-code site.
  - slice c: `RefactoringSignatureService.cs` (1): let `UnresolvedCallSitesException` through (its sites stay in `StructuredDetail`; the
    one-line `detail` copy of them goes); `RefactoringStructuralService.cs` (2): the two-code site, and the `TargetIneligible` site that carries an offer in
    `StructuredDetail`; `RefactoringExtractionDocsService.cs` (1, "no change produced") to `TargetIneligibleException`;
    `MemberEditEngine.cs` (1, `RemoveMemberSetAsync`) to one throw per branch.
  - slice d: `ToolsetControlTools.cs` (2): `ToolsetsUnavailable` to `OperationBlockedException`, `InvalidArgument` to
    `InvalidArgumentException`, both with their detail text joined to the message; `LargeResultReader.cs` (1, stored file has no payload) to
    `PreconditionNotMetException`.
- Depends on: Step 9
- Effect: codes unchanged, except the two sites that used the code `Exception` for a known cause (now `TargetIneligible` and
  `PreconditionNotMet`). The validate error's `otherData` moves into `structuredDetail`.
- Change: as mapped. The four two-code sites become two throws each; their `NotFound` branch gets the kind `File` (`DeleteFileTool`; its
  other branch is `SolutionNotLoadedException`), `Snippet` (`ReplaceSnippet` on an empty file), `Directory` (`ListWorkspaceSolutions`; new,
  in `UnmappedKinds`) and `Attribute` (`ModifyAttribute` batch). A "guard" throws `UnreachableException` with the same text; on the wire it stays the code `Exception`.
- Done when: `Build` 0 errors; T10 and `ErrorPolicyKindRatchetTests` pass; the 25 sites no longer construct `ResultErrorException`.
- Defaults: 18 sites re-raise a code or data taken from another result
  (`RefactoringToolHelpers` x3, `RefactoringStructuralService` x3, `IntelligenceService` x2, `SymbolNavigationService` x2, `CoreRefactoringService`
  x2, one each in `AsyncifyService`, `AdvancedRefactoringService`, `RefactoringSignatureService`, `QualifyCrefsService`,
  `TestCategoryTaggingService`, `WorkspaceFileEditService`): they are passed-on errors and stay for Phase 5.
- Lane: `implementer-senior`. Effort: M
- Done: a bec0983b0; b 942558088; c e15bebbbe; d f55cc4763; T10 `WholeFileWriteServiceRefusalTests` be1fe176a. `Directory` added to `UnmappedKinds`. `RemoveMemberSetAsync` now throws a `NotFoundException` with kind `Member`. Validate paths other than `ApplyUnifiedDiffTool` keep compile diagnostics in the message text, as before.

### Step 11 - Fold five codes into their kind
- Files: `WorkspaceFileEditService.cs`, `WorkspaceReadNavigationService.cs`, `RoslynSentinel.Common/ErrorPolicy/ErrorPolicyClassifier.cs`,
  `RoslynSentinel.Common/NotFound/NotFoundEvidence.cs`, `RoslynSentinel.Common/NotFound/MissingTargetKinds.cs`,
  `RoslynSentinel.Common/OperationLedger/EditEffectEvidence.cs`, `SentinelCallToolResult.cs` (constants). Tests that name an old code:
  `Tests.Tools.Basic`: `GetMethodSourceTests`, `UndoChangeTests`, `UndoChangeCreatedAndValidationTests`, `FileNotFoundConsumerPathTests`,
  `FileBareNameAutoResolveTests`, `ReadFileTests`, `WorkspaceLookupMissTests`; `Tests.Services.Basic`: `CallableToolHintTests`,
  `FileNotFoundDeclaringTypeTests`; `Tests.Server`: `ErrorPolicyFilterTests`, `ErrorPolicyIntentTableTests`,
  `NotFoundEvidenceWiringTests`, `FileNotFoundHintReachesResponseTests`; `Tests.Engines.Basic`: `ErrorPolicyClassifierKindTests`,
  `ErrorPolicyOptionsTests`; `RoslynSentinel.Tests`: `NotFoundEvidenceTests`, `SpeculativeAdviceTests`. Goldens under
  `Tests.Server/Resources/Golden`: the nine files that contain an old code.
- Depends on: Step 9
- Effect: behaviour-changing: `FileNotFound`, `MethodNotFound`, `NoOperationBlobFound` become `NotFound`; `SyntaxRootNotFound`,
  `NoReversibleItems` become `TargetIneligible`.
- Change: the four static builders (`BuildFileNotFoundError` in both services, `BuildMethodNotFoundErrorAsync`,
  `BuildSignatureNotFoundError`) return a `NotFoundException` instead of a `ResultError`, with `MissingTargetKinds.File` or `.Method`, their
  facts, and their candidate rows as `candidates`; the callers throw it. `CallableToolHintTests` and `FileNotFoundDeclaringTypeTests` call a
  builder directly and read `.Message` and `.ErrorCode`, which exist on the exception. The undo miss gets the new unmapped kind
  `Operation`. `EditEffectEvidence` tests the recorded target kind instead of the old code. Delete the five constants.
- Done when: `Build` 0 errors; T8 and `ErrorPolicyKindRatchetTests` pass; the goldens differ only in the code; search for the five old
  strings finds only the defaults below.
- Defaults: the policy keys `FileNotFound.Lookup` and `FileNotFound.Edit` are policy names and stay, with their prompts. In
  `Tests.ModelEval.ErrorVariants` the folder `ErrorVariants/FileNotFound`, its recorded transcripts and the tests over them stay: a
  variant must match the code in its recorded transcript, and those were recorded with the old code. A new recording has the code
  `NotFound` and goes into the existing `NotFound` folder; say so in the comment header of `roslynsentinel-errorvariants.ps1`.
- Lane: `implementer-senior`, then `test-writer`. Effort: M
- Done: e393be7f1 (nine wire goldens differ only in the code; the undo miss uses the new unmapped kind `Operation`; the `ErrorVariants` folder stays on the old code, with the recording note in the header of `scripts/roslynsentinel-errorvariants.ps1`).

### Step 12 - Fold `EngineError` into the family
- Files: `RoslynSentinel.Common/ErrorVocabulary/EngineError.cs` (deleted with `DeleteFile`), `SymbolWireResolver.cs`,
  `SymbolResolution.cs`, `MissingParameterListResolver.cs` (doc comment), `DiscoveryEngine.cs`, `WorkspaceProjectManagementService.cs`,
  `RefactoringSignatureService.cs`, `PersistentWorkspaceManager.cs`; tests `ErrorPolicySymbolWireResolverRouteTests`,
  `SurfaceAwareHintsSymbolResolverTests`, `DocCommentIdNotFoundCandidateTests`, `RenameSymbolTests`, `FakeWorkspaceManager`,
  `EditImpactAnalyzerTests` (`RoslynSentinel.Tests`; asserts the symbol instead of `Resolved`), `ResultStatusTests` (delete `EngineError_ToToolResponse_EmitsIsErrorAndNoSuccessField`: the type it covers is gone).
- Depends on: Step 3
- Effect: text-neutral.
- Change: `SymbolWireResolver.ResolveAsync` (behind `ISymbolResolver.ResolveFromWireAsync`) throws `NotFoundException` (kind `Symbol`, the id as name) or
  `InvalidArgumentException` (several overloads); the three readers drop their check. Remove `Error` and
  `Resolved` from `SymbolResolution` (a returned resolution is always resolved), and `ToToolErrorCode` and `ToResultError` from
  `SymbolWireResolver`.
- Done when: `Build` 0 errors; T9 and `ErrorPolicyKindRatchetTests` pass; a case-sensitive text search for `EngineError` finds nothing.
- Defaults: log the deletion in `docs/current/references/reference_removed_code.md`. A caller that uses the unresolved result as an
  answer keeps doing so with a typed catch.
- Lane: `implementer-senior`. Effort: S
- Done: 53116f480 (deletion logged in `reference_removed_code.md`; `ToResultError_OtherCode_RecordsNothing` dropped with no replacement, its enum is gone). Also f0cc70a6c: `PersistentWorkspaceManagerApiSnapshotTests.InterfaceMaps_MatchBaseline` had been red since Step 6 (default interface method on `IWorkspaceReader`); baseline updated, production untouched.

### Step 13 - Replace three .NET exceptions that callers see
- Files: `RoslynSentinel.Engines.Basic/CsprojEdgeWriter.cs`, `RoslynSentinel.Engines.Basic/MemberEditEngine.cs`,
  `RoslynSentinel.Engines.Workspace/SolutionPathResolver.cs`; tests `CsprojEdgeWriterTests`, `AddMembersAsyncTests`,
  `SolutionPathResolverTests` (its missing-base-directory test asserts `ArgumentException` today).
- Depends on: Step 3
- Effect: behaviour-changing: the code `Exception` becomes the one below.
- Change: `Splice`, line 53 (no closing `</Project>` tag): `TargetIneligibleException`. `AddFieldAsync`, line 186 (a const field
  needs an initializer): `InvalidArgumentException`. `ResolveSolutionPath`, line 48 (base directory does not exist):
  `InvalidArgumentException`. Same message text.
- Done when: `Build` 0 errors; T11 passes.
- Defaults: every other .NET throw stays (Decision, "Plain .NET exceptions").
- Lane: `implementer`, then `test-writer`. Effort: S
- Done: 62bab3c85 (T11 has one case per site; the base-directory error no longer sets `ParamName`).

### Step 14 - Ratchet, docs and close
- Files: T7 and its baseline `docs/known-result-error-exceptions.txt` (new); `reference_exception_wire_routes.md`,
  `reference_not_found_error_inventory.md`, `reference_architecture_map.md`, `reference_common_family_map.md`,
  `reference_tool_response_pipeline.md`, `finding_per_area_data_carrier_variants.md`, `.claude/skills/dto-conventions/SKILL.md`, the
  three open plans named in "Execution rules", the source proposal, the roadmap, `TODO.md`, `INBOX.md`.
- Depends on: all earlier steps
- Effect: text-neutral.
- Change: measure the baseline; rename types and codes in the live docs; write the three pass-through rules (Decision, Q2) into
  `reference_exception_wire_routes.md`; the roadmap's Phase 5 gets the remaining count and the 18 re-raised errors as its work, and its
  Phase 5.3 "Done when" (no `ResultErrorException` in services or engines) moves to the end of Phase 5.
- Done when: T1 to T12 pass; `Build` 0 errors with no warning beyond `docs/known-build-warnings.*.txt`.
- Defaults: closed and archived docs are not touched.
- Lane: `test-writer`, then the dispatcher. Effort: M
- Done: T7 eb5d9a1a1 (baseline `docs/known-result-error-exceptions.txt`: 187 `new ResultErrorException` sites in 30 product files; not comparable to the 428 above, which counted before Steps 9-10; target-typed `new(...)` is not counted); docs and roadmap 5ea22c018. Final fast suites: Engines.Basic 3706, Server 1443, Services.Basic 404, Tools.Basic 1839, Asyncify 160, RoslynSentinel.Tests 1427, Tools.Advanced 237, Harness surface and T12 135, ModelEval surface 16; 0 failures. Build 0 errors, 74 warnings (baseline file lists 71; the 3 extra are `CS0618` on obsolete `AddRoslynSentinelTools*` overloads in Tests.Server).

## Out of scope

- The 176 errors that pass on another call's error, and the 18 that re-raise another result's code or data: Phase 5, by area.
- Where the response is built (Phase 5.4), numeric codes, tool names in service messages, the typed per-item batch failure.
- `ResultUnwrapEngine` keeps writing `ResultErrorException` into converted code; a `// TODO:` marks it for the end of Phase 5.

## Risks and open decisions

None open. Risks:
1. **A broad catch missed in Step 7 or 8** would swallow a converted error. T6 scans for it; the services' own tests assert codes.
2. **Catching a kind now takes its subtypes.** Step 3 lists and checks each existing clause.
3. **`RenameSymbol` was probed as a dry run only.** If the real call fails, the step stops with a blocker; nothing later has started.
4. **Codes re-raised from engine results** stay untyped until Phase 5, so the hard requirement "no `ResultErrorException` at or below
   services" is met at the end of Phase 5, not of this plan (accepted with Q1). The ratchet keeps the count falling.

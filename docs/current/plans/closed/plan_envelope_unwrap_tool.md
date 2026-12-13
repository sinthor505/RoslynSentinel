# Plan: A tool that rewrites envelope-returning service methods into domain returns and throws

**Status:** IMPLEMENTED 2026-12-13. `UnwrapResultEnvelope` is in master at 6f11374b; live check passed.

**Worktree:** `..\RoslynSentinel-wt-envelope_unwrap_tool`

**Part of:** [Services.Advanced move](../plan_move_advanced_services_into_services_advanced.md), its D6 prerequisite.

## Problem

Converting a service to domain results (move plan D1) means rewriting `return new SentinelCallToolResult<T>{...}` sites, the return type,
catch blocks and forwarding tool methods together. No tool does it (TODO.md TOOL-GAP 2026-12-13). `Tools.Advanced` has 320 sites;
`Services.Basic` and `Tools.Experimental` have the same rewrite ahead.

Grounding (2026-12-13, two `explore-tier2` passes, sonnet, at or after 3af3afca; nothing built):

- `replaceConstruction` emits only a factory call (`ConstructionReplacer.cs:297-399`); the compile gate rejects a half-converted method.
- Sites: 181 success, 59 catch blocks, 53 `new ResultError`, 24 `apply.Error`, 3 `ErrorData = error`.
- `ToolCall.RunAsync<T>(string toolName, ILogger logger, Func<Task<T>> call)` (`Tools.Core/ToolCall.cs`) rethrows
  `OperationCanceledException`, maps other exceptions with `toolName` as context, and needs `T` to equal the envelope's `T`.
- `ExtractClassWithForwarders` forwarders are `=> _field.XTool(args)` (`Engines.Basic/MoveMemberTextEdits.cs:267`).
- Not every catch-all only maps the error: `IntelligenceTools.TraceVariableLifetimeTool` appends a hint to it before returning.
- Seven `Tools.Advanced` tool classes have an `ILogger<XxxTools> _logger` field today; `SubAgentTools` and `SubAgentEvalTools` have none.
  Extraction removes a private field it leaves unused, with its constructor assignment (`Engines.Basic/ExtractionSolutionOps.cs:678`), so
  `_logger` is gone wherever only moved methods used it (`CommentingTools`, `QualityTools`).
- The envelope's `IsError` defaults to `true` (`Common/SentinelCallToolResult.cs:351`): a plain payload with no `IsError` is a failure.
- The move runner starts its server with `--mode=all` (`scripts/roslynsentinel-movedriver.ps1:106`), which does not include Experimental.

## Decision

- **2026-12-13 (owner, move plan Q5 = A):** build the tool before the conversion.
- **2026-12-13 (owner, Q6 = A):** a separate on-demand tool, narrow to the envelope, converting one whole method at a time.
  `SemanticFindReplace` is not changed.
- **2026-12-13 (move plan D4):** a pass-through exception carries a finished `ResultError` to the wire unchanged.
- **2026-12-13 (owner):** during execution, if fixing a tool issue is complex, hand-convert all refused or affected methods. The goal is
  to complete the migration without side tracks into tool fixing or design.
- **Implementer defaults** (rarely used internal tool: anything unusual is refused with the reason):
  - Name `UnwrapResultEnvelope`, a method on `CodeTransformTools` (`Tools.Experimental`); engine `ResultUnwrapEngine` in
    `Engines.Advanced`. Off by default, so no claude-lean schema cost and no toolset or class-table edit.
  - The unit is one method: return type, returns, catch blocks and its forwarder change together, or the method is refused. All accepted
    methods of a call are applied in one compile-gated edit: a compile failure rejects the whole call, under either policy, and the caller
    narrows with `methodNames`.
  - `errorPolicy` reuses `ExtractionErrorPolicy`. `rejectAll` (default) with any refusal writes nothing; `keepValid` writes the accepted
    methods. When nothing is written the result is not an error: `Applied` is null, `Converted` is empty, `Refused` says why.
  - Accepted envelope initializers, exactly: `SuccessData` with a literal `IsError = false`, or `ErrorData` with `IsError = true` or
    omitted. `SuccessData` with `IsError` omitted is a failure and is refused. Any other member (`Hints`, paging members) or a non-literal
    `IsError` refuses the method.
  - The tool does not add a logger: a forwarder class with no `ILogger` field is refused (`CallerNotForwarder`). Where extraction removed
    `_logger`, the field and its assignment are restored on the tool class by hand before the tool runs (the constructor parameter too, if
    missing). A class that never had a logger (the two SubAgent classes) is converted by hand.
  - Refused, not guessed: `.Ok`/`.Fail`, a returned existing envelope, `Task.FromResult` forms, a method that returns the envelope without
    `Task<>`, expression-bodied envelope methods, interface implementations, `virtual`/`override` methods, the two-type-argument envelope,
    a payload typed `object` whose value is an envelope, a caller that is not a pure forwarder, a forwarder whose class has no `ILogger`
    field, a `methodNames` entry that matches nothing, and a `return` turned `throw` (or a kept `return` of a converted method) inside a
    `try` whose remaining `catch` (bare, `Exception` or `ToolException`) would take it.
  - A `return` of a call to another method converted in the same run is kept, and such a caller is allowed (service helper methods). A
    refused method also refuses the envelope methods it calls (`CallerNotForwarder`), repeated until the set is stable.
  - Catch blocks. A catch that neither returns an envelope nor is a catch-all is left as is. A typed catch that returns one is converted to
    a carried throw, never deleted. A catch-all (bare or `Exception`, no `when` filter) is deleted only when its body is log calls, an
    optional local holding `ToolErrorMapper.ToResultError(ex, ..., <constant>)` and one return of that error; any other catch-all that
    returns, and a filtered one, refuses the method. A catch-all that does not return is left as is. A `try` left with no `catch` and no
    `finally` is replaced by its block's statements; a resulting name clash is left to the compile gate.
  - The `RunAsync` label is the deleted catch-all's constant (a string literal or a `const`); different constants in one method refuse it. A
    method with no deleted catch-all uses the method name without the `Tool` suffix.
  - Deleting a catch-all makes cancellation rethrow instead of returning a `Cancelled` envelope and drops that site's log arguments; the
    tool description says so.
  - This runs before `plan_shared_tool_execution_pipeline.md` (DRAFT, rewrites the same returns), which is re-grounded afterwards.

### Design review (checklist 1-7, 2026-12-13)

| Item | Result |
| --- | --- |
| 1 named types | pass: `ResultUnwrapPlan`, `ResultUnwrapRefusal`, `ResultUnwrapRefusalReason`, `ResultUnwrapResult` |
| 2 one definition | envelope type, member and using names are constants in the engine; the tool name is one constant in the tool class (the intent table and the move runner key it by literal); refusal reasons are an enum |
| 3 reuse | pass: `ExtractionErrorPolicy`, `AppliedChangeSummary`, `ValidateAndApplyService`, `SymbolFinder`, `NameTargetLookup`, `DocumentLookup`; the `OutParamRefactoringEngine` helpers are private and are copied as patterns |
| 4 layering, size | justified: the new exception is in `Common.ErrorVocabulary`, the family of its base `ToolException`; `CodeTransformTools.cs` is 1,482 lines and gains one thin method, passing 1,500 |
| 5 blast radius | pass: `ToResultError` behaviour changes only for the new exception type, which nothing throws before this tool |
| 6 structured | pass |
| 7 simplicity | the simplest version is hand edits (320 sites); no option beyond `methodNames`, `errorPolicy`, `dryRun`, `returnDiff` |

NEW-DTO: `ResultUnwrapRefusal` (Item, Engines.Advanced). Evaluated: `BatchEditFailure` - carries an `ErrorCode`, the same for every
refusal, so a test could only tell reasons apart by message text. `ResultUnwrapResult` (Result, Tools.Experimental): evaluated
`ExtractClassWithForwardersResult` - carries extraction warnings, not refusals. Wire impact: new tool output.

- **2026-12-13:** Readiness (plan-design): independent review clean at 8aff27ad.

## Execution rules

Run mode: Batched.

- Start after [the Common namespace sweep](plan_common_hub_family_namespace_sweep.md) is IMPLEMENTED: it moves `ToolException`, `ValidateAndApplyService`,
  `AppliedChangeSummary` and `IWorkspaceManager` and rewrites `using` lines. Re-locate every named type then.
- `Build` 0 errors before every commit; one commit per step, `Plan: plan_envelope_unwrap_tool` trailer.
- A rewrite rule that proves complex to implement or fix becomes a refusal with a `// TODO:`; its methods are converted by hand (owner,
  2026-12-13). A silent wrong write is never left in: refuse that shape.
- The engine must not name `SentinelCallToolResult` as a C# identifier (no `typeof`/`nameof`): `EnvelopeReferenceRatchetTests` counts it
  in `Engines.*`. Match by metadata name string (`SentinelCallToolResult.cs` is outside the sweep, so the type stays in
  `RoslynSentinel.Common`).
- A `ToolNotFoundException` written by the rewrite would need a missing-target kind (`ErrorPolicyKindRatchetTests`); the rewrite only
  writes the carried exception.

| Step | Files | Lane | Effort |
| --- | --- | --- | --- |
| 1 pass-through exception | 3 | implementer | S |
| 2 its tests | 3 | test-writer | S |
| 3 engine skeleton | 3 | implementer | S |
| 4 engine: returns, signature, forwarder | 1 | implementer-senior | M |
| 5 engine: catches and refusals | 1 | implementer-senior (same dispatch as 4) | M |
| 6 tool method and registration | 4 plus generated | implementer-senior | M |
| 7 engine and tool tests | 2 new | test-writer | M |
| 8 live check | 0 | main session | S |

## Steps

### Step 1 - Pass-through exception
- Files: `RoslynSentinel.Common/ErrorVocabulary/ResultErrorException.cs` (new), `RoslynSentinel.Common/ToolErrorDetail.cs`,
  `RoslynSentinel.Services.Core/ToolErrorMapper.cs`
- Depends on: none (after the sweep, see Execution rules)
- Effect: text-neutral (no thrower yet)
- Change: `public sealed class ResultErrorException : ToolException` in namespace `RoslynSentinel.Common.ErrorVocabulary`, constructor
  `(ResultError error)`, property `Error`, `ErrorCode => Error.ErrorCode`, base message `Error.Message`. `ToolErrorDetail.ToResultError`
  returns `Error` itself before any prefixing, and `ToErrorMessage` returns `Error.Message`. `ToolErrorMapper.ToResultError` returns early
  so `Facts` and `Trace` are not overwritten (the `with` near `:44`).
- Done when: `Build` 0 errors; `CommonFamilyNamespaceRatchetTests`, `LayeringRatchetTests` pass.
- Defaults: no other exception or mapper change.
- Effort: S

### Step 2 - Tests for the pass-through
- Files: `ToolErrorDetailTests` (`Tests.Engines.Basic`), `ToolErrorMapperFactsTests` (`Tests.Server`), `ToolCallTests`
  (`Tests.Tools.Basic`)
- Depends on: 1
- Effect: text-neutral
- Change: add `ToolErrorDetailTests.CarriedError_ReturnsSameInstance`, `ToolErrorMapperFactsTests.CarriedError_KeepsFactsAndTrace`,
  `ToolCallTests.CarriedError_ReachesWireUnchanged`.
- Done when: the three classes pass.
- Defaults: assert on the `ResultError` instance and its fields, never on message text.
- Effort: S
- Pairs with: Step 3

### Step 3 - Engine skeleton
- Files: `RoslynSentinel.Engines.Advanced/ResultUnwrapEngine.cs` (new), `RoslynSentinel.Engines.Advanced/ResultUnwrapPlan.cs` (new),
  `RoslynSentinel.Engines.Advanced/EngineServiceCollectionExtensionsAdvanced.cs`
- Depends on: 1
- Effect: text-neutral
- Change: `record ResultUnwrapRefusal(FilePathWrapper FilePath, string Method, ResultUnwrapRefusalReason Reason, int Line)`; enum
  `ResultUnwrapRefusalReason` with `JsonStringEnumConverter` (`ReturnShapeNotSupported`, `SynchronousMethod`, `UnsupportedMethodShape`,
  `CatchNotSupported`, `ThrowInsideRemainingCatch`, `EnvelopeInPayload`, `CallerNotForwarder`, `MethodNotFound`);
  `record ResultUnwrapPlan(IReadOnlyDictionary<FilePathWrapper,string> Changes, IReadOnlyList<string> Converted,
  IReadOnlyList<ResultUnwrapRefusal> Refused)`; `ResultUnwrapEngine.PlanAsync(FilePathWrapper filePath, string className,
  IReadOnlyList<string>? methodNames, CancellationToken cancellationToken = default)` returning `Task<ResultUnwrapPlan>`, body
  `throw new NotImplementedException(); // TODO: implement (Step 4)`; `AddSingleton<ResultUnwrapEngine>()` beside the
  `OutParamRefactoringEngine` registration. `methodNames` null means every method that returns the envelope. The engine takes no
  policy: it always returns every acceptable method's change and every refusal.
- Done when: `Build` 0 errors.
- Defaults: constructor dependencies copy `OutParamRefactoringEngine`'s; a missing file raises what `DocumentLookup` raises; a missing
  class (`NameTargetLookup.RequireSingle` returns null) throws `ToolNotFoundException` with the existing type `MissingTargetKinds` constant.
- Effort: S

### Step 4 - Engine: returns, signature, forwarder
- Files: `ResultUnwrapEngine.cs`
- Depends on: 3
- Effect: text-neutral (no caller yet)
- Change: for each selected method: return type `Task<SentinelCallToolResult<T>>` -> `Task<T>` (`WithReturnType`, pattern
  `OutParamRefactoringEngine.cs:292-300`); own returns only (skip lambdas and local functions), including target-typed `new()`, with the
  accepted initializers of the Decision entry: success -> `return x;`; error (`new ResultError(...)` or an error expression) ->
  `throw new ResultErrorException(<expression>);`, adding `using RoslynSentinel.Common.ErrorVocabulary;`. Find callers with
  `SymbolFinder.FindReferencesAsync` (skip `cref`/`nameof`); rewrite `=> _field.XTool(args)` to
  `=> ToolCall.RunAsync("<label>", <logger>, () => _field.XTool(args))`, where `<logger>` is the forwarder class's field of type `ILogger`
  or `ILogger<T>` (none: refuse with `CallerNotForwarder`), and add `using RoslynSentinel.Tools.Core;`. Line endings via `ResolveEolAsync`; picks via `ExactlyOne`.
- Done when: `Build` 0 errors; `EnvelopeReferenceRatchetTests` passes.
- Defaults: any other return shape refuses the method with `ReturnShapeNotSupported`.
- Effort: M

### Step 5 - Engine: catches and refusals
- Files: `ResultUnwrapEngine.cs`
- Depends on: 4
- Effect: text-neutral
- Change: apply the catch, label, refusal and refusal-propagation rules of the Decision entry, each mapped to its
  `ResultUnwrapRefusalReason`. Examples to read: `AdvancedRefactoringTools.cs:92-123`, `AsyncifyTools.cs:155`,
  `IntelligenceTools.cs:278-291` (must be refused), `ScanTools.cs:74-94`, `:697`, `:845`.
- Done when: `Build` 0 errors; no `NotImplementedException` in the two new files.
- Defaults: a shape not named is refused (`CatchNotSupported` for catches, else `UnsupportedMethodShape`).
- Effort: M

### Step 6 - Tool method and registration
- Files: `RoslynSentinel.Tools.Experimental/CodeTransformTools.cs`, `RoslynSentinel.Tools.Experimental/ResultUnwrapResult.cs` (new),
  `RoslynSentinel.Common/ErrorPolicy/ErrorPolicyIntentTable.cs`, `scripts/roslynsentinel-movedriver.ps1`, generated docs and goldens
- Depends on: 5
- Effect: behaviour-changing: a new tool, off by default.
- Change: inject `ResultUnwrapEngine`; `[McpServerTool(Name = UnwrapResultEnvelopeToolName)]` (a `private const string`
  `"UnwrapResultEnvelope"`, also the apply operation name and error context) with parameters in the order and attribute style of
  `ExtractClassWithForwarders` (`CoreRefactoringTools.cs:61`): `ToolCallReason reason`, `filePath`, `className`,
  `string[]? methodNames = null`, `ExtractionErrorPolicy errorPolicy = ExtractionErrorPolicy.rejectAll`, `bool dryRun = false`,
  `bool returnDiff = false`, `CancellationToken cancellationToken = default`. Apply all files in one `ValidateAndApplyAsync` call, only
  when the policy allows and something converted. Return `ResultUnwrapResult { AppliedChangeSummary? Applied;
  IReadOnlyList<string> Converted; IReadOnlyList<ResultUnwrapRefusal> Refused }`. The description states the cancellation and log
  argument effect. Add the `ErrorPolicyIntentTable` row copied from the neighbouring `CodeTransformTools` rows. In the move driver add
  `UnwrapResultEnvelope = @{ DryRun = $true; Required = 'filePath', 'className' }` to `$script:MoveTools` and change its `--mode=all`
  argument to `--mode=all,Experimental` (and the `.DESCRIPTION` line). The dispatcher runs `scripts/Generate-ArchitectureMap.ps1` and
  regenerates `ToolSurfaceGolden` with `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1` (that run fails by design).
- Done when: `Build` 0 errors; `ErrorPolicyIntentTableTests`, `ArchitectureDocFreshnessTests`, `ToolSurfaceParityTests`,
  `ToolsetSurfaceParityTests`, `ToolReturnShapeRatchetTests`, `ExperimentalModeTests` pass.
- Defaults: no `ToolsetCatalog` entry (it changes a claude-lean description).
- Effort: M

### Step 7 - Engine and tool tests
- Files: `RoslynSentinel.Tests.Engines.Advanced/ResultUnwrapEngineTests.cs` (new),
  `RoslynSentinel.Tests.Server/CodeTransformUnwrapTests.cs` (new)
- Depends on: 6
- Effect: text-neutral
- Change: fixtures copy `NewFeaturesTests.cs:20-50` (engine) and `CodeTransformMethodToPropertyTests.cs:40-100` (tool); the test sources
  declare stubs for the envelope (in namespace `RoslynSentinel.Common`), `ResultError`, the exception, `ToolCall`, `ToolErrorMapper` and
  `ILogger`.

| Test | Behaviour | Asserts |
| --- | --- | --- |
| `ResultUnwrapEngineTests.SuccessReturn_BecomesValueReturn` | success shape | converted source compiles; return type `Task<T>` |
| `.NewResultError_BecomesCarriedThrow` | literal error | throw of the carried exception |
| `.ApplyError_BecomesCarriedThrow` | passed-through error | same |
| `.CatchAll_IsDeletedAndLabelUsedByForwarder` | catch and label rule | no catch, no empty `try`; forwarder label argument and logger field |
| `.NoCatchAll_UsesMethodNameAsLabel` | label fallback | forwarder label argument |
| `.TypedCatch_BecomesCarriedThrow` | catch rule | catch kept |
| `.ReturnOfConvertedHelper_IsKept` | helper calls | both converted; `return` kept |
| `.RefusedCaller_RefusesItsHelper` | propagation | both in `Refused`; texts unchanged |
| `.UnsupportedMethod_IsRefused` (one case per reason, plus an extra envelope member, a success with `IsError` omitted, a forwarder class with no logger and a catch-all that edits the error) | refusals | `Reason`; method text unchanged |
| `CodeTransformUnwrapTests.KeepValid_ConvertsAndReportsRefusals` | tool | `Converted`/`Refused`; files changed |
| `CodeTransformUnwrapTests.RejectAll_WithRefusal_WritesNothing` | policy | `Applied` null; `Converted` empty; text unchanged |
| `CodeTransformUnwrapTests.DryRun_WritesNothing` | tool | `Applied.DryRun`; text unchanged |

- Done when: both classes pass.
- Defaults: no out-of-process test.
- Effort: M

### Step 8 - Live check
- Files: none
- Depends on: 6 committed, 7, and `plan_extract_advanced_services.md` IMPLEMENTED (out-of-run until it is)
- Effect: none
- Change: restart so the newest build under `builds` is at or after the Step 6 commit. In a throwaway worktree:
  1. Restore the removed `_logger` field and assignment on each tool class that lost it.
  2. With a runner from `scripts/New-MoveScript.ps1`, run with `-SolutionPath <worktree>\RoslynSentinel.slnx -AllowDirty -DryRunOnly`:
     `UnwrapResultEnvelope` as a dry run with `errorPolicy: keepValid` on every extracted service class. Read converted and refused
     counts by reason from the raw response files.
  3. Apply: a real `UnwrapResultEnvelope` on `CommentingService`, then `Build`.
- Done when: the counts are recorded, and for `CommentingService` one outcome: converted and builds; refused for a reason other than a
  missing logger; or compile-rejected (a tool defect: fixed if simple, else recorded and its methods left to hand conversion). The refusal
  count is reported; it does not stop the move plan.
- Defaults: the worktree is removed afterwards.
- Effort: S

## Outcome (2026-12-13)

| Step | Commit |
| --- | --- |
| 1 pass-through exception | 86ae9356; fixes f26d0834 (`[JsonIgnore]`), 66ebce24 (forwards `Facts`) |
| 2 its tests | ccdbfaca |
| 3 engine skeleton | 8c45675a |
| 4 and 5 engine body | b65d99b3 |
| 6 tool method and registration | bb26589e |
| 7 engine and tool tests (28 engine, 3 tool cases) | 8d668dcd |
| merged with `master` | 6f11374b (Build 0 errors; six test projects, fast suite, all passed) |
| 8 live check | no commit |

Step 8, on build 6f11374b in the worktree, after restoring `_logger` on six tool classes (all but `GenerationTools`): dry run over the
seven services converted 34 methods and refused 15 (`ReturnShapeNotSupported` 6, `CatchNotSupported` 5, `SynchronousMethod` 4).
`BulkComment` on `CommentingService` applied and the solution built with 0 errors. The edits were discarded with the worktree.

Deviations: return types are edited as text, not with `WithReturnType`; a caller keeping `return await Helper()` labels the helper's
unexpected errors with its own label; also refused are `[McpServerTool]` methods, preprocessor directives, comments or side-effecting log
arguments in a deleted catch, and unusual forwarders. Open: partial-class parts in other files are not scanned
(`ResultUnwrapEngine.cs`, `// TODO:`).

## Out of scope

- `SemanticFindReplace`, generic construction rewrites, `Services.Basic` and `Tools.Experimental` conversions.

## Risks and open decisions

- Usefulness margin: the round 1 reviewer estimated, from searches, about 13 refusals in about 50 methods. Step 8 measures it; refused
  methods are converted by hand.
- A converted error return now passes through `RunAsync`, which logs it at error level; before, many returned without a log line.
- Test sources may need more stub types than listed (not verified how much the in-memory fixtures reference).

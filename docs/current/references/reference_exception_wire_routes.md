# Reference: routes from an exception to wire text

**Status:** CURRENT 2026-12-04 for the render step (3760249e, plan_render_hints_at_top_layer). The route table's rows and line anchors were checked at HEAD aee5ea57 on 2026-12-02 and not re-verified since.

## Purpose

Consult this before moving tool text out of a throw site: an exception that carries facts (`SentinelException.Facts`)
only gets its sentences on the wire if its route carries them to a render point. On any other route the facts are lost.

## How it works

### Current state

- `SentinelException.Facts` (`RoslynSentinel.Common/ErrorVocabulary/SentinelException.cs`) carries the facts; it is empty by default.
- `ToolErrorDetail.ToResultError` / `ToErrorMessage` in `RoslynSentinel.Common` are the kernel; it copies no facts.
- `ToolErrorMapper` is in `RoslynSentinel.Services.Core/ToolErrorMapper.cs`. `ToResultError` calls the kernel, then copies the exception's
  facts onto the wire-ignored `ResultError.Facts`. It renders nothing. `ToErrorMessage` (bare string) drops the facts (`// TODO` there).
- Sentences are appended above the tools: for a returned error by `Server.Advanced/Delivery/RenderingResultMarshaller.cs`, for an escaped exception by
  `Server.Advanced/CallToolFailureHandler.cs` (`RenderFacts`). Mode `off` renders none.
- One throw site sets facts: `Engines.Basic/ThreadSafetyEngine.cs` (`ThreadSafetyHint`, rendered by
  `Rendering/ThreadSafetyHintRenderer.cs`). Where the named tool is not callable the sentence is omitted.
- Each render point passes the `ActiveToolSurface` in a `RenderContext`; there is no ambient render state.

### Classes

| Class | Meaning |
| --- | --- |
| mapper renders | goes through `ToolErrorMapper`; facts are attached to the `ResultError` and rendered at a render point |
| tool/server text, allowed | the Tools or Server layer writes the wire text itself |
| engine text bypassing the mapper, accepted gap (Phase 5) | engine exception text reaches the wire without the mapper; facts would be lost |
| accepted gap: un-rendered | uses the kernel by decision D-Q3 |
| Build/RunTest, done in 4.2 | `Facts` ride the exception or the result to the render point (plan_build_runtest_facts_extraction, 2026-12-09) |
| out of the exception family | not a `SentinelException` |

### Routes

Paths are relative to the repo root; `Tools.Basic` means `RoslynSentinel.Tools.Basic`, and so on.

| Route | file:line | Class |
| --- | --- | --- |
| 146 `ToolErrorMapper.ToResultError` call sites in tool projects: Tools.Basic 75, Tools.Advanced 61, Tools.Experimental 10 (for example `Tools.Advanced/AdvancedRefactoringTools.cs:122`, `Tools.Experimental/CodeTransformTools.cs:196`) | see left | mapper renders |
| Central call-tool filter, general branch | `Server.Advanced/CallToolFailureHandler.cs:78` | mapper renders |
| `ToErrorMessage`, string stored in `OperationItemRecord.Reason` and `FailureDetail.Reason` | `Tools.Advanced/AsyncifyTools.cs:3955` | mapper string form: facts dropped |
| Member replace / remove / add enum member: mapped, then a tool-layer hint appended (counted in the 146). Moved, see these anchors (was `:709,809,928`) | `Services.Basic/Refactoring/RefactoringStructuralService.cs:711-712,811-812,930-931` | mapper renders; tool-layer hint allowed |
| Pre-image read and pre-validate catches, kernel call. Moved, see these anchors (was `:76,136`) | `Engines.Core/EditApplication/ValidateAndApplyService.cs:88,169` (namespace `RoslynSentinel.Engines.Core.EditApplication`) | accepted gap: un-rendered, no facts expected (hypothesis, from reading only) |
| `JsonException` branch, `ex.Message` direct | `Server.Advanced/CallToolFailureHandler.cs:75` | tool/server text, allowed |
| `UnknownToolError` (`:99-144`), `ToolCallHint.Call` at `:116,117,131,142` | `Server.Advanced/CallToolFailureHandler.cs:99` | tool/server text, allowed |
| `BuildAmbiguousMethodError` result; container miss result | `Services.Basic/Navigation/WorkspaceReadNavigationService.cs:292,405` | tool/server text, allowed |
| `new ResultError(InvalidArgument, ex.Message)` | `Tools.Advanced/AsyncifyTools.cs:160,260` | tool text or engine text without hints, accepted gap (Phase 5) |
| `GetPublicApiSurface failed: {ex.Message}` | `Tools.Advanced/ScanTools.cs:1149` | same |
| MoveFile `WriteLockBusy` result | `Services.Basic/FileEdits/WholeFileWriteService.cs:942` | same |
| ConstructorParameter `UnresolvedCallSites` result | `Services.Basic/Refactoring/RefactoringSignatureService.cs:546` | same |
| ListWorkspaceSolutions result; LoadSolution timeout result | `Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs:283,875` | same |
| Batch path: catches at `:304,435,563` call `AddEngineFailures` (`:177-190`, `perEditErrors.Add(ex.Message)` at `:189`), then `BatchFailureMessage.Compose` (`Services.Basic/Snippets/BatchFailureMessage.cs`) at `:318,466,577` | `Services.Basic/Refactoring/RefactoringStructuralService.cs` | engine text bypassing the mapper, accepted gap (Phase 5) |
| `BatchEditFailure` record, and 24 construction sites feeding the batch path (for example `:313,320,337`) | `Engines.Core/EditApplication/BatchEditFailure.cs:8` (namespace `RoslynSentinel.Engines.Core.EditApplication`); `Engines.Basic/DeclarationModifierEngine.cs` | same; hints are lost twice (the per-edit catch builds a string, the tool layer re-catches) |
| Re-throws that copy a message (list below) | see below | accepted gap (D-Q5): copy `Facts` when the area converts |
| `Build` and `RunTest` `catch (SentinelException)` build a `ResultError` directly and copy the exception's facts (`Facts = ex.Facts`, no mapper prefix). Facts ride `SentinelException.Facts` for the Build zero-project errors (`BuildEngine.cs:96,99,216,259`, `BuildHint`) and are rendered by `RenderingResultMarshaller`; the `catch (Exception)` fallbacks (`FailureCode.Exception`) carry none | `Services.Basic/BuildTest/WorkspaceBuildTestService.cs:465` (Build), `:580` (RunTest); fallbacks `:470`, `:585` | Build/RunTest, done in 4.2 (SentinelException catches); fallbacks accepted gap |
| Build/RunTest throw texts: zero-project texts name no tool (facts instead); gate-busy throws keep the message and add `GateBusyDetail` as `StructuredDetail` | `Engines.Basic/BuildEngine.cs:303`, `Engines.Basic/TestRunEngine.cs:243` | Build/RunTest, done in 4.2 |
| Launcher errors: `NotFoundException` (kinds `TestInstance`, `BuildOutput`), `TargetIneligibleException`, `TestInstanceException(BuildFailed)` carry `TestInstanceHint` facts (`Engines.Basic/TestInstanceLauncher.cs`, search `TestInstanceHint`); `LaunchedTestInstance.Facts` carries `StopWhenDone` on success. `ServerControlTools.ControlTestInstancesResultAsync` keeps the `ResultError` (facts intact) and is the route `McpServerControlTool` calls; the string-returning `ControlTestInstancesAsync` wrapper (`ServerControlTools.cs:95`) drops facts (`// TODO` there) | `Server.Advanced/ServerControl/ServerControlTools.cs:95,109` | Build/RunTest, done in 4.2 (the string wrapper: accepted gap) |
| `RunTest` filter facts (`TestRunHint`, zero match and all skipped) ride `TestRunResult.Facts` (success route, `[JsonIgnore]`), set by `WorkspaceBuildTestService`, rendered into `hints[]` | `Engines.Basic/TestRunEngine.cs:~77` (`Facts`), `Engines.Basic/TestSuiteFilter.cs` (`ZeroMatchFact`, `AllSkippedFact`) | Build/RunTest, done in 4.2 |
| `SubAgentLaunchException` (a `SentinelException`, `Services.SubAgent/SubAgentRunNaming.cs`); an unexpected run failure carries the `SubAgentRunFailedHint` fact | `Services.SubAgent/SubAgentService.cs`, `Services.SubAgent/SubAgentEvalService.cs`, `SubAgent.Harness/SubAgentChildServerLauncher.cs` | facts ride the exception, rendered by `Rendering/SubAgentRunFailedHintRenderer.cs` |

| ReplaceSnippet batch: per-edit `catch (SentinelException)` copies `toolEx.Message` into a list, later composed with `BatchFailureMessage.Compose` | `Services.Basic/FileEdits/WorkspaceFileEditService.cs:2503,2512,2586` | engine text bypassing the mapper, accepted gap (Phase 5) |
| LoadSolution general catch uses `toolEx.Message` in its own `ResultError` | `Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs:878-888` | engine text bypassing the mapper, accepted gap (Phase 5) |
| Scan detector `catch (ArgumentException)` returns `aex.Message` (not a `SentinelException` catch) | `Tools.Advanced/ScanTools.cs:803-808` | tool/server text, allowed |
| Miss exception built by `MemberRefactoringNotFound`, then re-wrapped with its message (a re-throw in effect) | `Engines.Basic/SignatureEditEngine.cs:441-442,497-498` | accepted gap (D-Q5) |
| Verification build result embeds `ex.Message` (a `BuildNotRunException` catch; no `ToolCallHint` sentence is in those messages, so no facts are lost; plan Q22) | `Services.Basic/BuildTest/WorkspaceBuildTestService.cs:320-325` | Build/RunTest, done in 4.2 |

The last five rows were not in the plan's Appendix A (found 2026-12-02); the owner accepted their classes the same day.

The `NotFoundException` catches in `Build` and `RunTest` (`WorkspaceBuildTestService.cs:461,576`) do use the mapper and are part of the 146.

### Re-throw sites (D-Q5)

A re-throw builds a new exception from the old message, so `Facts` is dropped unless copied. The base now has an inner-exception
constructor (plan_exception_taxonomy), and a layer that only adds information should use `AttachDetail` and `throw;` instead (see
"Pass-through rules"). These sites stay untouched until their area converts.

| file:line | Note |
| --- | --- |
| `Engines.Basic/SymbolNavigationEngine.cs:1640,2015` | appends a find-references next call |
| `Services.Basic/FileEdits/WorkspaceFileEditService.cs:1936,1941` | appends a rejected-origin or rewrite note |
| `Engines.Basic/TestInstanceLauncher.cs:330` | prefixes the build-did-not-run sentence; copies `Facts` (4.2) |
| `Engines.Basic/TestRunEngine.cs:187` | appends "RunTest needs a loaded solution."; copies `Facts` (4.2) |
| `Engines.Basic/TestRunEngine.cs:243` | gate busy, `busy.Message`; passes `GateBusyDetail` (4.2) |
| `Engines.Basic/BuildEngine.cs:303` | gate busy, `busy.Message`; passes `GateBusyDetail` (4.2) |
| `Engines.Advanced/CodeGenerationEngine.cs:1273` | wraps a non-specific message |

### `ex.Message` is not the inventory

The plan records 155 production `ex.Message` hits (2026-12-02). A re-count the same day gave 144 for `\bex\.Message\b` and
157 for `\b\w*[eE]x\w*\.Message\b` (non-test projects, comments included). Most are logs and `ResultError` builds. The hits are
**not** an exhaustive list of flows into DTOs (for example `Reason` and `Error` fields in `Engines.Advanced/AsyncBatchEngine.cs`
and `Tools.Advanced/AsyncifyTools.cs`), and flows through other variable names do not match at all.

## Pass-through rules

Decided in plan_exception_taxonomy (Q2). The family is `SentinelException` and its kinds (`NotFoundException`, `InvalidArgumentException`,
`AmbiguousTargetException`, `TargetIneligibleException`, `PreconditionNotMetException`, `TimedOutException`,
`OperationNotImplementedException`, `EditRefusedException`, `OperationBlockedException`), plus direct children that are not
kinds because the operation ran and failed (for example `BuildFailedException`, `SolutionLoadFailedException`; the full list
is in `ExceptionFamilyShapeTests`).

1. **Exceptions pass through by default.** A layer lets a family exception travel up; it neither wraps nor re-creates it.
2. **Catch only to recover, or to throw a more specific type** with the original as the inner exception (`SentinelException` has a
   constructor that takes an inner exception).
3. **A broad `catch (Exception)` that converts errors skips the family:** `catch (Exception ex) when (ex is not SentinelException)`.
   `BroadCatchFamilyFilterTests` (`RoslynSentinel.Tests.Ratchets`) enforces it for `catch (Exception)` blocks in the `Services.*`
   and `Tools.*` projects that throw a new exception.

A layer that knows more than the thrower **attaches, never wraps**: `SentinelException.AttachDetail(object)` adds a typed row to
`AttachedDetail`, and the catch rethrows the same exception with `throw;`. `ToolErrorDetail` appends the attached rows after the
exception's own `StructuredDetail` on the wire. A catch that builds a new exception instead loses `AttachedDetail` unless it copies it
(together with `Facts` and `StructuredDetail`).

The base members are `ErrorCode` (abstract), `Category`, `StructuredDetail` (settable at construction), `Facts`, an inner-exception
constructor and `AttachedDetail`.

The mapper (`ToolErrorMapper`) adds no tool-name prefix to a family error (the `context` label prefixes only cancelled, timed-out and
unexpected-exception messages). `ToolCall.LogFailure` (`RoslynSentinel.Tools.Core/ToolCall.cs`) logs a family exception at Information, any
other exception at Error, and carries the throwing assembly name as `Source`.

## Usage

Before converting a throw site to facts, find every route that site can take (search its callers for `catch`) and check the class
here. Only "mapper renders" routes (and the central filter) deliver the rendered sentence. There is no drift test for this list (D-Q7), so re-verify the
anchors before relying on them.

Counts can be re-checked with `Search(mode: "text", query: "ToolErrorMapper\.ToResultError\(", fileGlob: "RoslynSentinel.Tools.Basic/**/*.cs")`
(and the other two tool projects).

## Gotchas

- A per-edit or per-item catch that turns an exception into a string loses the facts even if the outer layer later uses the mapper.
- A re-throw loses `Facts` silently; nothing checks it.
- `ToolErrorDetail` in `Common` builds the same `ResultError` as the mapper but copies no facts; a new caller of it is an un-rendered route.

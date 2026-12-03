# Reference: routes from an exception to wire text

**Status:** DRAFT 2026-12-02. Anchors verified at HEAD 6120371a; "mapper renders" is the planned design that lands with Step 5 of [plan_services_exception_channel_pilot.md](../plans/plan_services_exception_channel_pilot.md); the plan's Step 7 does the final check.

## Purpose

Consult this before moving tool text out of a throw site: an exception that carries facts (`ToolException.EngineHints`)
only gets its sentences on the wire if its route renders them. On any other route the facts are lost.

## How it works

### State today (before Step 5)

- `ToolException.EngineHints` exists (`RoslynSentinel.Common/ToolException.cs:36`, commit 6135a6a8). No throw site sets it yet;
  `ThreadSafetyEngine.cs:128-132` still writes its `ToolCallHint.Call` text into the message.
- `ToolErrorDetail.ToResultError` / `ToErrorMessage` in `RoslynSentinel.Common` are the render-less kernel.
- `ToolErrorMapper` is still in `RoslynSentinel.Common/ToolErrorMapper.cs` (namespace `RoslynSentinel.Services.Core`) and only
  delegates to the kernel (`:25-38`). **Nothing renders exception facts yet.**
- Planned (Step 5): the mapper moves to the `RoslynSentinel.Services.Core` project, calls the kernel, then appends the rendered facts.

### Classes

| Class | Meaning |
| --- | --- |
| mapper renders | goes through `ToolErrorMapper`; facts are rendered once Step 5 lands |
| tool/server text, allowed | the Tools or Server layer writes the wire text itself |
| engine text bypassing the mapper, accepted gap (Phase 5) | engine exception text reaches the wire without the mapper; facts would be lost |
| accepted gap: un-rendered | uses the kernel by decision D-Q3 |
| Build/RunTest, deferred to 4.2 | handled by roadmap Phase 4.2 |
| out of the exception family | not a `ToolException` |

### Routes

Paths are relative to the repo root; `Tools.Basic` means `RoslynSentinel.Tools.Basic`, and so on.

| Route | file:line | Class |
| --- | --- | --- |
| 146 `ToolErrorMapper.ToResultError` call sites in tool projects: Tools.Basic 75, Tools.Advanced 61, Tools.Experimental 10 (for example `Tools.Basic/AdminTools.cs:496`, `Tools.Advanced/AdvancedRefactoringTools.cs:122`, `Tools.Experimental/CodeTransformTools.cs:196`) | see left | mapper renders |
| Central call-tool filter, general branch | `Server.Advanced/CallToolFailureHandler.cs:78` | mapper renders |
| `ToErrorMessage`, string stored in `OperationItemRecord.Reason` and `FailureDetail.Reason` | `Tools.Advanced/AsyncifyTools.cs:3955` | mapper renders (string form) |
| Member replace / remove / add enum member: mapped, then a tool-layer hint appended (counted in the 146). Moved, see these anchors (was `:709,809,928`) | `Tools.Basic/RefactoringStructuralService.cs:711-712,811-812,930-931` | mapper renders; tool-layer hint allowed |
| Pre-image read and pre-validate catches, kernel call. Moved, see these anchors (was `:76,136`) | `Common/ValidateAndApplyService.cs:75,135` | accepted gap: un-rendered, no facts expected (hypothesis, from reading only) |
| `JsonException` branch, `ex.Message` direct | `Server.Advanced/CallToolFailureHandler.cs:75` | tool/server text, allowed |
| `UnknownToolError` (`:99-144`), `ToolCallHint.Call` at `:116,117,131,142` | `Server.Advanced/CallToolFailureHandler.cs:99` | tool/server text, allowed |
| `BuildAmbiguousMethodError` result; container miss result | `Tools.Basic/WorkspaceReadNavigationService.cs:292,405` | tool/server text, allowed |
| `new ResultError(InvalidArgument, ex.Message)` | `Tools.Advanced/AsyncifyTools.cs:160,260` | tool text or engine text without hints, accepted gap (Phase 5) |
| `GetPublicApiSurface failed: {ex.Message}` | `Tools.Advanced/ScanTools.cs:1149` | same |
| MoveFile `WriteLockBusy` result | `Tools.Basic/WholeFileWriteService.cs:942` | same |
| ConstructorParameter `UnresolvedCallSites` result | `Tools.Basic/RefactoringSignatureService.cs:546` | same |
| ListWorkspaceSolutions result; LoadSolution timeout result | `Tools.Basic/WorkspaceProjectManagementService.cs:283,875` | same |
| Batch path: catches at `:304,435,563` call `AddEngineFailures` (`:177-190`, `perEditErrors.Add(ex.Message)` at `:189`), then `BatchFailureMessage.Compose` at `:318,466,577` | `Tools.Basic/RefactoringStructuralService.cs` | engine text bypassing the mapper, accepted gap (Phase 5) |
| `BatchEditFailure` record, and 24 construction sites feeding the batch path (for example `:313,320,337`) | `Common/ToolException.cs:346` (moved, was `:342`); `Engines.Basic/DeclarationModifierEngine.cs` | same; hints are lost twice (the per-edit catch builds a string, the tool layer re-catches) |
| Re-throws that copy a message (list below) | see below | accepted gap (D-Q5): copy `EngineHints` when the area converts |
| `Build` and `RunTest` `ToolException` and `Exception` catches build a `ResultError` directly | `Tools.Basic/WorkspaceBuildTestService.cs:492,497,596,601` | Build/RunTest, deferred to 4.2 |
| Build/RunTest throw texts (for example gate-busy throws) | `Engines.Basic/BuildEngine.cs:339`, `Engines.Basic/TestRunEngine.cs:228` | Build/RunTest, deferred to 4.2 |
| `SubAgentLaunchException` (derives from `Exception`, `Tools.Advanced/SubAgentRunNaming.cs:73`) | `Tools.Advanced/SubAgentService.cs:106`, `Tools.Advanced/SubAgentEvalService.cs:91` | out of the exception family, no action |

The `ToolNotFoundException` catches in `Build` and `RunTest` (`WorkspaceBuildTestService.cs:487,591`) do use the mapper and are part of the 146.

### Re-throw sites (D-Q5)

A re-throw builds a new exception from the old message, so `EngineHints` is dropped unless copied. The base has only
`ctor(string)`; no wrapping constructor exists. These sites stay untouched until their area converts.

| file:line | Note |
| --- | --- |
| `Engines.Basic/SymbolNavigationEngine.cs:1640,2015` | appends a find-references next call |
| `Tools.Basic/WorkspaceFileEditService.cs:1936,1941` | appends a rejected-origin or rewrite note |
| `Engines.Basic/TestInstanceLauncher.cs:327` | prefixes the build-did-not-run sentence |
| `Engines.Basic/TestRunEngine.cs:173` | appends "RunTest needs a loaded solution." |
| `Engines.Basic/TestRunEngine.cs:228` | gate busy, `busy.Message` |
| `Engines.Basic/BuildEngine.cs:339` | gate busy, `busy.Message` |
| `Engines.Advanced/CodeGenerationEngine.cs:1273` | wraps a non-specific message |

### Not in the plan's Appendix A (found 2026-12-02)

Found while verifying. The class column is a proposal using the existing classes; the owner or Step 7 confirms it.

| Route | file:line | Proposed class |
| --- | --- | --- |
| ReplaceSnippet batch: per-edit `catch (ToolException)` copies `toolEx.Message` into a list, later composed with `BatchFailureMessage.Compose` | `Tools.Basic/WorkspaceFileEditService.cs:2503,2512,2586` | engine text bypassing the mapper, accepted gap (Phase 5) |
| LoadSolution general catch uses `toolEx.Message` in its own `ResultError` | `Tools.Basic/WorkspaceProjectManagementService.cs:878-888` | same |
| Scan detector `catch (ArgumentException)` returns `aex.Message` | `Tools.Advanced/ScanTools.cs:803-808` | tool/server text, allowed (not a `ToolException` catch) |
| Miss exception built by `MemberRefactoringNotFound`, then re-wrapped with its message (a re-throw in effect) | `Engines.Basic/SignatureEditEngine.cs:441-442,497-498` | accepted gap (D-Q5) |
| Verification build result embeds `ex.Message` | `Tools.Basic/WorkspaceBuildTestService.cs:348` | Build/RunTest, deferred to 4.2 |

### `ex.Message` is not the inventory

The plan records 155 production `ex.Message` hits (2026-12-02). A re-count the same day gave 144 for `\bex\.Message\b` and
157 for `\b\w*[eE]x\w*\.Message\b` (non-test projects, comments included). Most are logs and `ResultError` builds. The hits are
**not** an exhaustive list of flows into DTOs (for example `Reason` and `Error` fields in `Engines.Advanced/AsyncBatchEngine.cs`
and `Tools.Advanced/AsyncifyTools.cs`), and flows through other variable names do not match at all.

## Usage

Before converting a throw site to facts, find every route that site can take (search its callers for `catch`) and check the class
here. Only "mapper renders" routes deliver the rendered sentence. There is no drift test for this list (D-Q7), so re-verify the
anchors before relying on them.

Counts can be re-checked with `Search(mode: "text", query: "ToolErrorMapper\.ToResultError\(", fileGlob: "RoslynSentinel.Tools.Basic/**/*.cs")`
(and the other two tool projects).

## Gotchas

- A per-edit or per-item catch that turns an exception into a string loses the facts even if the outer layer later uses the mapper.
- A re-throw loses `EngineHints` silently; nothing checks it.
- `ToolErrorMapper.cs` sitting in `Common` under a `Services.Core` namespace does not mean it renders.

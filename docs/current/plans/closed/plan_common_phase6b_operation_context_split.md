# Plan: Phase 6b - a neutral OperationContext replaces ToolCallContext below the tool layer, and CallGuards is split

**Status:** IMPLEMENTED 2026-12-21. Steps 1-13, commits c75ec765b..2e0694ca8 (per-step hashes under each step). No wire, golden or operation-blob change.

**Part of:** [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md), Phase 6 ("Rest of Common"), slice 6b
(the per-operation context split plus the `CallGuards` carve-out). Slice 6a runs before this one (Decision, "Order"). The delivery move
(slice 6d: result delivery and tool surface types) is gated by slices 0-1 of [plan_tool_tests_to_services.md](plan_tool_tests_to_services.md)
and by this plan.

## Problem

`ToolCallContext` (`RoslynSentinel.Common/CallContext/ToolCallContext.cs`, 293 lines, `public sealed class ToolCallContext : IDetachedPayloadSource`)
is the ambient per-call state (`AsyncLocal`). It mixes two kinds of member:

- **neutral per-operation state** that Git, the engines, the services and Common read or write: caller identity (`AgentId`, `AgentType`,
  `SessionId`), the operation label (`ToolName`), the call id (`ToolCallId`), `Reason`, `StartSeq`, the not-found slots (`TargetFilePath`,
  `MissingTerm`, `QueriedType`, `SolutionRoot`, `WorkspaceCurrent`, `EditEffects`, `CurrentSolution`, `MissingTargetKind`,
  `HasEditEffectFact`), the write state (`GatePassed`, `GateRemovePaths`, `LastWriteUtc`) and the edit-effect record
  (`RecordEffect`, `TakePendingEffects`, `CommitPendingEffects`, `StampCommittedEffects`);
- **delivery state** that only the response pipeline needs: `Arguments` (retry-call rendering), `WireShape`, `Response`
  (an `IErrorItemsEnvelope`), and the payload detaching (`Detach`, `Detached`, `DetachCurrent`, the `IDetachedPayloadSource` implementation).

Measured 2026-12-20 (`InspectSymbol blastRadius` on the type, 802 references in 21 projects):

| Where | Files | References |
| --- | --- | --- |
| `Git` | 1 (`GitEngine`) | 3 |
| `Engines.Core` | 1 (`EditEffectEmitters`) | 4 |
| `Engines.Core.Workspace` | 3 (`ObservedHashLedger`, `OpenerTrackingLedger`, `PersistentWorkspaceManager`) | 12 |
| `Services.Basic` | 6 (`WholeFileWriteService`, `WorkspaceFileEditService`, `GitService`, `ZeroHitEvidence`, `CoreRefactoringService`, `RefactoringSignatureService`) | 12 |
| `Common` (22 files including the declaration) | 22 | 60 |
| `Rendering` | 2 | 3 |
| `Tools.Core` | 1 (`ToolCall`) | 1 |
| `Server.Advanced` | 9 | 18 |
| production total | 45 | 113 |
| test projects (13 projects) | 103 | 689 |

The roadmap says "12 files" below the Services layer; the measure is 11 files (Git 1, Engines 4, Services.Basic 6) with 31 references.
`Search(mode: references)`, which `Verify-PlanAnchors` uses, counts the same type as 707 references with tests and 112 without (it counts fewer sites than
`blastRadius`); Done-when checks use the `Search` figure.

Of the test references, 81 files construct the type (193 `new ToolCallContext(` sites) and 99 files call `ToolCallContext.Set` (373 sites).

Because the lower layers read the whole class, every `Common` hub family that reads it (EditApplication, NotFound, OperationLedger, Lookup,
WorkspaceManagement) cannot move into an `Engines.Core` slice (owner Q4, roadmap Phase 6) until the neutral part is a type of its own.
**This plan is the prerequisite of every hub-move plan** (sizing in "Hub sizing" below).

`CallGuards/` (10 files in `Common`) is the second part: the loop latch names tools (a `ReadTools` array and the refusal text), and
`UnrecoverableBreakerPolicy` reads the MCP SDK by reflection, while the breaker contracts are used by `Engines.Core.Workspace`.

## Original intent

(Owner text; only the owner changes this section. Written from the owner's decisions of 2026-12-20.)

- **Goal:** replace `ToolCallContext` below the tool layer by a neutral ambient `OperationContext` in `Common` that holds the members
  Git, the engines, the services and Common may see, and keep a server-side companion named `ToolCallContext` (it wraps or derives from the
  neutral context) for the delivery members. Split `CallGuards` so the tool-named and SDK-bound parts leave `Common`.
- **Hard requirements (must hold):**
  - the ambient flow semantics do not change (an `AsyncLocal` reference that flows into awaits and `Task.Run` children, mutations visible to
    the caller, `Set` inside an awaited helper does not replace the caller's value);
  - every slice compiles and its tests stay green; wire text, output shape and operation-blob JSON do not change;
  - the tests change by a mechanical rename plus one helper, not by hand edits across 100 files.
- **Rejected earlier (owner):** passing the context explicitly (about 50 chokepoint call sites).
- **Aims:** no tool or wire concept is visible through the neutral context; a ratchet pins what still uses `ToolCallContext`.
- **Non-goals:** the hub moves themselves, the delivery move (6d), AgentLoop placement, exception taxonomy.
- **Parent target state:** roadmap Phase 6 "Done when": nothing at or below `Services.*` uses `ToolCallContext`, and `Common` holds only
  what "Target state" lists. **Interim in this plan:** `ToolCallContext` stays in `Common` (namespace `RoslynSentinel.Common.CallContext`) with its
  delivery members because three `Common` delivery files still read it; slice 6d moves it to `Server.Advanced` with them (see Decision, D5).

## Decision

Owner decisions, recorded verbatim:

- **2026-12-20, Q6 = A** ("neutral ambient context in Common, server-only members in a Server companion; tests change by a mechanical
  rename"): replace `RoslynSentinel.Common/CallContext/ToolCallContext.cs` by a neutral ambient `OperationContext` (default name; the
  implementer may keep a better name if the codebase has a convention) in `Common` holding the lower-layer-visible members, and a
  Server-side companion (keep the name `ToolCallContext` in `Server.Advanced`, wrapping, deriving from or holding the `OperationContext`)
  holding the server-only members. Rejected earlier: passing the context explicitly (about 50 chokepoint call sites). Goal (roadmap Phase 6
  done-when): nothing at or below `Services.*` (and no `Common` type other than the context itself) names a tool or wire concept via
  `ToolCallContext`. Also in this plan: `CallGuards` (10 files, moves to `Server` with a breaker-contract carve-out).
- **2026-12-20, Q9 = design 6a and 6b now** (the rest stay TODO items). 6a is independent and can run in parallel. Slices 0-1 of
  `plan_tool_tests_to_services` gate the later delivery move (6d) only.
- **2026-12-20, 6b.1 = agreed** (owner answer, relayed by the dispatcher): keep `ToolCallId` in the neutral context as `OperationId`, and rename
  `ToolName` to `OperationName`.
- **2026-12-20, 6b.2 = agreed** (owner answer, relayed by the dispatcher): leave the `ToolCallContext` companion in `Common` until the delivery
  move (6d).
- **2026-12-20, D8 / 6b.3 = A** (owner answer, relayed by the dispatcher): "keep most of CallGuards in Common as your plan does; only the circuit
  breaker attribute moves to Tools.Core." Reason: `AgentLoop`, `Tools.Basic` and `Engines.Core.Workspace` use those `CallGuards` pieces from below
  `Server`, so moving them to `Server` would close a project reference cycle. **Accepted deviation from the roadmap's Target state:** two readers
  of wire JSON (`PayloadFailureText`, `LoopLatchRefusal`) and the `toolName` parameters on the breaker interfaces stay in `Common`. The per-file
  table under D8 stands, including its moves of the latch state, its options and the breaker policy to `Server.Advanced`.

- **2026-12-20, 6b.3 confirmed = "keep"** (owner answer, relayed by the dispatcher): under 6b.3 = A the loop-latch state, the latch options and
  the breaker policy still move to `Server.Advanced`, and the breaker attribute to `Tools.Core`.

**Order (2026-12-20, relayed by the dispatcher after the round 2 review; not an owner quote):** slice 6a runs before slice 6b. This narrows
the "can run in parallel" in the Q9 record above: 6b starts after 6a is committed.

Design decisions of this session (implementer defaults unless marked; each is reversible):

- **D1 (2026-12-20) Rename first, then split.** The first code step is one `RenameSymbol` of the type `ToolCallContext` to `OperationContext`
  (148 files, atomic and compile-green, probe P1), then a new derived `ToolCallContext` is added beside it and only the delivery sites (about 8
  production files, 11 test files) are moved to it. This inverts the "add the new type, mark the old one `[Obsolete]`, sweep every caller"
  sequence the dispatch skill suggests, because (a) the sweep tools cannot retarget `ToolCallContext.Current` (a static property read) or
  `new ToolCallContext(...)` at 148 files except by a `ReplaceSnippet` batch per file, (b) the delivery sites are about 20 files and the neutral
  sites about 128, so the rename leaves the smaller set to hand, and (c) no `[Obsolete]` is needed: the delivery members stay on the base type
  until every user reads them through the derived type (Steps 6 and 7), then move down in one edit (Step 8).
- **D2 (2026-12-20) Derive, do not hold.** `ToolCallContext : OperationContext`. One `AsyncLocal` slot (in `OperationContext`), one object per
  call, so reference identity (`EdgeGateLease` compares the holder by reference), `MarkGatePassed` visibility and `Task.Run` flow are the
  same as today. `ToolCallContext.Current` is `OperationContext.Current as ToolCallContext`; `Set` is the inherited base static (probe P5).
- **D3 (2026-12-20) Delivery members.** `Arguments`, `WireShape`, `Response`, `Detach`, `Detached`, `DetachCurrent` and the
  `IDetachedPayloadSource` implementation move to `ToolCallContext` (owner's list). `ToolCallId` is **not** delivery: Git (commit trailers),
  the operation blob writer and `RecordEffect` use it as the call identity, so it stays neutral under the name `OperationId`
  (`AssignToolCallId` becomes `AssignOperationId`, called by the Server echo stage), and `ToolName` becomes `OperationName` (the write-lock
  holder label, the opener ledger, the edit-attribution ledger and `EdgeGateLease` read it). Owner agreed (6b.1). Names stay in the ledger
  vocabulary ("operation" already names the operation blob, the scoped operation ledger and `OperationBlobWriter`). **The persisted names do
  not change**: `EditEffect.ToolCallId`/`ToolName` record fields and the operation-blob JSON key `toolCallId` are disk and wire formats;
  probe P2 showed neither rename touches `EditEffect.cs`.
- **D4 (2026-12-20) Changed files become a neutral fact that the marshaller delivers.** `ValidateAndApplyHelper.DetachChangedFiles` (and the read
  in `AppliedChangeSummary.NotEchoedHint`) are the only lower-layer uses of `Detach`/`Detached`. They move to a neutral typed list on
  `OperationContext`: `IReadOnlyList<ChangedFile> ChangedFiles` and `RecordChangedFiles(...)` (appends across batches under a lock, like today's
  list). The result marshaller reads that list from `OperationContext.Current` and adds the `("changedFiles", rows)` entry itself, after the
  result-level and explicit context entries, so the wire result is byte-identical. Delivery therefore does **not** depend on the derived type:
  the hint's condition and the delivery read the same field, and rows recorded on any context cannot be dropped while the hint points at
  `largeResult`. Today's duplicate failure is kept in both orders: `Detach("changedFiles", ...)` after a recorded batch throws
  `ArgumentException`, and `RecordChangedFiles` after an explicit detach of that name throws it too (today the second order appends when the
  payload is a `List<ChangedFile>`; no production code detaches that name explicitly, the only production `Detach` call is the helper). The
  method `DetachChangedFiles` is renamed `RecordChangedFiles`. The generic `ToolCallContext.Detach(name, payload)` stays server-only.
  The payload name moves from `ValidateAndApplyHelper.ChangedFilesPayloadName` to `ChangedFile.PayloadName`
  (`Common/Data/ChangedFile.cs`): the context and the marshaller read it, and the `EditApplication` hub later moves to `Engines.Core`, which
  `Common` cannot reference.
- **D5 (2026-12-20) The companion physically moves in 6d, not here.** Three `Common` files still read the delivery members and are
  themselves delivery files scheduled for `Server.Advanced` by the type-home table (`WirePaths` reads `WireShape`, `EnvelopeWire` writes
  `Response`, `ToolResultMarshaller` reads `Detached`). So this plan lands the split inside `Common` (derived class in
  `RoslynSentinel.Common.CallContext`, pinned by a ratchet) and slice 6d does one `MoveFile` of `ToolCallContext.cs` to `Server.Advanced`
  together with those three files. Owner agreed (6b.2).
- **D6 (2026-12-20) `Arguments` stays server-only.** `Rendering` (below `Server.Advanced`) reads it in 3 places today through the `Common`
  type; after 6d it cannot see the `Server.Advanced` type. That is a 6d decision (Risks, item 2); nothing in this plan blocks either answer.
- **D7 (2026-12-20) Namespace and file.** `OperationContext` keeps the namespace `RoslynSentinel.Common.CallContext` (112 production files
  import it for `ToolCallReason` and others; a namespace change would touch all of them for no gain). `RenameSymbol` renames the file to
  `OperationContext.cs` (`fileRenamed`, probe P1).
- **D8 (2026-12-20) CallGuards, per file. Owner agreed (6b.3 = A).** This differs from the line recorded under Q6
  ("moves to `Server` with a breaker-contract carve-out"): more than the breaker contracts stays below `Server`. Counts measured 2026-12-20;
  "users" are distinct files.

  | File | Types | Tool or SDK link | Users | Decision |
  | --- | --- | --- | --- | --- |
  | `ICircuitBreaker.cs` | `ICircuitBreaker`, `IManualCircuitBreaker`, `ManualCircuitBreakerExtensions`, `IAutomaticCircuitBreaker`, `IUnrecoverableBreaker` | a parameter named `toolName` on `Trip` | 21 (Engines.Core.Workspace implements them, Server stages read them) | stays in `Common` (breaker contract); the parameter keeps its name, with a `// TODO:` |
  | `IRateLimiter.cs` | `IRateLimiter` | parameter `toolName` | in the 10 users of the next row | stays; same `// TODO:` |
  | `WorkspaceBreakers.cs` | record `WorkspaceBreakers` | none | 10 (with `IRateLimiter`) | stays |
  | `HaltInfo.cs`, `HaltHint.cs`, `BreakerStatusReport.cs` | halt facts and status DTO | typed facts (`HaltHintKey`) | 22 (Engines, Services.Advanced, Rendering, Server) | stay (typed facts, no tool name) |
  | `PayloadFailureText.cs` | reader of a failure payload | reads wire keys | `AgentLoop`, `Server.Advanced` (`LoopLatchFilter`), tests | stays; moves with the envelope and client-wire work (6d), not part of this plan |
  | `ToolLoopLatch.cs` | `LoopLatchAgentState`, `ToolLoopLatch` (state) and its static refusal readers (`RefusalMarker`, `IsRefusalBody`, `RefusalMessage`) | `ReadTools` array and tool names in the refusal text (5 places); the static readers are used by `AgentLoop` (`ModelAgentRunner`) | state: 4 Server files; readers: AgentLoop, Harness tests | split: the static refusal contract becomes `LoopLatchRefusal` (new, stays in `Common/CallGuards`, no tool name, reads the refusal's wire JSON); `ToolLoopLatch` and `LoopLatchAgentState` move to `Server.Advanced` |
  | `LoopLatchOptions.cs` | `LoopLatchOptions` | startup flag | Server (3 files), AgentLoop (`IgnoredRefusalLimit`, 2 files) | `IgnoredRefusalLimit` moves to `LoopLatchRefusal`; the rest moves to `Server.Advanced` |
  | `UnrecoverableBreakerAttribute.cs` | `UnrecoverableBreakerAccess`, `UnrecoverableBreakerAttribute`, `UnrecoverableBreakerPolicy` | the Policy reflects over `McpServerToolType`/`McpServerTool` (MCP SDK) | attribute applied in `Tools.Basic` (4 files) and `Server.Advanced` (3 files); Policy used by `BreakerFilters` and one golden test | split: attribute and enum to `Tools.Core/CallGuards` (visible to `Tools.*` and `Server`, no SDK use); the Policy to `Server.Advanced` |
| `BatchResultSummary.cs`, `AsyncifyPhaseBreakdown.cs`, `AsyncifyPhaseCount.cs`, `FailureDetail.cs`, `FailureSummary.cs` (arrive with plan 6a Step 13, from `Common/Migration/BatchTypes.cs`; row added after 6b.3, implementer default) | batch failure data records and the static `FailureSummary` helper | none (no tool name, no SDK use) | `ICircuitBreaker.CheckBreaker` returns `BatchResultSummary`; also `Engines.Core.Workspace`, `Engines.BuildTest`, `Services.Advanced`, `Tools.Advanced`, tests | stay in `Common/CallGuards` |

  **Reason:** consumers of these pieces sit below `Server`, so a `Server` home would close a project cycle. `AgentLoop` references only
  `Common` and is itself referenced by `Services.Advanced`, which `Server.Advanced` reaches through `Tools.Advanced`; `Tools.Basic`, which
  applies the attribute, is referenced by `Server.Advanced`; `Engines.Core.Workspace` implements the breaker contracts.
  **Cost of the move-to-`Server` alternative:** `AgentLoop` would need its own copy of the refusal marker, the refusal body shape and the
  failure-text reader (two wordings that can drift and silently stop the harness's latch detection), or the sub-agent dependency would have to
  be inverted first (roadmap "AgentLoop placement", not designed); the attribute could not move at all, so the allowed-tool set would become a
  name list in `Server`, away from the tools it marks.
  **What this leaves in `Common` against the roadmap's Target state:** two readers of wire JSON (`PayloadFailureText`, `LoopLatchRefusal`)
  until the client wire reader exists, and `toolName` parameters on `IUnrecoverableBreaker.Trip` and `IRateLimiter.CheckRateLimit`.

- **D9 (2026-12-20) A ratchet pins the end state.** `ToolCallContextReferenceRatchetTests` (new, `Tests.Ratchets`, the `EnvelopeReferenceRatchetTests`
  shape) counts the identifier `ToolCallContext` per production file in `Common`, `Git`, `Engines.*`, `Services.*` and `Tools.*` (not
  `Rendering`, not `Server.*`). The scanned name is a **string literal**, not `nameof`: Step 2 renames the type and a `nameof` would follow it.
  It is added first (Step 1) so no new user appears while the migration runs; its baseline `docs/known-tool-call-context-references.txt` is
  generated once there and regenerated only in Step 12, never in between (after Step 2 most rows show a decrease; regenerating then would drop
  rows that the Step 7 sites need back).
- **D10 (2026-12-20) Test helper, not a test sweep.** `OperationContextScope` (new, `Tests.Support.Basic`, which every unit-test project sees and
  which references no NUnit) sets a context and restores the previous one on `Dispose`. The 99 existing test files get only the mechanical
  rename of Step 2 plus the delivery-site retarget of Steps 5b and 6; adopting the helper in them is not part of this plan (`// TODO:` in the
  helper).
- **D11 (2026-12-20) Tool routes are probed at design time** (below), so no probe step remains in the run.
- **D12 (2026-12-20) One production setter, pinned.** `AgentIdentityCapture` is the only production caller of `Set` and, from Step 4, constructs
  a `ToolCallContext`. A test added in Step 9 pins that: a plain `OperationContext` set in production would silently lose `Response` (and use the
  startup `WireShape`, and render retry calls without arguments).
- **2026-12-20, Readiness (plan-design): independent review clean at 94b7f5eb6.**

### Probe records (2026-12-20, run by the plan author)

Setup: a private playbook server (newest committed build, `10ec86d5`) on a throwaway `git worktree` under the scratch root, branch
`probe/op-ctx-plan`; the shared server's loaded solution was never switched. Each route was applied for real and the worktree built with
`Build(level: fullBuild)`; worktree and branch were removed afterwards. A first attempt whose solution was loaded before the first build
(no restore) refused P3 and P4 with unresolved package references; after build plus `LoadSolution(forceReload: true)` they passed.

| Probe | Route | Result |
| --- | --- | --- |
| P1 | `RenameSymbol(docCommentId: "T:...ToolCallContext", projectName: "RoslynSentinel.Common", newName: "OperationContext")`, dry run then apply | works; 148 files; `fileRenamed` to `OperationContext.cs`; residual mentions 37 comment, 1 string, 186 non-source. `docCommentId` without `projectName` is refused |
| P2 | `RenameSymbol` of `ToolName` (12 files), `ToolCallId` (7), `AssignToolCallId` (22), the constructor parameter `toolName` by snippet route (1) | works; `EditEffect.cs` untouched |
| P3 | `MoveMember` of the three static refusal readers to a new static class (`createStaticTarget: true`, dry run then apply; 7 files), then `IgnoredRefusalLimit` into it (4 files) | works; the new file keeps an unused `using Microsoft.Extensions.Logging;` |
| P4 | `MoveType` x2 (`ownFile`); `MoveFile(namespaceHandling: update)` of the policy to `Server.Advanced` (with `UnrecoverableBreakerPolicyTests`), then of attribute and enum to `Tools.Core` (11 files, including `ArchitectureDocGenerator.cs`); of `ToolLoopLatch.cs`/`LoopLatchOptions.cs` to `Server.Advanced` (4 files) | works **in that order**; moving the attribute while the policy is still in `Common` is refused (project cycle); the moved attribute file keeps `using ModelContextProtocol.Server;` |
| P5 | unseal, `CreateFile` of the derived class with `public static new ToolCallContext? Current => OperationContext.Current as ToolCallContext;`, `ToolCallContext.Set(new ToolCallContext(` in `AgentIdentityCapture` | works; build 0 errors |

Final state of the probe tree: 0 errors, 103 warnings (the same count as before the changes).

## Target shape

Neutral type, `RoslynSentinel.Common/CallContext/OperationContext.cs` (the renamed file; members as they are today except the renames and
the additions marked):

```csharp
public class OperationContext          // unsealed in Step 4
{
    public OperationContext(string? agentId, string? agentType, string operationName, string? reason, long startSeq);
    public static OperationContext? Current { get; }                 // the one AsyncLocal slot
    public static void Set(OperationContext? context);
    public string? AgentId { get; }  public string? AgentType { get; }  public string OperationName { get; }   // was ToolName
    public string? Reason { get; }   public long StartSeq { get; }     public string? OperationId { get; private set; } // was ToolCallId
    public void AssignOperationId(string operationId);                                                            // was AssignToolCallId
    public string? SessionId { get; init; }  public string? TargetFilePath { get; init; }  public string? MissingTerm { get; init; }
    public string? QueriedType { get; init; }  public string? SolutionRoot { get; init; }  public bool? WorkspaceCurrent { get; init; }
    public EditEffectIndex? EditEffects { get; init; }  public Func<Solution?>? CurrentSolution { get; init; }
    public bool GatePassed { get; }  public IReadOnlyCollection<FilePathWrapper>? GateRemovePaths { get; }  public void MarkGatePassed(...);
    public DateTime? LastWriteUtc { get; }  public void MarkWritten(DateTime utc);
    public string? MissingTargetKind { get; }  public void RecordMissingTarget(string? kind);  public bool HasEditEffectFact { get; set; }
    public void RecordEffect(...);  TakePendingEffects();  CommitPendingEffects(EditEffectIndex);  StampCommittedEffects(string);
    public IReadOnlyList<ChangedFile> ChangedFiles { get; }                                  // new (D4)
    public virtual void RecordChangedFiles(IReadOnlyCollection<ChangedFile> files);          // new (D4), appends under a lock
}
```

Server companion (lands as a derived class in `Common/CallContext/ToolCallContext.cs` now, moves to `Server.Advanced` in 6d):

```csharp
public sealed class ToolCallContext : OperationContext, IDetachedPayloadSource
{
    public ToolCallContext(string? agentId, string? agentType, string operationName, string? reason, long startSeq) : base(...);
    public static new ToolCallContext? Current { get; }                  // OperationContext.Current as ToolCallContext
    public IReadOnlyDictionary<string, JsonElement>? Arguments { get; init; }
    public WireShapeKind? WireShape { get; init; }
    public IErrorItemsEnvelope? Response { get; set; }
    public IReadOnlyList<(string Name, object Payload)> Detached { get; }   // explicit detaches only
    public void Detach(string name, object payload);                        // also refuses "changedFiles" once ChangedFiles is non-empty
    public override void RecordChangedFiles(IReadOnlyCollection<ChangedFile> files);  // refuses after an explicit "changedFiles" detach
    public static void DetachCurrent(string name, object payload);
}
```

**How the context is set.** At the chokepoint, `AgentIdentityCapture.Enter` (Server, the one production `Set` call, plus `Set(null)` in its catch) builds
`new ToolCallContext(...) { Arguments, SessionId, TargetFilePath, MissingTerm, QueriedType, SolutionRoot, EditEffects, CurrentSolution, WorkspaceCurrent,
WireShape }` and calls `Set(...)`; the echo stage calls `AssignOperationId` on `OperationContext.Current`. Lower layers read
`OperationContext.Current`; only `Rendering` and `Server` (and, until 6d, three `Common` delivery files) read `ToolCallContext.Current`.
**In tests**, after the Step 2 rename, a test builds `new OperationContext(agentId, null, "ReadFile", null, 0) { ... }` and calls
`OperationContext.Set` (the same lines as today with the type renamed); a test of delivery behaviour (the 11 files of Step 6) builds a
`ToolCallContext`; new tests use `OperationContextScope.Begin(...)` from `Tests.Support.Basic`.

## Hub sizing (input for the later hub plans)

Measured 2026-12-20. "Users" are `Common` files that name `ToolCallContext`. After Step 5b every hub user reads only neutral members; none
reads a delivery member, so each hub plan can move its files once this plan's Step 8 has landed.

| Hub (folder in `Common`) | Files | Users | The users and the neutral members they read |
| --- | --- | --- | --- |
| EditApplication | 24 | 4 | `AppliedChangeSummary` (`ChangedFiles`), `ValidateAndApplyHelper` (`RecordChangedFiles`), `ValidateAndApplyService` (`MarkGatePassed`), `WriteRefusal` (`SessionId`, `SolutionRoot`) |
| NotFound | 20 | 5 | `FileNotFoundMessage` (`SolutionRoot`, `WorkspaceCurrent`), `NotFoundEvidence` (`HasEditEffectFact`, `EditEffects`), `NotFoundMemberInventory`, `SpeculativeAdvice` (`TargetFilePath`, `HasEditEffectFact`), `SymbolNotFoundDetail` (`WorkspaceCurrent`) |
| OperationLedger | 19 | 5 | `EditAttributionFindings` (`AgentId`, `SessionId`), `EditAttributionLedger` (the context as a parameter), `EditEffect` (doc cref only), `EditEffectEvidence` (`TargetFilePath`), `OperationBlobWriter` (applier identity, `LastWriteUtc`, `StampCommittedEffects`, `OperationId`) |
| Lookup | 11 | 1 | `DocumentLookup` (`RecordMissingTarget`, `SolutionRoot`) |
| WorkspaceManagement | 18 | 1 | `EdgeGateLease` (`OperationName`, holder identity by reference) |
| Snippets | 18 | 0 | none |
| LineEndings | 9 | 0 | none |
| seven hubs | 119 | 16 | |
| outside the hubs | | 6 | `Envelope/EnvelopeWire`, `Envelope/WirePaths` (delivery, 6d), root `ToolErrorDetail` (`RecordMissingTarget`), root `ToolResultMarshaller` (delivery, 6d), root `DetachedPayloads` (doc cref only), `CallContext/ToolCallContext.cs` (the declaration) |

The roadmap's "about 122 hub files" is 119 by folder count (the remaining 3 are in other families).

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Common.CallContext.ToolCallContext` | exists; public |
| path | `RoslynSentinel.Common/CallContext/ToolCallContext.cs` | exists |
| path | `RoslynSentinel.Common/CallContext/OperationContext.cs` | absent (new, written by the Step 2 rename) |
| path | `RoslynSentinel.Common/CallGuards/LoopLatchRefusal.cs` | absent (new) |
| path | `RoslynSentinel.Server.Advanced/ToolLoopLatch.cs` | absent (new home) |
| path | `RoslynSentinel.Server.Advanced/LoopLatchOptions.cs` | absent (new home) |
| path | `RoslynSentinel.Server.Advanced/UnrecoverableBreakerPolicy.cs` | absent (new home) |
| path | `RoslynSentinel.Tools.Core/CallGuards/UnrecoverableBreakerAttribute.cs` | absent (new home) |
| path | `RoslynSentinel.Tests.Support.Basic/OperationContextScope.cs` | absent (new) |
| path | `RoslynSentinel.Tests.Ratchets/ToolCallContextReferenceRatchetTests.cs` | absent (new) |
| path | `RoslynSentinel.Tests.Common/OperationContextShapeTests.cs` | absent (new) |
| path | `RoslynSentinel.Tests.Server/ToolCallContextDetachedTests.cs` | absent (new) |
| path | `docs/known-tool-call-context-references.txt` | absent (new, generated); not git-ignored |
| symbol | `M:RoslynSentinel.Common.CallContext.ToolCallContext.#ctor(System.String,System.String,System.String,System.String,System.Int64)` | exists; public |
| symbol | `P:RoslynSentinel.Common.CallContext.ToolCallContext.ToolName` | exists; public |
| symbol | `P:RoslynSentinel.Common.CallContext.ToolCallContext.ToolCallId` | exists; public |
| symbol | `M:RoslynSentinel.Common.CallContext.ToolCallContext.AssignToolCallId(System.String)` | exists; public |
| symbol | `P:RoslynSentinel.Common.CallContext.ToolCallContext.Arguments` | exists; public |
| symbol | `P:RoslynSentinel.Common.CallContext.ToolCallContext.WireShape` | exists; public |
| symbol | `P:RoslynSentinel.Common.CallContext.ToolCallContext.Response` | exists; public |
| symbol | `P:RoslynSentinel.Common.CallContext.ToolCallContext.Detached` | exists; public |
| symbol | `M:RoslynSentinel.Common.CallContext.ToolCallContext.Detach(System.String,System.Object)` | exists; public |
| symbol | `M:RoslynSentinel.Common.CallContext.ToolCallContext.DetachCurrent(System.String,System.Object)` | exists; public |
| type | `RoslynSentinel.Common.Data.ChangedFile` | exists; public |
| symbol | `M:RoslynSentinel.Common.EditApplication.ValidateAndApplyHelper.DetachChangedFiles(System.Collections.Generic.IReadOnlyDictionary{RoslynSentinel.Common.Paths.FilePathWrapper,System.String})` | exists; public |
| type | `RoslynSentinel.Common.Envelope.WirePaths` | exists; public |
| type | `RoslynSentinel.Common.Envelope.EnvelopeWire` | exists; public |
| type | `RoslynSentinel.Server.Advanced.AgentIdentityCapture` | exists; public |
| type | `RoslynSentinel.Common.CallGuards.ToolLoopLatch` | exists; public |
| type | `RoslynSentinel.Common.CallGuards.LoopLatchAgentState` | exists; public |
| type | `RoslynSentinel.Common.CallGuards.LoopLatchOptions` | exists; public |
| type | `RoslynSentinel.Common.CallGuards.UnrecoverableBreakerAttribute` | exists; public |
| type | `RoslynSentinel.Common.CallGuards.UnrecoverableBreakerAccess` | exists; public |
| type | `RoslynSentinel.Common.CallGuards.UnrecoverableBreakerPolicy` | exists; public |
| type | `RoslynSentinel.Common.CallGuards.IUnrecoverableBreaker` | exists; public |
| type | `RoslynSentinel.Common.CallGuards.IRateLimiter` | exists; public |
| type | `RoslynSentinel.Tests.Common.ToolCallContextTests` | exists |
| type | `RoslynSentinel.Tests.Common.ToolCallContextEffectsTests` | exists |
| type | `RoslynSentinel.Tests.Ratchets.EnvelopeReferenceRatchetTests` | exists |
| type | `RoslynSentinel.Tests.Ratchets.SourceCountBaseline` | exists |
| refs | `T:RoslynSentinel.Common.CallContext.ToolCallContext` | 112 |
| refs | `T:RoslynSentinel.Common.CallContext.ToolCallContext` | 707 tests |
| refs | `P:RoslynSentinel.Common.CallContext.ToolCallContext.ToolName` | 11 |
| refs | `P:RoslynSentinel.Common.CallContext.ToolCallContext.ToolCallId` | 9 |
| refs | `M:RoslynSentinel.Common.CallContext.ToolCallContext.AssignToolCallId(System.String)` | 30 tests |
| refs | `P:RoslynSentinel.Common.CallContext.ToolCallContext.Arguments` | 12 tests |
| refs | `P:RoslynSentinel.Common.CallContext.ToolCallContext.Response` | 16 tests |
| refs | `T:RoslynSentinel.Common.CallGuards.ToolLoopLatch` | 47 tests |
| refs | `T:RoslynSentinel.Common.CallGuards.LoopLatchOptions` | 37 tests |
| tool | `RenameSymbol.dryRun` | parameter exists |
| tool | `RenameSymbol.projectName` | parameter exists |
| tool | `MoveMember.createStaticTarget` | parameter exists |
| tool | `MoveFile.namespaceHandling` | parameter exists |
| tool | `MoveFile.addProjectReferences` | parameter exists |
| tool | `MoveType.destination` | parameter exists |
| tool | `ReplaceSnippet.batchEdits` | parameter exists |
| snippet | `RoslynSentinel.Common/CallContext/ToolCallContext.cs`: `public sealed class ToolCallContext : IDetachedPayloadSource` | 1 match |
| snippet | `RoslynSentinel.Common/Envelope/WirePaths.cs`: `public static WireShapeKind Current => ToolCallContext.Current?.WireShape ?? WireShapeOptions.Selected;` | 1 match |
| snippet | `RoslynSentinel.Common/EditApplication/AppliedChangeSummary.cs`: `if (ToolCallContext.Current?.Detached.Any(detached => detached.Name == ValidateAndApplyHelper.ChangedFilesPayloadName) == true)` | 1 match |
| snippet | `RoslynSentinel.Common/DetachedPayloads.cs`: `<see cref="ToolCallContext.Detach"/>` | 1 match |
| snippet | `RoslynSentinel.Common/ToolResultMarshaller.cs`: `<see cref="ToolCallContext.Detach"/>` | 1 match |
| snippet | `docs/known-long-message-pins.txt`: `ToolCallContextTests.cs` | 1 match |
| snippet | `RoslynSentinel.Common/CallGuards/UnrecoverableBreakerAttribute.cs`: `public static class UnrecoverableBreakerPolicy` | 1 match |
| snippet | `RoslynSentinel.Common/CallGuards/ToolLoopLatch.cs`: `private static readonly string[] ReadTools = ["ReadFile", "GetFileOutline", "GetMethodSource", "Search"];` | 1 match |
| slice | Step 3a: 12 files, 2 operations, 17 call sites, 6 projects | within tier S3 |
| slice | Step 3b: 28 files, 2 operations, 39 call sites, 11 projects | within tier S3 |
| slice | Step 4: 3 files, 4 edits | within tier D1 |
| slice | Step 5a: 3 files, 5 edits | within tier D1 |
| slice | Step 6: 11 files, 1 operations, 43 call sites, 1 projects | within tier S2 |
| slice | Step 7: 8 files, 1 operations, 11 call sites, 3 projects | within tier S2 |
| slice | Step 10a: 9 files, 2 operations, 30 call sites, 4 projects | within tier S3 |
| probe | `RenameSymbol` of the type (Step 2) | probe record: P1 (works) |
| probe | `RenameSymbol` of members and a parameter on the context (Steps 3a, 3b) | probe record: P2 (works) |
| probe | `MoveMember` static members to a new static class with call sites in other projects (Step 10a) | probe record: P3 (works) |
| probe | `MoveType` then cross-project `MoveFile` (Steps 10b, 11) | probe record: P4 (works, policy before attribute) |
| probe | derived class with a `new static Current` and the inherited `Set` (Step 4) | probe record: P5 (works) |
| number | `(Get-ChildItem RoslynSentinel.Common/CallGuards/* -Include *.cs -Exclude BatchResultSummary.cs,AsyncifyPhaseBreakdown.cs,AsyncifyPhaseCount.cs,FailureDetail.cs,FailureSummary.cs).Count` | 10 |
| number | `(Get-ChildItem RoslynSentinel.Common/CallContext -Filter *.cs).Count` | 4 |
| number | `(Get-ChildItem RoslynSentinel.Common/EditApplication -Recurse -Filter *.cs).Count` | 24 |
| number | `(Get-ChildItem RoslynSentinel.Common/NotFound -Recurse -Filter *.cs).Count` | 20 |
| number | `(Get-ChildItem RoslynSentinel.Common/OperationLedger -Recurse -Filter *.cs).Count` | 19 |
| number | `(Get-ChildItem RoslynSentinel.Common/Snippets -Recurse -Filter *.cs).Count` | 18 |
| number | `(Get-ChildItem RoslynSentinel.Common/Lookup -Recurse -Filter *.cs).Count` | 11 |
| number | `(Get-ChildItem RoslynSentinel.Common/WorkspaceManagement -Recurse -Filter *.cs).Count` | 18 |
| number | `(Get-ChildItem RoslynSentinel.Common/LineEndings -Recurse -Filter *.cs).Count` | 9 |

## Execution rules

Run mode: **Batched**, one orchestrator, one batch at a time. Reasons: 16 steps across 20 production and test projects, relocation routes
(`MoveFile` across projects) that need supervision, and ratchets that must stay green between slices. Two lanes at most; the dispatcher
builds once at a time (no two `Build`/`RunTest` calls at once).

- **Baseline pin.** Design-time code HEAD is `10ec86d57` (later commits are docs only). A run pins the commit it starts from; "baseline 0
  failures" is judged against that commit.
- **Fresh worktree.** A run in a new worktree builds once and then calls `LoadSolution(forceReload: true)` before the first rename or move
  (probe records: without restored packages, `MoveMember` and `MoveFile` refuse).
- **Slice order.** Steps 1 to 9 are the context line and run in the listed order. Each step's own test filter is green when the step ends.
  Steps 10a, 10b and 11 (CallGuards) are independent of the context line: they pair with a context step that touches disjoint files (10a with 3b,
  10b with 8, 11 with 6).
- **Ratchet baseline.** Generated in Step 1, regenerated only in Step 12 (D9). A "decrease" warning in between is expected; any "growth" failure
  is a defect in the slice.
- **Overlap.**
  - `plan_pwm_p3_workspace_kernel_and_lock_api.md` (not in progress) rewrites `PersistentWorkspaceManager.cs` (9 context references):
    file overlap only, so do not run both at once.
  - [plan_common_phase6a_independent_moves.md](plan_common_phase6a_independent_moves.md) is IMPLEMENTED (2026-12-21,
    0f85758a7..f18b7b910). Its Step 15 added five files to `Common/CallGuards/` (15 now; the Anchors count excludes those five, so it
    stays 10) and its moves updated `using` lines in files this plan also edits. Re-run `Verify-PlanAnchors` and update any CHANGED row
    before the first dispatch.
  - `plan_tool_tests_to_services.md` (DRAFT) moves and rewrites test files in `Tests.Tools.Basic`, `Tests.Services.Basic` and others. `RenameSymbol`
    and `MoveFile` resolve by symbol, so a moved test file is renamed wherever it sits; Steps 5b and 6 name test files by class, re-resolved at
    dispatch. The two must not run in the same batch window on the same test files.
  - `plan_services_core_tools_core_navigation.md` (DRAFT) moves services and tools into `Services.Core`/`Tools.Core`; Step 11 adds one
    folder (`Tools.Core/CallGuards/`). Disjoint files.
  - No peer session holds these files (design-time `Git(status)`: only docs are dirty). The dispatcher re-checks before each dispatch.
- **Test runs** (dispatcher, never an implementer): per slice, the step's filter with `-WithRatchets`
  (`reference_autonomous_run_conventions.md`, "Which tests to run"); per batch and at close, `suite: fast` for `Tests.Common`, `Tests.Server`,
  `Tests.Ratchets`, `Tests.Services.Basic`, `Tests.Engines.Basic`, `Tests.Git`, `Tests.Tools.Basic`, `Tests.Harness`. No tool signature,
  description or error text changes, so the schema-budget and golden-surface runs are not needed; the 72 wire goldens (`WireGoldenTests`) run in
  the steps that name them because they prove the response bytes did not change. No solution-wide unfiltered run.
- **Layering check.** `scripts/build.ps1 -Flavor Solution` at Steps 11 and 13 (Basic and Advanced never reference each other).
- **Wire, text, golden and behaviour changes:** none on the wire. One in-process behaviour change (D4): `RecordChangedFiles` after an explicit
  `Detach("changedFiles")` throws where today it appends; no production caller does that. Operation-blob JSON keys unchanged.
- **Lane tools.** Every route below is listed in `McpToolSearch(mode: showList)` as active (checked 2026-12-20 for `RenameSymbol`, `MoveMember`,
  `MoveType`, `MoveFile`, `ChangeSignature`, `SemanticFindReplace`); `ReplaceSnippet`/`Member`/`UsingDirective`/`CreateFile` are basics.
  `ApplyDiff`, `Declaration` and `ParameterEdit` are not used.

Sizing (counts measured 2026-12-20, file counts from the probes; the dispatcher re-measures with `InspectSymbol(aspect: blastRadius)` at dispatch):

| Step | Files | Edits or operations | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 2 new | 1 test class, 1 baseline | - | 1 | - | test-writer |
| 2 | 148 | 1 operation | 802 | 21 | over S3 (500 sites, 14 projects) | implementer-senior |
| 3a | 12 | 2 operations | 17 | 6 | S3 | implementer-sweep |
| 3b | 28 | 2 operations | 39 | 11 | S3 | implementer-sweep |
| 4 | 3 | 4 edits | - | 2 | D1 | implementer |
| 5a | 3 | 5 edits | - | 1 | D1 | implementer |
| 5b | 10 | 1 rename plus different edits per file | about 25 | 4 | over D1 (3 files); not one repeated operation | implementer-senior |
| 6 | 11 | 1 repeated operation | 43 | 1 | S2 | implementer-sweep |
| 7 | 8 | 1 repeated operation | 11 | 3 | S2 | implementer-sweep |
| 8 | 4 | 1 batch | - | 1 | over D1 (3 files) | implementer-senior |
| 9 | 9 (3 new, 2 renamed, 4 edited) | 11 tests | - | 4 | - | test-writer |
| 10a | 9 | 2 operations | 30 | 4 | S3 | implementer-sweep |
| 10b | 5 | 1 operation (2 moves), 1 baseline row | 6 | 3 | - (cross-project relocation) | implementer-senior |
| 11 | 16 | 4 moves plus usings and TODOs | 12 | 5 | - (cross-project relocation) | implementer-senior |
| 12 | 3 docs, 1 baseline | docs edits | - | - | - | main session (Edit/Write on Markdown) |

Tier numbers are read from `.claude/implementer-tiers.json` (D1 = depth tier 1: 3 files, 15 edits; S2 and S3 = sweep tiers with 2 operations).

## Steps

(Step 0, the tool probes, was run at design time; see "Probe records".)

### Step 1 - Ratchet that pins the users of `ToolCallContext` (test first)
- Files: `RoslynSentinel.Tests.Ratchets/ToolCallContextReferenceRatchetTests.cs` (new), `docs/known-tool-call-context-references.txt` (new, generated).
- Depends on: none.
- Effect: text-neutral.
- Change: `ToolCallContextReferenceRatchetTests` in the shape of `EnvelopeReferenceRatchetTests`: `[TestFixture]` with `[Category("Ratchet")]`; counts
  identifier tokens named by the string constant `"ToolCallContext"` (**not** `nameof`, which Step 2 would rename) per production file name
  (`SourceCountBaseline.Tally`), over the project directories `RoslynSentinel.Common`, `RoslynSentinel.Git`, `RoslynSentinel.Engines.*`,
  `RoslynSentinel.Services.*`, `RoslynSentinel.Tools.*` (`IncludeProject`); `Rendering` and `Server.*` are not scanned. Tests:
  `ToolCallContextReferences_NeverExceedTheBaseline` (calls `SourceCountBaseline.Verify` with `HeaderLines` and a `FailureAdvice` that says "read
  OperationContext; ToolCallContext is the server companion"), `Scanner_CountsATypeUse`, `Scanner_IgnoresDocCrefsCommentsAndStringLiterals`.
  Generate the baseline once with `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1` (RunTest `environment`), then rerun plain. The HEAD baseline
  is expected to list 34 production files (the 45 users minus 2 in `Rendering` and 9 in `Server.Advanced`); the scan's own count is authoritative.
- Done when: `Build` 0 errors; `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Ratchets, filter: FullyQualifiedName~ToolCallContextReferenceRatchetTests)` passes (3 tests).
- Defaults: baseline format is the helper's (`<File.cs> | <count>`); no new env var.
- Effort: S. Lane: test-writer.
- Done: c75ec765b (baseline 32 files, 71 references).

### Step 2 - Rename the type `ToolCallContext` to `OperationContext`
- Files: the 148 files the rename reports; the declaration file becomes `RoslynSentinel.Common/CallContext/OperationContext.cs` (`fileRenamed`).
- Depends on: Step 1.
- Effect: text-neutral (identifier only).
- Change: one `RenameSymbol(docCommentId: "T:RoslynSentinel.Common.CallContext.ToolCallContext", projectName: "RoslynSentinel.Common", newName: "OperationContext")`,
  first with `dryRun: true`, then for real. The tool updates doc crefs, so no `using` changes are needed (the namespace is kept, D7). The delivery
  members stay inside this class until Step 8.
- Done when: `Build` 0 errors; `Search(mode: symbol, query: ToolCallContext)` finds no type declaration; `Search(mode: references, includeTests: true)` on
  `T:RoslynSentinel.Common.CallContext.OperationContext` reports within 5 of the 707 it reported for the old name. Dispatcher tests: `Tests.Common`
  filter `FullyQualifiedName~ToolCallContext|FullyQualifiedName~EditAttribution|FullyQualifiedName~EditEffect`, `Tests.Server` filter
  `FullyQualifiedName~AgentIdentity|FullyQualifiedName~WireGolden`, `-WithRatchets` (the new ratchet passes with a decrease warning).
- Defaults: `residualMentions` (comments and strings that still say "ToolCallContext") are left as they are, except where a later step of this plan
  edits the file; the count is reported. The test classes keep their names until Step 9. The ratchet baseline is not regenerated (D9).
- Effort: M. Lane: implementer-senior (802 sites in 21 projects is over S3; one tool call).
- Done: af84714b5 (148 files; 707 references before and after).

### Step 3a - Rename `ToolName` to `OperationName`
- Files: `OperationContext.cs`, `RoslynSentinel.Common/OperationLedger/EditAttributionLedger.cs`, `RoslynSentinel.Common/ToolResultMarshaller.cs`,
  `RoslynSentinel.Common/WorkspaceManagement/EdgeGateLease.cs`, `RoslynSentinel.Engines.Core.Workspace/OpenerTrackingLedger.cs`,
  `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`, `RoslynSentinel.Rendering/CandidateRowRendering.cs`,
  `RoslynSentinel.Rendering/RenderingResultMarshaller.cs`, `RoslynSentinel.Tools.Core/ToolCall.cs`, `RoslynSentinel.Tests.Common/ToolCallContextTests.cs`,
  `RoslynSentinel.Tests.Server/AgentIdentityFilterTests.cs`, `RoslynSentinel.Tests.Server/TasksResponseSlotTests.cs`.
- Depends on: Step 2.
- Effect: text-neutral.
- Change: two `RenameSymbol` calls: the property (`docCommentId: "P:...OperationContext.ToolName"`, `projectName: "RoslynSentinel.Common"`, new name
  `OperationName`), then the constructor parameter by snippet route (`filePath`, `contextSnippet` = the constructor line, `symbolName: "toolName"`,
  `newName: "operationName"`; no named-argument callers).
- Done when: `Build` 0 errors; `Search(mode: references)` of `P:...OperationContext.OperationName` reports 11 production references; `EditEffect`'s
  `ToolName` record field still exists. Dispatcher tests: `Tests.Common` `FullyQualifiedName~ToolCallContext|FullyQualifiedName~EditAttribution`,
  `Tests.Server` `FullyQualifiedName~AgentIdentityFilter|FullyQualifiedName~TasksResponseSlot`.
- Defaults: if the rename touches a record field of `EditEffect`, RESCOPE (persisted format).
- Effort: S. Lane: implementer-sweep, tier S3, operation: `RenameSymbol` x2.
- Done: c7fa6467d (12 files, 16 references).

### Step 3b - Rename `ToolCallId` and `AssignToolCallId`
- Files: `OperationContext.cs`, `OperationBlobWriter.cs`, `ToolResultMarshaller.cs`, `EdgeGateLease.cs`, `RoslynSentinel.Git/GitEngine.cs`,
  `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs`, `ToolCallTranscriptRecorder.cs`, `Response/StampStages.cs`, and the 20 test files that
  call `AssignToolCallId` (listed by `Search(mode: references)` at dispatch, in `Tests`, `Tests.Common`, `Tests.Git`, `Tests.Git.ProcessState`,
  `Tests.Server`, `Tests.Services.Basic`, `Tests.Tools.Advanced`, `Tests.Tools.Basic`).
- Depends on: Step 3a (the same declaration file).
- Effect: text-neutral.
- Change: two `RenameSymbol` calls with `projectName: "RoslynSentinel.Common"`: `ToolCallId` to `OperationId` (9 references), `AssignToolCallId(System.String)`
  to `AssignOperationId` (30 references; the parameter follows as `operationId`).
- Done when: `Build` 0 errors; `Search(mode: references)` reports 9 references of `OperationId` (production) and 30 of `AssignOperationId` (with tests);
  `EditEffect.ToolCallId` still exists. Dispatcher tests: `Tests.Services.Basic` `FullyQualifiedName~EditEffect`, `Tests.Git` `FullyQualifiedName~Trailer`,
  `Tests.Common` `FullyQualifiedName~EditEffect|FullyQualifiedName~OperationBlob`.
- Defaults: if the rename touches the operation blob's `toolCallId` key or an `EditEffect` field, RESCOPE.
- Effort: S. Lane: implementer-sweep, tier S3, operation: `RenameSymbol` x2. Pairs with: Step 10a.
- Done: 7399f5bc8 (28 files).

### Step 4 - Unseal `OperationContext`, add the derived `ToolCallContext`, construct it at the chokepoint
- Files: `OperationContext.cs`, `RoslynSentinel.Common/CallContext/ToolCallContext.cs` (new), `RoslynSentinel.Server.Advanced/AgentIdentityCapture.cs`.
- Depends on: Step 3b.
- Effect: text-neutral (the derived class adds no behaviour yet).
- Change: (1) `ReplaceSnippet` `public sealed class OperationContext : IDetachedPayloadSource` to `public class OperationContext : IDetachedPayloadSource`;
  (2) rewrite its summary comment to describe the neutral per-operation context; (3) `CreateFile` `ToolCallContext.cs` in namespace
  `RoslynSentinel.Common.CallContext`: `public sealed class ToolCallContext : OperationContext` with the constructor
  `(string? agentId, string? agentType, string operationName, string? reason, long startSeq) : base(...)` and
  `public static new ToolCallContext? Current => OperationContext.Current as ToolCallContext;`; (4) in `AgentIdentityCapture.Enter`,
  `new OperationContext(` becomes `new ToolCallContext(` (the initializers are unchanged). The delivery members are NOT added yet (the base still
  holds them; adding them would hide the base members and split the state). No `NotImplementedException` stubs.
- Done when: `Build` 0 errors; `Search(mode: class, query: ToolCallContext)` returns one row, in `RoslynSentinel.Common/CallContext/ToolCallContext.cs`.
  Dispatcher tests: `Tests.Server` `FullyQualifiedName~AgentIdentity|FullyQualifiedName~WireGolden`, `Tests.Ratchets`
  `FullyQualifiedName~ToolCallContextReferenceRatchetTests` (no growth: the new file names the type 4 times, the old declaration file 5 times).
- Defaults: the derived class lives in `Common/CallContext` until 6d (D5). The baseline is not regenerated, whatever the ratchet warns (D9); a
  growth failure is fixed in the code.
- Effort: S. Lane: implementer, tier D1.
- Done: 864e42384.

### Step 5a - Neutral changed-files record, delivered by the marshaller (additive)
- Files: `OperationContext.cs`, `RoslynSentinel.Common/ToolResultMarshaller.cs`, `RoslynSentinel.Common/Data/ChangedFile.cs`.
- Depends on: Step 4.
- Effect: text-neutral (nothing records yet).
- Change: on `OperationContext` add `IReadOnlyList<ChangedFile> ChangedFiles` (snapshot) and `virtual void RecordChangedFiles(IReadOnlyCollection<ChangedFile> files)`
  (private list plus `Lock`, append; an empty collection records nothing; throws `ArgumentException` when `"changedFiles"` is already detached
  explicitly); in the existing `Detach` also refuse the name `ChangedFile.PayloadName` when `ChangedFiles` is non-empty (same
  exception as a duplicate name). In `ToolResultMarshaller.CollectDetached` append a `(ChangedFile.PayloadName, <a copy of the rows
  as List<ChangedFile>>)` entry when `OperationContext.Current?.ChangedFiles` is non-empty, after the result and context entries.
  In `ChangedFile.cs` add `public const string PayloadName = "changedFiles";` to the record, and remove
  `using RoslynSentinel.Common.EditApplication;` together with the `<see cref="ValidateAndApplyHelper"/>` in its summary (reword the sentence).
  The old `ValidateAndApplyHelper.ChangedFilesPayloadName` stays until Step 5b.
- Done when: `Build` 0 errors. Dispatcher tests: `Tests.Server` `FullyQualifiedName~ToolResultMarshallerDetached|FullyQualifiedName~CompactResultLargeResultNote`,
  `Tests.Common` `FullyQualifiedName~ChangedContentOffload|FullyQualifiedName~AppliedChangeSummary` (unchanged, green).
- Defaults: the two refusals use the message of today's duplicate-name refusal.
- Effort: S. Lane: implementer, tier D1.
- Done: 9d7af7f78.

### Step 5b - Switch the producer, the hint and their tests to the neutral record (one dispatch)
- Files: `RoslynSentinel.Common/EditApplication/ValidateAndApplyHelper.cs`, `ValidateAndApplyService.cs` (the rename follows), `AppliedChangeSummary.cs`;
  `RoslynSentinel.Tests.Common/AppliedChangeSummaryTests.cs`, `RoslynSentinel.Tests.Common/ChangedContentOffloadTests.cs`,
  `RoslynSentinel.Tests.Server/ConvertedLargeResultHintTests.cs`, `RoslynSentinel.Tests.Server/AppliedChangeSummaryLargeResultNoteTests.cs`,
  `RoslynSentinel.Tests.Server/CompactResultLargeResultNoteTests.cs`, `RoslynSentinel.Tests.Tools.Basic/WholeFileApplyResultShapeTests.cs`,
  `RoslynSentinel.Tests.Server/ToolResultMarshallerDetachedTests.cs` (calls `DetachChangedFiles`, around line 270; only the rename touches it).
- Depends on: Step 5a.
- Effect: text-neutral on the wire (same entry, now synthesized by the marshaller).
- Change: production and tests change together, so no filter is red and no assertion passes vacuously in between. `RenameSymbol`
  `ValidateAndApplyHelper.DetachChangedFiles` to `RecordChangedFiles`; its body becomes `OperationContext.Current?.RecordChangedFiles(rows)` (no-op
  without a context; empty `changes` records nothing). `AppliedChangeSummary.NotEchoedHint` tests `OperationContext.Current?.ChangedFiles.Count > 0`.
  Tests: simulations `context.Detach("changedFiles", new List<ChangedFile> { new("test.cs", "content") })` become
  `context.RecordChangedFiles([new ChangedFile("test.cs", "content")])`; every read of the `changedFiles` entry from `context.Detached`
  (`ChangedContentOffloadTests`, `CompactResultLargeResultNoteTests`) reads `context.ChangedFiles` (same rows: path and text);
  `WholeFileApplyResultShapeTests.AssertNoChangedFilesDetached` asserts `context.ChangedFiles` is empty (it keeps its `result.Detached` assertion).
  Then remove the constant `ValidateAndApplyHelper.ChangedFilesPayloadName`; `AppliedChangeSummary`'s hint path text
  (`"successData." + ...`) uses `ChangedFile.PayloadName`.
- Done when: `Build` 0 errors; `Search(mode: text, query: "Detached|Detach\(", fileGlob: "RoslynSentinel.Common/EditApplication/*.cs")` finds no code use.
  Dispatcher tests: the six classes above, plus `Tests.Server` `FullyQualifiedName~ToolResultMarshallerDetached` (its real-apply test now goes through the
  new delivery).
- Defaults: the batch-append behaviour of a second apply in one call is kept by `RecordChangedFiles`.
- Effort: S. Lane: implementer-senior (10 files, one rename and a different edit per file: over D1 and not a sweep).
- Done: 9c85a721c.

### Step 6 - Move the delivery test files to the derived type
- Files (all `RoslynSentinel.Tests.Server/`): `AgentIdentityCaptureArgumentsTests.cs`, `CandidateRowRenderingTests.cs`, `MemberEditHintRenderingTests.cs`,
  `MoveSignatureHintRenderingTests.cs`, `RefusalRetryCallRenderingTests.cs`, `SelectionNoteTests.cs`, `ServiceHintRenderingTests.cs` (the 7 that set or read
  `Arguments`), `ResponseSlotTests.cs`, `TasksResponseSlotTests.cs`, `ResponseReadTests.cs` (the 3 that read `Response`),
  `ToolResultMarshallerDetachedTests.cs` (uses `Detach`/`Detached`).
- Depends on: Step 5b.
- Effect: text-neutral (test files). Tests move before production (Step 7): they are green either way here, because the chokepoint already builds a
  `ToolCallContext` (Step 4) and the members are still inherited from the base.
- Change: a `ReplaceSnippet` batch per file: every `new OperationContext(` becomes `new ToolCallContext(`; `OperationContext.Current!.Response` /
  `.Arguments` / `.Detached` / `.Detach(...)` become `ToolCallContext.Current!...`; a local typed `OperationContext` that is later read for delivery
  members becomes `ToolCallContext`.
- Done when: `Build` 0 errors. Dispatcher tests: those 11 classes pass.
- Defaults: `OperationContext.Set` calls stay (the inherited static).
- Effort: S. Lane: implementer-sweep, tier S2. Pairs with: Step 11.
- Done: 58d9a1df2.

### Step 7 - Move the production delivery sites to the derived type
- Files: `RoslynSentinel.Common/Envelope/EnvelopeWire.cs`, `RoslynSentinel.Common/Envelope/WirePaths.cs`, `RoslynSentinel.Common/ToolResultMarshaller.cs`,
  `RoslynSentinel.Rendering/RenderingResultMarshaller.cs`, `RoslynSentinel.Rendering/CandidateRowRendering.cs`,
  `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs`, `RoslynSentinel.Server.Advanced/Response/GuardStages.cs`,
  `RoslynSentinel.Server.Advanced/Response/ResponseRead.cs`.
- Depends on: Step 6.
- Effect: text-neutral.
- Change: a `ReplaceSnippet` batch per file: where a site reads a delivery member (`Arguments`, `WireShape`, `Response`, `Detached`),
  `OperationContext.Current` becomes `ToolCallContext.Current` (about 11 sites: `EnvelopeWire` 1, `WirePaths` 1, `ToolResultMarshaller` 1 (the `Detached`
  read in `CollectDetached`, not the `ChangedFiles` read), `RenderingResultMarshaller` 2, `CandidateRowRendering` 1, `CallToolFailureHandler` 1,
  `GuardStages` 1 (the `Response` read, not the `AgentId` read), `ResponseRead` 3). Sites that read only neutral members (for example
  `ToolResultMarshaller.LogResolutionTrace`, `ServerStatusTools`, `ErrorPolicyFilter`, `ToolCallTranscriptRecorder`) stay on `OperationContext`.
- Done when: `Build` 0 errors. Dispatcher tests: `Tests.Server` `FullyQualifiedName~WireGolden|FullyQualifiedName~ResponseSlot|FullyQualifiedName~ResponseRead|FullyQualifiedName~AgentIdentity|FullyQualifiedName~CandidateRowRendering|FullyQualifiedName~SelectionNote|FullyQualifiedName~HintRendering|FullyQualifiedName~RetryCallRendering|FullyQualifiedName~ToolResultMarshallerDetached`, `-WithRatchets`.
- Defaults: a site that reads both neutral and delivery members uses `ToolCallContext.Current`; a null receiver (test or in-process host) keeps
  today's null check.
- Effort: S. Lane: implementer-sweep, tier S2, operation: repeated `ReplaceSnippet` batch.
- Done: 6a94ccdb6.

### Step 8 - Move the delivery members down to `ToolCallContext`
- Files: `OperationContext.cs`, `ToolCallContext.cs`, `RoslynSentinel.Common/DetachedPayloads.cs`, `RoslynSentinel.Common/ToolResultMarshaller.cs`.
- Depends on: Step 7 (every reader of a delivery member now goes through `ToolCallContext`).
- Effect: text-neutral (same members, same behaviour, one object).
- Change: one `ReplaceSnippet` call with `batchEdits`, definitions first. In `ToolCallContext.cs` add `Arguments` (`init`), `WireShape` (`init`),
  `Response` (`get; set`), the private detached list and lock, `Detached` (explicit entries only), `Detach` (`DetachedPayloads.Validate`, duplicate
  refusal, refusal of `ChangedFile.PayloadName` when `ChangedFiles` is non-empty), the `override` of `RecordChangedFiles` (refusal after an explicit
  detach of that name, else `base`), the static `DetachCurrent`, and `: IDetachedPayloadSource`. In `OperationContext.cs` remove those members, the
  `IDetachedPayloadSource` base, the two cross-refusals and the usings only they needed (after plan 6a, `IErrorItemsEnvelope` is in
  `Common.ResultDelivery`, not today's namespace). Point the doc crefs that Step 2 renamed to
  `OperationContext.Detach` back at `ToolCallContext.Detach` (`DetachedPayloads.cs` around line 19, `ToolResultMarshaller.cs` around line 50;
  the plain comment around line 113 already reads correctly); doc crefs do not fail the build, so check them by search.
- Done when: `Build` 0 errors (the compile gate proves no reader is left on the base);
  `Search(mode: text, query: "IErrorItemsEnvelope|WireShapeKind", fileGlob: "RoslynSentinel.Common/CallContext/OperationContext.cs")` finds nothing;
  `Search(mode: text, query: "cref=.OperationContext\.(Detach|Detached|Arguments|WireShape|Response)", fileGlob: "RoslynSentinel.Common/**/*.cs")`
  finds nothing. Dispatcher tests: `Tests.Server` `FullyQualifiedName~WireGolden|FullyQualifiedName~ToolResultMarshallerDetached|FullyQualifiedName~CompactResultLargeResultNote|FullyQualifiedName~ResponseSlot`, `Tests.Common` `FullyQualifiedName~ChangedContentOffload|FullyQualifiedName~AppliedChangeSummary`, `-WithRatchets`.
- Defaults: if the compile gate reports a reader left on the base type, fix that site to `ToolCallContext` (a Step 6 or 7 miss) rather than
  re-adding a member to the base.
- Effort: S. Lane: implementer-senior (4 files, over D1's 3). Pairs with: Step 10b.
- Done: 5a9af8aa9.

### Step 9 - Test helper, context tests, renamed test classes
- Files: `RoslynSentinel.Tests.Support.Basic/OperationContextScope.cs` (new), `RoslynSentinel.Tests.Common/OperationContextShapeTests.cs` (new),
  `RoslynSentinel.Tests.Common/ToolCallContextTests.cs` (class renamed `OperationContextTests`, file follows),
  `RoslynSentinel.Tests.Common/ToolCallContextEffectsTests.cs` (class renamed `OperationContextEffectsTests`),
  `RoslynSentinel.Tests.Server/AgentIdentityFilterTests.cs`, `RoslynSentinel.Tests.Server/ToolCallContextDetachedTests.cs` (new),
  `RoslynSentinel.Tests.Server/ToolResultMarshallerDetachedTests.cs`, `RoslynSentinel.Tests.Ratchets/ToolCallContextReferenceRatchetTests.cs`,
  `docs/known-long-message-pins.txt`.
- Depends on: Step 8.
- Effect: text-neutral (tests).
- Change: the helper:
  ```csharp
  public sealed class OperationContextScope : IDisposable
  {
      public static OperationContextScope Begin(string? agentId = null, string? agentType = null,
          string operationName = "ReadFile", string? reason = null, long startSeq = 0);   // builds and sets a plain OperationContext
      public static OperationContextScope Begin(OperationContext context);                 // sets the given context (any derived type)
      public OperationContext Context { get; }
      public void Dispose();                                                              // Set(the value Current had at Begin)
  }
  ```
  with a `// TODO:` that existing tests may adopt it. The two classes are renamed with `RenameSymbol` (files follow). In
  `docs/known-long-message-pins.txt` the row `ToolCallContextTests.cs | 1` becomes `OperationContextTests.cs | 1` (moved to its sorted place);
  without it the long-message ratchet fails on the renamed file. New tests are the rows of the test table that name Step 9. Async asserts are
  awaited (NUnit 5).
- Done when: `Build` 0 errors; `Tests.Common` `FullyQualifiedName~OperationContext`, `Tests.Server`
  `FullyQualifiedName~AgentIdentityFilter|FullyQualifiedName~ToolCallContextDetached|FullyQualifiedName~ToolResultMarshallerDetached` and
  `Tests.Ratchets` `FullyQualifiedName~ToolCallContextReferenceRatchetTests|FullyQualifiedName~MessageTextRatchet` pass.
- Defaults: the parallel-scope test uses 8 `Task.Run` children (small, in-process, no sleeps beyond `Task.Yield`).
- Effort: M. Lane: test-writer.
- Done: 9c54db5dd.

### Step 10a - Carve the loop-latch refusal contract out of `ToolLoopLatch` and `LoopLatchOptions`
- Files: `RoslynSentinel.Common/CallGuards/ToolLoopLatch.cs`, `LoopLatchOptions.cs`, `LoopLatchRefusal.cs` (new, created by the tool),
  `RoslynSentinel.AgentLoop/ModelAgentRunner.cs`, `AgentTranscript.cs` (doc cref), `RoslynSentinel.Tests.Harness/LoopLatchRunnerTests.cs`,
  `WireShapeReaderTests.cs`, `ThinkingRunnerTests.cs`, `RoslynSentinel.Tests.Server/LoopLatchTests.cs`.
- Depends on: none (probe P3).
- Effect: text-neutral.
- Change: `MoveMember(sourceFilePath: ToolLoopLatch.cs, sourceClassName: ToolLoopLatch, memberNames: [RefusalMarker, IsRefusalBody, RefusalMessage],
  targetClassName: LoopLatchRefusal, createStaticTarget: true)`, then `MoveMember(sourceClassName: LoopLatchOptions, memberNames: [IgnoredRefusalLimit],
  targetClassName: LoopLatchRefusal)`. Call sites are rewritten by the tool. Then `UsingDirective` removes the copied
  `using Microsoft.Extensions.Logging;` from `LoopLatchRefusal.cs`. `LoopLatchRefusal` names no tool.
- Done when: `Build` 0 errors; `Search(mode: text, query: "ToolLoopLatch|LoopLatchOptions", fileGlob: "RoslynSentinel.AgentLoop/**/*.cs")` finds only doc
  comments. Dispatcher tests: `Tests.Harness` `FullyQualifiedName~LoopLatchRunner|FullyQualifiedName~WireShapeReader|FullyQualifiedName~ThinkingRunner`,
  `Tests.Server` `FullyQualifiedName~LoopLatch`.
- Defaults: if `MoveMember` leaves an unresolved site, fix it with `ReplaceSnippet` in the same dispatch (at most 3 sites); more is a RESCOPE.
- Effort: S. Lane: implementer-sweep, tier S3, operation: `MoveMember` x2. Pairs with: Step 3b.
- Done: c4d6e635f (9 files).

### Step 10b - Move the loop-latch state and options to `Server.Advanced`
- Files: `RoslynSentinel.Common/CallGuards/ToolLoopLatch.cs` and `LoopLatchOptions.cs` (moved), `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`,
  `RoslynSentinel.Tests.Server/WireGoldens/WireGoldenTests.cs`, `docs/known-engine-tool-names.txt`; consumers that must still compile, edited only if the tool reports them:
  `RoslynSentinel.Tests.Server/LoopLatchTests.cs`, `RoslynSentinel.Tests.Harness/LoopLatchRunnerTests.cs`.
- Depends on: Step 10a.
- Effect: text-neutral (the refusal text and the `ReadTools` list move with the state to the server).
- Change: `MoveFile(moves: [both files to RoslynSentinel.Server.Advanced/], namespaceHandling: update)`, dry run first. `LoopLatchAgentState` moves with
  `ToolLoopLatch.cs`; `ToolLoopLatch.cs` keeps `using RoslynSentinel.Common.CallGuards;` (it needs `LoopLatchRefusal`). The row `ToolLoopLatch.cs | 5` leaves
  `docs/known-engine-tool-names.txt` (that ratchet scans `Common`, not `Server`).
- Done when: `Build` 0 errors; `RoslynSentinel.Common/CallGuards` holds `LoopLatchRefusal.cs` and neither `ToolLoopLatch.cs` nor `LoopLatchOptions.cs`.
  Dispatcher tests: `Tests.Server` `FullyQualifiedName~LoopLatch|FullyQualifiedName~WireGolden|FullyQualifiedName~ArchitectureDocFreshness`, `Tests.Harness` `FullyQualifiedName~LoopLatchRunner`, `-WithRatchets`.
- Defaults: a project reference the tool only reports is added with `addProjectReferences: true` and noted.
- Effort: S. Lane: implementer-senior (cross-project relocation). Pairs with: Step 8.
- Done: c92020d44.

### Step 11 - Split the unrecoverable-breaker attribute from its reflection policy
- Files: `RoslynSentinel.Common/CallGuards/UnrecoverableBreakerAttribute.cs` (split by `MoveType`), then `RoslynSentinel.Server.Advanced/UnrecoverableBreakerPolicy.cs`,
  `RoslynSentinel.Tools.Core/CallGuards/UnrecoverableBreakerAttribute.cs` and `UnrecoverableBreakerAccess.cs`; updated by `MoveFile`:
  `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs`, `WorkspaceTools.cs`, `AdminTools.cs`, `GitTools.cs`,
  `RoslynSentinel.Server.Advanced/ServerControl/LargeResultTools.cs`, `McpToolSearchTools.cs`, `ServerStatusTools.cs`,
  `RoslynSentinel.Tests.Server/UnrecoverableBreakerPolicyTests.cs`, `ArchitectureDocGenerator.cs`; edit only:
  `RoslynSentinel.Common/CallGuards/ICircuitBreaker.cs`, `IRateLimiter.cs` (two `// TODO:` comments).
- Depends on: none (probe P4).
- Effect: text-neutral (the allowed-tool set is computed by the same reflection over the same attribute; the golden set must be unchanged).
- Change, in this order: (1) `MoveType(destination: ownFile)` for `UnrecoverableBreakerAccess` and `UnrecoverableBreakerPolicy`; (2)
  `MoveFile(namespaceHandling: update, addProjectReferences: true)` of the **policy first** to `RoslynSentinel.Server.Advanced/`; (3) the same call for
  the attribute and enum files to `RoslynSentinel.Tools.Core/CallGuards/` (refused as a project cycle if the policy is still in `Common`); (4) the
  dispatched implementer removes leftover `using` lines with `UsingDirective`, at least `using ModelContextProtocol.Server;` in the moved attribute
  file (the build does not flag an unused using); (5) add to `IUnrecoverableBreaker.Trip` and `IRateLimiter.CheckRateLimit`:
  `// TODO: rename parameter toolName to operationName (the breaker contract names no tool)`. `UnrecoverableBreakerPolicy` still scans every loaded
  assembly whose name starts with `RoslynSentinel.`, so the new home of the attribute is covered.
- Done when: `Build` 0 errors; `scripts/build.ps1 -Flavor Solution` exits 0; `Search(mode: text, query: "ModelContextProtocol", fileGlob: "RoslynSentinel.{Common,Tools.Core}/CallGuards/*.cs")` finds nothing.
  Dispatcher tests: `Tests.Server` `FullyQualifiedName~UnrecoverableBreakerPolicy`, `Tests.Battery.Basic` `FullyQualifiedName~UnrecoverableBreaker`,
  `Tests.Server` `FullyQualifiedName~ArchitectureDocFreshness` (regenerate with `scripts/Generate-ArchitectureMap.ps1` if it fails).
- Defaults: the `toolName` rename itself is not done here.
- Effort: M. Lane: implementer-senior. Pairs with: Step 6.
- Done: 3adb87e24.

### Step 12 - Baseline, roadmap and architecture docs
- Files: `docs/known-tool-call-context-references.txt` (regenerated), `docs/current/plans/plan_roadmap_layering_and_project_splits.md`,
  `docs/current/references/reference_architecture_map.md`, this plan (Status).
- Depends on: Steps 1-11.
- Effect: text-neutral.
- Change: regenerate the baseline with `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`. Roadmap Phase 6: the table row "Engines, Git and services
  read and write `ToolCallContext` (12 files)" gets "done by plan_common_phase6b_operation_context_split (commits ...)", the Phase 6 change text names
  the 6d move of `ToolCallContext.cs` and the `Rendering` `Arguments` question, and the hub-move plans cite this plan as their prerequisite.
  Architecture map: the `ToolCallContext.GatePassed` sentence names `OperationContext`, the "Layers" rows for `Tools.Core` and `Server` list the moved
  `CallGuards` files, and the `CallContext/` and `CallGuards/` notes in "Request pipeline" follow. Follow `docs/current/templates/README.md` rules 8
  and 11 (Status, `Plan:`/`Closes:` trailers, move to `closed/` with the closing commit).
- Done when: `Grep(pattern: "^\S+\.cs \| [0-9]+", path: "docs/known-tool-call-context-references.txt")` returns exactly four rows, for
  `EnvelopeWire.cs`, `ToolCallContext.cs`, `ToolResultMarshaller.cs` and `WirePaths.cs` (the files that move in 6d);
  `Grep(pattern: "plan_common_phase6b_operation_context_split", path: <roadmap>)` matches; `Tests.Ratchets`
  `FullyQualifiedName~ToolCallContextReferenceRatchetTests` passes with no decrease warning.
- Defaults: the dispatcher edits the docs (Markdown, `Edit`/`Write`); no `.cs` here.
- Effort: S. Lane: main session.
- Done: 0e167eca6 (run by the batch 2 orchestrator).

### Step 13 - Close-out verification
- Files: none.
- Depends on: Step 12.
- Effect: text-neutral.
- Change: `Search(mode: text, query: "NotImplementedException", fileGlob: <the files named in Steps 4-11>)` finds none (this plan adds no stubs). `Build`
  0 errors; compare build warnings with `docs/known-build-warnings.*.txt`. Per-batch `suite: fast` runs for `Tests.Common`, `Tests.Server`,
  `Tests.Ratchets`, `Tests.Services.Basic`, `Tests.Engines.Basic`, `Tests.Git`, `Tests.Tools.Basic`, `Tests.Harness`, `Tests.Battery.Basic`. Baseline is
  0 failures; any failure is new.
- Done when: all of the above pass; `Git(status)` shows only this plan's files; the closing commit carries `Closes: plan_common_phase6b_operation_context_split`.
- Defaults: a flake is re-run alone once and recorded.
- Effort: S. Lane: main session (verification is never a supervisor job).

## Test table

Layer "common" is `Tests.Common`; "server" is `Tests.Server`. Fixtures are in-process; nothing starts a process or touches disk except the ratchet
scans (which read source files, like every ratchet). All asserts are on typed values (reference identity, booleans, counts, type information),
never message text.

| # | Test (class.method) | Layer | Behaviour covered | Fixture | Asserts | Pass criterion |
| --- | --- | --- | --- | --- | --- | --- |
| T1 | `OperationContextTests.Current_SetThenReadAfterYield_ReturnsSameInstance` (existing, renamed in Step 9) | common | the context flows across an await | none | `Current` is `SameAs` the set instance after `Task.Yield` | green, same as today |
| T2 | `OperationContextTests.Current_SetBeforeTaskRun_VisibleInsideTaskRun` (existing) | common | the context flows into `Task.Run` children | none | the value read inside `Task.Run` is `SameAs` the set instance | green |
| T3 | `OperationContextTests.MarkGatePassed_InsideAwaitedHelperAndTaskRunChild_VisibleToCaller` (existing) | common | a mutation deep in a call is visible to the caller | none | `GatePassed` false, then true after the helper and after a `Task.Run` child | green |
| T4 | `OperationContextTests.Set_InsideAwaitedHelper_DoesNotReplaceCallerValueAfterReturn` (existing) | common | `Set` in an awaited helper does not leak to the caller | none | `Current` `SameAs` the caller's context | green |
| T5 | `OperationContextTests.Current_DerivedToolCallContext_FlowsAsBaseAndTypedAccessor` (new, Step 9) | common | the companion uses the one slot | `OperationContextScope` | after `Task.Yield` and `Task.Run` both `Current` accessors are `SameAs` the set `ToolCallContext`; with a plain `OperationContext` set, `ToolCallContext.Current` is null | green |
| T6 | `OperationContextTests.Current_ParallelScopes_EachFlowSeesItsOwnContext_AndTheParentIsUntouched` (new, Step 9) | common | parallel `Task.Run` scopes each set their own context; mutations stay on their instance | 8 children, each sets a context, awaits `Task.Yield`, calls `MarkGatePassed`/`RecordMissingTarget` | each child reads its own instance with `GatePassed` true; parent `Current` `SameAs` parent, `GatePassed` false, `MissingTargetKind` null | green |
| T7 | `OperationContextTests.Scope_Nested_DisposeRestoresTheOuterContext` (new, Step 9) | common | the helper restores, it does not clear | two nested scopes | after the inner `Dispose`, `Current` is `SameAs` the outer context; after the outer, it is the value from before (null) | green |
| T8 | `OperationContextShapeTests.DeliveryMembers_LiveOnToolCallContext_NotOnOperationContext` (new, Step 9) | common | the split | reflection | `GetMember(name)` empty on `OperationContext` and non-empty on `ToolCallContext` for `Arguments`, `WireShape`, `Response`, `Detached`, `Detach`, `DetachCurrent`; only `ToolCallContext` is an `IDetachedPayloadSource` | green |
| T9 | `OperationContextShapeTests.ToolCallContext_DerivesFromOperationContext_AndKeepsTheConstructorShape` (new, Step 9) | common | D2 | reflection | assignability; the constructor parameter types are `(string, string, string, string, long)` on both | green |
| T10 | `OperationContextShapeTests.PublicMemberNames_NameNoToolOrWireConcept` (new, Step 9) | common | the neutral surface carries no tool or wire name | reflection | no public member name of `OperationContext` contains `Tool`, `Wire` or `Envelope` | green |
| T11 | `ChangedContentOffloadTests` (existing, moved in Step 5b) | common | D4: rows recorded per batch, appended, none for an empty batch or without a context | existing | `ChangedFiles` rows of both batches in order; empty batch leaves it unchanged; no context does not throw | green |
| T12 | `ToolResultMarshallerDetachedTests.ChangedFilesRecordedOnAPlainOperationContext_AreStoredAsTheChangedFilesPayload` (new, Step 9) | server | D4: delivery does not depend on the derived type | existing marshaller fixture, a plain `OperationContext` | the stored result holds `successData.changedFiles` with the recorded paths and texts | green |
| T13 | `ToolCallContextDetachedTests.Detach_OfChangedFilesAfterARecordedBatch_Throws` and `.RecordChangedFiles_AfterAnExplicitChangedFilesDetach_Throws` (new, Step 9) | server | D4: today's duplicate failure in both orders | `ToolCallContext` | both throw `ArgumentException`; the first payload is unchanged | green |
| T14 | `CompactResultLargeResultNoteTests.ModifyModifier_Applied_DetachesTheUpdatedTextAsChangedFilesAndNotePointsAtLargeResultAsync` (existing, Step 5b) | server | end to end: a real apply records the file and the note points at `largeResult` | existing | `context.ChangedFiles.Single()` has the written file's text | green |
| T15 | `ToolResultMarshallerDetachedTests.Detach_OnTheCallContext_IsHandledLikeADetachOnTheResult` and `.Detach_ChangedFilesFromARealApply_...` (existing) | server | explicit context detach and the real-apply path | existing | unchanged asserts | green |
| T16 | `AgentIdentityFilterTests.Enter_SetsAToolCallContext_ReadableAsOperationContext` (new, Step 9) | server | the chokepoint sets the derived type through the one slot | `AgentIdentityCapture.Enter` with arguments carrying identity keys | `OperationContext.Current` is `InstanceOf<ToolCallContext>`; `AgentId`, `OperationName`, `Arguments` (without identity keys) as set; `WireShape` non-null | green |
| T17 | `ToolCallContextReferenceRatchetTests.ToolCallContextReferences_NeverExceedTheBaseline` (new, Step 1) | ratchet | D9: no new user below `Rendering`; the baseline only shrinks | source scan, `SourceCountBaseline.Verify` | counts do not exceed the baseline; after Step 12 it lists four files | green; a decrease is a warning |
| T18 | `ToolCallContextReferenceRatchetTests.Scanner_CountsATypeUse` and `.Scanner_IgnoresDocCrefsCommentsAndStringLiterals` (new, Step 1) | ratchet | the scanner counts identifier tokens only | in-memory syntax trees | 1 for a type use; 0 for a cref, comment and string | green |
| T19 | `ToolCallContextReferenceRatchetTests.OnlyTheChokepointSetsTheContext_AndNoProductionCodeConstructsABaseContext` (new, Step 9) | ratchet | D12: one production setter, always the derived type | source scan of every production project, `Server.*` included | the files that call `Set` on either context type are exactly `AgentIdentityCapture.cs`; no production `new OperationContext(` | green |
| T20 | `UnrecoverableBreakerPolicyTests` golden set (existing) | server | Step 11: the allowed-tool set is unchanged | existing | `AllowedToolNames` equals the golden list | green, golden unchanged |
| T21 | `LoopLatchTests`, `LoopLatchRunnerTests`, `WireShapeReaderTests.LatchRefusal_ShapedBody_IsDetected`, `ThinkingRunnerTests` (existing) | server / harness | Steps 10a, 10b: the latch behaves the same; the harness reads the refusal through `LoopLatchRefusal` | existing | the same asserts | green |
| T22 | `WireGoldenTests` (existing, 72 goldens) | server | the whole plan is wire-neutral | existing rigs | each golden equals its stored file | green in Steps 2, 4, 7, 8, 10b |
| T23 | `EditEffectChokepointTests`, `EditAttributionConflictRefusalTests`, `FileNotFoundMessageTests`, `NotFoundEvidenceTests`, `GitCommitTrailerTests` (existing) | common / engine / git | the neutral members behave the same after the renames | existing fakes | unchanged asserts | green in Steps 2, 3a, 3b |

Every behaviour in the Decision log maps to a test: D1/D2 (T1-T6, T9), D3 (T8, T10, T16, T23), D4 (T11-T15), D5/D9 (T17, T18), D7 (build),
D8 (T20, T21), D10 (T7; T5, T6 use the helper), D12 (T16, T19), D6 and D11 (no behaviour).
Heavy fixtures: none; the ratchets read source text. No test starts a process.

## Out of scope

- The hub moves (EditApplication, NotFound, OperationLedger, Snippets, Lookup, WorkspaceManagement, LineEndings into `Engines.Core` slices): separate plans that this plan unblocks.
- Slice 6d: moving `ToolCallContext.cs`, `WirePaths`, `EnvelopeWire`, `ToolResultMarshaller`, `ToolCallTranscript` and `ToolCallEchoOptions` to `Server.Advanced`; gated by `plan_tool_tests_to_services` slices 0-1. Hand-off: the first step of 6d is one `MoveFile` of
  `RoslynSentinel.Common/CallContext/ToolCallContext.cs` to `Server.Advanced` once the three delivery readers are there, then the ratchet baseline becomes empty.
- Slice 6a (runs before this plan) and slice 6c.
- `PayloadFailureText` (stays in `Common` until the client wire reader work), the `toolName` parameter rename on `IUnrecoverableBreaker.Trip` and `IRateLimiter.CheckRateLimit` (a `// TODO:`), adoption of `OperationContextScope` in the existing 99 test files.
- `ToolCallReason` (263 references, stays in `Common`), any change to `EditEffect` or operation-blob field names.

## Risks and open decisions

1. **Closed: where `CallGuards` goes (D8).** Owner agreed (6b.3 = A); see the Decision log.
2. **`Rendering` and `Arguments` (decide before 6d, owner).** `Rendering` reads `ToolCallContext.Arguments` in `RenderingResultMarshaller` and
   `CandidateRowRendering` (3 references). After 6d `ToolCallContext` is in `Server.Advanced`, above `Rendering`. Options: (a) a small
   `ICallArguments` seam owned by `Rendering` that `Server.Advanced` sets per call (recommended: keeps the context free of tool arguments); (b)
   `Arguments` on the neutral `OperationContext` (cheap, but then lower layers can read tool arguments, against the goal); (c) `Rendering` receives the
   arguments as a parameter of `MarshalAsync` (needs the SDK hook signature to change). Nothing in this plan depends on the answer.
3. **Overlap with `plan_pwm_p3_workspace_kernel_and_lock_api` and plan 6a** (see Execution rules): 6a lands first; between this plan and PWM
   P3, whichever lands second re-checks its counts. The Step 1 ratchet catches a new lower-layer use of `ToolCallContext`.
4. **Residual prose.** Comments (37 reported by the rename) and docs still say "ToolCallContext" where they mean the neutral context. Harmless to
   the build and the ratchet (identifier tokens only); fixed when the file is next edited.
5. **Probe limits.** The probes ran on server build `10ec86d5`. The hand edits of Steps 5a to 8 were not probed (they are ordinary compile-gated
   edits). A later change to `RenameSymbol`, `MoveMember`, `MoveType` or `MoveFile` before the run is a reason to dry-run again.
6. **Hot path.** `OperationContext.Current` is the same `AsyncLocal` read as before; `ToolCallContext.Current` adds one type check for the delivery
   readers only. No performance probe is needed.
7. **Verify-PlanAnchors SKIP rows.** The five `probe` rows are SKIP by design; their records are in "Probe records".

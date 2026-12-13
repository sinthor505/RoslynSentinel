# Move PersistentWorkspaceManager out of Common into its own project

**Status:** IMPLEMENTED 2026-12-13 (968fb0b0). Plan: [plan_move_persistent_workspace_manager_into_own_project.md](../../plans/closed/plan_move_persistent_workspace_manager_into_own_project.md)
(it corrects several numbers and claims below; the rebuild-time gain is small).

## Motivation

`RoslynSentinel.Common/PersistentWorkspaceManager.cs` is 3,571 lines (one file, not partial; 17 interfaces plus `IDisposable`, line 40) at the
bottom of the layering, so editing it rebuilds nearly the whole solution, and it alone (with `Workspace/WorkspaceStatusBuilder.cs`) needs
Common's MSBuild packages. In production only two projects use the concrete class:

- `Engines.Basic`: `EngineServiceCollectionExtensionsBasic.cs:154-155`, the only construction (DI singleton).
- `Server.Advanced`: `PostStartupActions.cs:29` resolves it; `LargeResultOffloadFilter.cs:29` and
  `ServiceRegistrationExtensionsBasic.cs:678,736` use it only as `ILogger<PersistentWorkspaceManager>`.

**No code in Common uses the concrete class** (only comments and crefs, for example `IWorkspaceManager.cs:8,15`,
`IWorkspaceReader.cs:9`, `IBackgroundReloadSource.cs:5`, `ValidationEngine.cs:46`), so nothing there blocks the move at compile level.

Tests use `TestEngines.PersistentWorkspaceManager(...)` at 183 call sites (Tools.Basic 77, Tests 43, Services.Basic 23, Engines.Basic 19,
Battery.Basic 10, Engines.RoslynFeatures 5, Asyncify 4, Engines.Advanced 2) and construct it directly three times
(`WorkspaceWarmupWiringTests.cs:30,112`, `AnalyzerRuleStoreWorkspaceLoadTests.cs:26`).

## Proposal

A new project (working name `RoslynSentinel.Workspace`) between Common and the engines takes the class, whole.

- **Moves:** the class, the helpers only it uses, and the packages `Microsoft.Build.Locator`,
  `Microsoft.CodeAnalysis.Workspaces.MSBuild`, `Microsoft.Build.Framework`, `Microsoft.NET.StringTools` (keep the last two's
  `ExcludeAssets`/`PrivateAssets`).
- **Stays in Common:** `IWorkspaceManager` and the other interfaces, and the code shared with others (about 158 files / 22,700 lines,
  by name matching).
- **Helper candidates:** 32 files / 2,876 lines have no other user inside Common (largest: `ServerBinaryStaleness` 397, `EdgeGateLease`
  294, `MutationCircuitBreaker` 224, `ScopedOperationLedgerEngine` 183, `CrossProcessWriteLock` 164, `EditEffectSeeder` 160). Not all are
  private to the manager: some options and interfaces have users in other projects (`Engines.Core` uses `IWorkspaceWarmup`) and should
  stay. `ContentFingerprint` stays (`AgentLoop/WorkflowContract.cs:49`).
- **References:** `Engines.Basic`, `Server.Advanced`, and the test projects that use the class. If an interface used by `Engines.Core`
  moves, `Engines.Core` needs one too. A project not named `Engines.*` must be added to the server-staleness source lists.
- **InternalsVisibleTo, Common -> new project:** `WorkspaceStaleText`, `ProjectLoadFailureCollector`, `ProjectLoadFailedException`, and any
  helper left behind that is internal.
- **InternalsVisibleTo, new project -> tests:** `Tests`, `Tests.Engines.Basic`, `Tests.Tools.Basic`, `Tests.Services.Basic` (seams such as
  `SetTestSolutionRoot`, `WriteLockOptions`).

### Order

After the Phase 4.3 Build/RunTest move.

| Step | Effort |
| --- | --- |
| Settle the open questions below (design) | S/M |
| Remove the tool-surface coupling: the manager reports facts, takes no `ActiveToolSurface` or `ToolCallHint` | M |
| Decide which helpers move; handle the three shared internal types; clean the crefs | S |
| Create the project (packages, references, grants), one `MoveFile`, namespace change, re-key tests | M |

Recommendations given to the owner, not yet decided: move the class whole (splitting it, facade phases P2-P7, is L and not needed for
the move); remove `PersistentWorkspaceManager.cs` from step 8 of
[plan_common_hub_family_namespace_sweep.md](../../plans/closed/plan_common_hub_family_namespace_sweep.md) so it is not renamed twice; fix the
tool-name coupling before the move.

### Probes (2026-12-12, `MoveFile(namespaceHandling: keep, dryRun: true)`, into existing projects)

- Class plus 32 files into `Engines.Core`: 63 errors (1 CS0012 missing `Microsoft.Build.Framework`, `PersistentWorkspaceManager.cs:3171`;
  62 CS0122 on internal test seams). `Engines.Core` already has InternalsVisibleTo from Common, which hides the internal coupling.
- Class alone into `Services.Core` (no such grant): 192 errors (73 CS0122 on 12 internal Common types plus that CS0012; 2 CS0246 in
  `Engines.Basic`, missing reference; 116 CS0122 on test seams).
- No cycle found in code. A real new project has not been tried; runtime assembly copying of the MSBuild packages is unverified.

## Alternatives considered, not pursued

- **`Engines.Core` as the home:** compiles with grants, but breaks its admission rule (no tool names, no tool-surface checks): the class
  calls `ToolCallHint.Call("ReadFile", ...)` (line 2725) and `ActiveToolSurface.IsCallable` (lines 745, 3475).
- **Leave it in Common until Phase 6 takes it apart last** (the roadmap's current order): no work now; the rebuild cost and the MSBuild
  dependency of Common stay.

## Open questions

- Where the tool-surface dependency and the refusal wording end up; how much of the write path's text must become typed facts (untraced).
  The move compiles without fixing it, but it becomes a blocker when Phase 6 moves that code to the tool layer.
- New project, or the kernel project below Common that the layering proposal's D-Q106 raises.
- This reverses the roadmap's "the workspace manager goes last": owner decision.
- Which of the 32 helper candidates move.

## Cost / risk

Effort M for the move, plus M for the coupling. A second namespace change if the hub sweep moves the file first. Tests to re-key or check:
`PersistentWorkspaceManagerApiSnapshotTests`, `RealWorkspaceManagerRatchetTests`, `WhitespaceRatchetTests.cs:31`. Server write path: the
class is the write chokepoint, so the move needs a live check on a restarted server.

## Related

- [plan_roadmap_layering_and_project_splits.md](../../plans/plan_roadmap_layering_and_project_splits.md), Phase 6
- [proposal_pwm_composition_facade.md](../proposal_pwm_composition_facade.md) (only P1 done; assumes helpers stay in Common)
- [plan_split_persistent_workspace_manager.md](../../plans/closed/plan_split_persistent_workspace_manager.md) (moving the class was a non-goal)
- [reference_splitting_functionality_out_of_common.md](../../references/reference_splitting_functionality_out_of_common.md)

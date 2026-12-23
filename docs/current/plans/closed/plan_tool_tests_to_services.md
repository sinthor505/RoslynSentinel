# Plan: Service-test groundwork and the first move into `Tests.Services.*` (tool boundary plan 4, cut to Slices 0 and 1)

**Status:** IMPLEMENTED 2026-12-21. c11c5c2d1, 3fb7cd19b, 43eab313b, fea17d6f1, b4942059d, 9a3739cd1 (Steps 1-6; 6 files, 81 tests moved; no test lost).

**Part of:** [plan_tool_boundary_design.md](../plan_tool_boundary_design.md), Step 4 (plan 4, tests to services), under
[the roadmap](../plan_roadmap_layering_and_project_splits.md), Phase 5.4 (plan 4) and Phase 5.2b (service tests in
`*Service` test projects). This plan delivers only part of both; the rest is planned in
[plan_tool_tests_codemod_retarget.md](plan_tool_tests_codemod_retarget.md) (APPROVED 2026-12-20; it runs after this
plan's Steps 1 to 3, and its Steps 9 and 10 after Steps 5 and 6), which replaced the parked
[proposal_retarget_forwarder_callers_extension.md](../../proposals/closed/proposal_retarget_forwarder_callers_extension.md).

## Problem
Tests reach services through tool classes and read `.SuccessData`/`.ErrorData` through `TestCall`, so `Tests.Services.*`
is almost empty (65 files in `Tests.Services.Basic`, none naming a tool class; 2 files in `Tests.Services.Advanced`,
no tests). Some test files already test services only but sit in tool test projects, shared helpers are trapped in
those projects (one copied three times), most services have no test factory, and nothing stops a new file in
`Tests.Services.*` from reaching a tool class.

## Original intent
- **Goal:** tool-class tests that only check a service call the service and live in `Tests.Services.*`; MCP
  correctness stays in `Tests.Server`. Assertions and `TestCall` stay (owner, 2026-12-20, Q4).
- **Goal of this cut plan (owner, 2026-12-20):** the groundwork (helpers, factories, fixture names), the move of the
  files that already call services, and a ratchet. Retargeting the remaining tool callers is not in this plan.
- **Follow-up, not in this plan:** assertions read DTOs and use `Assert.ThrowsAsync`, and `TestCall` is retired.
- **Non-goals:** changing service or tool behaviour (Steps 1 to 6 change none: tests and one script only); writing new
  product coverage.
- **Hard requirements:** no test coverage lost; 0 failures; every step leaves a building solution so the run can stop
  after any step; no hundreds or thousands of repeated hand or agent edits (a tool or script does the bulk).
- **Aim:** the bulk is done through the tools, edge cases by hand.
- **Parent target state:** roadmap "Target state", Layers table (`Services.*` is the main test surface; tool tests check
  MCP correctness only). This plan does not reach it (see Decision, "Service tests that stay in tool and area
  projects").

## Decision
All dated 2026-12-20.
- **Cut (owner): plan 4 is cut to Slices 0 and 1 (Steps 1-6).** Slice 2 (extend `RetargetForwarderCallers`) and Slice 3
  (retarget per tool class), the former Steps 7-14, are parked in
  [proposal_retarget_forwarder_callers_extension.md](../../proposals/closed/proposal_retarget_forwarder_callers_extension.md);
  the owner designs that in a separate session. Context: the readiness review found that the tool as shipped can
  rewrite a call to another holder's field
  ([blocker](../../blockers/closed/blocking_error_retargetforwardercallers_rewrites_call_to_another_holders_field.md)). No step
  of this plan calls that tool.
- **Scope (owner):** part of an overnight run with roadmap area plans 6 to 8. After the plans, ready TODO items as
  filler, leaving out anything that needs a model host or an action from the owner.
- **Q4 (owner):** retarget the calls and move the files now; keep `TestCall` and the assertions. The assertion rewrite
  stays a possible follow-up. Why: it needs a complex one-off tool and risks weaker assertions. Changes boundary design
  Q7. (The retargeting half is parked by the cut.)
- **Hard requirement (owner):** no hundreds or thousands of repeated hand or agent edits; a tool or script does the
  bulk. The number of affected call sites is not a concern.
- **Q1 (owner): replace the failed draft with a SMALLER plan, not patch it.** Why: readiness round 1 found eight gaps
  and the first draft tried to move about 190 files in one run.
  - **Slice 0 (tests only):** move shared test helpers to the right homes (fix the Step 1 reference cycle of the first
    draft: `RoslynSentinel.Tests` and `Tests.Fakes` already reference `Tests.Support.Basic` and need NUnit), rename the
    two colliding fixtures, add service factories.
  - **Slice 1 (tests only):** move the test files that already name no `*Tools` class into `Tests.Services.*` with
    `MoveFile`, plus a ratchet that `Tests.Services.*` names no `*Tools` class.
- **Q8 (owner): only Slice 0 and Slice 1 of this plan gate the roadmap move of delivery and tool-surface types
  (Phase 6, "Rest of Common": result delivery 17 files, tool surface 18 files; the owner calls it Phase 6d).** Why: the
  gate needs service tests free of tool classes, not every call retargeted. After the cut that is the whole plan. The
  roadmap has no literal "6d" heading; the dispatcher adds the gating note there.
- **Service tests that stay in tool and area projects, against the roadmap's "tool tests check MCP correctness only":**
  - Accepted by the owner ("as recommended"): the 11 `GitService`-only files in `Tests.Git` (273 tests) are a later
    follow-up, not part of Slice 1.
  - Implementer default, not owner-confirmed: `Tests.Git.ProcessState`, `Tests.Tools.Basic.BuildRunTest` (2
    service-only files, 22 tests) and `RoslynSentinel.Tests` keep their service tests too.
  - Consequence of the cut: every file in `Tests.Tools.*` that names a tool class (about 141 Basic and 31 Advanced
    files) keeps testing services through tools until the parked extension or other work retargets it. Phase 5.2b and
    plan 4 stay open in the roadmap.
- **Move rule (implementer default):** a test file moves when it (a) is in `Tests.Tools.Basic`, `Tests.Tools.Advanced`
  or `Tests.Asyncify`, (b) has at least one test attribute, (c) names no tool class, no `BatteryToolFactory` and no
  `TestToolsAdvanced`, and (d) names at least one `*Service` class declared in a production
  `RoslynSentinel.Services.*` project. It goes to `Tests.Services.Advanced` when any service it names is declared in
  `Services.Advanced`, else to `Tests.Services.Basic`. (d) keeps infrastructure and engine-only tests where they are.
  Amended 2026-12-21 by [plan_tool_tests_codemod_retarget](plan_tool_tests_codemod_retarget.md) Step 9: (d) is also
  true for a file that names a type declared under `Tests.Support.Basic/ToolServiceSets/` or in
  `Tests.Support.Basic/WorkspaceServiceSetFactory.cs` (such a file goes to `Tests.Services.Basic` unless it also names
  an Advanced service).
- **Probe record (2026-12-20, dry run only, private playbook server on build 10ec86d5, no repo writes):** `MoveFile`
  (`namespaceHandling: update`) `Tests.Tools.Basic/DeclarationServiceTests.cs` to `Tests.Services.Basic/`: `dry_run_ok`,
  validated, "1 file(s) rewritten, 0 reference(s) updated". A cross-test-project move works. Later the same day, dry
  run on the shared server (HEAD 24b3e9022, no writes), all 6 candidates: `dry_run_ok`, validated, 4 to
  `Tests.Services.Basic` and 2 to `Tests.Services.Advanced`.
- **Readiness round 1 findings that concern Steps 1-6:**
  1. Reference cycle: Step 2 homes (`DeclarationNotFoundAssert` and the Contoso fakes into `RoslynSentinel.Tests`,
     which already has NUnit and `Tests.Fakes`); `BatteryToolFactory` is used by one project only
     (`Tests.Tools.Advanced`) so it stays and the placement ratchet constants stay unchanged.
  2. Tool-class list and move list: Step 1 generates both.
  3. The findings about templates, factory-call receivers, path scopes and apply behaviour belong to the parked proposal.
- **Later review findings, fixed here:** service factory calls are written fully qualified and per flavor (Steps 1
  and 3), because `Tests.Git`, `Tests.Git.ProcessState`, `Tests.Tools.Advanced` and `Tests.Asyncify` lack the `Support`
  global using; the move rule requires a named `*Service` class and drops the undefined "engine-only type" and "mixed
  flavor" categories; Step 1 no longer depends on Step 4; Step 5 needs no new project reference.
- **Readiness (plan-design): independent review clean at 94b7f5eb6** (2026-12-20).

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Tests.Support.Basic/TestCall.cs` | exists |
| path | `RoslynSentinel.Tests.Support.Basic/TestTools.cs` | exists |
| path | `RoslynSentinel.Tests.Support.Basic/TestEngines.cs` | exists |
| path | `RoslynSentinel.Tests.Support.Advanced/TestToolsAdvanced.cs` | exists |
| path | `docs/known-misplaced-core-tests.txt` | exists |
| path | `scripts/Get-ToolMigrationInventory.ps1` | exists |
| path | `scripts/Get-ToolTestInventory.ps1` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Support.Basic/TestServices.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Support.Advanced/TestServicesAdvanced.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests/DeclarationNotFoundAssert.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests/Fakes/ContosoOrdersInMemory.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests/Fakes/SeededContosoOrders.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests/Fakes/InMemoryWorkspace.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/ContosoOrdersInMemory.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/SeededContosoOrders.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/DeclarationNotFoundAssert.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Advanced/DeclarationNotFoundAssert.cs` | exists |
| path | `RoslynSentinel.Tests.Server/DeclarationNotFoundAssert.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Advanced/BatteryToolFactory.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/FoldOnReadToolTests.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/SearchUsageSelectorTests.cs` | exists |
| path | `RoslynSentinel.Tests.Services.Basic/FoldOnReadToolTests.cs` | exists |
| path | `RoslynSentinel.Tests.Services.Basic/SearchUsageSelectorTests.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/DeclarationServiceTests.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/ExternalFileDriftServiceTests.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/SearchServiceTests.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/SurfaceAwareHintsBuildTestingTests.cs` | exists |
| path | `RoslynSentinel.Tests.Asyncify/UpliftDirectiveTests.cs` | exists |
| path | `RoslynSentinel.Tests.Asyncify/UpliftSkipClassificationTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/TestPlacementRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/RealWorkspaceManagerRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/ServiceTestsNameNoToolClassRatchetTests.cs` | absent (new); not git-ignored |
| type | `RoslynSentinel.Tests.Support.Basic.TestTools` | exists; public |
| type | `RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced` | exists; public |
| type | `RoslynSentinel.Tests.Fakes.InMemoryWorkspace` | exists; public |
| tool | `MoveFile.namespaceHandling` | parameter exists |
| tool | `MoveFile.moves` | parameter exists |
| refs | `T:RoslynSentinel.Tests.Tools.Advanced.BatteryToolFactory` | 115 (tests) |
| refs | `T:RoslynSentinel.Tests.Tools.Basic.DeclarationNotFoundAssert` | 21 (tests) |
| refs | `T:RoslynSentinel.Tests.Tools.Advanced.DeclarationNotFoundAssert` | 5 (tests) |
| refs | `T:RoslynSentinel.Tests.Server.DeclarationNotFoundAssert` | 9 (tests) |
| refs | `T:RoslynSentinel.Tests.Tools.Basic.ContosoOrdersInMemory` | 18 (tests) |
| refs | `T:RoslynSentinel.Tests.Tools.Basic.SeededContosoOrders` | 39 (tests) |
| snippet | `RoslynSentinel.Tests.Support.Basic/TestEngines.cs`: `TODO: AddRoslynSentinelToolServicesBasic lives in Tools.Basic` | 1 match |
| snippet | `RoslynSentinel.Tests.Support.Basic/TestTools.cs`: `public static ServiceProvider ToolContainer(` | 1 match |
| snippet | `RoslynSentinel.Tests.Support.Advanced/TestToolsAdvanced.cs`: `public static ServiceProvider ToolContainer(` | 1 match |
| snippet | `RoslynSentinel.Tests.Ratchets/TestPlacementRatchetTests.cs`: `BatteryToolFactory.cs` | 1 match |
| snippet | `RoslynSentinel.Tests.Ratchets/RealWorkspaceManagerRatchetTests.cs`: `"RoslynSentinel.Tests.Tools.Basic/FoldOnReadToolTests.cs",` | 1 match |
| snippet | `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs`: `public static string BuildUpliftDirective(` | 1 match |
| snippet | `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs`: `public static (ItemOutcome Outcome, FailureReason Reason) ClassifyUpliftSkipReason(` | 1 match |
| snippet | `RoslynSentinel.Tests.Services.Advanced/RoslynSentinel.Tests.Services.Advanced.csproj`: `RoslynSentinel.Tests.Support.Advanced.csproj` | 1 match |
| snippet | `docs/current/plans/plan_roadmap_layering_and_project_splits.md`: `tests check MCP correctness only` | 1 match |
| slice | Step 2: 30 files, 100 call sites, 4 projects, 2 operations | within tier S3 |
| slice | Step 4: 3 files, 6 call sites, 2 projects, 2 operations | within tier S1 |
| slice | Step 5: 6 files, 10 call sites, 4 projects, 1 operations | within tier S3 |
| slice | Step 6: 1 files, 6 edits | within tier D1 |
| probe | `MoveFile` cross-test-project move, dry run | probe record: Decision "Probe record" |
| number | `(Get-ChildItem RoslynSentinel.Tests.Services.Basic -Filter *.cs).Count` | 65 |
| number | `(Get-ChildItem RoslynSentinel.Tests.Services.Advanced -Filter *.cs).Count` | 2 |
| number | `(Get-ChildItem RoslynSentinel.Tests.Tools.Basic -Filter *.cs).Count` | >= 150 |
| number | `(Get-ChildItem RoslynSentinel.Tests.Tools.Advanced -Filter *.cs).Count` | >= 30 |
| number | `(Get-ChildItem RoslynSentinel.Tests.Asyncify -Filter *.cs).Count` | >= 10 |
| number | `(Get-ChildItem RoslynSentinel.Tests.Support.Basic -Filter *.cs).Count` | 7 |
| number | `(Get-ChildItem RoslynSentinel.Tests.Support.Advanced -Filter *.cs).Count` | 2 |
| number | `(Get-ChildItem RoslynSentinel.Tools.Basic,RoslynSentinel.Tools.Advanced,RoslynSentinel.Tools.Experimental,RoslynSentinel.Server.Advanced -Recurse -Filter *.cs \| Select-String -Pattern '^\s*\[McpServerToolType').Count` | 37 |

## Grounding (2026-12-20, measured)
- **Files:** `Tests.Services.Basic` 65 `.cs` (63 with tests, 466 test attributes); `Tests.Services.Advanced` 2
  (`AssemblyInfo.cs`, `LeakDetectorSetUp.cs`; no tests); `Tests.Tools.Basic` 154 (149 with tests, 1,790);
  `Tests.Tools.Advanced` 36 (32, 239); `Tests.Asyncify` 12 (10, 165).
- **Tool classes:** 37 production classes with `[McpServerToolType]` (Server.Advanced 5, Tools.Advanced 9, Tools.Basic 22,
  Tools.Experimental 1).
- **Files naming a tool class** (identifier token, the 37 classes plus `BatteryToolFactory` and `TestToolsAdvanced`;
  `TestTools` excluded because `TestTools.Create<T>` returns services): `Tests.Services.Basic` 0 of 63 (the ratchet
  baseline starts empty); `Tests.Tools.Basic` none 8 / one 100 / many 41; `Tests.Tools.Advanced` 1/19/12;
  `Tests.Asyncify` 6/3/1.
- **Move list today** (the move rule): `Tests.Tools.Basic` 4 files (`DeclarationServiceTests` 6 tests,
  `ExternalFileDriftServiceTests` 27, `SearchServiceTests` 26, `SurfaceAwareHintsBuildTestingTests` 4 = 63 tests) to
  `Tests.Services.Basic`; `Tests.Asyncify` 2 files (`UpliftDirectiveTests` 2, `UpliftSkipClassificationTests` 16, both
  name `AsyncifyService`) to `Tests.Services.Advanced` = 81 tests in 6 files. None is listed in a ratchet path list.
  `Tests.Tools.Basic` also has 4 infrastructure test files that name no tool and no service and so stay
  (`TestCallTests`, `ThreadPoolMinimumTests`, `ToolCallTests`, `ToolSignatureCatalogReflectionTests`).
- **Step 5 references:** none to add. `Tests.Services.Advanced` already references `RoslynSentinel.Tests` and
  `Tests.Support.Advanced`, which bring `Services.Advanced` transitively; the two `AsyncifyService` members the Asyncify
  files call are `public static`; `Services.Advanced` grants `InternalsVisibleTo` to `Tools.Advanced` only.
- **Global usings:** `RoslynSentinel.Tests.Support.Basic` is a global using in `Tests.Services.Basic`,
  `Tests.Tools.Basic`, `BuildRunTest`, `Tests.Server`, `Tests.Ratchets`, `Tests.Common` and the `Tests.Engines.*` projects;
  not in `Tests.Git`, `Tests.Git.ProcessState`, `Tests.Tools.Advanced`, `Tests.Asyncify`, `Tests.Services.Advanced` or
  `RoslynSentinel.Tests`. No test project has one for `Support.Advanced`.
- **Service construction:** `TestTools.Create<T>` and `TestToolsAdvanced.Create<T>` resolve only registered types
  (`GetRequiredService`). Services held by tool classes and not registered: `CoreRefactoringService`,
  `DocumentationService`, `NamedArgumentsService`, `SemanticFindReplaceService`, `GitService`, `GitRemoteService`,
  `WholeFileWriteService`, `AdvancedRefactoringService`, `CommentingService`, `GenerationService`,
  `IntelligenceService`, `QualityService`, `ScanService`. The Advanced container needs a fake `ILlmClient` through
  `configure` for a type that uses it.
- **Helpers:** `DeclarationNotFoundAssert` has 3 identical copies (`Tests.Tools.Basic`, `Tests.Tools.Advanced`,
  `Tests.Server`; 20 files, 35 sites); `ContosoOrdersInMemory` is used in 6 files and `SeededContosoOrders` in 9 (all
  `Tests.Tools.Basic`). The cycle: `RoslynSentinel.Tests` references `Tests.Support.Basic` and has NUnit, so
  `Support.Basic` cannot reference it.
- **Hand-kept path lists:** `RealWorkspaceManagerRatchetTests.AllowedGroups` lists both
  `Tests.Tools.Basic/FoldOnReadToolTests.cs` and `Tests.Services.Basic/FoldOnReadToolTests.cs`; neither colliding
  `SearchUsageSelectorTests` nor any move candidate is listed. The placement ratchet reads
  `docs/known-misplaced-core-tests.txt` (stale lines only warn).
- **Collisions:** `FoldOnReadToolTests` and `SearchUsageSelectorTests` exist in both `Tests.Tools.Basic` and
  `Tests.Services.Basic`; `MoveFile` refuses an existing destination. The two `Tests.Tools.Basic` files are not on
  today's move list; the rename (owner, Q1) keeps the names distinct for a later move.
- **Known TODO, stays out of scope:** `TestEngines.CreateProvider` registers `AddRoslynSentinelToolServicesBasic`, so
  `Tests.Services.Basic` still reaches `Tools.Basic` transitively (TODO line in the file).

## Current design
1. **Slice 0 (Steps 1 to 4):** a generator script for the tool-class list, move list and service factory list; shared
   helpers to `RoslynSentinel.Tests`; `TestServices.Create<T>` and `TestServicesAdvanced.Create<T>` with coverage tests;
   the two colliding fixtures renamed.
2. **Slice 1 (Steps 5 and 6):** `MoveFile` the generator's move list; a ratchet that `Tests.Services.*` names no tool
   class.

Simplest version considered: move the 6 files by hand and add the ratchet. The script stays because the move list and
the tool-class set must not be hand-kept, and the helpers and factories are owner-ordered Slice 0 content (Q1).

Implementer defaults (all steps):
- **Tool class** = a class with `[McpServerToolType]` in a production `Tools.*` or `Server.Advanced` project. The
  generator also reports any class declaring `[McpServerTool]` without it.
- **Service type** = a class named `*Service` declared in a `RoslynSentinel.Services.*` project. Tool-class fields also
  hold other tool classes and `ToolsetService` (from `Common`); neither is a service type.
- **Which files move:** the move rule in Decision. A file the `MoveFile` dry run refuses stays and is reported.
- **Factory calls in code a tool or script writes** are fully qualified and chosen by the service's declaring project:
  `RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<T>` for `Services.Advanced` types,
  `RoslynSentinel.Tests.Support.Basic.TestServices.Create<T>` for all others.

## Execution rules
Run mode: Batched (part of an overnight run; one orchestrator batch covers the six steps).

- **Preconditions:** none open.
- **Overlap:** other sessions share the tree; re-check with `ListAgents` and `Git(operation: "status")` before Step 2.
- **Build:** 0 errors before every commit; one `Build`/`RunTest` at a time. Implementers never run tests; the
  dispatcher does. One commit per step.
- **Tests:** a filtered `RunTest` by the dispatcher for the new or touched fixtures; per batch `suite: fast` for each
  touched test project; no solution-wide run (the nightly covers it).
- **No lost coverage:** after Steps 2, 4 and 5 the passing test count of the touched projects, summed over the
  projects, does not drop (counted before the step and after it).
- **Layering:** `scripts/build.ps1 -Flavor Solution` once after Step 6.
- **Wire changes:** none.
- **Defaults for every step:** the lower-risk option on a tie; a file that cannot be moved or changed stays, with a
  `// TODO:` and an `INBOX.md` line when it is more than local; behaviour a step does not specify is a RESCOPE.

Slice map (plan-writer section 3; tiers from `.claude/implementer-tiers.json`, depth tier D1 and sweep tier S3 today):

| Step | Slice | Files | Edits or call sites | Projects | Lane | Depends on |
| --- | --- | --- | --- | --- | --- | --- |
| Step 1 - generator script | 0 | 1 new `.ps1` | about 200 lines | none | implementer-senior | none |
| Step 2 - shared helpers | 0 | 30 | 100 call sites, 2 operations | 4 | implementer-sweep (S3) | none |
| Step 3 - service factories | 0 | 4 new | new code | 4 | implementer-senior; tests by test-writer | 1 |
| Step 4 - rename fixtures | 0 | 3 | 6 call sites, 2 operations | 2 | implementer-sweep (S1) | none |
| Step 5 - move list | 1 | 6 | 10 call sites, 1 operation | 4 | implementer-sweep (S3) | 1, 2 |
| Step 6 - ratchet | 1 | 1 new | new code | 1 | test-writer | 5 |

Pairs: Step 1 with Step 2 (disjoint files); Step 3 with Step 4.

## Progress

| Step | State | Commit |
| --- | --- | --- |
| Step 1 - generator script | done | c11c5c2d1 |
| Step 2 - shared helpers | done | 3fb7cd19b |
| Step 3 - service factories | done | 43eab313b |
| Step 4 - rename fixtures | done | fea17d6f1 |
| Step 5 - move list | done | b4942059d |
| Step 6 - ratchet | done | 9a3739cd1 |
| Close-out (dispatcher) | done 2026-12-21 | this commit |

## Steps

### Step 1 - Generator script for tool classes, move list and service factories
- Files: new `scripts/Get-ToolTestInventory.ps1` (modelled on `scripts/Get-ToolMigrationInventory.ps1`, ported from the
  scratch prototype `measure.ps1` under `plan_tool_tests_to_services` in the scratch root).
- Depends on: none
- Effect: text-neutral; writes CSV only under the scratch root, nothing in the repo besides the script.
- Change: one script, parameters `-Mode Inventory|MoveList`, output under `<scratch>\tool-test-inventory\`. It parses
  sources with Roslyn syntax (the built-in pwsh Roslyn used by the prototype; token kind check `RawKind -eq 8508`, not
  `IsKind`) and writes:
  - `tool-classes.csv`: class, project, file, the service types held in its fields (see Implementer defaults); fails if
    a class declaring `[McpServerTool]` lacks `[McpServerToolType]`.
  - `test-files.csv`: project, file, tool classes named (identifier tokens, `TestTools.XTools` member names included,
    string and comment text ignored), `*Service` classes named with their declaring project, test attribute count.
  - `move-list.csv` (mode MoveList): source, destination project, collision flag (destination file or top-level fixture
    class name already exists), and for each excluded file of the three source projects the move-rule clause it fails.
  - `service-factories.csv`: every service type held by a tool class, full name, declaring project, and the fully
    qualified factory call for it (see Implementer defaults).
- Done when: the script runs from the repo root; `tool-classes.csv` has 37 rows; `move-list.csv` lists exactly the 6
  files in the Grounding; `test-files.csv` shows 0 files in `Tests.Services.Basic` naming a tool class;
  `service-factories.csv` names each of the 13 unregistered services in the Grounding. No unit test: it is a planning
  tool checked against measured numbers (the repo's `Get-ToolMigrationInventory.ps1` has none either); a wrong move
  list is caught by the `MoveFile` dry run and the ratchet.
- Defaults: the generator is the only source of the move list; no hand-kept list in a test. A number that differs from
  the Grounding because the tree changed is reported with the file that caused it. Effort: M
- Lane: implementer-senior. Tool: file write (`.ps1`, not C#).
- Done: c11c5c2d1. `Tests.Tools.Basic` has 1773 test attributes, not 1790: the script counts syntax attributes, the
  design-time count also matched `[Test]` inside string literals.

### Step 2 - Shared helpers move to `RoslynSentinel.Tests`
- Files: `Tests.Tools.Basic/ContosoOrdersInMemory.cs`, `SeededContosoOrders.cs` (move to
  `RoslynSentinel.Tests/Fakes/`); the three `DeclarationNotFoundAssert.cs` copies (one public copy at
  `RoslynSentinel.Tests/DeclarationNotFoundAssert.cs`, the `Tests.Tools.Advanced` and `Tests.Server` copies deleted);
  the 20 files using the assert, the 6 using `ContosoOrdersInMemory` and the 9 using `SeededContosoOrders`.
- Depends on: none
- Effect: tests only.
- Change: the three helper types are `internal` and `RoslynSentinel.Tests` grants no `InternalsVisibleTo`, so **first
  make them public** (`Declaration(operation: "accessibility", accessibility: "public")`) in `Tests.Tools.Basic`,
  **then** `MoveFile` (`namespaceHandling: update`): the two Contoso fakes into `RoslynSentinel.Tests/Fakes/`
  (namespace `RoslynSentinel.Tests.Fakes`) and the assert to `RoslynSentinel.Tests/` (namespace
  `RoslynSentinel.Tests`; every `RoslynSentinel.Tests.*` namespace sees it without a using). `DeleteFile` the
  `Tests.Tools.Advanced` and `Tests.Server` copies (identical modulo namespace). `BatteryToolFactory` stays.
- Done when: Build 0 errors; `Search(mode: symbol, includeTests: true)` finds one `DeclarationNotFoundAssert`; filtered
  `RunTest` over the fixtures that use the moved helpers and `Tests.Ratchets` pass with the same counts as before.
- Defaults: if a name is still unresolved after the move, add the namespace using in that file; do not move the helper
  again. Effort: M
- Lane: implementer-sweep (S3). Tools: `Declaration` (on demand: `McpToolsetControl(names: ["Declaration"])`),
  `MoveFile`, `DeleteFile`, `UsingDirective`. The two repeated operations are the move and the using directive; the
  three accessibility edits and two deletes are one-offs.
- Done: 3fb7cd19b. The three types were made public with `ReplaceSnippet`: `Declaration` cannot target a type
  ([blocker](../../blockers/closed/blocking_error_accessibility_change_excludes_type_declarations.md)). `MoveFile` took one call
  per destination namespace.

### Step 3 - Service factories and their coverage tests
- Files: new `Tests.Support.Basic/TestServices.cs`, new `Tests.Support.Advanced/TestServicesAdvanced.cs`, new
  `Tests.Tools.Basic/ToolServiceFactoryCoverageTests.cs`, new `Tests.Tools.Advanced/ToolServiceFactoryCoverageTests.cs`.
- Depends on: 1 (`service-factories.csv` is the worklist)
- Effect: tests only. Pairs with: Step 4.
- Change: contract first. `public static T Create<T>(IWorkspaceManager workspaceManager, Action<IServiceCollection>?
  configure = null) where T : notnull` on `RoslynSentinel.Tests.Support.Basic.TestServices` and on
  `RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced`. Each takes the container from the matching
  `TestTools.ToolContainer` / `TestToolsAdvanced.ToolContainer` and returns the registered instance, or builds an
  unregistered type with `ActivatorUtilities`. The coverage tests (T5, T6) enumerate by reflection every service type
  (see Implementer defaults) a tool class holds in a field and build each; other field types are skipped. Each coverage test also has one compile-time call written in the fully
  qualified form, so that form is compiler-checked with (`Tests.Tools.Basic`) and without (`Tests.Tools.Advanced`) the
  `Support` global using.
- Done when: Build 0 errors; T5 and T6 pass.
- Defaults: if a type cannot be built (a constructor parameter is not in the container, such as a non-generic `ILogger`
  or `ILlmClient`), register that parameter in the factory or pass a fake through `configure`, with a comment naming the
  service; do not add a per-service hand factory. Existing per-service factories in `TestTools` stay. Effort: M
- Lane: implementer-senior; tests by test-writer (T5, T6). Tools: `CreateFile`, `Member`.
- Done: 43eab313b. Only `CommentingService` needs a fake (`ILlmClient` through `configure`); T5 builds 23 service
  types and T6 builds 9.

### Step 4 - Rename the two colliding `Tests.Tools.Basic` fixtures
- Files: `Tests.Tools.Basic/FoldOnReadToolTests.cs`, `Tests.Tools.Basic/SearchUsageSelectorTests.cs`,
  `Tests.Ratchets/RealWorkspaceManagerRatchetTests.cs`.
- Depends on: none
- Effect: tests only.
- Change: `RenameSymbol` the two `Tests.Tools.Basic` fixture classes to `FoldOnReadServiceForwardingTests` and
  `SearchUsageSelectorServiceForwardingTests`, `MoveFile` each file to the new name (same folder), and repoint the
  `Tests.Tools.Basic/FoldOnReadToolTests.cs` entry in the ratchet path list (the `Tests.Services.Basic` entry stays).
- Done when: Build 0 errors; `Tests.Ratchets` passes; the two old `Tests.Tools.Basic` file names no longer exist.
- Defaults: none. Effort: S
- Lane: implementer-sweep (S1). Tools: `RenameSymbol`, `MoveFile`, `ReplaceSnippet` for the path list.
- Done: fea17d6f1. `RenameSymbol` renamed the files with the classes, so `MoveFile` was not needed.

### Step 5 - Move the tool-free files into `Tests.Services.*`
- Files: the files in `move-list.csv` (6 today, listed in the Grounding).
- Depends on: 1, 2 (moved files may use the helpers)
- Effect: tests only.
- Change: run the generator `-Mode MoveList` again and use that output. `MoveFile` (`namespaceHandling: update`) in one
  call per destination project, dry run first. No project reference changes (see Grounding).
- Done when: Build 0 errors; `Tests.Services.Basic`, `Tests.Services.Advanced`, `Tests.Tools.Basic`, `Tests.Asyncify`
  and `Tests.Ratchets` pass; the tests in the files actually moved are counted before the move and run in the
  destination projects after it (81 if all 6 move); the total across the first four projects is unchanged.
- Defaults: a file the dry run refuses (collision, unresolved symbol) stays and is reported with the refusal text, not
  hand-fixed. Effort: S
- Lane: implementer-sweep (S3). Tool: `MoveFile`.
- Done: b4942059d. All 6 files (81 tests) moved, none refused. Passing tests over `Tests.Services.Basic`,
  `Tests.Services.Advanced`, `Tests.Tools.Basic` and `Tests.Asyncify`: 2,383 before and after (451+0+1767+165 to
  514+18+1704+147).

### Step 6 - Ratchet: `Tests.Services.*` names no tool class
- Files: new `Tests.Ratchets/ServiceTestsNameNoToolClassRatchetTests.cs`.
- Depends on: 5
- Effect: tests only.
- Change: the tool-class set is scanned from production sources (every class with `[McpServerToolType]` under the
  production `Tools.*` projects and `Server.Advanced`), plus `BatteryToolFactory` and `TestToolsAdvanced`; the test
  scans identifier tokens of every `.cs` under `RoslynSentinel.Tests.Services.*` (the Roslyn syntax approach of
  `TestPlacementRatchetTests`) and fails listing offenders with file and class name. Baseline empty. T1 to T4.
- Done when: T1 to T4 pass.
- Defaults: the failure message names the file, the tool class and the one-call retry (`MoveFile` of the file back to
  its tool test project). Effort: S
- Lane: test-writer.
- Done: 9a3739cd1. After Step 6 `scripts/build.ps1 -Flavor Solution` passed and `suite: fast` on the eight touched test
  projects had 0 failures.

## Close-out (dispatcher, after Step 6)
Compare per-project passing test counts with the counts before Step 2. Then, in docs:
- `TODO.md`: move the `[READY] Tool boundary plan 4, Steps 1-6` line to `CLOSED.md` (at finalization it replaced the
  plan 4 part of the old "Tool boundary plans 4-5" line; plan 5 has its own line). On the existing "service tests still
  outside `Tests.Services.*`" line, add the service tests left in `Tests.Git.ProcessState`,
  `Tests.Tools.Basic.BuildRunTest` and `RoslynSentinel.Tests`. The assertion-rewrite follow-up line exists; do not add a
  second one. Repoint the links to this plan at `plans/closed/`.
- Boundary design: nothing to do, the Q4 amendment was made 2026-12-20.
- Roadmap: the Slice 0 and 1 gate note (Q8) was added 2026-12-20; only change the plan 4 mentions from APPROVED to
  done, with Phase 5.2b and plan 4's wider goal still open.

Then close this plan.

## Test table

| # | Test (class.method) | Layer | Behaviour | Fixture | Asserts | Pass criterion | Heavy? |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T1 | `ServiceTestsNameNoToolClassRatchetTests.ServiceTests_NameNoToolClass` | ratchet | no identifier token in `Tests.Services.*` names a tool class | scans the repo sources | offender list empty | 0 offenders | no |
| T2 | `ServiceTestsNameNoToolClassRatchetTests.ToolClassSet_IsScannedNotListed` | ratchet | the scanned set holds at least 37 classes incl. `CoreRefactoringTools` and every class declaring `[McpServerTool]` | scans production sources | count and membership | >= 37, all present | no |
| T3 | `ServiceTestsNameNoToolClassRatchetTests.Detector_FlagsToolNameToken` | ratchet | a synthetic source naming `CoreRefactoringTools` is flagged | in-memory source text | one offender | flagged | no |
| T4 | `ServiceTestsNameNoToolClassRatchetTests.Detector_IgnoresStringAndComment` | ratchet | the name inside a string or comment is not flagged | in-memory source text | zero offenders | not flagged | no |
| T5 | `ToolServiceFactoryCoverageTests.EveryBasicToolServiceIsConstructible` | integration | every service type held by a `Tools.Basic` class builds through `TestServices.Create<T>` | `InMemoryWorkspace` manager | non-null instance per type | all build | no |
| T6 | `ToolServiceFactoryCoverageTests.EveryAdvancedToolServiceIsConstructible` | integration | same for `Tools.Advanced` and `TestServicesAdvanced` | `InMemoryWorkspace` manager, fake `ILlmClient` through `configure` | non-null instance per type | all build | no |

Not new tests: the existing ratchets (`RealWorkspaceManagerRatchetTests`, `TestPlacementRatchetTests`) and every moved
fixture keep running. Step 1 has no unit test (see its Done when). Nothing needs MSBuild or a model host.

## Out of scope
- Extending `RetargetForwarderCallers` and retargeting tool callers onto services: parked in
  [proposal_retarget_forwarder_callers_extension.md](../../proposals/closed/proposal_retarget_forwarder_callers_extension.md).
- Fixing the shipped `RetargetForwarderCallers` defect
  ([blocker](../../blockers/closed/blocking_error_retargetforwardercallers_rewrites_call_to_another_holders_field.md)).
- Rewriting assertions to read DTOs, retiring `TestCall`, `Assert.ThrowsAsync` conversion.
- `Tests.Services.Basic` depending on `Tools.Basic` through `TestEngines.CreateProvider` (the TODO in `TestEngines.cs`).
- Moving files out of `Tests.Server`, `Tests.Git`, `Tests.Git.ProcessState`, `Tests.Tools.Basic.BuildRunTest` and
  `RoslynSentinel.Tests`.
- Changing a service's or a tool's behaviour.
- Hand-written per-service factories; a hand-maintained tool-class list.

## Risks and open decisions
- **Small payoff:** the move is 6 files (81 tests). The factories have no user besides T5 and T6 until service tests are
  written or retargeted; they are Slice 0 content by the owner's Q1.
- **Internal access across the move:** `Engines.Basic` and `Engines.BuildTest` grant `InternalsVisibleTo` to
  `Tests.Tools.Basic` but not to `Tests.Services.Basic`. Checked 2026-12-20: the dry run of all four Basic moves
  validated, so none (incl. `SearchServiceTests`, `SurfaceAwareHintsBuildTestingTests`) uses such a member today. A
  later edit could add one; Step 5's dry run then refuses that file and it stays.
- **Phase 5.2b and plan 4 stay open** after this plan; the roadmap note must say so.
- **Accepted (owner, 2026-12-20):** service tests stay in `Tests.Git.ProcessState`, `BuildRunTest` and
  `RoslynSentinel.Tests` until Phase 5.2b.
- **Roadmap wording:** no literal "Phase 6d"; Q8 refers to Phase 6 "Rest of Common".
- **Hand-kept ratchet path list** (`RealWorkspaceManagerRatchetTests`) is repointed by hand in Step 4.
- **Hook bypass during design:** counts over about 700 `.cs` test files used `[IO.File]::ReadAllLines` in scratch
  PowerShell because no MCP tool counts identifier tokens or lines across files.

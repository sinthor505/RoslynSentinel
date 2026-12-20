# Plan: organize the mixed test files left by the Analysis and Modernization move

**Status:** IMPLEMENTED 2026-12-19. 2ffdf8dd4, 4be90e7eb, 48022a779, 64a42d2be, 5a37eb131. Moves the tests of code now in Engines.Analysis and Engines.Modernization out of mixed files into the two area test projects; 5 steps.

**Part of:** [Engines.Basic regrouping](../../proposals/proposal_engines_basic_regrouping.md), decision 3, step 4, second slice
(first slice: [plan](plan_engines_analysis_modernization_projects.md)).

## Problem

Slice 1 moved the unmixed test classes into `Tests.Engines.Analysis` and `Tests.Engines.Modernization`. About 25 test
files still mix tests of the moved code with tests of other subjects (grounding 2026-12-19): 4 by class, 5 real method
groups, about 15 files with 1-4 moved tests each, plus incidental and layer-test files that stay. Most sit in
`Tests.Engines.Advanced` and `Tests.Battery.Advanced`. Source: TODO.md (entry closed in [CLOSED.md](../../CLOSED.md)).

## Original intent

- Goal: tests of code now in `Engines.Analysis` and `Engines.Modernization` live in `Tests.Engines.Analysis` and
  `Tests.Engines.Modernization`; tests of code that stays remain where they are.
- Non-goals: no test behaviour change (move and split only); no production moves; no tests for later slices'
  subjects (impact analyzer, flow methods, Augment conversions, Architecture, Safety, CodeQuality, Basic
  capability folders such as `SignatureEdit`).
- Note: line numbers, file names and Anchors rows below describe the tree before implementation.
- Hard requirement: the same test names run before and after, possibly in another project, and pass.
- Aim: the long tail of 1-3 test remnants may wait; "easy" extra moves are welcome.
- Parent target state: code is organized vertically by area and tests follow their subject.

## Decision

- 2026-12-19 Q1 (owner): scope is option A (the by-class files, the real method groups, missed unmixed files) plus
  additional easy moves.
- 2026-12-19 (owner, "all as recommended"):
  - "Mixed" means a file mixing tests of slice-1-moved code with tests of code that stays; a missed unmixed file
    counts too.
  - Layer tests stay in their layer (service, tool, server, ratchet files that use a moved engine); incidental files
    (the engine is only test setup: `SnippetPickTests`, `TestFactoryResolve*Tests`, `BatteryThirtyThreeTests`) stay.
  - Shared helpers a moved half needs are copied into the new class; a copy that would need more than the fixture
    (fields, `SetUp`/`TearDown`, `SetSource`-style helpers) leaves that file in place.
  - "Easy" extra moves: a mixed file with at least 3 moved-subject tests and no private helper shared with the rest,
    plus a missed unmixed file. The threshold is a hypothesis; Step 1's inventory shows the real counts.
  - Candidates are found with using counts as a first filter and settled by a per-method semantic inventory
    (`Search(mode: references)` on the moved types, mapped to the enclosing test method); a `using` says what a
    file touches, not what a test method touches, and factories hide engine types.
- 2026-12-19 (decided and reported): `TestEngines.cs` in `Tests.Support.Basic` gets `MetricsEngine` and
  `ControlFlowEngine` factories beside the other moved engines' factories; the two `TestEnginesAdvanced` factories
  delegate to them (one definition) and keep their callers. Moved tests call `TestEngines.X`, so they need no
  `Tests.Support.Advanced` reference. Callers are not re-pointed in bulk: that would turn
  `TestPlacementRatchetTests` red (it counts a class as Advanced by its use of `TestEnginesAdvanced`).
- 2026-12-19 (decided and reported): a moved test file must compile with only the references the new test projects
  already have (`Common`, its engine project, `Tests`, `Tests.Support.Basic`). The move never adds a reference to
  `Engines.Advanced` or `Tests.Support.Advanced`; a file needing one stays and gets a line in the INBOX entry.
  `using RoslynSentinel.Engines.Advanced;` and `using RoslynSentinel.Tests.Support.Advanced;` are removed from a
  moved file unless a type it names needs them.
- 2026-12-19 (decided and reported): a moved class's fixture is rewritten from `TestToolsAdvanced.ToolContainer` or
  `TestEnginesAdvanced.X` to `TestTools.ToolContainer` or `TestEngines.X`. Setup only; test bodies are unchanged.
- 2026-12-19 (decided and reported): the "same test names" key is `Class.Method(case)` with the namespace and project
  ignored, and a class that is renamed on its way is listed in a rename map (Step 1 creates it, later steps add
  rows), because split classes get new names.
- 2026-12-19 (decided and reported): the long-tail files (1-2 moved tests, or a shared helper that does not copy)
  get one INBOX line listing them and no per-file `// TODO:`; 15 comment edits cost more than they catch.
- 2026-12-19 (decided and reported): `MessageTextRatchetTests` pins message-text checks per file name
  (`docs/known-long-message-pins.txt`); every step that creates a new file refreshes that baseline
  (`ROSLYNSENTINEL_UPDATE_LONG_MESSAGE_BASELINE=1`) in the same commit.

- 2026-12-19: Direction check: no change of direction. Original intent confirmed by the owner in chat ("all as
  recommended"); growth listed: the two factories in `TestEngines.cs`, the message-text baseline refresh.
- 2026-12-19: Readiness (plan-design): independent review clean at 36b577942 after two rounds. Accepted open items:
  `MoveMember` into an existing fixture and `MoveType` using-copy behaviour are unprobed (fallbacks stated); the tier
  table has no call-site column because all steps are `implementer-senior`.

## Anchors

Checked with `scripts/Verify-PlanAnchors.ps1` at the plan's start commit; after a step runs, rows for what it moved
are expected to change. Only Step 1 has a `slice` row: every step is `implementer-senior` (no tier limits), and Step 1
is the one named as possible Haiku work.

| Kind | Target | Expect |
| --- | --- | --- |
| type | `T:RoslynSentinel.Engines.Analysis.MetricsEngine` | public |
| type | `T:RoslynSentinel.Engines.Analysis.ControlFlowEngine` | public |
| type | `T:RoslynSentinel.Engines.Analysis.UsageQueryEngine` | public |
| type | `T:RoslynSentinel.Engines.Modernization.SyntaxUpgradeEngine` | public |
| type | `T:RoslynSentinel.Engines.Modernization.BackgroundServiceModernizationEngine` | public |
| symbol | `RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.MetricsEngine` | public |
| symbol | `RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.ControlFlowEngine` | public |
| symbol | `RoslynSentinel.Tests.Support.Basic.TestEngines.UsageQueryEngine` | public |
| symbol | `RoslynSentinel.Tests.Support.Basic.TestEngines.SyntaxUpgradeEngine` | public |
| symbol | `RoslynSentinel.Tests.Support.Basic.TestEngines.SentinelConfiguration` | public |
| symbol | `RoslynSentinel.Tests.Support.Basic.TestTools.ToolContainer` | public |
| symbol | `RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer` | public |
| snippet | `RoslynSentinel.Tests.Support.Basic/TestEngines.cs`: `MetricsEngine MetricsEngine(` | 0 matches |
| snippet | `RoslynSentinel.Tests.Support.Basic/TestEngines.cs`: `ControlFlowEngine ControlFlowEngine(` | 0 matches |
| snippet | `RoslynSentinel.Tests.Support.Advanced/RoslynSentinel.Tests.Support.Advanced.csproj`: `RoslynSentinel.Tests.Support.Basic.csproj` | 1 match |
| snippet | `RoslynSentinel.Tests.Engines.Analysis/RoslynSentinel.Tests.Engines.Analysis.csproj`: `Advanced.csproj` | 0 matches |
| snippet | `RoslynSentinel.Tests.Engines.Modernization/RoslynSentinel.Tests.Engines.Modernization.csproj`: `Advanced.csproj` | 0 matches |
| slice | Step 1: 3 files, 3 edits | within tier D1 |
| type | `T:RoslynSentinel.Tests.Battery.Advanced.MetricsEngineTests` | exists |
| type | `T:RoslynSentinel.Tests.Battery.Advanced.ControlFlowEngineTests` | exists |
| type | `T:RoslynSentinel.Tests.Battery.Advanced.ControlFlowEngineGapTests` | exists |
| type | `T:RoslynSentinel.Tests.Engines.Advanced.EnumSwitchExhaustivenessTests` | exists |
| snippet | `RoslynSentinel.Tests.Battery.Advanced/BatteryTenTests.cs`: `TestEnginesAdvanced.MetricsEngine(_workspaceManager)` | 1 match |
| snippet | `RoslynSentinel.Tests.Battery.Advanced/BatteryThirteenTests.cs`: `TestEnginesAdvanced.ControlFlowEngine(_workspaceManager)` | 1 match |
| snippet | `RoslynSentinel.Tests.Battery.Advanced/BatteryTwentyFiveTests.cs`: `TestEnginesAdvanced.ControlFlowEngine(_workspaceManager)` | 1 match |
| snippet | `RoslynSentinel.Tests.Engines.Advanced/SentinelAccuracyTests.cs`: `TestEnginesAdvanced.ControlFlowEngine(_workspaceManager)` | 1 match |
| path | `RoslynSentinel.Tests.Engines.Analysis/MetricsEngineTests.cs` | absent, not git-ignored |
| path | `RoslynSentinel.Tests.Engines.Analysis/ControlFlowEngineTests.cs` | absent, not git-ignored |
| path | `RoslynSentinel.Tests.Engines.Analysis/ControlFlowEngineGapTests.cs` | absent, not git-ignored |
| path | `RoslynSentinel.Tests.Engines.Analysis/EnumSwitchExhaustivenessTests.cs` | absent, not git-ignored |
| path | `docs/known-long-message-pins.txt` | exists |
| type | `T:RoslynSentinel.Tests.Engines.Basic.SolutionStructureEngineTests` | exists |
| number | `(Select-String -Path RoslynSentinel.Tests.Engines.Basic/SolutionStructureEngineTests.cs -Pattern 'Task ConvertToBackgroundService_').Count` | 6 |
| number | `(Select-String -Path RoslynSentinel.Tests.Engines.Basic/SolutionStructureEngineTests.cs -Pattern 'Task FindCircularDependencies_').Count` | 2 |
| symbol | `RoslynSentinel.Tests.Engines.Basic.ProjectStructureNormalizeCharacterizationTests.ConvertToBackgroundService_ByteExact` | exists |
| symbol | `RoslynSentinel.Tests.Engines.Basic.ProjectStructureNormalizeCharacterizationTests.Build` | exists |
| symbol | `RoslynSentinel.Tests.Engines.Basic.ProjectStructureNormalizeCharacterizationTests.AssertPinned` | exists |
| symbol | `RoslynSentinel.Tests.Engines.Basic.ProjectStructureNormalizeCharacterizationTests.UntouchedLine` | exists |
| number | `(Select-String -Path RoslynSentinel.Tests.Engines.Basic/ProjectStructureNormalizeCharacterizationTests.cs -Pattern '^\s*\[TestCase\(').Count` | 3 |
| type | `T:RoslynSentinel.Tests.Battery.Advanced.B30_RegressionTests` | exists |
| number | `(Select-String -Path RoslynSentinel.Tests.Battery.Advanced/BatteryThirtyTests.cs -Pattern 'Task UseFieldBackedProperties_').Count` | 8 |
| snippet | `RoslynSentinel.Tests.Battery.Advanced/BatteryThirtyTests.cs`: `TestToolsAdvanced.ToolContainer(_ws)` | 1 match |
| type | `T:RoslynSentinel.Tests.Engines.Advanced.BatteryTwentyOneTests` | exists |
| number | `(Select-String -Path RoslynSentinel.Tests.Engines.Advanced/BatteryTwentyOneTests.cs -Pattern 'await _syntaxUpgradeEngine\.').Count` | 16 |
| path | `RoslynSentinel.Tests.Engines.Modernization/BackgroundServiceModernizationEngineTests.cs` | absent, not git-ignored |
| path | `RoslynSentinel.Tests.Engines.Modernization/BackgroundServiceNormalizeCharacterizationTests.cs` | absent, not git-ignored |
| path | `RoslynSentinel.Tests.Engines.Modernization/BatteryThirtyFieldBackedPropertyTests.cs` | absent, not git-ignored |
| path | `RoslynSentinel.Tests.Engines.Modernization/BatteryTwentyOneSyntaxUpgradeTests.cs` | absent, not git-ignored |
| type | `T:RoslynSentinel.Tests.Engines.Advanced.DiscoveryEngineTests` | exists |
| number | `(Select-String -Path RoslynSentinel.Tests.Engines.Advanced/DiscoveryEngineTests.cs -Pattern 'Task FindAllThrowSites_').Count` | 6 |
| number | `(Select-String -Path RoslynSentinel.Tests.Engines.Advanced/DiscoveryEngineTests.cs -Pattern 'Task FindObjectCreationSites_').Count` | 4 |
| number | `(Select-String -Path RoslynSentinel.Tests.Engines.Advanced/DiscoveryEngineTests.cs -Pattern 'Task FindServicesNotRegistered_').Count` | 3 |
| snippet | `RoslynSentinel.Tests.Engines.Advanced/DiscoveryEngineTests.cs`: `TestToolsAdvanced.ToolContainer(_workspaceManager)` | 1 match |
| path | `RoslynSentinel.Tests.Engines.Analysis/UsageQueryEngineTests.cs` | absent, not git-ignored |
| type | `T:RoslynSentinel.Tests.Engines.Advanced.BatteryTwentyThreeTests` | exists |
| type | `T:RoslynSentinel.Tests.Engines.Advanced.BatteryTwentyTwoTests` | exists |
| type | `T:RoslynSentinel.Tests.Engines.Advanced.ToolGapsTests` | exists |
| type | `T:RoslynSentinel.Tests.Engines.Advanced.MassiveIntelligenceTests` | exists |
| number | `(Select-String -Path RoslynSentinel.Tests.Engines.Advanced/MassiveIntelligenceTests.cs -Pattern '^\s*\[Test\]').Count` | 6 |
| type | `T:RoslynSentinel.Tests.Ratchets.TestPlacementRatchetTests` | exists |
| type | `T:RoslynSentinel.Tests.Ratchets.MessageTextRatchetTests` | exists |
| symbol | `M:RoslynSentinel.Tests.Ratchets.AreaEngineReferenceRatchetTests.AnalysisAndModernization_DoNotReferenceBasicOrAdvanced` | exists |
| tool | `MoveType.destination` | exists |
| tool | `MoveFile.namespaceHandling` | exists |
| tool | `MoveFile.addProjectReferences` | exists |
| tool | `MoveMember.dryRun` | exists |
| tool | `MoveMember.fieldMap` | exists |
| probe | `MoveType(destination: ownFile)` | probe record: Tool probes 2026-12-19 |
| probe | `MoveFile(namespaceHandling: update)` across test projects | probe record: Tool probes 2026-12-19 |
| probe | `MoveMember` out of a class with a shared fixture | probe record: Tool probes 2026-12-19 (refused; copy fallback) |

## Execution rules

Run mode: Batched; tests only, no behaviour change; one `Build`/`RunTest` at a time, so steps run one at a time.

- Moved files go to the new test project's root with `namespaceHandling: update`. A new class name that exists in the
  target project, or in any test project for a `Battery*` name, gets a subject suffix.
- Each step ends with `Build` (solution) at 0 errors, then `RunTest` on the projects it touched
  (`Tests.Engines.Advanced`, `Tests.Battery.Advanced`, `Tests.Engines.Basic`, `Tests.Engines.Analysis`,
  `Tests.Engines.Modernization`), then `Tests.Ratchets`, one at a time. Baseline: Step 1 runs those projects at the
  plan's start commit and writes the test names to `<scratch root>\plan_engines_mixed_tests\baseline.txt`
  (from the run's result file, key `Class.Method(case)`); the pass rule is in the Decision log.
- Before Step 1: `ListAgents` and `Git` status (peers `Overnight run 12-19` and `roslynsentinel-53` were idle,
  tree clean on 2026-12-19; `plan_class_split_pilot_small_engines` and `plan_parameter_rename` are IMPLEMENTED).
- Line numbers are from 2026-12-19; re-find by name. Tools: `MoveType` is gated; the lane runs
  `McpToolsetControl(names: ["MoveType"], enabled: true)` first. If it cannot, `CreateFile` plus `Member` copy.

### Tool probes (2026-12-19, dry runs on the real tree, nothing written)

- `MoveType(destination: ownFile, dryRun: true)` on `BatteryTenTests.cs` / `MetricsEngineTests`: `dry_run_ok`, new file
  `MetricsEngineTests.cs` beside the source. A cross-project `targetFolder` was not probed and is not needed: split in
  place, then `MoveFile`. Whether the new file copies the source's `using` lines was not shown; the step strips the
  Advanced ones.
- `MoveFile(namespaceHandling: update, addProjectReferences: true, dryRun: true)` of
  `Tests.Engines.Advanced/MassiveIntelligenceTests.cs` to `Tests.Engines.Analysis`: `dry_run_ok`, but it would add
  project references to `Engines.Advanced` and `Tests.Support.Advanced`. Keep `addProjectReferences` false and treat
  a reported reference as the stop signal.
- `MoveMember(dryRun: true)` of the six `ConvertToBackgroundService_*` tests out of `SolutionStructureEngineTests`
  into a new class: refused, because the bodies use `SetSource` and `_workspaceManager`, which the staying tests
  also use. `MoveMember` into a target that already declares the same fixture (with `fieldMap`) was not probed;
  Step 3's first forward-route group tries it once with `dryRun`, and the copy fallback is the default.

### Routes

- **By class:** `MoveType(ownFile)`; check the diff for a dropped `//` comment above the type (TODO.md:80) and
  restore it; strip the Advanced `using` lines; fix the fixture to `TestEngines`/`TestTools`; `MoveFile` to the target.
- **Method group, forward** (the moved half is the smaller one): `CreateFile` the new test class beside the source
  with a copy of the fixture the moved tests use; try `MoveMember` with `dryRun` (and `fieldMap`); if refused, write the
  moved test bodies into the new class (`GetMethodSource`, `Member`) and remove the originals with `Member`; then
  `MoveFile` the new file.
- **Method group, inverse** (the moved half is the larger one): `MoveFile` the whole file to the target project, rename
  the class and file for the moved subject (`RenameSymbol`, then `MoveFile` for the file name), delete from the moved
  copy the fields, helpers and `using` lines only the staying tests use (for example the `SolutionStructureEngine
  _engine` field, `SetMultipleFiles` and `using ...Engines.Basic.ProjectStructure`), then copy the staying tests back to
  a new class in the old project by the forward route's copy steps. The staying class keeps its original name, so its
  tests keep their keys.

## Steps

| Step | Files (about) | Edits (about) | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 factories and baseline | 3 | 3 | 2 | implementer-senior |
| 2 class-level splits | 8 | 12 | 3 | implementer-senior |
| 3 Modernization method groups | 12 | 15 | 4 | implementer-senior |
| 4 Analysis method group | 6 | 6 | 3 | implementer-senior |
| 5 easy extras and close | 10 | 12 | 4 | implementer-senior |

Steps 2, 3 and 4 touch disjoint files and depend only on Step 1; they run one at a time because only one `Build`
runs at once. `implementer-senior` is used for all steps because the routes need judgement on refusals; the Step 1
work is within the Haiku tier (D1) if the dispatcher prefers; Step 4 (about 6 files) is over the D1 limit of 3 files.

### Step 1 - factories, baseline, inventory
- Files: `Tests.Support.Basic/TestEngines.cs`; `Tests.Support.Advanced/TestEnginesAdvanced.cs` (`ControlFlowEngine`
  :94, `MetricsEngine` :109).
- Depends on: none
- Effect: text-neutral
- Change: add `MetricsEngine` and `ControlFlowEngine` factories to `TestEngines.cs` (model: the `UsageQueryEngine`
  factory at :155); make the two `TestEnginesAdvanced` members call them (if `Support.Advanced` does not reference
  `Support.Basic`, keep both and leave a `// TODO:` plus an INBOX line). Run the baseline (Execution rules). Write the
  inventory to `<scratch root>\plan_engines_mixed_tests\inventory.csv`: per test file, per moved subject, the test
  classes and methods that reference it (from `Search(mode: references)` on the moved types and renamed methods),
  with a verdict (by class, by method group, unmixed, incidental, layer) and the shared helpers each half needs; the
  scratch inventory is the generated list Steps 2-5 work from (checklist item 15). Also write
  `<scratch root>\plan_engines_mixed_tests\compare-names.ps1`: it takes the baseline file, a fresh run's names and
  `rename_map.csv` (old class to new class, filled in as steps move classes) and prints names missing or new after
  applying the map; Step 5 and each step's Done check use it.
- Done when: `Build` 0 errors; `Tests.Ratchets` and `Tests.Engines.Advanced` green; baseline, inventory and
  `compare-names.ps1` written.
- Defaults: use the grounding's candidate list as the inventory's starting point; extend it for any file the
  `Search` finds.
- Effort: M
- Done: 2ffdf8dd4. Baseline 4593 tests. The inventory found three easy files the plan did not list
  (`ModernizationTests`, `BatteryThirtyFiveTests`, `AdvancedToolsTests`). `compare-names.ps1` takes `-Projects`, and
  its rename map has `OldClass,NewClass,Method,NewProject` columns.

### Step 2 - class-level splits
- Files: `Tests.Battery.Advanced/BatteryTenTests.cs` (`MetricsEngineTests`), `BatteryThirteenTests.cs`
  (`ControlFlowEngineTests`), `BatteryTwentyFiveTests.cs` (`ControlFlowEngineGapTests`);
  `Tests.Engines.Advanced/SentinelAccuracyTests.cs` (`EnumSwitchExhaustivenessTests`); `docs/known-long-message-pins.txt`.
- Depends on: 1
- Effect: text-neutral
- Change: by-class route per class (the four classes are distinct top-level classes using only the fake workspace
  manager, `TestSolutionBuilder` and the engine; each file also carries the Advanced `using` lines to strip). Refresh
  the message-text baseline.
- Done when: `Build` 0 errors; the four classes run in `Tests.Engines.Analysis`; affected projects and
  `Tests.Ratchets` green.
- Defaults: a class that still needs an Advanced reference after the fixture rewrite stays and is listed in the INBOX line.
- Effort: M
- Done: 4be90e7eb. `MoveType` copied only the needed usings and dropped the banner comment above each type
  (restored).

### Step 3 - Modernization method groups
- Files: `Tests.Engines.Basic/SolutionStructureEngineTests.cs` (6 of 8 `ConvertToBackgroundService_*`: inverse
  route; new class `BackgroundServiceModernizationEngineTests`; the 2 `FindCircularDependencies_*` tests stay and are
  copied back),
  `ProjectStructureNormalizeCharacterizationTests.cs` (`ConvertToBackgroundService_ByteExact`, 3 rows, with its
  `Build`, `AssertPinned`, `UntouchedLine` helpers, used only by that test: inverse route; the moved class is named
  `BackgroundServiceNormalizeCharacterizationTests` and its subject category and doc comment are updated; the staying
  test needs `_engine`, `SetSource` and the fixture and keeps the class name
  `ProjectStructureNormalizeCharacterizationTests`); `Tests.Battery.Advanced/BatteryThirtyTests.cs` (class
  `B30_RegressionTests`, 8 `UseFieldBackedProperties_*` tests; forward route; new class `BatteryThirtyFieldBackedPropertyTests`; its `Setup`
  uses `TestToolsAdvanced.ToolContainer`, rewrite to `TestEngines.SyntaxUpgradeEngine(_ws, TestEngines.SentinelConfiguration())`);
  `Tests.Engines.Advanced/BatteryTwentyOneTests.cs` (about 16 `_syntaxUpgradeEngine` tests; forward route; new class
  `BatteryTwentyOneSyntaxUpgradeTests`); `docs/known-long-message-pins.txt`. Targets in `Tests.Engines.Modernization`.
- Depends on: 1
- Effect: text-neutral
- Change: per group, its route. The first forward-route group (`BatteryThirtyTests`) is the pilot for the
  `MoveMember` attempt; note which route worked in this step's Done line. Refresh the message-text baseline.
- Done when: `Build` 0 errors; the moved tests run in `Tests.Engines.Modernization`; names match the baseline
  (with the rename map).
- Defaults: a group whose copy needs more than the fixture stays and is listed in the INBOX line.
- Effort: M
- Done: 48022a779. `MoveMember` was refused on the pilot (private `SetSource` shared with staying tests, and
  `fieldMap` cannot bind a helper), so bodies were copied. Inverse groups: rename in place, recreate the staying class
  under the old name, trim, `MoveFile`.

### Step 4 - Analysis method group
- Files: `Tests.Engines.Advanced/DiscoveryEngineTests.cs` (6 `FindAllThrowSites_*` and 4 `FindObjectCreationSites_*`
  tests; they use only `_usageQueryEngine` and `SetSource`; the fixture builds engines with
  `TestToolsAdvanced.ToolContainer`, rewrite to `TestEngines.UsageQueryEngine` (`TestEngines.cs:155`)); target
  `Tests.Engines.Analysis/UsageQueryEngineTests.cs` (a suffix if the name exists); `docs/known-long-message-pins.txt`.
- Depends on: 1
- Effect: text-neutral
- Change: forward route. `DiscoveryEngineTests` keeps `GetPublicApiSurface_*`, `PreviewRenameImpact_*` and the 3
  `FindServicesNotRegistered_*` tests (they test `DependencyInjectionEngine`; note them in the INBOX line).
  Refresh the message-text baseline.
- Done when: `Build` 0 errors; 10 tests run in `Tests.Engines.Analysis`; names match the baseline.
- Defaults: as Step 3.
- Effort: M
- Done: 64a42d2be. 10 tests moved, 15 stay.

### Step 5 - easy extras and close
- Files: the files the Step 1 inventory marks easy (at least 3 moved tests, no shared helper; candidates from the
  grounding: `BatteryTwentyThreeTests`, `BatteryTwentyTwoTests` and `ToolGapsTests` in `Tests.Engines.Advanced`,
  `MassiveIntelligenceTests` by method group: 4 moved-subject tests, its 2 `DeadCodeEngine` tests stay);
  `docs/known-long-message-pins.txt`; `docs/current/proposals/proposal_engines_basic_regrouping.md` (Progress),
  `docs/current/TODO.md` (line 87), `docs/current/INBOX.md`.
- Depends on: 2, 3, 4
- Effect: text-neutral
- Change: apply the right route per file. Append one INBOX line naming every left-behind file and why (long tail,
  blocked by a reference, shared helper, `DependencyInjectionEngine` tests in `DiscoveryEngineTests`). Compare test
  names with the baseline and the rename map. Update the proposal Progress row and TODO.md.
- Done when: `Build` 0 errors; the name comparison shows only moved names; affected projects and `Tests.Ratchets`
  green; build warnings no higher than `docs/known-build-warnings.*.txt`.
- Defaults: a file that fails the easy rule is not moved.
- Effort: M
- Done: 5a37eb131. Seven groups (33 cases) moved. A shared constant or `CreateSolution`-style helper counted as
  fixture and was copied. `ToolGapsTests` gave only its 3 Analysis tests (its 1 Modernization test stays). Final run:
  no baseline name missing. Build: 0 errors, 102 warnings, unchanged across all steps; this is above
  `docs/known-build-warnings.Solution.txt`, from warnings (mostly CS0618) in files this plan did not touch.

## Tests

Move-only work; the existing tests are the check, compared by test name before and after.

| Test | Layer | Covers | Pass |
| --- | --- | --- | --- |
| the moved classes and groups (Steps 2-5) | engine | moved engines behave as before | same `Class.Method(case)` keys pass in the new project |
| `Tests.Ratchets`: `TestPlacementRatchetTests`, `MessageTextRatchetTests`, `AnalysisAndModernization_DoNotReferenceBasicOrAdvanced` | ratchet | placement, message pins and project references hold | passes |
| existing tool, service and server suites | tool, service, server | `TestEnginesAdvanced` delegation unchanged | 0 failures |

## Out of scope

- Long-tail files with 1-2 moved tests, and files whose moved half needs an Advanced reference (INBOX line).
- Incidental files and layer tests (they stay by decision).
- Organizing Basic capability tests by class (`SignatureEdit` and similar) in `Tests.Engines.Basic`; the Step 1
  inventory method can be reused for it in a separate plan.
- Other SPLIT engines' mixed files (`BasicRefactoringEngine`, `MsToolAugmentEngine`).

## Risks and open decisions

- The `MoveMember` path with an existing fixture is unprobed; the copy fallback is the default, so a refusal costs
  tokens, not a rescope.
- Inventory counts come from outlines and match lines; `ToolGapsTests`, `BatteryTwentyThreeTests` and
  `BatteryThirtyThreeTests` bodies were not read in full.
- Whether `MoveType` copies the source `using` lines into the new file is unprobed; the by-class route strips them.
- Three classes share the name `BatteryTwentyTwoTests` across projects; the key ignores namespace, so a collision in
  the baseline file is resolved by listing the project in the key for that class.

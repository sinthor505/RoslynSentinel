# Plan: Retarget tool-class tests onto services with a compiler-driven codemod (tool boundary plan 4, retarget half)

**Status:** IMPLEMENTED 2026-12-21. 0c3fc030b..b60d267b2 plus close-out a0c603db3: 152 test files moved to `Tests.Services.*`, 2780 passing tests before and after the moves; tool-surface tests and `AsyncifyTools` tests stay on the tools.

**Part of:** [plan_tool_boundary_design.md](../plan_tool_boundary_design.md), Step 4 (plan 4, tests to services), under
[the roadmap](../plan_roadmap_layering_and_project_splits.md), Phase 5.2b. Continues
[plan_tool_tests_to_services.md](plan_tool_tests_to_services.md) (its Steps 1 to 3, and 5 to 6 for Steps 9 and 10, are
prerequisites). Source doc: [proposal_retarget_forwarder_callers_extension.md](../../proposals/closed/proposal_retarget_forwarder_callers_extension.md)
(the engine extension it proposed is not built; see Decision).

## Problem
Tests reach services through tool classes and read `.SuccessData`/`.ErrorData` through `TestCall`. About 2,026 call-site
lines in about 190 test files (25 tool classes with call sites; `Tests.Server` excluded) still name a tool class, so
roadmap Phase 5.2b and plan 4 stay open. Today's `RetargetForwarderCallers` recognizes 573 of those lines (28.3%); the
proposal's engine extension would reach 68.6% by static estimate and fails its own gate (refusals 31.4% vs 15%). A
compiler-driven codemod probe (PROBE3, Decision) retargeted a 25-file class with 1 hand-fixed line and a 15-file class
with 7 hand-fixed files, tests unchanged.

## Original intent
Confirmed by the owner 2026-12-20; the Goal's means changed by owner decision Q7 (Decision).
- **Goal:** tool-class tests that only check a service call the service and live in `Tests.Services.*`; the bulk of the
  retargeting is done by scripts driven by the compiler (replace, build, fix errors by script, hand-fix the leftovers),
  then the tool-free files move. Assertions and `TestCall` stay.
- **Non-goals:** rewriting assertions to DTOs or retiring `TestCall` (owner Q4, later follow-up); retargeting
  `Tests.Server` (stays on the tools for MCP correctness); changing service or tool behaviour; extending
  `RetargetForwarderCallers`; gating the roadmap Phase 6 move of delivery and tool-surface types (owner Q8 of the parent).
- **Hard requirements:** 0 test failures and no test removed or weakened (per-class test counts equal before and after);
  every step leaves a building solution except inside a class run (a non-compiling intermediate state is allowed there,
  repaired or restored before the commit); no hundreds or thousands of repeated hand or agent edits (scripts do the bulk;
  hand fixes are capped per class); no silent change of a call's meaning (a tool default or pinned constant the service does
  not share is written explicitly).
- **Aims:** all 25 classes; the cap on hand fixes keeps a hard class from consuming the run, its leftovers are recorded.
- **Parent target state:** roadmap Layers table: `Services.*` is the main test surface and tool tests check MCP
  correctness only.
- **Interim:** assertions still go through `TestCall`; the follow-up that removes it replaces that. Test files that test
  the tool surface by reflection stay on the tools.

## Decision
All dated 2026-12-20.
- **Readiness (plan-design): independent review clean at 77dafb2b8** (three judgement rounds, anchors script exit 0 with
  19 MATCH and 2 SKIP probe rows).
- **Q7 (owner): codemod playbook instead of the engine extension.** One plan covering all 25 classes: per class a
  named-argument pre-pass, a token swap, explicit insertion of tool defaults and pinned constants the service does not
  share, a compile-error-driven repair loop, capped hand fixes, filtered tests with equal counts, one commit. No engine,
  service or tool change, no wire change, no goldens. Why: PROBE3 (below) and the engine design failing its own static
  gate. This reopens the earlier staged Plan A/B/C (Q3) and the proposal's Q1 text "extend `RetargetForwarderCallers`";
  the owner approved the Original intent change by choosing option A with the direction check's "accept and update".
- **Q8 (owner): this plan runs after the parent plan's Steps 1 to 3** (`TestServices` factories, the inventory
  generator); Steps 9 and 10 also need the parent's Steps 5 and 6 (move list, ratchet). Why: do not create service
  factories in two places.
- **Q9 (owner): `DeliberateHookBypass` approved for this plan's scripted `.cs` text edits only.** Every shell command that
  runs the codemod scripts carries the comment `DeliberateHookBypass: plan_tool_tests_codemod_retarget scripted test edits`
  (`reference_hook_bypass.md`; the hook judges the command line, so it may not block a script call at all, in which case
  nothing is logged to `.claude/journal/hook-bypass.jsonl`). Hand fixes use the MCP tools. Production code is never edited by
  the scripts.
- **2026-12-21 (owner): extend the script and raise the cap.** The driver also swaps the multi-argument
  `TestTools.XTools(m, ...)` and `GetRequiredService<XTools>()` forms (so they are no longer hand fixes), and the hand-fix
  cap is raised from 10 to 25 files per class (the number is the dispatcher's choice). Why: these forms are in most of the
  remaining call-site lines and put `WholeFileWriteTools` over the old cap.
  Built 2026-12-21: multi-argument factories map only for the listed forms (`WholeFileWriteTools`, 2 and 6 arguments);
  `GetRequiredService<XTools>()` becomes `GetServiceOrCreateInstance<S>(provider)`; `new XTools(service)` and
  `XTools(impl)` unwrap to the service; a tool-only named argument is dropped; a file with `GetFields` or
  `Is.TypeOf<XTools>` stays on the tool; `report.json` lists every line still naming the class (`leftOnTool`).
  Still hand fixes: the 11-argument `WorkspaceTools` and `GenerationTools(m, logger)` factories, `new XTools(m)`.
  Trial on `WholeFileWriteTools`: exit 0, 21 files, 0 hand fixes, its changed fixtures 320 of 320 passed.
- **Decided and reported (no owner question; the owner can object):**
  - Hand-fix cap: at most 10 hand-edited files per class (proposal Former Step 13, files instead of sites). Over the cap, or
    after 8 repair iterations, the class is restored from the driver's backup, recorded with its remaining errors, and the run
    continues with the next class.
  - **Revert route (review findings):** `Git` has no restore operation and shell git is hook-blocked, so the revert is a
    scripted `.cs` write under Q9. The driver backs up `InScopeFiles` of the class plus the files the pre-pass preview names
    to `<scratch>\tool-test-retarget\<class>-<timestamp>\backup\` before the first edit, and every writer function backs up any
    other file (a using added, `BatteryToolFactory`, a set record's neighbours) just before first touching it. After the run it
    records a SHA-256 per touched file in `report.json` (`afterHashes`). `-Restore` copies the backups back and deletes the files the
    run created only if each file's current hash equals `afterHashes` (otherwise it refuses and names the file; `-Force` overrides,
    used only by the dispatcher after its own hand fixes). `-Restore` is valid only **before** the class commit (the created files are then
    untracked); after the commit a revert uses `Git(operation: revert)`.
  - **Peers:** before a class run the dispatcher calls `ListAgents` and sends `HOLD <the class's in-scope files and
    ToolServiceSets/*>` to every peer sharing the working tree, and `RELEASE` after the commit or restore (the non-compiling
    window fails any peer `Build`); `Git(status)` must show no uncommitted change in those files, else the class waits.
  - A file that uses reflection on the tool class (`typeof(XTools)`, `nameof(XTools.M)`, `GetMethod`) tests the tool surface:
    the script leaves it on the tool and lists it in `class-tiers.csv` (generated); the class gets a `// TODO:` per file. The
    earlier idea of excluding wrapper tests such as `RetargetForwarderCallersToolTests` is dropped: such a test calls the
    tool method only, so it becomes a service test and moves like the others.
  - `AsyncifyTools` (Advanced, custom construction, `ThrowIfOpen()` skipped by a direct call) is skipped; its 4 test files
    keep a `// TODO:`. `Tests.Server`, `Tests.Harness`, `Tests.Ratchets` and `Tests.Services.*` are never in scope.
  - Files in `Tests.Git`, `Tests.Git.ProcessState`, `Tests.Tools.Basic.BuildRunTest` and `RoslynSentinel.Tests` are retargeted
    like the others but do not move (the parent's move rule covers only `Tests.Tools.Basic`, `Tests.Tools.Advanced` and
    `Tests.Asyncify`, and the parent's Decision accepts service tests staying in those projects). They then call services.
  - A class holding more than one service type gets a generated test-support record, pinned here: name `<ClassBase>ServiceSet`
    (`ClassBase` is the class name without the `Tools` suffix), namespace `RoslynSentinel.Tests.Support.Basic.ToolServiceSets`
    (Basic only),
    `public sealed record <ClassBase>ServiceSet(<S1> <P1>, <S2> <P2>, ...)` with one property per service type, property name =
    the service's simple name without the `Service` suffix, and `public static <ClassBase>ServiceSet Create(IWorkspaceManager
    workspaceManager)` that builds each property with `TestServices.Create<S>(workspaceManager)` (fully qualified). The swap
    retypes the holder (token `XTools` becomes `XServiceSet`, `TestTools.XTools(m)` becomes `...ToolServiceSets.XServiceSet.Create(m)`)
    and the repair loop rewrites `holder.ToolMethod(` to `holder.<Property>.<ServiceMethod>(`. The set holds services only;
    tests still call the services.
  - The set record is generated for tier 2 (Basic) classes only. A tier 3 class that holds more than one service type is
    SKIPPED-EXCLUDED with a `// TODO:` (Advanced, low priority, none known today); its set path is therefore not needed.
  - Tier precedence in `class-tiers.csv`: 3 if the tool class's project is `Tools.Advanced`, `Tools.Experimental` or
    `Server.Advanced`; else 2 if it holds more than one service type; else 1 if any method is renamed or has an inserted
    default or constant; else 0. Class counts per tier are generated at run time; the 2026-12-20 census estimate is about 8
    tier 0.
  - Service construction in swapped initializers is `RoslynSentinel.Tests.Support.Basic.TestServices.Create<S>(m)` (or
    `RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<S>(m)`), fully qualified, only for the one-argument
    `(m)` factory form; the existing per-service `TestTools` factories stay (the parent keeps them). Any other initializer form
    (a helper, `new XTools(...)`, a factory with other arguments, `GetRequiredService<XTools>()`) is left to the hand fixes, and
    the report lists the forms found.
  - Test selection per class: the `RunTest` filter is `FullyQualifiedName~<fixture>` joined with `|` for the fixtures in the
    class's in-scope files, one call per test project, in chunks of at most 25 fixtures; baseline and result counts are
    recorded in the tracker; equal counts and 0 failures are required.
  - `markObsolete`, typed counts and the other engine-extension items are dropped with the extension.
  - Reconciling the main server: after a driver run (or `-Restore`) the dispatcher calls `LoadSolution` with `forceReload: true`
    before any hand fix or `Build` on the main server (`ExternalFileDrift` only lists drift and does not reload).
  - Reported decision (not owner-accepted): forwarding coverage of the tool wrappers moves to `Tests.Server` and the tool-surface
    parity tests; the swapped tests no longer exercise the tool's forwarding. The parent keeps MCP correctness in `Tests.Server`.
  - Review round 1 (explore-tier2, sonnet, 2026-12-20): two blockers (no revert route, Steps 7 and 8 pairing) and about 25 gaps
    were settled in this version; none needed an owner question.
- **PROBE1 (real apply of today's tool, worktree at 94b7f5eb6):** `RetargetForwarderCallers` with `deriveInitializers: true`
  on `DocumentationTools` (43 sites): 6 retargeted, 37 unresolved, Build 0 errors; a hand template failed the whole class
  (one helper-built holder); `[Obsolete]` is added to kept forwarders even with `removeForwarders: false`; a fresh worktree
  must be restored. Raw files under `<scratch>\plan_design_retarget_forwarder_callers_extension\` (`raw-*`).
- **Census INV1 to INV3 (syntax only, same scratch dir; `SUMMARY.md`, `FOLLOWUP.md`):** 2,026 in-scope call-site lines
  (the proposal's 1,924 double-counted two-hop lines and dropped 99 Advanced lines); 128 tool methods: shape A 61, B 43,
  C 24; 0 of 61 A methods have a default mismatch; 13 methods have one (11 B, 2 C; only `FindReferences.includeTests` and
  `ListAll.includeTests` differ in value, tool false and service true); 65 of the 128 call a service method of another
  name. Holder initializers 1,006: trivial helper 24 declarations, non-trivial 21, custom construction 136 rows.
- **PROBE3 (compiler-driven codemod, detached worktree at 77dafb2b8, restored; `p3*.ps1`, `p3-core-all.patch`,
  `p3b-signature-probe.patch`, `p3-*.json`, `p3b-errors-iter*.csv` in the same scratch dir):** the route was a private
  playbook server on the worktree (`scripts/roslynsentinel-playbook.ps1`: `Start-PlaybookServer`, `Invoke-McpTool`), through
  which the agent ran `NamedArguments`, `Build` (`fullBuildThrowaway`) and `RunTest` (scope project, fixture filter).
  - `CoreRefactoringTools` (25 files, 226 tests): `NamedArguments` pre-pass (190 call sites, 707 arguments named, 22 files,
    8-9 s per apply; the tool wanted `scopeName` and `minParameters` passed though the schema says omit `scopeName`);
    token swap (177 tokens in 23 files, existing `TestTools.CoreRefactoringService(m)` factory); 2 full builds (35.7 s,
    23.8 s); 1 hand fix (a `GetRequiredService<CoreRefactoringService>()`); tests 226 of 226 before and after; no
    `.SuccessData`/`.ErrorData` line changed (tool and service return the same payload types; `TestCall.Run` takes both
    shapes; only 8 methods repo-wide return `SentinelCallToolResult`). `RetargetForwarderCallersToolTests` was left
    unswapped in the probe only because the brief said so.
  - `RefactoringSignatureTools` (15 files plus `BatteryToolFactory`): 128 token swaps, 7 build iterations (errors 5, 93, 25,
    14, 2, 2, 0), 89 CS1061 renames and 35 CS7036 default insertions by error-driven scripts, 7 files hand or regex fixed;
    tests 206 of 206 Basic, 9 of 9 Advanced.
  - `SemanticFindReplace(replaceInvocation)` refuses a factory swap whose return type changes (`TargetIneligible`);
    `RenameSymbol` would change production code; so the swap is a script.
  - Estimate: about 8 classes easy, about 17 needing the repair loop and 5 to 10 hand-fixed files each.
  - Not probed: tier 2 (`WorkspaceTools`, `WorkspaceReadNavigationTools`), tier 3, a `MoveFile` apply of up to 25 files (the
    parent's record is a dry run on 6 files), a `Git` commit by listed scope (standard). Fallback for each: the class outcome
    classes; tier 2 starts with the smaller `WorkspaceReadNavigationTools`.
- **Superseded design:** the engine extension (argument mapping, local and factory-call holders, scopes, typed counts)
  stays described in the proposal; static pre-gate E 68.6%, U 31.4% (CustomConstruction 256, ParameterHolder 190,
  NonTrivialHelper 167, UnknownHolder 15). Not built.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `scripts/roslynsentinel-playbook.ps1` | exists |
| path | `scripts/Invoke-ScriptTests.ps1` | exists |
| path | `scripts/roslynsentinel-playbook.Tests.ps1` | exists |
| path | `scripts/Get-ToolMigrationInventory.ps1` | exists |
| path | `scripts/Get-ToolServiceMap.ps1` | absent (new); not git-ignored |
| path | `scripts/Get-ToolServiceMap.Tests.ps1` | absent (new); not git-ignored |
| path | `scripts/Invoke-ToolTestRetarget.ps1` | absent (new); not git-ignored |
| path | `scripts/Invoke-ToolTestRetarget.Tests.ps1` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Support.Basic/TestTools.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Advanced/BatteryToolFactory.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/TestPlacementRatchetTests.cs` | exists |
| tool | `NamedArguments.targetSymbol` | parameter exists; on toolset namedarguments |
| tool | `NamedArguments.minParameters` | parameter exists |
| tool | `MoveFile.namespaceHandling` | parameter exists |
| tool | `RunTest.filter` | parameter exists |
| tool | `LoadSolution.forceReload` | parameter exists |
| tool | `GitRemote.operation` | parameter exists |
| probe | `NamedArguments`, `Build` and `RunTest` through a private playbook server on a worktree | probe record: Decision PROBE3 |
| probe | swap script and repair loop on two classes | probe record: Decision PROBE3 |
| slice | Step 10 (one batch): 25 files, 2 operations, 3 projects | within tier S2 |
| number | `(Get-ChildItem RoslynSentinel.Tests.Tools.Basic -Filter *.cs -Recurse).Count` | >= 100 |

## Execution rules
Run mode: Batched. Why: 11 steps, the class steps are a loop of the same procedure over generated lists, and a tracker
must survive compaction. One `Build`/`RunTest` at a time (subagents included): no step pairs with another; the class runs
share one working tree and a deliberately non-compiling intermediate state.

**Prerequisites (check before Step 1, do not start otherwise):** parent plan Steps 1 to 3 implemented (`scripts/Get-ToolTestInventory.ps1`,
`RoslynSentinel.Tests.Support.Basic/TestServices.cs` and `RoslynSentinel.Tests.Support.Advanced/TestServicesAdvanced.cs` exist;
they are not Anchors rows because they do not exist yet at HEAD); Steps 9 and 10 also need parent Steps 5 and 6. If a
prerequisite is missing, stop and report.

**Overlap.** No session holds the test projects or `scripts/` for this work. `plan_services_core_tools_core_navigation.md`
(DRAFT) moves `WorkspaceReadNavigationTools` and splits `Search`; `plan_common_phase6b_operation_context_split.md` (DRAFT)
edits `Tests.Tools.Basic` files. Neither pins a baseline: this plan never hand-writes a class or file name, Step 1 regenerates
the tiers from the sources at run time, the dispatcher records HEAD in the tracker at the start and re-runs Step 1's script
when HEAD moves under another plan. Class names in this plan are examples from the 2026-12-20 census.

**Per-class procedure (Steps 4 to 8).** The dispatcher runs it for each class in the tier list, one class at a time:
0. Peers: `ListAgents`, `HOLD` to peers sharing the tree (Decision "Peers"); `Git(status)` shows no uncommitted change in the
   class's in-scope files.
1. Baseline: `RunTest` per test project with the filter of Decision "Test selection"; record total, passed, failed per project
   in the tracker.
2. `Invoke-ToolTestRetarget.ps1 -Class <X>` (every shell command carries the bypass comment of Decision Q9): backup, pre-pass,
   argument completion, swap, repair loop. It writes a report and leaves the files edited. It never commits.
3. `LoadSolution` with `forceReload: true` on the main server, then hand fixes for the remaining errors (implementer-senior, MCP
   tools, only files in the report), at most 10 files per class.
4. `Build` 0 errors; `RunTest` as in step 1: counts equal and 0 failed.
5. One `Git` commit, scope `listed`, files = `Git(status)` filtered to `report.json` `filesChanged` and `filesCreated` plus the hand-fixed files (never other dirty or untracked files),
   trailers `Plan: tool_tests_codemod_retarget` and `Co-Authored-By`; then `RELEASE` to the peers. A restore (`-Restore`, with
   `-Force` after hand fixes) instead of a commit also ends with `LoadSolution` (`forceReload: true`) and `RELEASE`.
Outcome classes per class (one table, used everywhere in this plan): **DONE**; **DONE-WITH-STAY** (files left on the tool by the
reflection rule, each with a `// TODO:`); **SKIPPED-OVER-CAP** (more than 10 hand-fix files, or exit code 3 of the driver: run
`-Restore`, record the remaining errors); **FAILED-TESTS** (counts differ or a test fails: investigate once; a real behaviour
difference between tool and service is named in the report and the class is restored; no test is weakened); **SKIPPED-EXCLUDED**
(Asyncify, or a tier 3 class with more than one service type: the generator marks it in `Notes`). Anything other than DONE or DONE-WITH-STAY goes to the close-out report, never to an open question. The caps (10 files,
8 iterations, 25 fixtures per filter chunk, 25 files per move batch) are decisions of this plan, not measurements: PROBE3
needed 1 and 7 hand-fix files and 2 and 7 iterations.

**Sizing table** (tiers in `.claude/implementer-tiers.json`; the scripts are new files, lane implementer-senior, which has no tier limit):

| Step | Files | Edits | Call sites | Projects | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 map generator | 2 new scripts | new | 0 | 0 (scripts) | implementer-senior |
| 2 text transforms and tests | 2 new scripts | new | 0 | 0 | implementer-senior, test-writer |
| 3 driver | 1 existing script (Step 2) | edits | 0 | 0 | implementer-senior |
| 4 to 8 class runs | per class, script plus up to 10 hand files | scripted | per class | test projects | orchestrator, implementer-senior for hand fixes |
| 9 move rule | 1 existing script (parent generator) | 1 clause | 0 | 0 | implementer-senior |
| 10 moves | per batch up to 25 files | 0 | 0 | 3 | implementer-sweep S2 |
| 11 close-out | scripts, docs | few | 0 | 0 | direct |

## Steps

### Step 1 - Tool-to-service map and class tiers (generator)
- Files: new `scripts/Get-ToolServiceMap.ps1`, new `scripts/Get-ToolServiceMap.Tests.ps1`.
- Depends on: none (prerequisites above). Pairs with: Step 2 (the CSV columns below are the contract; disjoint files; the
  dispatcher builds nothing, scripts only).
- Effect: text-neutral; writes CSV only under `<scratch>\tool-service-map\` (`scripts/roslynsentinel-scratch.ps1` resolves
  the scratch root).
- Change: one self-contained script. It does **not** consume the parent generator's CSVs: their column names are not pinned in
  the parent plan and its test-file scan is built for the move rule, not for the seven in-scope projects; the duplication is
  bounded because the prototypes already exist. It starts from the prototypes `inv1lib.ps1`, `inv1.ps1`, `inv1-post.ps1`
  (INV1) and `census.ps1`, `inv3.ps1` in `<scratch>\plan_design_retarget_forwarder_callers_extension\` (Roslyn syntax parse,
  `RawKind -eq 8508` for identifier tokens); if they are gone, write it from this spec. It reads every public method of each tool
  class (not only `[McpServerTool]` methods) and follows a delegator to another tool class (`WorkspaceTools` to
  `WorkspaceReadNavigationTools`) to the final service. Outputs, columns in this order:
  - `tool-service-map.csv`: `ToolClass, ToolMethod, WireName, ToolFile, ServiceType, ServiceMethod, ServiceProperty, Shape, ParamMap,
    InsertDefaults, InsertConstants, DroppedToolParams, UnboundServiceParams, Notes`. `WireName` is empty for a non-tool method;
    `ServiceType` is the full name (of the final service for a delegator);
    `ServiceProperty` is the simple name without the `Service` suffix; `Shape` is `A`, `B`, `C`, `Delegator` or `Block` (`Block` has no
    service method: the repair leaves such a call and lists it); `ParamMap` is
    `toolParam>serviceParam` pairs joined by `;`; `InsertDefaults` is `serviceParam=text` pairs joined by `;` (the **service**
    parameter name; the text is the tool parameter's default expression, for parameters whose tool default exists and the
    service has none or another); `InsertConstants` is `serviceParam=text` pairs for arguments the call passes that are not tool
    parameters; the last three are `;`-separated lists.
  - `class-tiers.csv`: `ToolClass, ToolProject, ServiceTypes, Tier, InScopeFiles, InScopeLines, Fixtures, TestsPerProject,
    ReflectionExcludedFiles, FactoryForms, Notes`, tier rule of Decision; `FactoryForms` lists the distinct initializer forms
    found (`TestTools.X(m)`, helper, `new`, `GetRequiredService`, other). In-scope projects: `Tests.Tools.Basic`,
    `Tests.Tools.Advanced`, `Tests.Asyncify`, `Tests.Git`, `Tests.Git.ProcessState`, `Tests.Tools.Basic.BuildRunTest`,
    `RoslynSentinel.Tests`.
  - Test T10 (plain assert script on a tiny temp source tree).
- Done when: running the script from the repo root writes both CSVs; the rows with a non-empty `WireName` equal the 2026-12-20 census
  (128 methods; A 61, B 43, C 24) or the difference is reported with its cause; `Invoke-ScriptTests.ps1` passes T10.
- Defaults: syntax-only binding with simple-name lookup in `Services.*` as the prototypes; an unresolvable method gets an
  `Unresolved` note and no row is guessed. Effort: M
- Lane: implementer-senior. Tool: file write (`.ps1`, not C#).
- Done: 0c3fc030b. 128 methods, A 61, B 43, C 24 (13 `C` plus 11 `Block`). Call-site lines 1999, not 2026: 27 are in
  reflection-excluded files. Tier classes 7/11/2/8. `WorkspaceReadNavigationTools` has no in-scope file (its one file uses
  `typeof`), so Step 7 has no pilot class (INBOX line).

### Step 2 - Text transforms and their tests
- Files: new `scripts/Invoke-ToolTestRetarget.ps1` (functions behind a dot-source guard: the body that runs only when the
  script is invoked, not dot-sourced), new `scripts/Invoke-ToolTestRetarget.Tests.ps1`.
- Depends on: none beyond the CSV contract of Step 1. Pairs with: Step 1.
- Effect: text-neutral (scripts only).
- Change: port `p3-swap.ps1`, `p3-fixer.ps1`, `p3-fixer-cs7036.ps1`, `p3-errors.ps1` from the scratch dir (spec below if gone) into
  functions, all preserving BOM and line endings (CRLF) and reading `tool-service-map.csv` by column name:
  - `Get-InScopeFiles` (from `class-tiers.csv`).
  - Signatures (text in, text out; no file I/O except where stated): `Convert-ToolTokens -Text <string> -ToolClass <string> -Service <map row
    set> -Tier <int> -> <string>`; `Complete-CallArguments -Text <string> -MapRows <rows of the class> -> <string>`;
    `Repair-FromDiagnostics -Text <string> -Diagnostics <object[]> -MapRows <rows> -Tier <int> -> <string>` where a diagnostic is
    `{Code, File, Line, Column, Message}` (1-based; `Column` is the start of the offending identifier, so the CS1061 rename reads the
    identifier at that position, not the compiler's English text; the CS7036 repair reads the parameter name in the message, which the
    server emits in English); `Test-ReflectionOnToolClass -Text -ToolClass -> <bool>`; `New-ServiceSetFile -ClassBase -Services
    -> <string>`. The order of operations on one file (pinned in Step 3): pre-pass, `Complete-CallArguments` (the file still names the
    tool class, which is the lookup key: a call matches a map row when its invoked name equals a `ToolMethod` of a class whose token the
    file names **and its receiver is a name the file types as that class** (declared `XTools name`, or `var name = ...XTools...(` , or a member such as `h.Tools` of a record the file declares); a same-named call on another receiver, or two classes in one file with the same method name, is left unchanged and listed for the hand fixes), `Convert-ToolTokens`, then the build and
    repair loop. The text between those steps is never built, so a call that has the tool method name and a service parameter name is
    expected.
  - `Convert-ToolTokens`: Roslyn identifier tokens only (strings and comments stay). `TestTools.<X>Tools(m)` and
    `BatteryToolFactory.Create<X>Tools(m)` with the single `(m)` argument become
    `RoslynSentinel.Tests.Support.Basic.TestServices.Create<S>(m)` (Advanced: `RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced`),
    `S` the full service name; for a tier 2 class the retype and factory of the set record of Decision; every other `XTools`
    token becomes the service (or set) simple name.
  - `Complete-CallArguments`: for a call to a method in the map whose argument list names no argument of that service
    parameter, insert `serviceParam: text` for each `InsertDefaults` and `InsertConstants` entry; calls already naming it are
    unchanged. Runs after the pre-pass (arguments are named).
  - `Repair-FromDiagnostics`: CS1061 rename from the map (for tier 2: `holder.ToolMethod(` to `holder.<ServiceProperty>.<ServiceMethod>(`);
    CS7036 insert `name: null` or the default text of the parameter the message names (one parameter per round: the compiler
    reports the first only); CS1739 rename a named argument from `ParamMap`; CS0246 add the using for the swapped type.
    A diagnostic it does not recognize stays in the report.
  - `Test-ReflectionOnToolClass`; `New-ServiceSetFile` (writes the record of Decision, text pinned there).
  - Tests T1 to T9 in the test table.
- Done when: `Invoke-ScriptTests.ps1` passes T1 to T9.
- Defaults: a diagnostic the fixers do not recognize is left in the report, never guessed. Effort: M
- Lane: implementer-senior (functions), test-writer (T1 to T9). Tool: file write.
- Done: af959ee7d. `Complete-CallArguments` and `Repair-FromDiagnostics` take an optional `-Skipped` list.

### Step 3 - Driver, backup and restore
- Files: `scripts/Invoke-ToolTestRetarget.ps1`, `scripts/Invoke-ToolTestRetarget.Tests.ps1`.
- Depends on: 1, 2
- Effect: text-neutral.
- Change: add the driver body, ported from `p3.ps1` (`Start-PlaybookServer($ServerDir, $SolutionPath, $RunDir)`,
  `Get-PlaybookTools`, `Invoke-McpTool`, `Stop-PlaybookServer` from `scripts/roslynsentinel-playbook.ps1`). Parameters:
  `-Class` (required), `-SolutionPath` (default the repo `RoslynSentinel.slnx`, so a worktree copy can be driven), `-ReportDir` (default
  `<scratch>\tool-test-retarget\<class>-<timestamp>\`), `-Restore <reportDir>` with `-Force`. Flow: back up `InScopeFiles` of the class
  into `<ReportDir>\backup\` keeping relative paths (every writer function also backs up any other file just before first touching it,
  and the preview's file list is added); start a private server; pre-pass `NamedArguments` per tool method of the class and per
  in-scope test project (`scope` `project`, `scopeName` the test project name, `minParameters` 1, `literalArgumentsOnly` false,
  `mode` preview then apply; `targetSymbol` found with `Search(mode: symbol)`; never solution scope, which would also touch
  `Tests.Server` and production callers); `Complete-CallArguments`; `Convert-ToolTokens`; the repair loop (`Build` with the
  `fullBuildThrowaway` level PROBE3 used, so the shared `bin/obj` stays untouched; collect errors, `Repair-FromDiagnostics`, at most 8
  iterations); write `report.json`; stop the server. `-Restore` is specified in the Decision "Revert route" (hash check, created files
  only, valid before the class commit). `report.json` fields: `class, startedAt, iterations[{n, errorCount, byCode}], filesChanged[],
  filesCreated[], afterHashes{path: sha256}, remainingErrors[{code, file, line, column, message}], factoryForms[], reflectionExcluded[],
  exitCode, backupDir`. Exit codes: 0 `Build` clean, 2 errors remain for hand fixes, 3 iteration cap reached, 1 script or server
  failure. Pure function `Get-ClassOutcome` maps (exit code, hand-fixed file count, test counts before and after) to the outcome classes
  of Execution rules (T11); the backup and restore round trip is T12. It never runs `RunTest` or `Git`, and deletes only files it created.
- Done when: `Invoke-ScriptTests.ps1` passes T11 and T12; run on a throwaway sibling worktree of HEAD under the scratch root
  (created with `GitRemote` `worktree add`, gated: `McpToolsetControl(names: ["GitRemote"])`, on the throwaway branch `tmp-codemod-step3` and removed afterwards with `worktree remove` and `discardUncommittedChanges`, then the branch deleted; restored with `dotnet restore`) for
  `CoreRefactoringTools` with `-SolutionPath` pointing at it, the driver ends with exit code 0 or 2 and at most 3 remaining
  errors, a valid `report.json`, and `-Restore -Force` returns the worktree to a clean `git status`. The throwaway worktree is outside
  the repo, so no bypass is needed there; Step 4 is the real run.
- Defaults: iteration cap 8 (PROBE3 needed 2 and 7). The pre-pass is one preview and one apply per tool method and per in-scope test project (8-9 s per apply in PROBE3): the tracker records elapsed time per class; `WorkspaceTools` is expected to take tens of minutes. Effort: M
- Lane: implementer-senior; T11 and T12 by test-writer. Tool: file write.
- Done: 05cf449b9. Worktree run of `CoreRefactoringTools`: exit 0, 24 files, no remaining errors, restore left the tree
  clean, 4 min 5 s. The driver regenerates the CSVs into `<ReportDir>\map`; run it with `pwsh -File`. A swapped
  `GetRequiredService<XService>()` compiles and can fail only in the tests.

### Step 4 - Pilot: `CoreRefactoringTools` (tier 0)
- Files: the class's in-scope test files (about 25 in `Tests.Tools.Basic`), per the per-class procedure.
- Depends on: 3
- Effect: tests only.
- Change: the per-class procedure for `CoreRefactoringTools`.
- Done when: outcome DONE with the baseline test counts equal before and after (PROBE3: 226 of 226 on 25 files), `Build` 0 errors, one commit.
- Defaults: if more than 3 files need hand fixes, stop the run and report (scripts diverge from PROBE3). Effort: M
- Lane: orchestrator; hand fixes implementer-senior.
- Done: 315f61aad. DONE, 226 of 226 before and after, 1 hand fix (Class outcomes).

### Step 5 - Tier 0 classes
- Files: the in-scope files of every tier 0 class in `class-tiers.csv`, per class.
- Depends on: 4
- Effect: tests only.
- Change: the per-class procedure for each tier 0 class, fewest lines first.
- Done when: every class has an outcome in the tracker; DONE or DONE-WITH-STAY classes are committed.
- Defaults: unspecified behaviour is a RESCOPE. Effort: L
- Lane: orchestrator; hand fixes implementer-senior.
- Done: e2da26a80 (last class commit). Every tier 0 class has an outcome: 3 DONE, 2 DONE-WITH-STAY (plus the
  pilot, DONE), 1 SKIPPED-OVER-CAP (WholeFileWriteTools). Outcomes under Class outcomes.

### Step 6 - Tier 1 classes (renames, defaults, constants)
- Files: the in-scope files of every tier 1 class.
- Depends on: 4 (run order 5 then 6; no data dependency)
- Effect: tests only.
- Change: the per-class procedure. `Complete-CallArguments` makes tool defaults and pinned constants explicit; verify that the
  two value differences (`FindReferences.includeTests`, `ListAll.includeTests`: tool false, service true) appear in the map and
  that every swapped call names them.
- Done when: every class has an outcome.
- Defaults: a class whose repair loop reaches iteration 8 is SKIPPED-OVER-CAP. Effort: L
- Lane: orchestrator; hand fixes implementer-senior.
- Done: ccac2bcce (last class commit). Every tier 1 class has an outcome (Class outcomes). `ListAll` belongs to the tier 2
  classes, so its `includeTests` is checked in Step 7; `FindReferences` calls name it.

### Step 7 - Tier 2 classes (more than one service type)
- Files: the in-scope files of every tier 2 class (`WorkspaceReadNavigationTools` first as the pilot, then `WorkspaceTools`, about 70
  files), and the generated `ToolServiceSets/*ServiceSet.cs`.
- Depends on: 4 (run order after 6)
- Effect: tests only.
- Change: the per-class procedure with `New-ServiceSetFile`. `WorkspaceTools`' delegators to `WorkspaceReadNavigationTools` have
  `Delegator` rows in the map (Step 1) pointing at the final service, so the repair rewrites them to that service's set property.
  Tier 2 is unprobed: if the pilot class is SKIPPED-OVER-CAP, record it and run
  `WorkspaceTools` anyway.
- Done when: every class has an outcome; the set records exist for the classes done.
- Defaults: the 10-file cap counts hand-edited files only, not scripted ones. Effort: L
- Lane: orchestrator; hand fixes implementer-senior.
- Done: 68ec3bdb7. Both tier 2 classes have an outcome (Class outcomes); `WorkspaceReadNavigationTools` had nothing to
  retarget. All four retargeted `ListAll` calls name `includeTests`.

### Step 8 - Tier 3 classes (Advanced, Experimental, Server.Advanced)
- Files: the in-scope files of every tier 3 class.
- Depends on: 4 (run order after 7, because the runs share one working tree and one Build)
- Effect: tests only.
- Change: the per-class procedure; `AsyncifyTools` is SKIPPED-EXCLUDED (Decision). A tool factory in `Tests.Tools.Advanced/BatteryToolFactory.cs`
  or `TestToolsAdvanced.cs` that loses its last caller stays with a `// TODO:` and is listed for Step 11.
- Done when: every class has an outcome.
- Defaults: Advanced classes are low priority; a class over a cap is recorded, not repaired. Effort: M
- Lane: orchestrator; hand fixes implementer-senior.
- Done: 4a5814f47 (last class commit). Every tier 3 class has an outcome (Class outcomes); `AsyncifyTools` is
  SKIPPED-EXCLUDED, the rest DONE-WITH-STAY.

### Step 9 - Move rule: a `ServiceSet` counts as naming a service
- Files: `scripts/Get-ToolTestInventory.ps1` (the parent plan's generator, implemented by parent Step 1).
- Depends on: 7 (the set layout `Tests.Support.Basic/ToolServiceSets/<ClassBase>ServiceSet.cs` exists), parent Steps 1 and 5
- Effect: text-neutral (the generator only writes CSV).
- Change: make the move rule's clause (d) ("names a `*Service` class declared in a production Services project") also true for a file that
  names a type declared under `Tests.Support.Basic/ToolServiceSets/`, so tier 2 files can move. No unit test, as the parent's generator
  has none: a wrong move list is caught by the `MoveFile` dry run and the ratchet (parent Step 1, Done when).
- Done when: `-Mode MoveList` lists the tier 2 files that are otherwise tool-free; the parent's move-rule Decision text is updated in Step 11.
- Defaults: none. Effort: S
- Lane: implementer-senior. Tool: file write.
- Done: e95294d7f. The move list had 152 files (23 of them qualify only through the set or the set factory).

### Step 10 - Move the newly tool-free files
- Files: the files the generator's `-Mode MoveList` lists after Steps 4 to 9; the ratchet path lists in `Tests.Ratchets`.
- Depends on: 9 (and parent Step 6)
- Effect: tests only.
- Change: regenerate the move list (`-Mode MoveList`), then `MoveFile` (`moves`: `sourcePath`/`destinationPath` pairs,
  `namespaceHandling: update`) in batches of at most 25 files per call and one destination project, dry run first; then
  `Search(mode: text)` the moved file names in `Tests.Ratchets` and repoint any path-list entry in the same commit as the moves it
  covers.
- Done when: `Build` 0 errors; per-project passing test counts across `Tests.Tools.*`, `Tests.Services.*`, `Tests.Asyncify` and
  `Tests.Ratchets` sum to the counts recorded before Step 4; the parent's ratchet passes.
- Defaults: a file the dry run refuses stays with the refusal reported, not hand-fixed. Effort: M
- Lane: implementer-sweep (S2 per batch). Tool: `MoveFile`.
- Done: e708abf2c (23 files to `Tests.Services.Advanced`), b60d267b2 (129 files to `Tests.Services.Basic`, ratchet path
  list repointed). No file was refused by the build check. Counts under Close-out.

### Step 11 - Close-out
- Files: the four script files (`scripts/Get-ToolServiceMap.ps1`, `scripts/Get-ToolServiceMap.Tests.ps1`,
  `scripts/Invoke-ToolTestRetarget.ps1`, `scripts/Invoke-ToolTestRetarget.Tests.ps1`), `docs/current/references/reference_removed_code.md`,
  the parent plans' progress tables and the parent Decision "Move rule" text, TODO.md.
- Depends on: 10
- Effect: docs and scripts only.
- Change: list dead tool factories (zero `Search(mode: references)` hits) and remove each unused method with `Member`; never delete
  `Tests.Tools.Advanced/BatteryToolFactory.cs` or `TestToolsAdvanced.cs` (the placement ratchet names them); `DeleteFile` each of the four script
  files, one call per file, logged in `reference_removed_code.md` (keep them if the owner asks); write the class outcome table into the
  plan's close-out; update `plan_tool_tests_to_services.md`, `plan_tool_boundary_design.md` Step 4 and the roadmap Phase 5.2b progress;
  leftovers (SKIPPED classes, stay files) become TODO.md lines.
- Done when: `Build` 0 errors; per-project counts equal to before; docs updated.
- Defaults: unspecified behaviour is a RESCOPE. Effort: S
- Lane: direct.
- Done: a0c603db3. `scripts/build.ps1 -Flavor Solution` passed afterwards. The plan's Status line, the move to `closed/`,
  its TODO.md line and the roadmap are left to the main session.

## Tests

Tests are plain assert scripts discovered by `scripts/Invoke-ScriptTests.ps1` (`*.Tests.ps1` next to the script, `Assert-That` style as
`scripts/roslynsentinel-playbook.Tests.ps1`), not Pester.

| # | Test (file: case) | Layer | Behaviour | Fixture | Asserts | Pass criterion |
| --- | --- | --- | --- | --- | --- | --- |
| T1 | `Invoke-ToolTestRetarget.Tests.ps1`: Convert-ToolTokens swaps identifier tokens only | script | strings and comments stay; BOM and CRLF preserved | in-memory source strings | output text and bytes | exact text |
| T2 | same: rewrites the tool factory call | script | `TestTools.XTools(m)` becomes the fully qualified `Create<S>(m)`; other forms untouched | in-memory source | output text | exact text |
| T3 | same: Complete-CallArguments inserts a differing tool default | script | `includeTests: false` written where omitted | in-memory source and map row | output text | exact text |
| T4 | same: inserts a pinned constant | script | `autoStage: true` written where omitted | same | output text | exact text |
| T5 | same: leaves a call that names the argument, and a same-named call on a receiver not typed as the tool class | script | no double insertion, no insertion on another receiver | same | output equals input | equal |
| T6 | same: Repair-FromDiagnostics renames CS1061, with the service-property hop | script | tier 2 rewrite | diagnostics fixture (JSON) | output text | exact text |
| T7 | same: CS7036, CS1739 and CS0246 repairs | script | default insertion, argument rename, using | diagnostics fixture | output text | exact text |
| T8 | same: Test-ReflectionOnToolClass flags typeof, nameof and GetMethod | script | exclusion rule | in-memory source | boolean | flagged |
| T9 | same: New-ServiceSetFile writes the record and factory | script | the record text of Decision | map rows | file text | exact text |
| T10 | `Get-ToolServiceMap.Tests.ps1`: maps A, B, C, Delegator and Block methods (tool and non-tool) with defaults, constants and tiers | script | rows and tier precedence | tiny temp source tree | CSV rows | expected rows |
| T11 | `Invoke-ToolTestRetarget.Tests.ps1`: Get-ClassOutcome classifies | script | outcome classes from exit code, hand-fix count and test counts | values | outcome name | each class once |
| T12 | same: backup and restore round trip | script | `-Restore` returns files and deletes created ones | temp dir | file bytes | identical |

The driver loop with a real server is checked by Step 3's throwaway-worktree run and Step 4's pilot, not by a unit test (no in-process fake
can judge a rewrite; the compiler is the oracle). Per-class acceptance (Steps 4 to 8) is `Build` 0 errors, equal counts and 0 failures in the
filtered `RunTest`, and the outcome class; the program acceptance is Step 10's per-project counts. No eval, no host work, no measurement
thresholds, no tool description, parameter or wire change (so no schema-budget or golden delta).

## Out of scope
- Extending `RetargetForwarderCallers` (proposal), assertion rewrite and `TestCall` retirement, `Tests.Server`.
- `AsyncifyTools` test files (Decision); files that test the tool surface by reflection.
- Service or tool behaviour changes, wire changes, goldens.

## Risks and open decisions
- Silent changes that still compile: a pinned constant or default the map misses. Mitigation: `Complete-CallArguments` from the
  map, equal test counts, and the two known value differences are named in Step 6. A map error is a script defect (Step 1).
- A tool that runs a guard the service lacks (`ThrowIfOpen()`-style): a swapped test fails and the class is FAILED-TESTS; no
  test is weakened.
- Tier 2 and tier 3 are unprobed (Decision PROBE3); the pilot order and the outcome classes are the fallback.
- Prerequisites (parent plan Steps 1 to 3, and 5 to 6 for Steps 9 and 10) are not built yet; this plan cannot start before them.
- The census is syntax-only; Step 1 re-measures against the sources at run time and reports differences.
- `NamedArguments` needs `scopeName` and `minParameters` passed although its schema says omit `scopeName` (INBOX line).

## Class outcomes

Tests are filtered `RunTest` counts per project at `suite: full`, before and after (passed, 0 failed unless said).

| Class | Tier | Outcome | Files changed | Hand-fixed files | Tests before -> after | Commit | Minutes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| CoreRefactoringTools | 0 | DONE | 24 | 1 (ChangeNamespaceToolTests) | Tools.Basic 226 -> 226 | 315f61aad | 11 |
| NamedArgumentsTools | 0 | DONE | 2 | 0 | Tools.Basic 14 -> 14 | ba0b08dac | 6 |
| SemanticFindReplaceTools | 0 | DONE | 5 | 0 | Tools.Basic 84 -> 84 | 570cab22e | 6 |
| DocumentationTools | 0 | DONE-WITH-STAY (DocumentationWireShapeTests) | 6 | 0 (1 TODO comment) | Tools.Basic 42 -> 42; Asyncify 20 -> 20 | bcd053b73 | 9 |
| WholeFileWriteTools | 0 | SKIPPED-OVER-CAP (restored) | 0 (run touched 24) | 0 | Tools.Basic 335, Tests 33 before; not run after (build failed) | none | 10 |
| GitRemoteTools | 0 | DONE | 10 | 0 | Tests.Git 238 -> 238 | 1f9573100 | 7 |
| GitTools | 0 | DONE-WITH-STAY (RoleInjectionTests) | 16 | 1 (RoleInjectionTests) | Tests.Git 291 -> 291; Tools.Basic 1 -> 1 | e2da26a80 | 10 |
| AdminTools | 1 | DONE-WITH-STAY (AdminToolsTests) | 3 | 2 (AdminToolsLedgerTests, ExternalFileDriftMissTests; 1 TODO comment) | Tools.Basic 12 -> 12 | 4483d8823 | 6 |
| TypePlacementTools | 1 | DONE | 1 | 1 (TypePlacementToolsTests) | Tools.Basic 6 -> 6 | 90eff17a9 | 7 |
| RefactoringExtractionDocsTools | 1 | DONE-WITH-STAY (UsingDocsTypedMemberTests) | 7 | 1 (ExtractMethodEolEndToEndTests; 1 TODO comment) | Tools.Basic 18 -> 18; Tools.Advanced 19 -> 19 | f02790217 | 11 |
| ParameterEditTools | 1 | DONE | 1 | 1 (ParameterEditToolTests) | Tools.Basic 20 -> 20 | 788987936 | 7 |
| DeclarationTools | 1 | DONE-WITH-STAY (ToolServiceFactoryCoverageTests) | 2 | 1 (DeclarationToolTests; 1 TODO comment) | Tools.Basic 30 -> 30 | 9a432f4f5 | 7 |
| SymbolRelationshipTools | 1 | DONE | 5 | 3 (DiscoveryMissTests, DocCommentIdNotFoundCandidateTests, SymbolNavigationMissTests) | Tools.Basic 34 -> 34; Tools.Advanced 36 -> 36 | ff8e975a7 | 10 |
| WholeFileWriteTools (rerun, 25-file cap) | 0 | DONE-WITH-STAY (MoveFileSetTests, RoleInjectionTests, TestFactoryResolveTests) | 23 | 0 (2 TODO comments) | Tools.Basic 335 -> 335; Tests 33 -> 33 | 4f66f3c8b | 13 |
| RefactoringSignatureTools | 1 | DONE | 16 | 4 (ConstructorParameterCallSiteFixupTests, MemberRefactoringMissClassEnumTests, MemberRefactoringMissMethodTypeTests, MemberRefactoringMissTargetTests) | Tools.Basic 210 -> 210; Tools.Advanced 9 -> 9 | 02586e386 | 10 |
| TestCategoryTaggingTools | 1 | DONE-WITH-STAY (TestCategoryTaggingToolTests, TestFactoryResolveTests) | 4 | 3 (TestCategoryApplyProjectsTests, TestCategoryApplyTests, TestCategoryTaggingMissTests; 1 TODO comment) | Tools.Basic 64 -> 64 | 5bf378d55 | 7 |
| SymbolNavigationTools | 1 | DONE | 4 | 0 | Tools.Basic 36 -> 36; Tools.Advanced 36 -> 36 | b09eea11a | 9 |
| RefactoringStructuralTools | 1 | DONE-WITH-STAY (TestFactoryResolveTests) | 39 | 1 (MemberOutcomeFollowsCauseTests) | Tools.Basic 551 -> 551; Tools.Advanced 9 -> 9; Tests 16 -> 16 | ccac2bcce | 17 |
| TypedMemberTools | 1 | DONE-WITH-STAY (UsingDocsTypedMemberTests, its only file; no call sites, driver not run) | 0 | 0 | none run | none | 0 |
| WorkspaceReadNavigationTools | 2 | DONE-WITH-STAY (nothing to retarget: its only file reflects on the class; driver not run) | 0 | 0 | none run | none | 0 |
| WorkspaceTools | 2 | DONE-WITH-STAY (MoveFileSetTests, RoleInjectionTests, TestFactoryResolveTests, ToolClassRegistrationTests, ToolsBasicProjectContentTests) | 73 | 6 (AnalyzerRulesToolLevelTests, BatteryTwentyTests, ComprehensiveToolTests, GetFileOutlineNestedShapeTests, MigrationScanResultTests, ReplaceSnippetSizeGuardTests) plus new WorkspaceServiceSetFactory | Tools.Basic 811 -> 811; Tests 93 -> 93; Asyncify 20 -> 20; Tools.Advanced 10 -> 10; BuildRunTest 37 -> 37 | 68ec3bdb7 | 45 |
| SubAgentEvalTools | 3 | DONE-WITH-STAY (RoleInjectionAdvancedTests, its only file; reflects over the tool instances, driver not run) | 0 | 0 | none run | none | 0 |
| SubAgentTools | 3 | DONE-WITH-STAY (RoleInjectionAdvancedTests, its only file; reflects over the tool instances, driver not run) | 0 | 0 | none run | none | 0 |
| QualityTools | 3 | DONE-WITH-STAY (DescribeAdvancedToolOptionsToolTests, TestFactoryResolveAdvancedTests) | 2 | 0 (1 file restored from the driver backup) | Tools.Advanced 16 -> 16; Asyncify 20 -> 20 | bb7044953 | 7 |
| GenerationTools | 3 | DONE-WITH-STAY (AdvancedToolsBareNameTests, TestFactoryResolveAdvancedTests, WrapRangeAndGenerationTests) | 5 | 3 (AdvancedToolsBareNameTests, ComprehensiveToolTests, WrapRangeAndGenerationTests) | Tools.Advanced 53 -> 53 | 93b7b1239 | 7 |
| ScanTools | 3 | DONE-WITH-STAY (TestFactoryResolveAdvancedTests, ToolsAdvancedProjectContentTests) | 7 | 0 | Tools.Advanced 76 -> 76; Asyncify 20 -> 20 | 834833d75 | 7 |
| IntelligenceTools | 3 | DONE-WITH-STAY (TestFactoryResolveAdvancedTests) | 6 | 0 | Tools.Advanced 85 -> 85 | 0034a9109 | 6 |
| AsyncifyTools | 3 | SKIPPED-EXCLUDED (Decision; 4 test files carry a TODO) | 0 | 0 | none run | none | 0 |
| AdvancedRefactoringTools | 3 | DONE-WITH-STAY (TestFactoryResolveAdvancedTests) | 17 | 0 | Tools.Advanced 128 -> 128 | 4a5814f47 | 7 |

**Step 8:** hand fixes only for `GenerationTools`: its `GenerateMapping` has no service method (three tests keep a tool
instance), and one factory call with a logger argument. `DescribeAdvancedToolOptionsTool` likewise has no service method.
No tier 3 class holds more than one service type. No `TestToolsAdvanced` factory lost its last caller
(`TestFactoryResolveAdvancedTests` calls them all); eleven `BatteryToolFactory` methods have none and are named in a
TODO there for Step 11.

**Step 7:** first real run of the set-record path (`WorkspaceServiceSet`, six services; four builds: 77, 40, 547, 5
errors). Hand fixes: five sites of the 11-argument `WorkspaceTools` factory now call a hand-written
`Tests.Support.Basic/WorkspaceServiceSetFactory.cs` with the same engines, and one
`ActivatorUtilities.CreateInstance<WorkspaceTools>(provider, manager)` had been token-swapped to the set record, which
compiles and throws at run time (driver gap, one site, not fixed in the script).

**Step 6, last five classes:** hand fixes were three driver gaps, none fixed in the script: a target-typed `new(service)`
that wrapped the service in the tool is not unwrapped (Signature); a `reason: new ToolCallReason("...")` argument is not
dropped, since only a literal or a name is (Tagging); a tool factory around a helper that returns the service becomes
`TestServices.Create<S>(service)` (Structural). Outside the plan's in-scope projects,
`Tests.Engines.Advanced/MassiveRefactoringTests.cs` still builds `RefactoringSignatureTools` over a service.

**Tier 1, first six classes:** after each class no in-scope file builds the tool through a factory form the script did not
swap (dead `TestTools` and `BatteryToolFactory` factories are left for Step 11). `UsingDocsTypedMemberTests` still counts
among the changed files because the pre-pass named arguments in it (22 of 22 pass after). Hand fixes were the driver's gaps:
a named argument the service lacks (`reason`) is not dropped, `new XTools(...)` is renamed to `new XService(...)` with the
tool's arguments, and `TypeConsumersTool` (a `Block` row) is left for hand fixing. `FindReferences` calls name
`includeTests`.

**WholeFileWriteTools remaining errors** (driver exit 2 after 4 builds: 13 CS1503, 3 CS0029; report under
`<scratch>\tool-test-retarget\WholeFileWriteTools-20261221-041135\report.json`). Cause: factory forms with more than
`(m)`, `TestTools.WholeFileWriteTools(m, workspaceTools[, ...])`, are not swapped (CS0029), and the `ILogger<WholeFileWriteTools>`
argument passed to them is (CS1503). Error files: ApplyDiffSizeGuardTests, BatteryTwentyTests, EolInheritanceTests,
WholeFileApplyResultShapeTests, MoveFileSetErrorGroupTests, MoveFileCopyAndObsoleteTests, MoveFileTests,
MoveFileProjectEdgeTests, MutatingToolRejectionMessageTests, TestFactoryResolveTests (a factory test: only its logger
argument needs restoring). Not reported by the compiler: ApplyDiffLargeRemovalCautionTests stays on the tool through the
same factory form, and `GetRequiredService<WholeFileWriteService>` on `TestTools.ToolContainer` (CreateFileDeleteFileTests,
PathCaseLookupRegressionTests, ReplaceSnippetNonProjectFileTests, WriteFailureToolTests) would fail at run time, as in the
pilot. That is over 10 hand-edited files.

## Close-out (2026-12-21)

Class outcomes are the table above (the second `WholeFileWriteTools` row replaces the first).

Passing tests at `suite: "full"`, before the first Step 10 move and after Step 11:

| Project | Before | After |
| --- | --- | --- |
| Tests.Tools.Basic | 1708 | 242 |
| Tests.Tools.Advanced | 239 | 50 |
| Tests.Asyncify | 147 | 147 |
| Tests.Services.Basic | 529 | 1995 |
| Tests.Services.Advanced | 18 | 207 |
| Tests.Ratchets (1 skipped before and after) | 139 | 139 |
| Sum | 2780 | 2780 |

- Moved: 152 files (129 to `Tests.Services.Basic`, 23 to `Tests.Services.Advanced`, none from `Tests.Asyncify`). The build
  check refused none; `StaleRead` refusals on files the codemod had rewritten were retried after `ReadFile`.
- Still naming a tool class (generator, `test-files.csv`): 101 `.cs` files in all `Tests*` projects. 66 `Tests.Server`, 13
  `Tests.Tools.Basic`, 8 `Tests.Tools.Advanced` (one is `BatteryToolFactory`), 4 `Tests.Asyncify`, 4
  `Tests.Engines.Advanced`, 2 `Tests.ModelEval`, 2 `Support.Basic`, 1 `Support.Advanced`, 1 `Tests.Harness`.
- Removed (reference_removed_code.md): the four codemod scripts, 11 `BatteryToolFactory` methods and 3 `TestTools` tool
  factories. `WorkspaceServiceSetFactory.cs` stays; `WorkspaceServiceSet.cs` is now maintained by hand.
- Deviations: most Step 10 batches ran as two sweep dispatches at tier S3 rather than S2 per batch, and the last 54 files
  were applied without a separate dry run (the apply is build-checked and writes nothing when refused).

# Plan: return-shape ratchets for the engine and service layers

**Status:** IMPLEMENTED 2026-12-24. 76a90b9cc, ad72d294a, 4373e62f4, 2ef5cb951, 92de8328d, 6a51e9543; Step 7 in the closing commit.

**Part of:** [design_result_taxonomy](../../design/design_result_taxonomy.md), stage 2 (ratchets before any migration).

## Problem

Rule 2 of the result taxonomy says a public operation returns a named record that implements
`IOperationResult`, or nothing, or throws. Nothing enforces it below the tool layer: of 419 public methods
on `*Engine` classes 238 do not return such a type, and 75 of 129 on `*Service` classes return `object`
(reflection, build fa10897b, 2026-12-23). Tools already have `ToolReturnShapeRatchetTests` and
`ToolEnvelopeReturnRatchetTests`. Without a ratchet, new violations arrive while stages 3 to 5 remove old
ones, and the migration has no number to count down.

## Original intent

Posted to the owner 2026-12-23 and 2026-12-24; no correction was raised.

- Goal: one reflection ratchet for the Git and engine layer and one for the service layer. Each classifies
  the return type of every public operation against rule 2 and fails on a violation that is not in its
  baseline.
- Hard requirements:
  - No production code changes. No method is migrated here.
  - The baselines are generated, never typed in bulk by hand, and may only shrink.
  - A failure names the method, its violation class, the rule and the ways to resolve it.
  - The tests run in-process by reflection, with no build or other process.
- Aims: one count per layer, violation class and assembly, so stages 3 to 5 can report a burn-down.
- Non-goals: the tool ratchets' rules and baselines; side-channel members and failure-carrying members
  (stage 7); a DTO catalog; any migration.
- It worked when: both tests pass at HEAD against their generated baselines, and a synthetic engine class
  with a `string`-returning method is reported as a new violation.
- Parent target: design rule 2 and the "Ratchets" section.

## Decision

- 2026-12-23, owner (from the design): one root contract `IOperationResult`; building blocks that return a
  Roslyn type are exempt; Advanced and Experimental methods may stay in the baseline until their area is
  touched.
- 2026-12-24, owner (Q1): a public operation is a public method of a class named `*Engine` or `*Service`
  (definition A). It is stable and almost everything it counts is a real operation. It can be widened later
  by changing one predicate and rewriting the baseline.
- 2026-12-23 and 2026-12-24 (decided by the session, reported to the owner):
  - Q2, Q3: exact match, as the tool return-shape ratchet does: a stale line fails too.
  - Q4: Git is counted with the engines (one layer row in the roadmap).
  - Q5, Q6: the tests live in `RoslynSentinel.Tests.Server`, beside the tool return-shape ratchets, because
    every Git, engine and service assembly is in its output. `Tests.Ratchets` lacks `Engines.Advanced`,
    `Engines.RoslynFeatures` and `Services.Advanced`. Probe 2026-12-23: all 12 layer assemblies are in
    `RoslynSentinel.Tests.Server\bin\Debug\net10.0`.
  - Q7: the classifier rules in Step 3. A collection of Roslyn types is exempt like a single one. A shape
    no rule names is class `other`, a violation.
  - Q8: a rewrite only removes lines. It refuses when any line would be added; a new or renamed violation
    is edited into the file by hand. (A count guard was the first design; review round 1 showed it lets a
    one-for-one swap through.) The rule sits in the shared helper, so the two tool ratchets get it too;
    their headers already say "This file may only shrink".
  - Q9: the load, compare, describe and rewrite code is extracted from the two tool ratchets into one
    helper that all three ratchets call, each with its own wording. `ToolHintRatchetTests` has a further
    copy with a different format; it is left alone and gets a `// TODO:` (Step 6).
  - Q10: line format `<Type>.<Method> | <class>`, grouped under one comment line per assembly. One line per
    method, so overloads repeat the line and the comparison counts occurrences. The assembly is not part
    of the line, so a parameter change, a namespace move or a class moved to another project changes no line.
  - Q11: methods counted on a class: public, declared on it, instance or static; no property accessors,
    operators, compiler-generated members or overrides of `object` methods.
  - Layer projects are found from the repo's project folders, not from a hand-kept list
    (`OperationResultCodeSweepTests` has one, and it misses `Engines.RoslynFeatures`).
  - The rewrite variable is the existing `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES`
    (`TestHarnessSettings.UpdateCodeRatchetBaselinesSetting`). A new variable would need a `StartupSetting`
    declaration and a regenerated `docs/generated/configuration.md`.
  - The failure text also offers "make the method non-public": 47 of the 232 engine violations and 7 of
    the 99 service ones are called by no higher layer (probe 2026-12-24, scratch
    `not_referenced_from_higher_layer.tsv`; same-layer and test callers not counted).
  - The new helper types are `public`: a public test method cannot take an `internal` enum (CS0051).
- 2026-12-24, probe: `RunTest` has an `environment` parameter (schema read), so the rewrite needs no shell.
  The parameter was not exercised; Step 5 is its first use.
- 2026-12-24, design review (checklist items 1-7, 14, 15): pass. Item 7: the simplest version is a third
  copy of the baseline code, a hand-kept assembly list and a rewrite that accepts anything; the chosen
  design replaces the two existing copies, derives the list and enforces "may only shrink", and adds no
  option or knob.
- 2026-12-24, readiness review round 1: nine findings, all settled without owner input (undeclared
  variable, count guard, array classification, CS0051, one lost sentence, empty advice, repeated unwrap,
  exact texts for Step 5, `object` overrides). The parent design's "Ratchets" section and rule 2 were
  updated to match (shared helper, collections of Roslyn types, class `other`).
- 2026-12-24, readiness review round 2: verdict ready; all nine round-1 findings fixed; five new
  non-blocking findings, settled without owner input:
  - Step 6 counted 14 edits and named a fourth file: now 17 edits in 3 files, and the dispatcher appends the
    `INBOX.md` line.
  - The tool ratchets' rewrite sentence promised a rewrite that now refuses for a new entry: Step 6 replaces
    that one sentence.
  - Step 6 passes one sorted distinct list to both the compare and the rewrite.
  - Step 6's `Git(diff)` check proved nothing on a plain run: it now follows a rewrite run, so Step 6 runs
    after Step 5 (which proves that `RunTest` passes the variable).
  - The fixture retypes the variable name as the three sibling ratchets do; `EnvVarDeclarationGuardTests`
    checks that it is declared. The setting's description ("source-count ratchets") stays; Step 7's
    reference line says the layer ratchets use it.
  - Direction: the aim "one count per layer, violation class and assembly" was met only as two separate
    counts; each assembly section header now carries its count per class.
- 2026-12-24, Readiness (plan-design): independent review clean at 3bda8fb57. Round 2 gave the verdict
  ready; its five non-blocking findings were fixed afterwards and the anchor check was rerun (26 MATCH,
  2 SKIP); those fixes were not reviewed again.
- 2026-12-24, final direction check: no change of direction. Related growth: the two tool ratchets get the
  remove-only rewrite and one changed sentence through the shared helper.

- 2026-12-24, owner (run start): present during the run; mode Direct.

## Grounding (2026-12-23, explore-tier2 sonnet, build fa10897b)

- Sibling pattern: `ToolReturnShapeRatchetTests` and `ToolEnvelopeReturnRatchetTests` in
  `RoslynSentinel.Tests.Server` use runtime reflection, baselines `docs/known-untyped-tool-returns.txt`
  (`Type.Method | category`) and `docs/known-envelope-returning-tools.txt`, exact match, env vars
  `ROSLYNSENTINEL_UPDATE_TOOL_RETURN_BASELINE` / `ROSLYNSENTINEL_UPDATE_TOOL_ENVELOPE_BASELINE`,
  `[Category("Ratchet")]`. Each has private `DescribeBaselineDrift`, `LoadBaseline` and `WriteBaseline`.
- `EnvVarDeclarationGuardTests` (`Tests.ModelEval`) rejects a `ROSLYNSENTINEL_*` literal in test code that no
  `StartupSetting` declares.
- `Tests.Ratchets` ratchets are source or csproj scans; its `SetBaseline` helper needs a hand-written reason
  per line, which does not fit about 330 generated lines.
- Boundary definitions, violations of rule 2 (methods counted):

  | Definition | Engine layer with Git | Service layer |
  | --- | --- | --- |
  | A: classes named `*Engine` / `*Service` | 232 of 442 | 99 of 129 |
  | B: every public non-record class | 633 of 958 | 139 of 174 |
  | C: methods referenced from a higher layer | 325 of 529 | 116 of 144 |

- Under A, expected baseline sizes: engine 232 (named without the root 77, collection 128, primitive 19,
  tuple 8) with 6 Roslyn-exempt methods; service 99 (`object` 75, named without the root 16, primitive 5,
  collection 2, tuple 1). The reviewer reconciled these with `methods.tsv`; HEAD may differ by a few.
- A finds no method in `Engines.Core.Workspace` or `Engines.RoslynFeatures`; that is expected.
- Edge shapes under A: nullable results 16, BCL interface returns 6, nested result types 4, `out` 2; no
  arrays, `IAsyncEnumerable`, generic or extension methods.
- `RunTest` with `TestCategory=Ratchet` on `Tests.Server` is already part of the pre-commit set for slices
  that change tool text (`references/reference_autonomous_run_conventions.md`).
- Scratch: `..\RoslynSentinel-ScratchDir\plan_design_result_return_shape_ratchets\` (probe, `methods.tsv`).

## Current design

- Built: `RatchetBaselineFile` (shared load, compare, describe, remove-only rewrite),
  `ReturnShapeClassifier`, `LayerOperationScan`, the fixture `LayerReturnShapeRatchetTests` with one test per
  layer, baselines `docs/known-engine-return-shapes.txt` and `docs/known-service-return-shapes.txt`, unit
  tests for the three helpers. The two tool ratchets call `RatchetBaselineFile`.
- Left out: the tool ratchets' rules, side-channel members, any migration.
- Changed behaviour: the tool ratchets' rewrite refuses to add a line; the envelope ratchet prints its fix
  advice only when a new entry exists.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Common.IOperationResult` | exists; visible to test project RoslynSentinel.Tests.Server |
| type | `RoslynSentinel.Common.Paths.RepoRootLocator` | exists; visible to test project RoslynSentinel.Tests.Server |
| type | `RoslynSentinel.Tests.Server.ToolReturnShapeRatchetTests` | exists |
| type | `RoslynSentinel.Tests.Server.ToolEnvelopeReturnRatchetTests` | exists |
| type | `RoslynSentinel.Tests.Server.ToolHintRatchetTests` | exists |
| path | `RoslynSentinel.Tests.Server/RatchetBaselineFile.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Server/ReturnShapeClassifier.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Server/LayerOperationScan.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Server/RatchetBaselineFileTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Server/ReturnShapeClassifierTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Server/LayerOperationScanTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Server/LayerReturnShapeRatchetTests.cs` | absent (new); not git-ignored |
| path | `docs/known-engine-return-shapes.txt` | absent (new); not git-ignored |
| path | `docs/known-service-return-shapes.txt` | absent (new); not git-ignored |
| path | `docs/known-untyped-tool-returns.txt` | exists |
| path | `docs/known-envelope-returning-tools.txt` | exists |
| snippet | `RoslynSentinel.Tests.Server/ToolReturnShapeRatchetTests.cs`: `private static string? DescribeBaselineDrift(IReadOnlySet<string> current, IReadOnlySet<string> baseline)` | 1 match |
| snippet | `RoslynSentinel.Tests.Server/ToolEnvelopeReturnRatchetTests.cs`: `private static string? DescribeBaselineDrift(IReadOnlySet<string> current, IReadOnlySet<string> baseline)` | 1 match |
| snippet | `RoslynSentinel.Tests.Harness/TestHarnessSettings.cs`: `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES` | 1 match |
| tool | `RunTest.environment` | parameter exists |
| probe | layer assemblies in the Tests.Server output | probe record: Decision 2026-12-23 (Q5, Q6) |
| probe | RunTest with an environment variable | probe record: Decision 2026-12-24 (schema only) |
| slice | Step 1: 3 files, 3 edits | within tier D2 |
| slice | Step 2: 2 files, 2 edits | within tier D2 |
| slice | Step 3: 2 files, 2 edits | within tier D2 |
| slice | Step 4: 2 files, 2 edits | within tier D2 |
| slice | Step 5: 1 file, 1 edit | within tier D2 |
| slice | Step 6: 3 files, 17 edits | within tier D2 |

## Execution rules

Run mode: Direct - seven small slices in one test project, no production code.

- All C# through the MCP tools. New files with one `CreateFile` each; a body replaces a stub with `Member`
  or one `WriteFile`.
- `Build` 0 errors before every commit. One `Build` or `RunTest` at a time.
- Tests: `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Server, filter: ...)` with the filter each
  step names. Never unfiltered.
- New types are test-project code: a type-creating call carries `DTO-EXEMPT: test-project helper` in its
  `reason` if the DTO hook asks.
- ASCII only in code comments, baseline headers and messages.
- Overlap: `plan_service_tests_into_service_projects` (APPROVED) moves tests out of `Tests.Server`. If it has
  moved or changed the two tool ratchet files, Step 6 re-reads them first. `plan_common_phase6c_hub_families_move`
  (APPROVED) may change the namespace of `IOperationResult`; the compiler names the `using` to fix. No
  baseline is pinned: Step 5 generates both from the commit it runs on.

| Step | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 3 | 3 | 0 | 1 | D2: 3 files, 20 edits | implementer |
| 2 | 2 | 2 | 0 | 1 | D2 | implementer |
| 3 | 2 | 2 | 0 | 1 | D2 | implementer |
| 4 | 2 | 2 | 0 | 1 | D2 | implementer |
| 5 | 1 (+2 generated) | 1 | 0 | 1 | D2 | implementer |
| 6 | 3 | 17 | 0 | 1 | D2 | implementer |
| 7 | 4 docs | 4 | 0 | 0 | - | main session |

## Steps

### Step 1 - Contract skeleton
- Done: 76a90b9cc
- Files: `RoslynSentinel.Tests.Server/RatchetBaselineFile.cs` (new), `ReturnShapeClassifier.cs` (new),
  `LayerOperationScan.cs` (new), all in namespace `RoslynSentinel.Tests.Server`.
- Depends on: none.
- Effect: text-neutral (new members with no callers).
- Change: one `CreateFile` per file with these final signatures; every method body is
  `throw new NotImplementedException(); // TODO: implement (Step n)`.

  ```csharp
  // RatchetBaselineFile.cs (bodies: Step 2)
  public sealed record BaselineWording(string NewEntryPrefix, string StaleEntryPrefix, string FixAdvice, string StaleAdvice, string RewriteAdvice);

  public sealed record BaselineDrift(IReadOnlyList<string> NewEntries, IReadOnlyList<string> StaleEntries)
  {
      public bool IsEmpty => NewEntries.Count == 0 && StaleEntries.Count == 0;
  }

  public static class RatchetBaselineFile
  {
      public static IReadOnlyList<string> Entries(IEnumerable<string> fileLines);
      public static IReadOnlyList<string> Load(string path);
      public static BaselineDrift Compare(IReadOnlyList<string> current, IReadOnlyList<string> baseline);
      public static string? Describe(BaselineDrift drift, BaselineWording wording);
      public static string RewriteRefused(string path, IReadOnlyList<string> newEntries);
      public static string? TryRewrite(string path, IReadOnlyList<string> fileLines);
  }

  // ReturnShapeClassifier.cs (bodies: Step 3)
  public enum ReturnShape { Root, NoResult, RoslynExempt, NamedWithoutRoot, Collection, Primitive, Tuple, Object, Other }

  public static class ReturnShapeClassifier
  {
      public static ReturnShape Classify(Type declaredReturn);
      public static bool IsViolation(ReturnShape shape);
      public static string Label(ReturnShape shape);
  }

  // LayerOperationScan.cs (bodies: Step 4)
  public enum ResultLayer { Engine, Service }

  public sealed record OperationMethod(string AssemblyShortName, string TypeName, string MethodName, Type ReturnType);

  public static class LayerOperationScan
  {
      public static IReadOnlyList<string> ProjectNames(string repoRoot, ResultLayer layer);
      public static IReadOnlyList<OperationMethod> Operations(IEnumerable<Type> types);
  }
  ```
- Done when: `Build` 0 errors.
- Defaults: signatures are the contract for Steps 2 to 6; a needed change to one is a RESCOPE.
- Effort: S

### Step 2 - Baseline file helper
- Done: ad72d294a
- Files: `RoslynSentinel.Tests.Server/RatchetBaselineFile.cs`, `RatchetBaselineFileTests.cs` (new).
- Depends on: Step 1. Pairs with: Step 3.
- Effect: text-neutral.
- Change:
  - `Entries`: the given lines, trimmed, without blank lines and lines starting with `#`; duplicates and
    order kept.
  - `Load`: `Entries` of the file's lines; an absent file gives an empty list.
  - `Compare`: counts occurrences. A line is new once for each occurrence `current` has beyond `baseline`,
    stale once for each occurrence `baseline` has beyond `current`. Both lists in ordinal order.
  - `Describe`: null when the drift is empty. Otherwise one line per entry (`NewEntryPrefix` or
    `StaleEntryPrefix` followed by the entry; new entries first), then `FixAdvice` if any entry is new,
    `StaleAdvice` if any is stale, then `RewriteAdvice`; an empty advice string is skipped; joined with
    `Environment.NewLine`.
  - `TryRewrite`: `fileLines` is the whole file to write, comments included. When the file exists and
    `Compare(Entries(fileLines), Load(path)).NewEntries` is not empty, change nothing and return
    `RewriteRefused(path, thoseEntries)`. Otherwise write `fileLines` with `File.WriteAllLines` and return
    null. An absent file is always written.
  - `RewriteRefused`: the path, the number of lines that would be added, each of them on its own line, and
    the facts that a rewrite only removes lines and a new line is added by editing the file.
  - Tests (fixture `RatchetBaselineFileTests`, `[Category("Ratchet")]`), temp files in a fresh folder under
    `Path.GetTempPath()` deleted in teardown:
    `Entries_SkipsCommentsAndBlankLines_KeepsDuplicates`, `Load_AbsentFile_IsEmpty`,
    `Compare_NewEntry_IsReportedAsNew`, `Compare_StaleEntry_IsReportedAsStale`,
    `Compare_RepeatedLine_CountsEachOccurrence`, `Compare_IdenticalLists_IsEmpty`,
    `Describe_EmptyDrift_ReturnsNull`, `Describe_NamesEachEntryAndEveryWordingPart`,
    `Describe_EmptyStaleAdvice_IsSkipped`, `TryRewrite_WhenFileIsAbsent_WritesTheLines`,
    `TryRewrite_WhenOnlyLinesAreRemoved_Rewrites`,
    `TryRewrite_WhenALineWouldBeAdded_RefusesAndLeavesTheFile`,
    `TryRewrite_WhenOneLineIsSwappedForAnother_Refuses`.
    Asserts read `BaselineDrift` lists and file lines. The text asserts compare against the
    `BaselineWording` values and the `RewriteRefused(...)` result, never a literal.
- Done when: `Build` 0 errors; `RunTest` filter `FullyQualifiedName~RatchetBaselineFileTests` passes.
- Defaults: behaviour not listed here is a RESCOPE.
- Effort: S

### Step 3 - Return-shape classifier
- Done: 4373e62f4
- Files: `RoslynSentinel.Tests.Server/ReturnShapeClassifier.cs`, `ReturnShapeClassifierTests.cs` (new).
- Depends on: Step 1. Pairs with: Step 2.
- Effect: text-neutral.
- Change: `Classify` applies these rules in order to the declared return type. "Roslyn" means a type whose
  namespace is `Microsoft.CodeAnalysis` or below it.
  1. `void`, `Task`, `ValueTask`: `NoResult`. While the type is `Task<T>`, `ValueTask<T>` or `Nullable<T>`,
     replace it with `T` (repeat until none applies).
  2. `object`: `Object`.
  3. A generic type parameter: `Other`.
  4. A `System.Tuple` or `System.ValueTuple` type: `Tuple`.
  5. Assignable to `IOperationResult`: `Root`.
  6. An array: `RoslynExempt` if its element type is Roslyn, otherwise `Collection`. (An array reports its
     element's assembly and namespace, so this rule comes before 7 and 8.)
  7. Roslyn: `RoslynExempt`.
  8. Declared in an assembly whose name starts with `RoslynSentinel.`: an enum is `Primitive`; anything
     else is `NamedWithoutRoot`, also when it derives from a collection type.
  9. `string`: `Primitive`.
  10. Implements `System.Collections.IEnumerable`: `RoslynExempt` if it is generic and its last generic
      argument is Roslyn, otherwise `Collection`.
  11. A primitive, an enum, or a value type in namespace `System`: `Primitive`.
  12. Anything else: `Other`.

  `IsViolation`: true for `NamedWithoutRoot`, `Collection`, `Primitive`, `Tuple`, `Object`, `Other`.
  `Label`: `named-no-root`, `collection`, `primitive`, `tuple`, `object`, `other`; for the three
  non-violations `root`, `none`, `roslyn`.
  - Tests (fixture `ReturnShapeClassifierTests`, `[Category("Ratchet")]`):
    `Classify_ReturnsTheShape(string methodName, ReturnShape expected)` as `[TestCase]` rows over private
    synthetic methods of a nested class, looked up by name, one row per rule branch. At least: `void`,
    `Task`, `ValueTask`, `Task<T>` of a synthetic root record, `Task<bool?>`, a nullable value tuple,
    `object`, `Task<object>`, a type parameter, a value tuple, a synthetic root record, `ISymbol`,
    `List<ISymbol>`, `ISymbol[]`, an array of a synthetic class, `string[]`, a synthetic class, a synthetic
    enum, a synthetic class deriving `Dictionary<string, string>` (rule 8: `NamedWithoutRoot`),
    `List<string>`, `IReadOnlyList<T>` of a synthetic class, `Dictionary<ISymbol, string>` (`Collection`),
    `System.Collections.IEnumerable`, `string`, `bool`, a BCL enum, `Regex` (`Other`).
    Also `IsViolation_IsTrueForTheSixViolationShapes` and `Label_IsDistinctPerShape`.
    Asserts compare `ReturnShape` values. The synthetic types are nested in the fixture; the test
    assembly's name starts with `RoslynSentinel.`, so rule 8 applies to them.
- Done when: `Build` 0 errors; `RunTest` filter `FullyQualifiedName~ReturnShapeClassifierTests` passes.
- Defaults: a case this step does not list follows the rules as written; a result that looks wrong is
  reported, not fixed by changing a rule.
- Effort: S

### Step 4 - Layer operation scan
- Done: 2ef5cb951
- Files: `RoslynSentinel.Tests.Server/LayerOperationScan.cs`, `LayerOperationScanTests.cs` (new).
- Depends on: Step 1. Pairs with: Step 2 or Step 3.
- Effect: text-neutral.
- Change:
  - `ProjectNames`: the names of the repo-root folders that hold a `<folder name>.csproj`, where the name is
    `RoslynSentinel.Git` or starts with `RoslynSentinel.Engines.` (layer `Engine`), or starts with
    `RoslynSentinel.Services.` (layer `Service`); ordinal order.
  - `Operations`: for each type that is a class, `IsVisible`, and whose name ends in `Engine` or
    `Service`: its methods from
    `GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)`
    that are not `IsSpecialName`, carry no `CompilerGeneratedAttribute`, and do not override a method
    declared on `object` (`GetBaseDefinition().DeclaringType == typeof(object)`). `AssemblyShortName` is the
    assembly name without the `RoslynSentinel.` prefix; `TypeName` is `Type.Name`.
  - Tests (fixture `LayerOperationScanTests`, `[Category("Ratchet")]`):
    `Operations_ListPublicDeclaredMethodsOfEngineAndServiceClasses` over public nested synthetic classes
    (`SyntheticEngine` with a public method, a static method, a property, an operator, a private method and
    a `ToString` override; `DerivedEngine : SyntheticEngine` with one own method; `SyntheticService`;
    `SyntheticHelper`; an `internal` `HiddenEngine`), asserting the `TypeName.MethodName` list;
    `ProjectNames_Engine_ListsGitAndEngineProjectsOnly` and `ProjectNames_Service_ListsServiceProjectsOnly`,
    asserting on the returned names (contains `RoslynSentinel.Git` and `RoslynSentinel.Engines.Core`; every
    name has the layer prefix; none starts with `RoslynSentinel.Tests`).
- Done when: `Build` 0 errors; `RunTest` filter `FullyQualifiedName~LayerOperationScanTests` passes.
- Defaults: the repo root comes from `RepoRootLocator.Find(AppContext.BaseDirectory)`.
- Effort: S

### Step 5 - The two layer ratchets and their baselines
- Done: 92de8328d
- Files: `RoslynSentinel.Tests.Server/LayerReturnShapeRatchetTests.cs` (new); generated:
  `docs/known-engine-return-shapes.txt`, `docs/known-service-return-shapes.txt`.
- Depends on: Steps 2, 3, 4.
- Effect: behaviour-changing for contributors: a new public method on an `*Engine` or `*Service` class
  that breaks rule 2 fails `TestCategory=Ratchet`.
- Change: fixture `LayerReturnShapeRatchetTests`, `[Category("Ratchet")]`, with
  `EngineLayer_MatchesBaseline` and `ServiceLayer_MatchesBaseline`. Constants:
  `UpdateEnvVar = "ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES"`,
  `RuleReference = "docs/current/design/design_result_taxonomy.md, rule 2"`, and the two baseline paths.
  Each test:
  1. takes `LayerOperationScan.ProjectNames(root, layer)` and asserts it is not empty;
  2. loads each with `Assembly.Load(new AssemblyName(name))`; a failed load fails the test with the project
     name and the fact that the project is not in the `Tests.Server` output;
  3. collects `LayerOperationScan.Operations(assembly.GetTypes())` and asserts the layer total is above 0
     (one assembly may have none);
  4. builds the entries with a private static `ViolationLines(IEnumerable<OperationMethod>)`: one
     `<TypeName>.<MethodName> | <Label>` per violating method;
  5. writes a summary to `TestContext.Out`: methods scanned, violations per label, and per assembly with
     its count per label;
  6. when `UpdateEnvVar` is `1`, calls `TryRewrite(path, BaselineFileLines(...))` and asserts it returned
     null (the refusal text is the message), then returns;
  7. otherwise asserts `Compare(lines, Load(path)).IsEmpty` with `Describe(...)` as the message.

  `BaselineFileLines` (private static) returns the whole file. `<layer>` is `engine layer (Git and Engines.*)`
  or `service layer (Services.*)`, `<test>` the test method name, `<path>` the baseline's repo-relative path:

  ```
  # Known return-shape violations of the <layer>: baseline for LayerReturnShapeRatchetTests.<test>.
  # Rule: <RuleReference>. A public method of a class named *Engine or *Service returns a named record that
  # implements IOperationResult, or nothing, or throws. Roslyn types and collections of them are exempt.
  # This file may only shrink. To remove lines that no longer violate, set <UpdateEnvVar>=1 and run the test.
  # A new line is added by editing this file.
  # Line format: <Type>.<Method> | <class>. Overloads repeat the line. Lines are grouped by assembly.
  # Counts: total <n>; <label> <n>, <label> <n>, ...
  # -- <AssemblyShortName> (<n>: <label> <n>, <label> <n>, ...)
  <entries of that assembly, ordinal order>
  # -- <next assembly> (<n>: ...)
  ...
  ```
  Labels (in the counts line and in each section header) and assemblies are in ordinal order; a label with
  no violation is left out; an assembly with no violation has no section.

  Wording, one `BaselineWording` per layer from a private static `WordingFor(string test, string path)`:
  - `NewEntryPrefix`: `new violation (not in baseline): `
  - `StaleEntryPrefix`: `baseline entry no longer violates (remove it): `
  - `FixAdvice`: `Options: return a named record that implements IOperationResult (<RuleReference>); make the method non-public if no higher layer calls it; if the method was renamed, change its line in <path>; or add the line to <path> as an accepted exception.`
  - `StaleAdvice`: `Those methods comply now, so their lines leave <path>.`
  - `RewriteAdvice`: `To remove stale lines: set <UpdateEnvVar>=1 and run LayerReturnShapeRatchetTests.<test>. The rewrite refuses to add a line.`

  One more test in the fixture: `SyntheticEngineWithAStringMethod_IsReportedAsANewViolation`. A nested public
  `ProbeEngine` has a `string` method, a `Task` method and a method returning a synthetic root record. The
  test runs `Operations`, `ViolationLines` and `Compare` against an empty baseline and asserts `NewEntries`
  is the single line `ProbeEngine.<string method> | primitive`.

  The dispatcher then runs the fixture once with
  `environment: { "ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES": "1" }` and the filter below, to create
  both files, and once without the variable.
- Done when: `Build` 0 errors; the plain `RunTest` with filter `FullyQualifiedName~LayerReturnShapeRatchetTests`
  passes; both baseline files exist and their counts lines are quoted in the commit message. Expected:
  engine about 232, service about 99 (Grounding). A total more than 15 away from either (a judgement
  threshold, not a measured one) is reported before the commit, with the labels that differ.
- Defaults: if `RunTest` does not pass the variable to the test process, report it as a tool finding and
  stop (CLAUDE.md, "Tool failures and hooks"). Both tests only read the variable, so the fixture stays
  parallel. The update run uses the filter, so no other ratchet that reads the same variable runs.
- Effort: S

### Step 6 - The tool ratchets use the shared helper
- Done: 6a51e9543
- Files: `RoslynSentinel.Tests.Server/ToolReturnShapeRatchetTests.cs`, `ToolEnvelopeReturnRatchetTests.cs`,
  `ToolHintRatchetTests.cs` (a comment only).
- Depends on: Step 2 and Step 5 (Step 5 proves that `RunTest` passes an environment variable).
- Effect: behaviour-changing for contributors. The two tool baselines' rewrite refuses to add a line, and
  their rewrite sentence says so. The envelope ratchet prints its fix advice only when a new entry exists
  (today also for a stale-only drift). Every other failure sentence is unchanged.
- Change, in each of the two files:
  - a `private static readonly BaselineWording Wording`. New-entry prefix, stale-entry prefix, fix advice
    and stale advice are the file's existing strings, unchanged. `ToolEnvelopeReturnRatchetTests` has no
    stale advice: pass an empty string. The rewrite advice replaces the sentence that starts
    `To rewrite the baseline from the current scan:` with
    `To remove stale lines: set <UpdateEnvVar>=1 and run <fixture>.Scan_MatchesBaseline. The rewrite refuses to add a line.`
    (`<fixture>` is the file's class name);
  - the header lines move to a `private static readonly string[] BaselineHeader`, text unchanged;
  - `Scan_MatchesBaseline` builds the scan's lines once as a distinct list in ordinal order. On the update
    path it calls `RatchetBaselineFile.TryRewrite(path, header followed by that list)` and asserts it
    returned null; otherwise it asserts on `Compare(thatList, Load(path))` with `Describe` as the message;
  - delete the private `DescribeBaselineDrift`, `LoadBaseline` and `WriteBaseline`;
  - in `ToolReturnShapeRatchetTests`, delete the four `DescribeBaselineDrift_*` tests. Step 2's tests cover
    the comparison; the wording is not under test. `Collect_ClassifiesEachUntypedCategoryAndNothingElse` stays.
  - In `ToolHintRatchetTests.cs`: one comment above its `WriteBaseline`:
    `// TODO: use RatchetBaselineFile for load, compare and rewrite`. The dispatcher, not the implementer,
    appends the matching line to `docs/current/INBOX.md` (format in its header) in the same commit.
- Done when: `Build` 0 errors; one `RunTest` with the filter
  `FullyQualifiedName~ToolReturnShapeRatchetTests|FullyQualifiedName~ToolEnvelopeReturnRatchetTests` and
  `environment: { "ROSLYNSENTINEL_UPDATE_TOOL_RETURN_BASELINE": "1", "ROSLYNSENTINEL_UPDATE_TOOL_ENVELOPE_BASELINE": "1" }`
  passes, and `Git(diff)` then shows no change to the two tool baseline files (the rewrite reproduces
  them); the same filter without the variables passes; `Search(mode: text)` for `DescribeBaselineDrift` in
  `RoslynSentinel.Tests.Server` finds nothing.
- Defaults: a difference in a tool baseline after the rewrite run is reported before the commit, not
  committed.
- Effort: S

### Step 7 - Docs and stub check
- Done: closing commit
- Files: `docs/current/design/design_result_taxonomy.md`, `.claude/skills/dto-conventions/SKILL.md`,
  `docs/current/TODO.md`, `docs/current/references/reference_working_conventions.md`.
- Depends on: Steps 5, 6.
- Effect: text-neutral.
- Change:
  - `Search(mode: text, query: "NotImplementedException", fileGlob: "RoslynSentinel.Tests.Server/{RatchetBaselineFile,ReturnShapeClassifier,LayerOperationScan}.cs")`
    returns no match.
  - Design doc: the stage 2 row of its `## Progress` table says done, with the commit hashes and the two
    measured totals.
  - `dto-conventions`, section 4: one line naming the two layer ratchets and their baseline files.
  - `reference_working_conventions.md`: one line where it covers ratchet baselines, or a new short entry if it
    has none: the layer baselines are rewritten with `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1` and a
    filter on `LayerReturnShapeRatchetTests`, and a rewrite only removes lines.
  - TODO.md: one line per later stage of the design that has no entry yet (stages 3, 4 and 5), each with the
    count from the new baselines and its first scope: the Core, Basic, Git and BuildTest projects (design,
    Migration).
- Done when: the search is empty; `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Server, filter: "TestCategory=Ratchet")` passes.
- Defaults: none.
- Effort: S

## Out of scope

- Any change to a production method, including making one non-public.
- Widening the boundary beyond definition A.
- A ratchet for `Error`, `Message` or other side-channel members (design stage 7).
- Moving the tool ratchets or the new ones to `Tests.Ratchets`.
- Converting `ToolHintRatchetTests` to the shared helper.

## Risks and open decisions

None open.

- `RunTest.environment` is verified by schema only (Step 5 Defaults).
- The classifier in Step 3 was specified from the probe's classes; the expected totals in Step 5 are the check.
- Design open item 6 (when stage 6 may start) was settled by the owner on 2026-12-24, after this plan's
  readiness review: when the two baselines hold no Core, Basic, Git or BuildTest method. It changes only
  the wording of the TODO.md lines in Step 7.

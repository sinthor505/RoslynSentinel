# Plan: class-split pilot - replacer PlanAsync helpers, DeclarationModifierEngine split, IntroduceParameterObject move-out

**Status:** IMPLEMENTED 2026-12-25. Step 15 compared the owner's metrics export with the baseline: the hot methods are far simpler, the classes are not smaller overall (numbers in the finding, "Metrics deltas"). Steps 1-14 done 2026-12-18: b91cd70a9, 5fbb072b7, f38024ec8, 53b37771b, 695a9531a, 4f9ac0292, b522c9415, 16d373e26, 9dcdc4efd, 8b880e640, 60bd8488c, b82254e5e, b9055937b, close commit. Pilot of three small class splits (replacer phase helpers, DeclarationModifierEngine into per-aspect engines, IntroduceParameterObject into ParameterObjectEngine); 14 in-run steps, 3 lanes, no behaviour change.

## Problem

[finding_class_split_candidates_from_code_metrics.md](../../findings/finding_class_split_candidates_from_code_metrics.md)
(OPEN 2026-12-17) ranks production classes as split candidates by cyclomatic complexity (CC), class coupling (Cpl) and
lines of source (LOC). No other split is decided. Its proposed splits come from member-level metric rows and member
names, not from reading the source, so field sharing between the proposed groups was unverified. This plan is a pilot of
three small, low-risk candidates, one of each kind of change the finding recommends:

| Item | Class and file | Kind |
| --- | --- | --- |
| A | `InvocationReplacer.PlanAsync` (CC 66, 290 lines) and `ConstructionReplacer.PlanAsync` (CC 42) / `GetSkipReason` (CC 29), `RoslynSentinel.Engines.Basic/SemanticReplace/` | private phase-helper extraction inside one method, plus deduping verbatim copies |
| B | `DeclarationModifierEngine` (CC 163, Cpl 95, 1153 lines, 14 public methods), `RoslynSentinel.Engines.Basic/DeclarationEdit/` | split by member cluster into one class per declaration aspect |
| C | `StructuralRefactoringEngine.IntroduceParameterObjectAsync` (CC 92, 391 lines), `RoslynSentinel.Engines.Advanced/AdvancedStructuralEngine.cs` (2596 lines) | move the operation into its own class, decompose it into phases, rename the file |

## Original intent

**Proposed by the assistant from the invocation text and answered in part by the owner (Decision log, Q1-Q4); the owner
has not otherwise edited it.**

- **Goal:** reduce the complexity and coupling hotspots of the three items, with no behaviour change, and learn which
  split techniques and MCP tools (`MoveMember`, phase-helper extraction, the pattern of
  [plan_change_signature_phase_extraction.md](plan_change_signature_phase_extraction.md)) work on small cases
  before larger candidates (MemberMoveEngine, WorkspaceFileEditService, BasicRefactoringEngine) get plans.
- **Non-goals:** every other candidate in the finding; behaviour, wire or text changes; the cross-class consolidation of
  the async engines; the `SemanticReplaceEngine` split (#17); the `InlineMethod` inliner split (#7);
  `RefactoringStructuralService` (#19, the service-layer mirror of Item B); `ThreadSafetyEngine` and `MemberEditEngine`
  (examined and dropped, see Decision log Q2).
- **Hard requirements:** Build 0 errors; the gate tests stay as green as the Step 1 baseline; no tool output changes;
  layering stays one-way.
- **Aims:** lower CC for the three hot methods and lower coupling for the classes, shown by an owner-run Visual Studio
  metrics re-export; each result corrects the finding's untested effort estimates.
- **Why:** the finding's estimates are guesses; a pilot on S-sized items tests them cheaply.
- **Parent target state:** none (the finding is the source). Item 6 of the finding (SignatureEditEngine) already landed
  as the model for "extract the operation, decompose into phases".

## Grounding (2026-12-18; HEAD 823542a10, working tree clean apart from untracked plan docs; explore-tier2 reports, verified unless marked)

- Baseline metrics: `RoslynSentinel-ScratchDir/CodeMetrics/2026-12-18.csv` (post-ChangeSignature export; rows for these
  types equal the 2026-12-17 export). No export script exists; the owner exports from Visual Studio.
- **A:** `InvocationReplacer.cs` 919 lines, `ConstructionReplacer.cs` 574; both `public static class`.
  `InvocationReplacer.PlanAsync` 34-323; phases: guards and project filter 36-52, resolve source and target 54-98 (local
  function `ProjectRetry` at 54), difference checks 100-111, type-id walk 114-122 (TODO at 113), scan 130-300 (per-name body
  178-300, classification 203-253 in a `try`, call grouping 255-270, record 272-299), `RefuseWithCallGroups` 303-306, apply
  edits 308-320, sort 321. The scan shares mutable collections across phases: `sites`, `editsByFile`, `textByFile`, `seen`,
  `todos`, `calls`, and a mid-loop `continue` crosses the per-site boundary. `ConstructionReplacer.PlanAsync` 36-272 (13
  early `Fail` returns): guards 38-52, target 55-61, classification 63-89, factory 91-125, type-id walk 128-136, scan
  143-239, apply with nested-edit dedupe 241-269, sort 270. `ConstructionReplacer.GetSkipReason` 274-411 (10 parameters, 2 of
  them `out`; initializer-to-named-argument mapping 339-382). Exact duplicates: `UnresolvedAsync` (private static in both,
  same body, ConstructionReplacer.cs:556 and InvocationReplacer.cs:913), the type-id walk, the sort line
  (ConstructionReplacer.cs:270, InvocationReplacer.cs:321). `Fail` differs by its message prefix and is not shared.
  `internal static` helpers already in `ConstructionReplacer` (:423-552) serve `InvocationReplacer`,
  `NullForgivingRemover` and `SemanticReplaceEngine`. `SemanticReplaceOutcome(..., ResultError? Error)` already carries an
  error. Callers: Invocation `PlanAsync` from `SemanticReplaceEngine.cs:1609` and `SharedMethodRemovalFinder.cs:144`;
  Construction from `SemanticReplaceEngine.cs:1599`; direct test calls in `ReplacerDuplicateIdTests` and
  `InvocationReplacerExtensionTests`. Code TODOs at InvocationReplacer.cs 100, 113, 775, 837 must survive. `Engines.Basic`
  internals are visible to `Tests.Engines.Basic` and `Tests.Tools.Basic` only. The shape sibling is
  `NullForgivingRemover.PlanAsync`, not `SemanticReplaceEngine` (which only delegates); it is left untouched.
- **B:** `public class DeclarationModifierEngine` (:23-1152, namespace `RoslynSentinel.Engines.Basic.DeclarationEdit`);
  fields `IWorkspaceManager _workspaceManager` and `SymbolNavigationEngine _symbolNavigationEngine` (used only at :202, :247,
  :270 by the three enum wrappers); constructor `(IWorkspaceManager, SymbolNavigationEngine)`. Clusters (members are not
  contiguous; move by name): enum {`ModifyEnumAsync` 48-188, `AddEnumMemberAsync`, `RemoveEnumMemberAsync`,
  `ReplaceEnumMemberAsync`; the wrappers call `ModifyEnumAsync`}; modifier {`ApplyModifierBatchAsync` 295-415,
  `AddModifierAsync` 605-653, `RemoveModifierAsync` 655-702}; attribute {`ApplyAttributeBatchAsync` 423-603,
  `AddAttributeAsync`, `ReplaceAttributeAsync`, `RemoveAttributeAsync`, private statics `MatchExistingAttributes`,
  `BuildAmbiguousAttributeMatch`, `DescribeRemoved`}; base type {`AddBaseTypeAsync` 930-974, `RemoveBaseTypeAsync`,
  `ApplyBaseTypeBatchAsync` 1040-1151}. No private member is shared across clusters. One production consumer,
  `RefactoringStructuralService` (`Services.Basic/Refactoring/`, 1572 lines): field `_declarationModifierEngine` (:43), 3rd
  constructor parameter (:63), exactly 14 call sites: 337 `ApplyModifierBatchAsync`, 482 `ApplyAttributeBatchAsync`, 614
  `ApplyBaseTypeBatchAsync`, 762 `ReplaceEnumMemberAsync`, 882 `RemoveEnumMemberAsync`, 1053 `AddEnumMemberAsync`, 1235
  `ModifyEnumAsync`, 1322/1326/1330 `Add/Replace/RemoveAttributeAsync`, 1416/1420 `Add/RemoveModifierAsync`, 1490/1494
  `Add/RemoveBaseTypeAsync`. DI: `EngineServiceCollectionExtensionsBasic.cs:79`. Test factories:
  `Tests.Support.Basic/TestEngines.cs:129-130` (`DeclarationModifierEngine(IWorkspaceManager, SymbolNavigationEngine)` via
  `ActivatorUtilities`); `TestTools.cs:103-111` (`RefactoringStructuralService` factory passing nine explicit arguments to
  `CreateInstance`; its callers are `Tests.Tools.Basic/TestFactoryResolveTests.cs:426` and `:446` and
  `Tests.Services.Advanced/MassiveRefactoringTests.cs:57`: adding a constructor parameter without updating these callers
  breaks them); `TestFactoryResolveTests.cs:322-329` (`DeclarationModifierEngine_ManagerAndNavigation`);
  `MassiveRefactoringTests.cs:60` (engine factory). Test call sites of the engine's members (by cluster): enum 17
  (`MemberRefactoringTests` 13, `MemberRefactoringMissClassEnumTests` 4), modifier 14 (`MemberRefactoringTests` 12,
  `EditPreferenceTests` 1, `MemberRefactoringMissTargetTests` 1), base type 14 (`MemberRefactoringTests`), attribute the
  remainder (`AttributeAddMultiListTests` 7, `AttributeReplaceRemoveTests` 5, others). How tests hold the engine:
  `MemberRefactoringTests`, `AttributeAddMultiListTests`, `AttributeReplaceRemoveTests` have fields from
  `GetRequiredService<DeclarationModifierEngine>()`; `EditPreferenceTests` has `_modifierEngine`;
  `MemberRefactoringMissClassEnumTests` and `MemberRefactoringMissTargetTests` use a helper method
  `CreateModifierEngine(workspace)`. No `docs/known-*.txt` or ratchet entry names the class; the file uses no `Services.*`
  namespace and the new files must not add one.
- **C (Advanced tier):** `public class StructuralRefactoringEngine` (:23); fields `_workspaceManager`,
  `ValidationEngine? _validationEngine`; constructor `(IWorkspaceManager, ValidationEngine? = null)`.
  `IntroduceParameterObjectAsync(FilePathWrapper filePath, string methodName, string? newTypeName = null, string[]?
  parameterNames = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null,
  CancellationToken cancellationToken = default)` returns `Task<DocumentEditResult>` (:1345-1735); uses only
  `_workspaceManager`. Move set: `RewriteMethodForParameterObject` (:1274-1343, private static), `NamespaceNeedsUsing`
  (:1261-1266, private static), `RequireSyntaxRoot` (:1249-1257, public static, only for the test at
  `AdvancedStructuralFormatCharacterizationTests.cs:762`), nested `private class ParamToPropertyRewriter :
  CSharpSyntaxRewriter` (:1737-1803, no outer-instance dependency); no member is shared with staying members. About 557
  lines move; the class file keeps about 2040 lines. Phase landmarks in the method: load 1350 (the hand-built line ending
  `SyntaxFactory.EndOfLine(...)` is here); method resolution 1356-1442 (static local functions 1362-1388; the first-match
  pick `methodMatches[0]` is here); grouping 1444-1479; contract resolution 1482-1535; type-parameter refusal 1537-1561;
  record 1565-1577; implementers 1582-1621; group by document 1623; local function `EditDocumentAsync` 1630-1685 (about 13
  captured variables, plus a local function `ChangeKey` closing over `document` and `filePath`); assemble 1687-1723.
  Tuples inside the method: `implementers` (`List<(...)>` of declaration, document, namespace), the `editable` list, and the
  deconstruction `(contractSymbol, target, targetDocument) = editable[0]`. `MethodFamilyKey` and `ImplementedInterfaceMembers`
  are used in two different phases. Code TODO at :1522 travels. Receivers: `AdvancedRefactoringService.cs` field
  `_advancedStructuralEngine` (:30), 3rd constructor parameter (:41), the one production call at :188 inside
  `IntroduceParameterObjectTool`; `AdvancedRefactoringTools.cs:35` takes the engine and builds `new
  AdvancedRefactoringService(...)` at :40 (the only construction; test tools are built through DI, `TestToolsAdvanced.cs:47`);
  `CodeTransformTools` takes the engine but does not call IPO. DI `EngineServiceCollectionExtensionsAdvanced.cs:30`; test
  factory `Tests.Support.Advanced/TestEnginesAdvanced.cs:51-52`. IPO test calls: 38 (30 in
  `AdvancedStructuralFormatCharacterizationTests`, which holds `_engine` set at :39; 3 `AdvancedToolsTests` and 2
  `FinalRegressionTests` with inline `TestEnginesAdvanced.StructuralRefactoringEngine(...)` receivers; 3 `BugFixTests`
  `Bug55_78BatchRegressionTests` with a factory at :3301), all in `Tests.Engines.Advanced`. `using
  RoslynSentinel.Services.Core.Hints;` is used by the moved block (`ToolCallHint` at :1253, :1418), so the new file needs its
  own line in `docs/known-services-namespace-users.txt`; the old file keeps its line (`ResolveInlineTargetClass`, :231).
- **Hand-maintained and generated files (ratchet semantics verified):** `RoslynSentinel.Tests.Ratchets/NewlineLiteralRatchetTests.cs`
  keys on `file::enclosing member` and fails on a new key, a higher or lower count and a stale key (a local function counts
  as its enclosing method); `FirstMatchRatchetTests` reads `docs/known-symbol-picks.txt` with the same strictness;
  `known-services-namespace-users.txt` fails on growth and on stale lines; `docs/known-build-warnings.Solution.txt` is
  rewritten only by `scripts/build.ps1 -Flavor Solution -UpdateBaseline` and carries a date header. Entries for Item C:
  `known-symbol-picks.txt:7` and `NewlineLiteralRatchetTests.cs:34` (both key `AdvancedStructuralEngine.cs::IntroduceParameterObjectAsync`
  = 1); lines `known-symbol-picks.txt:3-6`, `NewlineLiteralRatchetTests.cs:33,35,36` and `known-services-namespace-users.txt:27` key
  other members of the same file and change only on the file rename; `known-build-warnings.Solution.txt:75` is the line-keyed
  `CS8602 AdvancedStructuralEngine.cs:2573`.
- **Tools active (checked):** `MoveMember` (`dryRun`, `fieldMap`, `callSiteFixups`, `unresolvedSites`), `Member`,
  `ReplaceSnippet`, `ReplaceRange`, `RenameSymbol`, `MoveFile`, `SemanticFindReplace`, `Git`, `Search`. Gated:
  `ParameterEdit`, `Declaration`, `MoveType`, `ExtractMethod`, `ApplyDiff`, `ChangeSignature` is active but refuses to remove a
  parameter whose body still uses it (`ChangeSignatureEngine.cs:653`), so Step 9 does not use it.
- **Related docs and overlaps:** `plan_tool_migration` is CLOSED (its edit to `AdvancedRefactoringTools.cs` landed in
  7b49574db); it never changed the `RefactoringStructuralService` constructor. `plan_pwm_p2_followup_ledger_and_symbol_resolver`
  (APPROVED, not run) edits other lines of `EngineServiceCollectionExtensionsBasic.cs`: sequence the edits, no content
  conflict. `plan_central_engine_throw_and_lookup_helpers` (DRAFT 2026-11-21, stale) has a step that edits the same
  `AdvancedStructuralEngine.cs` regions including `RequireSyntaxRoot`: the pilot lands first (Decision Q9).
  `issue_structural_refactoring_open_defects` lists two decided but unfixed IPO changes (class-targeted interface cascade,
  symbol-based `ParamToPropertyRewriter` matching): out of scope, the code TODOs travel verbatim.
  `proposal_semantic_find_replace_construction_initializers_and_skip_echo` (PROPOSED, stale) names
  `ConstructionReplacer.GetSkipReason`: left alone. `proposal_usage_based_core_split` moves `MoveTypeToOuterScopeAsync` out of
  the same file later: no conflict. `proposal_engines_basic_regrouping` (APPROVED) marks `DeclarationModifierEngine` "keep" and
  tentatively moves `NullForgivingRemover` later: no conflict. Peer sessions hold none of these files.
- **Known red at HEAD:** the nightly run at f48bdb1b reported one failing test, `Test_Literals_AreDeclared`
  (`RoslynSentinel.Tests.ModelEval/EnvVarDeclarationGuardTests.cs`; results `C:\tmp\rs-testtrees\_results\f48bdb1b-20261218-060002-36520`).
  Step 1 records whether it is red at the plan's start.

## Decision

- **2026-12-18, Q2:** Item B is `DeclarationModifierEngine` (split by declaration aspect), not `ThreadSafetyEngine`. Why:
  Basic-tier tool use, no open plan or proposal touching it, four clusters that share only `_workspaceManager` (and
  `_symbolNavigationEngine` inside the enum cluster). `ThreadSafetyEngine` (no Basic tool; overlaps the approved regrouping
  proposal) and `MemberEditEngine` (1753 lines, 35 shared helper lines, 3 ratchet lines, 4 code TODOs) are dropped;
  `RefactoringStructuralService` (#19) stays out.
- **2026-12-18, Q1:** success is green build and tests plus an owner-run Visual Studio metrics re-export compared with
  `2026-12-18.csv`; deltas are reported, nothing is gated on a number (pilot; the re-export is an out-of-run step).
- **2026-12-18, Q3:** Item C moves `IntroduceParameterObjectAsync` and its private helpers into a new class and decomposes
  the method into phase methods (a context record for the variables `EditDocumentAsync` captures). The owner chose the name
  `ParameterObjectEngine` (shorter than the assistant's proposal); no symbol of that name exists (`Search`, 2026-12-18).
- **2026-12-18, Q4:** Item A extracts private phase helpers in both `PlanAsync` methods and in
  `ConstructionReplacer.GetSkipReason`, and dedupes the verbatim copies (`UnresolvedAsync`, the type-id walk, the sort line)
  into the existing shared `internal static` set in `ConstructionReplacer`; `NullForgivingRemover` is untouched.
- **2026-12-18, Q5 probes (MoveMember `dryRun`, four calls):**
  1. Direct move into a NEW class, twice (IPO cluster to `ParameterObjectEngine`; attribute cluster to `AttributeEditEngine`):
     refused, because the instance field `_workspaceManager` is used by staying members and the new class has no field.
  2. Base-type cluster (`AddBaseTypeAsync, RemoveBaseTypeAsync, ApplyBaseTypeBatchAsync`) from `DeclarationModifierEngine` to the
     EXISTING `MemberEditEngine` (which has `_workspaceManager`), no `fieldMap`, `unresolvedSites: refuse`: `dry_run_ok`;
     it retargeted the 3 production sites in `RefactoringStructuralService.cs` (614, 1490, 1494) and 14 sites in
     `MemberRefactoringTests` to the holder's existing `_memberEditEngine` field automatically. So a same-name, same-type target
     field needs no `fieldMap`, and an existing target-typed field in the holder makes the call-site retarget automatic.
  3. IPO cluster including the nested private `ParamToPropertyRewriter` to the EXISTING `CodeGenerationEngine`: no complaint
     about the nested type or the fields; refused only on the 38 test call sites in four files (`NoCandidateIntroducible`:
     no field of the target type in those files), with `callSiteFixups` or a receiver field as the stated remedy.
  Design consequence: each extraction is (a) a compile-green shell class with its constructor and field(s), (b) receiver
  FIELDS of the new type added to the holders (`RefactoringStructuralService`, the test classes) so that `MoveMember`
  retargets automatically (the candidate lookup, `ReceiverCandidateLookup.cs`, accepts only fields, properties, parameters and
  locals: a helper method such as `CreateModifierEngine(workspace)` or an inline factory call is not a candidate), (c)
  `MoveMember` without `fieldMap` unless the dry run asks for it, (d) `callSiteFixups` for the sites it still reports, keyed
  `"<path>:<line>"` or `"<path>:*"` with a receiver expression as the value (for example `"CreateEnumMemberEditEngine(workspace)"`).
  Not probed: the real move into a shell (cannot dry-run without writing), `RenameSymbol` and `MoveFile` on these types
  (standard tools; a failure is a RESCOPE).
- **2026-12-18, owner answers (AskUserQuestion), explicit exceptions:** Q12 accepted: the extra `known-services-namespace-users.txt` line for
  `ParameterObjectEngine.cs` (moved code, not new coupling). Q13 accepted: `RefactoringStructuralService` (over 1500 lines) gains three engine
  fields and constructor parameters and its coupling rises. Q10 accepted: the original class is renamed `AttributeEditEngine` and keeps the
  attribute cluster (details below).
- **2026-12-18, Q6-Q15, assistant decisions reported, owner may veto before approval (Q10, Q12 and Q13 are also owner-accepted, above):**
  - Q6 `AdvancedStructuralEngine.cs` is renamed to `StructuralRefactoringEngine.cs` (Step 13), last in Lane C, with the keyed
    files updated in the same step.
  - Q7 one plan with three lanes; the items do not depend on each other's results.
  - Q8 no new characterization tests for any item: every step is a verbatim move or a behaviour-neutral extraction and
    the existing suites are the gate (Item A is structurally asserted; Item B is `Does.Contain`-pinned and its consumers
    are covered by tool-level tests added to the gate; Item C is byte-exact).
  - Q9 the pilot's Item C lands before `plan_central_engine_throw_and_lookup_helpers` Step 7; Step 14 adds a one-line note to
    that draft.
  - Q10 Item B keeps the attribute cluster in the original class, renamed `AttributeEditEngine`; the enum, modifier and
    base-type clusters move to `EnumMemberEditEngine`, `ModifierEditEngine` and `BaseTypeEditEngine` (new, namespace
    `RoslynSentinel.Engines.Basic.DeclarationEdit`, same folder).
  - Q11 refusal handling in the extracted Item A phases: shared mutable scan collections live in one named internal sealed
    class per replacer (`InvocationScanState`, `ConstructionScanState`); a phase that can refuse returns a nullable
    `SemanticReplaceOutcome` (it already carries `Error`); per-site results are named records or a small enum for the
    `continue` signal; no tuples, no shared `Phase<T>` (the ChangeSignature one is private).
  - Q12 `ParameterObjectEngine.cs` gets its own line in `docs/known-services-namespace-users.txt` because the moved block
    uses `ToolCallHint` (`Services.Core.Hints`); the old file keeps its line. This is moved code, not new coupling, and
    removing the dependency would change the error hint construction (a behaviour change); it is listed as an exception to
    the "old uses are being removed" direction, not as new design.
  - Q13 `RefactoringStructuralService.cs` (1572 lines, over the 1500 limit) gains three fields and constructor parameters
    (Step 5). Placement justification: it is the sole composition consumer of the four engines, the split's whole purpose is
    to give each aspect its own class, and the service-layer mirror split (finding #19) later reduces it; Item B shifts
    coupling from `DeclarationModifierEngine` to this service (+3 engine types) while lowering the engine's own coupling.
  - Q14 the test table is by gate class, not method: no behaviour is added or changed, so there is no new behaviour to map
    to a test method (checklist item 8 applies to behaviour in the Decision log; this log has none).
  - Q16 `plan_navigation_typed_facts` (APPROVED 2026-12-18, queued after the PWM P2 follow-up) Step 5b edits the same
    `ConstructionReplacer.cs` and `InvocationReplacer.cs` (their `UnresolvedAsync` and retry closures, `retryCall`
    parameters). Lane A lands first: it is small, text-neutral, and leaves one shared `UnresolvedAsync` for 5b to change
    instead of two copies; Step 14 adds a one-line note to that plan (line numbers in the two files shift). The plan owner
    is not identified; no peer holds the files.
  - Q15 simplest alternatives considered (checklist item 7): partial classes (zero risk, reduces no coupling, rejected);
    a delegating facade that keeps `DeclarationModifierEngine`'s public surface and leaves `RefactoringStructuralService`
    unchanged (no ripple, but the facade couples to all four classes and keeps today's class coupling, the finding's target;
    rejected); one `MoveMember` call per cluster cannot target three classes at once, so the three clusters are three steps
    after one shared skeleton step (Step 5) that makes the constructor ripple happen once, not three times.

- **2026-12-18, Readiness (plan-design): independent review clean at 0dea3b80f** (three rounds with fresh then resumed explore-tier2
  reviewers; round 3 verdict READY; its remaining notes, the Step 9 test-method rename and the fully qualified factory name in Step 10, are
  applied). Q16 (the `plan_navigation_typed_facts` sequencing note) was added after the last round and changes no step beyond Step 14's docs.
- **2026-12-18, final direction check:** no change of direction from the original intent. Accepted differences: Item B is
  `DeclarationModifierEngine` (Q2), Item C includes decomposition and the name `ParameterObjectEngine` (Q3), and three owner-accepted exceptions
  (Q10, Q12, Q13). Related growth listed, not asked: the file rename (Q6), the dedupe of verbatim copies (Q4), notes in two other plans (Q9, Q16).

## Execution rules

Run mode: Batched (an orchestrator per lane). Fourteen in-run steps over three lanes, most dispatched to
`implementer-senior`, with hand-maintained ratchet files and shared DI/test factories; supervision is worth it.

- Build gates: `Build` (0 errors) after every step; one `Build`/`RunTest` at a time. Commit per step with scope `listed`,
  the step's files only, a `Plan: plan_class_split_pilot_small_engines` trailer and the `Co-Authored-By` trailer.
- No behaviour change anywhere: wire text, error codes and output shape stay byte-identical; a gate test that changes is a
  RESCOPE, never an assertion edit. Moved code keeps its text, order and its code TODO markers; before a step ends
  `Search(mode: text, query: "TODO")` over the touched files shows the same markers as before.
- "No blob" proxy for the decomposition steps (Steps 3, 4, 11, 12): after the step, no method the step wrote or extracted is
  over 120 lines (the proxy `plan_change_signature_phase_extraction` used); the original method is a short orchestrator.
  Records and signatures may grow the file (precedent: 1394 to 1779 lines): do not chase a line count.
- A step that moves members edits the keyed files named in it in the same commit; `LayeringRatchetTests`,
  `NewlineLiteralRatchetTests` and `FirstMatchRatchetTests` are part of the gate from Step 10 on. The warnings baseline is
  regenerated with `scripts/build.ps1 -Flavor Solution -UpdateBaseline`; "unchanged" means unchanged apart from the date header
  and the renamed or moved keys.
- Overlap: no peer holds these files; the working tree is clean. The baseline is pinned by Step 1 (a commit hash recorded in
  this plan), never by a HOLD message. The plan is text-neutral throughout, so no cross-plan A/B baseline is touched.
- Tools: only active ones are named. Hand edits use `Member`, `ReplaceSnippet`, `ReplaceRange`.

Gate sets (used by the steps; test projects and filters verified by `Search`):
- **Gate A:** `Tests.Tools.Basic` `FullyQualifiedName~SemanticFindReplaceConstruction|FullyQualifiedName~SemanticReplaceUnresolvedId|FullyQualifiedName~MemberRemoveSet`;
  `Tests.Engines.Basic` `FullyQualifiedName~ReplacerDuplicateId|FullyQualifiedName~InvocationReplacerExtension`;
  `Tests.Services.Basic` `FullyQualifiedName~UndoChangeConcurrentEdit`.
- **Gate B:** `Tests.Engines.Basic` `FullyQualifiedName~MemberRefactoringTests|FullyQualifiedName~AttributeAddMultiList|FullyQualifiedName~AttributeReplaceRemove`;
  `Tests.Resolution` `FullyQualifiedName~EditPreference`; `Tests.Tools.Basic`
  `FullyQualifiedName~MemberRefactoringMiss|FullyQualifiedName~TestFactoryResolve|FullyQualifiedName~ModifyAttributeBatch|FullyQualifiedName~ModifyBaseTypeBatch|FullyQualifiedName~ModifyModifierBatch|FullyQualifiedName~DeclarationModifierTests|FullyQualifiedName~MemberOutcomeFollowsCause|FullyQualifiedName~MemberRemoveTests|FullyQualifiedName~MemberAddReplaceView|FullyQualifiedName~DeclarationToolTests|FullyQualifiedName~CompactResultDefault`;
  `Tests.Engines.Advanced` `FullyQualifiedName~MassiveRefactoring`; `Tests.Server` `FullyQualifiedName~McpToolsetControlTests`
  (includes `OnDemandClasses_AreConstructibleFromTheLeanContainer`, which catches a missing DI registration).
- **Gate C:** `Tests.Engines.Advanced` `FullyQualifiedName~AdvancedStructuralFormatCharacterization|FullyQualifiedName~AdvancedToolsTests|FullyQualifiedName~Bug55_78BatchRegression|FullyQualifiedName~FinalRegression|FullyQualifiedName~MassiveRefactoring`;
  `Tests.Tools.Advanced` `FullyQualifiedName~IntroduceInline|FullyQualifiedName~ToolsAdvancedFileMiss|FullyQualifiedName~AmbiguousNameTargetTool|FullyQualifiedName~TestFactoryResolveAdvanced`
  (the tool-level route through `AdvancedRefactoringService` and the DI wiring); `Tests.Server` `FullyQualifiedName~McpToolsetControlTests`.
- **Ratchets:** `Tests.Ratchets` (all).

Sizing (limits from `.claude/implementer-tiers.json`: depth tier 1 = 3 files, 10 edits; sweeps not used):

| Step | Files | Edits | Call sites | Projects | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 Baseline | 0 (plan doc) | 1 | 0 | 0 | dispatcher plain calls |
| 2 Dedupe replacer copies | 2 | about 10 (at the tier-1 cap; more is reported) | 4 | 1 | implementer |
| 3 InvocationReplacer phases | 1 | about 20 | 0 | 1 | implementer-senior |
| 4 ConstructionReplacer phases | 1 | about 15 | 0 | 1 | implementer-senior |
| 5 Shells, DI, constructor ripple (B) | 8 | about 12 | 3 factory callers | 5 | implementer-senior |
| 6 Move enum cluster | about 5 | about 8 | 4 production, 17 test | 4 | implementer-senior |
| 7 Move modifier cluster | about 6 | about 8 | 3 production, 14 test | 5 | implementer-senior |
| 8 Move base-type cluster | about 4 | about 6 | 3 production, 14 test | 3 | implementer-senior |
| 9 Prune constructor, rename to AttributeEditEngine | about 15 | about 16 | 4 factory callers, 7 test files | 7 | implementer-senior |
| 10 Move IPO into ParameterObjectEngine | about 15 | about 20 | 1 production, 38 test | 6 | implementer-senior |
| 11 IPO decomposition (resolve) | 3 (engine, 2 ratchet keys) | about 15 | 0 | 2 | implementer-senior |
| 12 IPO decomposition (edit) | 1 | about 12 | 0 | 1 | implementer-senior |
| 13 File rename | about 6 | about 8 | 0 | 2 | implementer-senior |
| 14 Final verification, close-out | about 4 (docs) | 4 | 0 | 0 | dispatcher plain calls plus a doc edit |
| 15 Owner re-export | 0 | 0 | 0 | 0 | out-of-run, owner |

Pairs (disjoint files, one session builds): Steps 3 and 4 (after Step 2). Lanes A, B and C are independent of each other and
share no files; run at most two lanes at a time. Steps 5-9 are sequential (same files), Steps 10-13 are sequential.

## Steps

### Step 1 - Baseline at HEAD
- Files: this plan doc only (record the baseline under "Baseline (Step 1)" in Risks and open decisions).
- Depends on: none
- Effect: text-neutral (no code change)
- Change: record `git rev-parse HEAD`; run `Build`; run Gate A, Gate B, Gate C and Ratchets one `RunTest` at a time and record
  pass/fail counts for each; run `Tests.ModelEval` `FullyQualifiedName~Test_Literals_AreDeclared` and record whether it is red;
  copy `docs/known-build-warnings.Solution.txt` to the scratch root (`ROSLYNSENTINEL_SCRATCH_ROOT`) as the warnings baseline.
- Done when: the plan has a "Baseline (Step 1)" paragraph naming the hash and every gate's counts, and any red test is named
  as pre-existing.
- Defaults: a test red at HEAD is excluded from the later "no new failures" check by name and is never fixed in this plan.
- Effort: S
- Done: baseline recorded in "Risks and open decisions"; commit below

### Step 2 - Dedupe the verbatim copies in the replacers (Lane A)
- Files: `RoslynSentinel.Engines.Basic/SemanticReplace/ConstructionReplacer.cs`, `RoslynSentinel.Engines.Basic/SemanticReplace/InvocationReplacer.cs`
- Depends on: Step 1
- Effect: text-neutral
- Change: in `ConstructionReplacer` make `UnresolvedAsync` `internal static` (signature unchanged: `(Solution solution, string
  parameter, string id, Func<string, string?> retryCall, CancellationToken ct)`) and delete the copy in `InvocationReplacer`
  (its callers use `ConstructionReplacer.UnresolvedAsync`). Add `internal static HashSet<string> ContainingTypeIds(INamedTypeSymbol?
  type)` (new) to `ConstructionReplacer` implementing the shared loop (start at `type`, walk `ContainingType`, add each
  `OriginalDefinition.GetDocumentationCommentId()` when non-null, `StringComparer.Ordinal`) and call it from both walks
  (Invocation 114-122, Construction 128-136); the TODO at InvocationReplacer.cs:113 stays at its call site. Add
  `internal static List<SemanticReplaceSite> OrderSites(IEnumerable<SemanticReplaceSite> sites)` (new) with the verbatim
  `OrderBy(s => s.FilePath, StringComparer.Ordinal).ThenBy(s => s.Line).ToList()` and call it at ConstructionReplacer.cs:270 and
  InvocationReplacer.cs:321.
- Done when: `Build` 0 errors; `Search(mode: text, query: "Task<string> UnresolvedAsync")` over `SemanticReplace/` finds one
  declaration; Gate A green.
- Defaults: helper names as above; `Fail` stays private in each class (its prefix differs); the ordering at :870
  (`RefuseWithCallGroups`), the third copy of the sort line at `NullForgivingRemover.cs:199` (Decision Q4) and the container walk at
  `ConstructionReplacer.cs:292` (a different, inside-factory check) are left alone and reported; before editing, `Search(mode: text)`
  for other copies of the three patterns in `Engines.Basic/SemanticReplace/` and report any found; any further similarity is a
  RESCOPE, not an extra.
- Effort: S
- Done: 5fbb072b7

### Step 3 - InvocationReplacer.PlanAsync phase extraction (Lane A)
- Files: `RoslynSentinel.Engines.Basic/SemanticReplace/InvocationReplacer.cs`
- Depends on: Step 2. Pairs with: Step 4 (disjoint files; the dispatcher builds once)
- Effect: text-neutral
- Change: reduce `PlanAsync` (34-323, CC 66) to an orchestrator over private phase methods in the same class, hand-extracted
  with `Member`/`ReplaceSnippet` (`ExtractMethod` is gated and fails on exit-bearing blocks): (1) guards and project filter
  36-52; (2) resolve source/target and the kind, id and signature checks 54-111 (the `ProjectRetry` local function becomes a
  private static method or stays a local of the phase); (3) the per-solution scan 130-176; (4) the per-site body 178-300 split
  into classification 203-253 (the `try`/`catch`), grouping 255-270 and recording 272-299; (5) apply edits 308-320. The six
  shared collections (`sites`, `editsByFile`, `textByFile`, `seen`, `todos`, `calls`) go into `InvocationScanState`
  (new `internal sealed class`, same file); per-site results are a named record or a small enum signalling the former
  `continue`; refusals are a nullable `SemanticReplaceOutcome` per Decision Q11. Text and order of every message stay identical.
- Done when: `Build` 0 errors; Gate A green; `Search(mode: text, query: "TODO")` in the file finds the same four markers
  (100, 113, 775, 837 at their shifted positions); no method in the file over 120 lines.
- Defaults: method and record names are the implementer's within the pattern; a phase whose extraction needs a behaviour
  change (reordering a refusal) stays inline with a `// TODO:` and is reported; no new tests.
- Effort: M
- Done: f38024ec8 (PlanAsync 30-line orchestrator, longest method ClassifySite 68 lines, `InvocationScanState`, four TODO markers intact)

### Step 4 - ConstructionReplacer.PlanAsync and GetSkipReason phase extraction (Lane A)
- Files: `RoslynSentinel.Engines.Basic/SemanticReplace/ConstructionReplacer.cs`
- Depends on: Step 2. Pairs with: Step 3
- Effect: text-neutral
- Change: same technique and Decision Q11 pattern (`ConstructionScanState` for the scan collections). `PlanAsync` (36-272, CC 42):
  guards and filter 38-52, target 55-61, type/constructor classification 63-89, factory eligibility 91-125, scan 143-239 (per
  node 188-238), apply with nested-edit dedupe 241-269. `GetSkipReason` (274-411, CC 29, 10 parameters of which 2 `out`):
  inside-factory check 291-298, initializer validation 300-322, null/accessibility/assignability guards 324-337,
  initializer-to-named-argument mapping 339-382, speculative bind 384-410; the mapping becomes its own private method with a
  named result record instead of extra `out` parameters.
- Done when: `Build` 0 errors; Gate A green; no method in the file over 120 lines.
- Defaults: as Step 3.
- Effort: M
- Done: 53b37771b (PlanAsync 42-line orchestrator, longest `ScanCreation` 51 lines; `GetSkipReason` was replaced by the private `DecideSite` returning a `SiteDecision` record, with the mapping in its own method returning `ArgumentMapping`: Step 15 compares `DecideSite` where it names `GetSkipReason`)

### Step 5 - Shells, DI and constructor ripple for the Item B split (Lane B)
- Files: `RoslynSentinel.Engines.Basic/DeclarationEdit/EnumMemberEditEngine.cs` (new), `.../ModifierEditEngine.cs` (new),
  `.../BaseTypeEditEngine.cs` (new), `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`,
  `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`, `RoslynSentinel.Tests.Support.Basic/TestTools.cs`,
  `RoslynSentinel.Tests.Tools.Basic/TestFactoryResolveTests.cs`, `RoslynSentinel.Tests.Services.Advanced/MassiveRefactoringTests.cs`
- Depends on: Step 1
- Effect: text-neutral (new classes have no members and no callers yet)
- Change: (a) create the three shell classes in one compile-green write each, namespace
  `RoslynSentinel.Engines.Basic.DeclarationEdit`: `public class EnumMemberEditEngine` with fields `_workspaceManager` and
  `_symbolNavigationEngine` and constructor `(IWorkspaceManager workspaceManager, SymbolNavigationEngine symbolNavigationEngine)`;
  `public class ModifierEditEngine` and `public class BaseTypeEditEngine`, each with `_workspaceManager` and constructor
  `(IWorkspaceManager workspaceManager)`; no using of any `RoslynSentinel.Services.*` namespace. (b) register all three next to
  `EngineServiceCollectionExtensionsBasic.cs:79` (`services.AddSingleton<T>();`). (c) add three constructor parameters and
  fields to `RefactoringStructuralService` (`_enumMemberEditEngine`, `_modifierEditEngine`, `_baseTypeEditEngine`), placement
  per Decision Q13. (d) update the nine-argument `RefactoringStructuralService` factory in `TestTools.cs:103-111` and its callers
  `TestFactoryResolveTests.cs:426`, `:446` and `MassiveRefactoringTests.cs:57` so they still compile and run. Expected: no edit,
  because the factory builds the service with `ActivatorUtilities` and the container supplies the unpassed engines; the step runs
  Gate B to confirm and edits only what fails. The three shell files are created with `CreateFile`, one call each.
- Done when: `Build` 0 errors; Gate B green; `Tests.Server` `OnDemandClasses_AreConstructibleFromTheLeanContainer` green.
- Defaults: if an existing test factory passes arguments positionally and the new parameters need explicit values, add them
  to the factory signature and its three callers in this step; class docs name the aspect only.
- Effort: M
- Done: 695a9531a

### Step 6 - Move the enum cluster (Lane B)
- Files: `.../DeclarationEdit/DeclarationModifierEngine.cs`, `RefactoringStructuralService.cs`, `.../DeclarationEdit/EnumMemberEditEngine.cs`,
  `RoslynSentinel.Tests.Engines.Basic/MemberRefactoringTests.cs`, `RoslynSentinel.Tests.Tools.Basic/MemberRefactoringMissClassEnumTests.cs`
- Depends on: Step 5
- Effect: text-neutral
- Change: (a) before the move add a receiver FIELD of type `EnumMemberEditEngine` to each class that calls the four enum members
  and can hold one (`MemberRefactoringTests`: a field set from `GetRequiredService<EnumMemberEditEngine>()` next to the existing
  engine field), so `MoveMember` retargets by itself (Decision Q5 probe 2). `MemberRefactoringMissClassEnumTests` (4 sites) reaches
  the engine through the helper method `CreateModifierEngine(workspace)`: a method is not a candidate receiver, so add a helper
  `CreateEnumMemberEditEngine(workspace)` mirroring it and retarget those sites with `callSiteFixups`
  (`"<path>:*"` mapped to `CreateEnumMemberEditEngine(workspace)`; use the exact `workspace` variable name at each site). (b) `MoveMember` `memberNames: [ModifyEnumAsync, AddEnumMemberAsync,
  RemoveEnumMemberAsync, ReplaceEnumMemberAsync]` from `DeclarationModifierEngine` to `EnumMemberEditEngine`, first with
  `dryRun: true, unresolvedSites: refuse`; add `fieldMap` only if the dry run asks for it; then apply. (c) resolve any site the
  dry run still lists with `callSiteFixups` (receiver expression) or a hand edit with `ReplaceSnippet`, and count them in the report.
- Done when: `Build` 0 errors; Gate B green; `GetFileOutline` shows `DeclarationModifierEngine` without the four enum members and
  `EnumMemberEditEngine` with them; `Tests.Ratchets` green.
- Defaults: members keep their XML docs, order and text; the constructor of the shell is not changed; a dry run that reports more
  than 10 unresolved sites outside the test files named here is a RESCOPE.
- Effort: M
- Done: 4f9ac0292 (plan route failed: callSiteFixups swapping a helper receiver is refused by the binding guard, forwardUnresolved forwarder not retargeted; done via a temporary forwarder field, RetargetForwarderCallers and 4 hand sites; INBOX TOOL-GAP line)

### Step 7 - Move the modifier cluster (Lane B)
- Files: `.../DeclarationEdit/DeclarationModifierEngine.cs`, `RefactoringStructuralService.cs`, `.../DeclarationEdit/ModifierEditEngine.cs`,
  `MemberRefactoringTests.cs`, `RoslynSentinel.Tests.Resolution/EditPreferenceTests.cs`, `RoslynSentinel.Tests.Tools.Basic/MemberRefactoringMissTargetTests.cs`
  (one more file when the dry run lists one)
- Depends on: Step 6
- Effect: text-neutral
- Change: as Step 6 for `ApplyModifierBatchAsync`, `AddModifierAsync`, `RemoveModifierAsync` into `ModifierEditEngine`; receiver
  fields: one in `MemberRefactoringTests`, `_modifierEditEngine` next to `_modifierEngine` in `EditPreferenceTests`;
  `MemberRefactoringMissTargetTests` (1 site) uses a helper method, so add a helper and retarget that site with `callSiteFixups`;
  production sites RSS 337, 1416, 1420 retarget through the `_modifierEditEngine` field added in Step 5.
- Done when: as Step 6 with the three modifier members moved.
- Defaults: as Step 6.
- Effort: M
- Done: b522c9415 (reused the Step 6 route; 5 hand edits)

### Step 8 - Move the base-type cluster (Lane B)
- Files: `.../DeclarationEdit/DeclarationModifierEngine.cs`, `RefactoringStructuralService.cs`, `.../DeclarationEdit/BaseTypeEditEngine.cs`, `MemberRefactoringTests.cs`
- Depends on: Step 7
- Effect: text-neutral
- Change: as Step 6 for `AddBaseTypeAsync`, `RemoveBaseTypeAsync`, `ApplyBaseTypeBatchAsync` into `BaseTypeEditEngine`; the Step 5
  probe 2 already shows this cluster moves cleanly (3 production sites 614, 1490, 1494 and 14 sites in `MemberRefactoringTests`).
- Done when: as Step 6; `DeclarationModifierEngine` declares only the attribute cluster.
- Defaults: as Step 6.
- Effort: S
- Done: 16d373e26 (plain MoveMember, 0 hand sites)

### Step 9 - Prune the constructor and rename the remainder to AttributeEditEngine (Lane B)
- Files: `.../DeclarationEdit/DeclarationModifierEngine.cs` (renamed to `AttributeEditEngine.cs`), `RefactoringStructuralService.cs`,
  `EngineServiceCollectionExtensionsBasic.cs`, `RoslynSentinel.Tests.Support.Basic/TestTools.cs`, `.../TestEngines.cs`,
  `TestFactoryResolveTests.cs`, `MassiveRefactoringTests.cs`, `MemberRefactoringTests.cs`, `AttributeAddMultiListTests.cs`,
  `AttributeReplaceRemoveTests.cs`, `EditPreferenceTests.cs`, `MemberRefactoringMissClassEnumTests.cs`,
  `MemberRefactoringMissTargetTests.cs`, `RoslynSentinel.Engines.Basic/AttributeRemovalResult.cs`, `RoslynSentinel.Engines.Basic/DeclarationBatchItems.cs`
- Depends on: Step 8
- Effect: text-neutral
- Change: (a) the remainder no longer uses `_symbolNavigationEngine`: delete the field with `Member`, rewrite the constructor to
  `(IWorkspaceManager workspaceManager)` with `ReplaceSnippet` (`ChangeSignature` is not used: it refuses to remove a parameter
  that the body still uses); in the same commit change the `TestEngines.cs:129-130` factory to `AttributeEditEngine(IWorkspaceManager)`
  and update every caller of `TestEngines.DeclarationModifierEngine(...)`: `TestFactoryResolveTests.cs:322-329`, `:421`, `:449` (these
  are compile errors once the signature changes) and `MassiveRefactoringTests.cs:60`; the test
  `DeclarationModifierEngine_ManagerAndNavigation` (`TestFactoryResolveTests.cs:322-330`) asserts `Holds(engine, navigation)` and its body
  is edited to assert the manager only (the one assertion edit in the plan: the asserted dependency no longer exists) and the test
  method itself is renamed to `AttributeEditEngine_Manager` with `RenameSymbol` (names the factory it tests). (b) `RenameSymbol`
  the class `DeclarationModifierEngine` to `AttributeEditEngine`, `RenameSymbol` the factory method `TestEngines.DeclarationModifierEngine` to
  `AttributeEditEngine` (it is not renamed with the type), rename the lowercase field `_declarationModifierEngine` (in
  `RefactoringStructuralService` and four test files) and the matching constructor and factory parameter names in `TestTools.cs`, `MoveFile` the
  file to `AttributeEditEngine.cs`, and fix the doc comments in `AttributeRemovalResult.cs:10` and `DeclarationBatchItems.cs:5`.
- Done when: `Build` 0 errors; Gate B green; a case-insensitive `Search(mode: text, query: "declarationModifierEngine")` over `*.cs` and
  `docs/known-*.txt` finds nothing; `Tests.Ratchets` green.
- Defaults: if `RenameSymbol` leaves strings or comments behind, fix them with `ReplaceSnippet`; the only test edits in Lane B beyond
  receivers and call sites are names and the one assertion above.
- Effort: M
- Done: 9dcdc4efd (RenameSymbol also renamed the file; also renamed `_modifierEngine` in EditPreferenceTests and deleted two dead `CreateModifierEngine` helpers; post-split lines: AttributeEditEngine 445, EnumMemberEditEngine 278, ModifierEditEngine 260, BaseTypeEditEngine 249, RefactoringStructuralService 1580)

### Step 10 - Move IntroduceParameterObject into ParameterObjectEngine (Lane C)
- Files: `RoslynSentinel.Engines.Advanced/ParameterObjectEngine.cs` (new), `RoslynSentinel.Engines.Advanced/AdvancedStructuralEngine.cs`,
  `RoslynSentinel.Engines.Advanced/EngineServiceCollectionExtensionsAdvanced.cs`, `RoslynSentinel.Services.Advanced/Refactoring/AdvancedRefactoringService.cs`,
  `RoslynSentinel.Tools.Advanced/AdvancedRefactoringTools.cs`, `RoslynSentinel.Tests.Support.Advanced/TestEnginesAdvanced.cs`,
  `AdvancedStructuralFormatCharacterizationTests.cs`, `AdvancedToolsTests.cs`, `BugFixTests.cs`, `FinalRegressionTests.cs` (all in
  `RoslynSentinel.Tests.Engines.Advanced`), `docs/known-symbol-picks.txt`, `RoslynSentinel.Tests.Ratchets/NewlineLiteralRatchetTests.cs`,
  `docs/known-services-namespace-users.txt`, `docs/known-build-warnings.Solution.txt`
- Depends on: Step 1
- Effect: text-neutral
- Change: (a) shell `public class ParameterObjectEngine` (namespace `RoslynSentinel.Engines.Advanced`, file next to
  `AdvancedStructuralEngine.cs`) with field `_workspaceManager` and constructor `(IWorkspaceManager workspaceManager)`; DI line next
  to `EngineServiceCollectionExtensionsAdvanced.cs:30`; add a parameter and field `_parameterObjectEngine` to
  `AdvancedRefactoringService` and thread it through `AdvancedRefactoringTools` (:35 constructor, `new AdvancedRefactoringService(...)`
  at :40); add `TestEnginesAdvanced.ParameterObjectEngine(IWorkspaceManager)` (new, next to :51). (b) in each test class add a receiver of
  the new type (a field next to `_engine` at `AdvancedStructuralFormatCharacterizationTests.cs:39`; `AdvancedToolsTests` and
  `FinalRegressionTests` use inline factory-call receivers, which are not candidates, so give each a field or retarget their sites
  with `callSiteFixups` keyed `"<path>:<line>"` with `TestEnginesAdvanced.ParameterObjectEngine(<same wm variable>)` as the value, fully qualified as
  `RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced` where the existing sites are)
  so `MoveMember` retargets; the shell is added in its own compile-green write first, with the `using` directives the moved block
  needs added after the move as `Build` reports them; then `MoveMember` `memberNames: [IntroduceParameterObjectAsync, RewriteMethodForParameterObject,
  NamespaceNeedsUsing, RequireSyntaxRoot, ParamToPropertyRewriter]` from `StructuralRefactoringEngine` to `ParameterObjectEngine`, first
  `dryRun: true, unresolvedSites: refuse`, then apply; resolve the remaining sites with `callSiteFixups` per file (Decision Q5 probe 3:
  the 38 test sites in four files are the ones reported). The `RequireSyntaxRoot` test call becomes `ParameterObjectEngine.RequireSyntaxRoot`.
  If `MoveMember` refuses the nested private class, move the other four, copy `ParamToPropertyRewriter` verbatim into the new class with
  `Member`, and delete the original. (c) keyed files: re-key `known-symbol-picks.txt:7` and `NewlineLiteralRatchetTests.cs:34` to
  `RoslynSentinel.Engines.Advanced/ParameterObjectEngine.cs::IntroduceParameterObjectAsync`; add the new file's line to
  `known-services-namespace-users.txt` (Decision Q12); run `scripts/build.ps1 -Flavor Solution -UpdateBaseline` for the moved CS8602 entry.
- Done when: `Build` 0 errors; Gate C green with all 31 characterization tests; `Tests.Ratchets` green; `GetFileOutline` shows
  `StructuralRefactoringEngine` without the five members; the TODO that sat at :1522 is present in `ParameterObjectEngine.cs`; the warnings
  file differs from the Step 1 copy only by the date header and the moved or renamed keys.
- Defaults: `RequireSyntaxRoot` stays `public static` (the test uses it); `ParamToPropertyRewriter` stays a private nested class; behaviour
  TODOs (interface cascade, symbol-based matching) are not touched; unresolved test sites are fixed with `callSiteFixups` or by hand and counted.
- Effort: M
- Done: 8b880e640 (5 hand-fixed sites: temporary old-type fields in AdvancedToolsTests and FinalRegressionTests retargeted by MoveMember, then removed; TODO now in ParameterObjectEngine.cs; CS8602 baseline entry stayed in the old file, line :2573 -> :2015; regenerated warnings baseline also picked up older Tests.Server CS0618 line drift incl. one added entry at ToolResponseRouteTests.cs:338 not caused by this plan)

### Step 11 - Decompose IntroduceParameterObjectAsync, resolution phases (Lane C)
- Files: `RoslynSentinel.Engines.Advanced/ParameterObjectEngine.cs`, `RoslynSentinel.Tests.Ratchets/NewlineLiteralRatchetTests.cs`, `docs/known-symbol-picks.txt`
- Depends on: Step 10
- Effect: text-neutral
- Change: extract the phases before document editing into private methods with named record types (new, same file, for example
  `ParameterObjectTarget`, `ParameterObjectPlan`, `ParameterObjectImplementer`): load 1350; method resolution 1356-1442 (the static local
  functions at 1362-1388 become private static methods); grouping 1444-1479; contract resolution 1482-1535; type-parameter refusal 1537-1561;
  record creation 1565-1577; implementer discovery 1582-1621. The tuples `implementers`, `editable` and the `(contractSymbol, target,
  targetDocument)` deconstruction become named records; `MethodFamilyKey` and `ImplementedInterfaceMembers` become private static methods of
  the class used by both phases. The hand-built line ending (`SyntaxFactory.EndOfLine`, now in the load phase) and the `methodMatches[0]` pick
  (now in method resolution) move into new members, so both ratchet keys change: re-key `NewlineLiteralRatchetTests.cs` and
  `known-symbol-picks.txt` to the new member names in the same commit with the same counts.
- Done when: `Build` 0 errors; Gate C green (31 characterization tests, many `ByteExact`); `Tests.Ratchets` green; no method over 120 lines
  other than the edit phase still inline (Step 12).
- Defaults: a phase that cannot be extracted without reordering stays inline with a `// TODO:` and is reported; a ratchet count that changes
  (not just the key) is a RESCOPE because behaviour moved. Keep the receiver-suffix name (`...matches`) on the variable that holds the
  first-match pick, because the symbol-pick ratchet counts by that suffix; `Describe`, `UsesTypeParameter` and `Capitalize` are further
  static local functions that move with the phase that uses them.
- Effort: M
- Done: 60bd8488c (8 named records; ratchet keys re-keyed to LoadDocumentAsync and ResolveMethodAsync, counts unchanged)

### Step 12 - Decompose IntroduceParameterObjectAsync, edit and assemble phases (Lane C)
- Files: `RoslynSentinel.Engines.Advanced/ParameterObjectEngine.cs`
- Depends on: Step 11
- Effect: text-neutral
- Change: turn the local function `EditDocumentAsync` (1630-1685, about 13 captured variables) into a private method taking a named context
  record (new, for example `ParameterObjectEditContext`); the local function `ChangeKey` (closing over `document` and `filePath`) becomes a
  private static method taking those as parameters or a context member; extract grouping by document (1623) and the final assembly
  (1687-1723); `IntroduceParameterObjectAsync` becomes an orchestrator of about 60 lines.
- Done when: as Step 11, and no method in `ParameterObjectEngine.cs` is over 120 lines; ratchet keys unchanged unless a literal or pick moved into a new
  member, in which case re-key in the same commit.
- Defaults: as Step 11.
- Effort: M
- Done: b82254e5e (IntroduceParameterObjectAsync 53 lines, longest method 70 lines; keys unchanged)

### Step 13 - Rename AdvancedStructuralEngine.cs to StructuralRefactoringEngine.cs (Lane C)
- Files: `RoslynSentinel.Engines.Advanced/AdvancedStructuralEngine.cs` (renamed), `docs/known-services-namespace-users.txt`, `docs/known-symbol-picks.txt`,
  `RoslynSentinel.Tests.Ratchets/NewlineLiteralRatchetTests.cs`, `docs/known-build-warnings.Solution.txt`
- Depends on: Step 12
- Effect: text-neutral
- Change: `MoveFile` to `StructuralRefactoringEngine.cs` (same folder); re-key every entry that names `AdvancedStructuralEngine.cs` (the keyed lines in
  Grounding: `known-services-namespace-users.txt:27`, `known-symbol-picks.txt:3-6`, `NewlineLiteralRatchetTests.cs:33,35,36`); regenerate the warnings
  baseline with `scripts/build.ps1 -Flavor Solution -UpdateBaseline`. The test class `AdvancedStructuralEngineTests` and the `_advancedStructuralEngine`
  fields keep their names.
- Done when: `Build` 0 errors; `Tests.Ratchets` green; `Search(mode: text, query: "AdvancedStructuralEngine.cs")` over `*.cs` and `docs/known-*.txt` finds nothing;
  the warnings file differs from the Step 1 copy only by the date header and renamed or moved keys.
- Defaults: a ratchet count that changes (not just the key) is a RESCOPE.
- Effort: S
- Done: b9055937b (8 keys re-keyed, counts unchanged; no AdvancedStructuralEngine.cs reference left)

### Step 14 - Final verification and close-out
- Files: `docs/current/findings/finding_class_split_candidates_from_code_metrics.md`, `docs/current/plans/plan_central_engine_throw_and_lookup_helpers.md` (one-line note),
  `docs/current/plans/plan_navigation_typed_facts.md` (one-line note, Decision Q16), `docs/generated/todo_markers.md`, this plan, `docs/current/TODO.md`
- Depends on: Steps 2-13
- Effect: text-neutral
- Change: run `Build`; Gate A, Gate B, Gate C, Ratchets and `Tests.ModelEval` `FullyQualifiedName~Test_Literals_AreDeclared` once each; compare the warnings file with the
  Step 1 copy; `Search(mode: text, query: "NotImplementedException")` over the new files finds none; `Git(status)` shows only plan files. Update the finding: items A, B, C
  done with what the pilot learned (shell class before `MoveMember`, receiver fields before the move for automatic retarget, `ChangeSignature` refusing to remove a used
  parameter, the constructor ripple of Item B, post-split line counts of the touched files) and corrected estimates for the not-yet-planned candidates; add to
  `plan_central_engine_throw_and_lookup_helpers.md` a one-line note that IPO moved to `ParameterObjectEngine` and the file was renamed, and to
  `plan_navigation_typed_facts.md` a one-line note that Lane A landed (one shared `UnresolvedAsync` in `ConstructionReplacer`, phase-extracted
  `PlanAsync` methods, shifted line numbers); regenerate
  `docs/generated/todo_markers.md` with `scripts/Get-TodoMarkers.ps1` (its TODO line numbers shift); add a TODO.md line for the owner re-export (Step 15).
- Done when: all of the above pass and are recorded in the plan; the plan Status is IMPLEMENTED except for Step 15.
- Defaults: a gate red that was green at Step 1 is a new failure and blocks closing; a red from the baseline list is reported.
- Effort: S
- Done: final commit of this run (Build 0 errors, 75 warnings; Gates A, B, C and Ratchets at the Step 1 counts; Test_Literals_AreDeclared still the only red; warnings file differs from the Step 1 copy by the date header, shifted CS0618 lines, the one pre-existing added entry above and the moved CS8602 key; NotImplementedException none in the new files; finding, two plan notes and todo_markers updated; INBOX gap line added)

### Step 15 - Owner metrics re-export (out-of-run)
- Files: none (the owner exports `RoslynSentinel-ScratchDir/CodeMetrics/<date>.csv` from Visual Studio)
- Depends on: Step 14
- Effect: measurement only
- Change: compare the rows for `InvocationReplacer.PlanAsync`, `ConstructionReplacer.PlanAsync`/`GetSkipReason`, `AttributeEditEngine`, `EnumMemberEditEngine`,
  `ModifierEditEngine`, `BaseTypeEditEngine`, `RefactoringStructuralService`, `StructuralRefactoringEngine`, `ParameterObjectEngine` with `2026-12-18.csv`. Outcome
  classes: improved (hot-method CC and class coupling both down), partly improved (CC down, class coupling not), unchanged or worse (record why in the finding; the
  estimate for that kind of split is revised down), unmeasurable (export unavailable). `RefactoringStructuralService` coupling is expected to rise (+3 engine types,
  Decision Q13). No threshold gates the plan (Decision Q1).
- Done when: the finding records the deltas.
- Defaults: none; out-of-run, the run does not wait for it.
- Effort: S

## Test table

No new tests: every step is a verbatim move or a behaviour-neutral extraction, and the existing suites pin the behaviour (Decision Q8, Q14). Each row is a gate with the
layer that owns it; asserts are the existing structured and byte-exact ones; pass criterion: green, or red only if listed red in Step 1.

| Gate (class) | Layer | Covers | Fixture | Steps | Pin strength |
| --- | --- | --- | --- | --- | --- |
| `SemanticFindReplaceConstructionTests`, `SemanticReplaceUnresolvedIdTests`, `MemberRemoveSetTests` (`Tests.Tools.Basic`) | tool | replaceConstruction and replaceInvocation plans, skip reasons, unresolved-id text, shared-method removal route | `SeedInMemoryAsync` in-memory workspace | 2-4 | structured, one line-ending text check |
| `ReplacerDuplicateIdTests`, `InvocationReplacerExtensionTests` (`Tests.Engines.Basic`) | engine | direct `PlanAsync` calls | in-memory | 2-4 | structured |
| `UndoChangeConcurrentEditTests` (`Tests.Services.Basic`) | service | replaceConstruction through undo | in-memory | 2-4 | structured |
| `MemberRefactoringTests`, `AttributeAddMultiListTests`, `AttributeReplaceRemoveTests` (`Tests.Engines.Basic`) | engine | enum, modifier, attribute, base-type edits | `GetRequiredService<>()` on a test provider, `FakeWorkspaceManager` | 5-9 | `Is.EqualTo` and `Does.Contain`, no byte-exact |
| `EditPreferenceTests` (`Tests.Resolution`) | engine | attribute and modifier edit preferences | `TestTools.Create<>` | 5-9 | structured |
| `MemberRefactoringMissClassEnumTests`, `MemberRefactoringMissTargetTests`, `TestFactoryResolveTests`, `ModifyAttributeBatchTests`, `ModifyBaseTypeBatchTests`, `ModifyModifierBatchTests`, `MemberRemoveTests`, `MemberAddReplaceViewTests`, `DeclarationToolTests`, `CompactResultDefaultTests` (`Tests.Tools.Basic`) | tool | not-found hints, factory resolution, the tool routes that reach the 14 retargeted call sites | `TestTools.Create<>`, in-memory | 5-9 | structured; `TestFactoryResolveTests` pins factory names (renamed in Step 9) |
| `DeclarationModifierTests`, `MemberOutcomeFollowsCauseTests` (`Tests.Tools.Basic`) | tool | `ModifyEnum`, `AddModifier`, `RemoveModifier` and the enum hint route through the tools whose call sites Steps 6-7 retarget | `TestTools.Create<>`, in-memory | 6-9 | structured |
| `IntroduceInlineTests`, `ToolsAdvancedFileMissTests`, `AmbiguousNameTargetToolTests`, `TestFactoryResolveAdvancedTests` (`Tests.Tools.Advanced`) | tool | the `IntroduceParameterObject` tool route through `AdvancedRefactoringService` and the DI wiring | tool test factories | 10-14 | structured |
| `McpToolsetControlTests` (`Tests.Server`) | server | `OnDemandClasses_AreConstructibleFromTheLeanContainer` catches a missing DI registration | lean container | 5-14 | constructibility |
| `AdvancedStructuralFormatCharacterizationTests` (31), `AdvancedToolsTests`, `BugFixTests` (`Bug55_78BatchRegressionTests`), `FinalRegressionTests`, `MassiveRefactoringTests` (`Tests.Engines.Advanced`) | engine | `IntroduceParameterObject` output, many `ByteExact`; `RequireSyntaxRoot_...` test `IntroduceParameterObject_NullSyntaxRoot_ErrorNamesThePath` | `TestEnginesAdvanced` factories | 5-14 | strongest: byte-exact |
| `NewlineLiteralRatchetTests`, `FirstMatchRatchetTests`, `LayeringRatchetTests` (`Tests.Ratchets`) | ratchet | newline-literal counts and first-match picks keyed by file and member; Services namespace users | none | 6-14 | counts and keyed lists |

Out-of-process work: `scripts/build.ps1 -Flavor Solution -UpdateBaseline` (Steps 10 and 13), needed because the line-keyed CS8602 entry moves and is
only rewritten by that script (it is the generator, checklist item 15). The three other keyed files are existing hand-kept lists that tests enforce when stale; this plan only
edits their keys (checklist item 15: they have no generator, and replacing them is outside the pilot).

Measurement: Step 15 (owner re-export, no gate); baseline `2026-12-18.csv`.

## Out of scope

All other candidates in the finding; the `InlineMethod` split; `RefactoringStructuralService` (#19); `ThreadSafetyEngine` and the Analysis project lift of the regrouping
proposal; the two unfixed IPO behaviour items (interface cascade, symbol-based `ParamToPropertyRewriter`); splitting `StructuralRefactoringEngine` further (it stays about
2040 lines, over the 1500 limit, but smaller than before); `NullForgivingRemover` and `SemanticReplaceEngine`.

## Risks and open decisions

- **Baseline (Step 1), recorded 2026-12-18 at `b9ec8abf1`** (source identical to `51bf8294f`..`6b16b86ad` of the PWM follow-up run; `Build` 0 errors, 75 warnings; every run `suite: fast`, one at a time):
  Gate A: `Tests.Tools.Basic` 62/62, `Tests.Engines.Basic` 14/14, `Tests.Services.Basic` 10/10. Gate B: `Tests.Engines.Basic` 258/258, `Tests.Resolution` 5/5,
  `Tests.Tools.Basic` 288/288, `Tests.Server` McpToolsetControlTests 66/66, `Tests.Engines.Advanced` MassiveRefactoring inside the Gate C run (75/75).
  Gate C: `Tests.Engines.Advanced` 75/75 (characterization, AdvancedToolsTests, Bug55_78, FinalRegression, MassiveRefactoring), `Tests.Tools.Advanced` 53/53, `Tests.Server` 66/66.
  Ratchets: `Tests.Ratchets` 125 passed, 1 skipped. **Pre-existing red:** `Test_Literals_AreDeclared` (`Tests.ModelEval`), offender
  `RoslynSentinel.Tests.Server/ToolEnvelopeReturnRatchetTests.cs:20` (`ROSLYNSENTINEL_UPDATE_TOOL_ENVELOPE_BASELINE` undeclared); INBOX line added; not fixed here.
  Warnings baseline copy: `RoslynSentinel-ScratchDir/known-build-warnings.Solution.step1.txt`.
- The real `MoveMember` into a shell class was not dry-runnable (Decision Q5); the probes on existing target classes showed the retarget, nested-class and `fieldMap`
  behaviour. A refusal at Step 6 or Step 10 is a RESCOPE with the dry-run output attached.
- Item B shifts coupling to `RefactoringStructuralService` (+3 engine types, Decision Q13); the owner re-export will show it.
- `TestTools.cs`, the DI file and `TestFactoryResolveTests` change in Steps 5 and 9, so Lane B is sequential.
- Decisions Q6-Q9, Q11, Q14-Q16 are the assistant's, reported; Q10, Q12 and Q13 are owner-accepted.
- Lane A and `plan_navigation_typed_facts` Step 5b edit the same two files (Decision Q16): Lane A first.

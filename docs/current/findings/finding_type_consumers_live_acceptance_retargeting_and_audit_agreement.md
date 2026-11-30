# Finding: TypeConsumers live acceptance - walker dropped every cross-project use (fixed), audit agreement EXPLAINED

**Status:** FIXED 2026-11-30 (ddabfa65). The live-only walker bug is fixed; after the fix the audit comparison is EXPLAINED with 0 unexplained DANGEROUS rows.

## Context
Step 19 of `plan_type_consumers_tool`: `TypeConsumers(RoslynSentinel.Common, includeTests: false, treatAsTestProjects: [Tests.Support.Basic, Tests.Support.Advanced])` on the live 27-project solution, compared with the manual audit `common_dto_placement_audit.md` (scratch root, HEAD `25b00292`). First call ran on server build `e4eec039`, the rerun on `ddabfa65`. Result files: scratch `plan_design_type_consumers\accept\` (`audit_diff.csv`, `summary.md`, `tool_only_types.txt`).

## What is broken
First live call (before the fix): 555 types, 372 `Stays` and 183 `Unused`, `externalConsumers` and `testConsumers` empty on every row, including `ToolErrorDetail`, `ResultStatus`, `PersistentWorkspaceManager`. The 4-project unit fixtures were green throughout.

## Root cause
`TypeUseWalker.Walk.AddNamed` kept a use only when `SymbolEqualityComparer.Default.Equals(definition.ContainingAssembly, _declaringAssembly)`. In a live MSBuild workspace each consumer binds Common through a retargeting assembly symbol, never symbol-equal to the declaring compilation's source assembly. Confirmed with a scratch `MSBuildWorkspace` program on the real solution: for Engines.Basic, Tools.Basic, AgentLoop, Git and Server.Advanced the type seen from the consumer has `asmClass=NonSourceAssemblySymbol`, `refEq=False`, `symEq=False`, `nameEq=True`, while the consumer's references held the same `Compilation` instance as Common's. The unit fixtures give every project the same reference set, so no retargeting occurs there.

Fix (`ddabfa65`): compare `ContainingAssembly?.Name` ordinally. Regression test `Analyze_ConsumerBindsDeclaringProjectThroughRetargetingAssembly_StillCountsAsConsumer` gives Common two extra metadata references and asserts first, as a guard, that the consumer's `ContainingAssembly` is not symbol-equal to Common's.

## After the fix (server `ddabfa65`)
- Timing: cold 44.5 s, warm 20.0 s (under the 90 s keep-D6 threshold). Cold was called with `kinds: [enum]`, warm with five kinds; planning covers all kinds either way (unverified).
- 555 types: 231 Moves, 316 Stays, 6 Unused, 2 TestOnly. The four hand-checked `SuggestTypePlacement` sets match (Engines.Basic; Engines.Basic; Tools.Basic; Git).
- Audit comparison (adjudicated by reading code): 311 of 315 audit rows matched by name; the 4 missing are nested types folded into their container (`TypeUseWalker.KeyOf`), 1.3 percent, so not UNINFORMATIVE. AGREE 262 (includes the 4 DELETE rows as Unused and the 1 TEST-ONLY row as TestOnly), GIT-POLICY 7 (3 Moves [Git]: `GitAction`, `GitResetMode`, `GitStageScope`; 4 Stay for a cause read from code, for example `AgentLoop/SubAgentEvalResult.cs:60` uses `ResultStatus` and AgentLoop cannot see Git), DANGEROUS-CANDIDATE 34 (all explained), TOOL-PINS-MORE 8 (all explained), TOOL-DIFFERENT 0. First slice: 10 of 10 reproduced with the same targets. Reproduced-rate 125 of 133 audit Moves rows, 94.0 percent (threshold 70).
- The 34 candidates are explained by audit file-token cells (the other types in that file move together) and by audit lexical false positives (`SearchMode` is an enum member at `ToolOptionAttribute.cs:53`, `SymbolKindFilter` a const at `ToolParams.cs:102`).
- The 8 TOOL-PINS-MORE rows all come from a doc `cref` counted as a use (deliberate: `TypeUseWalker.Collect` walks with `descendIntoTrivia: true`, plan lines 450-456). Over-pinning is the safe direction; a cref can also widen a candidate beyond what real code needs (`ErrorPolicyClassifier` gets Engines.Basic partly from the cref at `ToolException.cs:253`).
- Mechanical check (b) flagged 1 row, `SourceTransformResult` (tool: Moves [Tools.Experimental]; audit lists Tools.Advanced as a consumer, which cannot see Tools.Experimental). Adjudicated as an audit false positive: Tools.Advanced has the name only inside a raw string (`GenerationTools.cs:312`); the real users are in `Tools.Experimental/CodeTransformTools.cs`. The plan calls (b) fully mechanical; this one needed adjudication.

## Why it matters
A live-only identity bug passed every in-memory test and would have produced a plausible but wrong answer ("everything stays") on the real solution. Acceptance on the real solution is what caught it.

## Recommendation
Decided: fix and test as committed. Open: Step 20 (compile check of the 10-type first slice in a scratch worktree). Optional: a cref-free pin report so a cref-only pin can be told apart from a code pin (not designed).

## Out of scope
Reflection, DI and by-name uses (not checked by the tool). Under-detected Moves (consumers that both the audit and the walker missed). The working tree has newer Common commits than the audit baseline (`def220c5`).

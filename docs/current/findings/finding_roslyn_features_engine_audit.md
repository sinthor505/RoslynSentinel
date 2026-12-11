# Finding: Engine operations versus Roslyn Features code: call, copy or keep audit

<!-- Intentional heading deviation (plan D16): this doc keeps the finding template's headings but fills them with audit content. "What is broken" holds the audit rows (one sub-heading per plan step), "Root cause" holds the Roslyn catalogue at the pin and the 2026-08 name map, "Why it matters" holds the ranking and the VS Code prior art. -->

**Status:** OPEN 2026-12-11. Audit in progress (plan_roslyn_features_engine_audit).

## Context

Sources:
- Plan: `docs/current/plans/plan_roslyn_features_engine_audit.md` (decisions D1-D16 there).
- Prior attempt: `docs/current/findings/closed/finding_roslyn_duplication_audit.md` (2026-08, 17 tools, most classed "Duplicate (unavoidable)"; its premise that Features services are reachable only through an editor MEF host was never probed for the provider route).
- INBOX line dated 2026-12-10 23:00: "audit per engine whether to call, copy (MIT) or keep".
- D8 probe summary (plan D8): the public-API call route works headless. Features refactoring providers (81) and code fix providers (169) composed through `MefHostServices.DefaultAssemblies`; plain actions (InlineTemporary, IntroduceVariable, ExtractMethod, MoveTypeToFile, InlineMethod, EncapsulateField, UseExpressionBody, ConvertToRecord) and code fixes (CS0246 add using, CS0535 implement interface) gave 0 compile errors; dialog actions (`CodeActionWithOptions`: ChangeSignature, ExtractInterface) need a reflected options object, which worked (this overturns the 2026-09 ChangeSignature "internal API" verdict); 121 IDE analyzers ran through `CompilationWithAnalyzers`. Probe output: `<scratch root>\plan_design_roslyn_features_engine_audit\probe_output_2026-12-11.txt`.

Roslyn pin (plan D7): commit `1324e1d34a0490454837a22370e75bbaeecffb87` (`release/insiders`, 2026-10-02), the commit of NuGet `Microsoft.CodeAnalysis.*` 5.12.0. Audit rows cite paths relative to the pin snapshot `src` folder: `C:\Users\Administrator\source\repos\RoslynSentinel-ScratchDir\roslyn_pin_1324e1d3\src` (extracted from `git archive 1324e1d3 src/Features src/Analyzers src/Workspaces src/LanguageServer src/CodeStyle`, 6256 `.cs` files), never the clone's HEAD.

RoslynSentinel commit: `67afdf11f879acd3ccad4d433b5cd5c05a7132d6` (short `67afdf11`, "List InterfaceCoverageResult as success-only"), the HEAD at the start of Step 1a. Rows cite `Class.Method` and file path, no line numbers (D14). Caveat: the operation inventory below was read from the working tree, and a peer session has `RoslynSentinel.Engines.Basic/SignatureEditEngine.cs` (and `ChangeSignatureHierarchy.cs`, `ChangeSignatureMessages.cs`) modified and uncommitted; the SignatureEditEngine operation list may differ from `67afdf11`, re-check it in Step 2.

### Legend (D11 verbatim)

Row schema and vocabulary: one Markdown table per audit slice with columns `# | Engine.Operation | Roslyn counterpart (type; path at pin) | Route | Gain | Loss | Effort | Confidence | Notes`. Route is one of `call-public` (a plain `CodeAction` / `CodeFixProvider` action through public API, or a public Workspaces API such as `Simplifier`, `Formatter`, `ImportAdder`, `SyntaxGenerator`, `Renamer`, `SymbolFinder`, or an IDE analyzer run through `CompilationWithAnalyzers`; discovering and instantiating an internal exported or `[DiagnosticAnalyzer]` type through its parameterless constructor is host discovery, as MEF does, and stays `call-public`; the follow-up adapter still covers that discovery with the version-pinned test of D3, see Step 11), `call-reflection` (a `CodeActionWithOptions` with reflected options, or an internal service, member or operation reached by reflection, D3), `copy` (MIT source copy, D4), `keep` (a counterpart exists but ours stays: it covers more, or the switch loses something that matters), `none` (no Roslyn counterpart). Gain is `H` (fixes a known defect, finding or refused case), `M` (better output: trivia, simplification, more input shapes) or `L` (parity only), followed by a few words. Effort is S/M/L (`plan-writer` 3a) for the switch, assuming the shared host adapter (Step 11) exists. Confidence is `source-read` or `probed`.

### Operation inventory

Operation = a `public` method (instance, static or extension) declared on the class or its partial parts; overloads share one row; properties, nested types and non-public methods are excluded (D16); operation names below drop the `Async` suffix. Counts were made by a text scan of public declarations checked against `GetFileOutline`; a public method with an unusual wrapped declaration could be missed, so slices re-verify with `GetFileOutline` when they read a class. `Services.Basic` and `Services.Core` contain no `*Engine` class; `Engines.Core` holds only `CompilationWarmupEngine`; no `*Engine` class exists outside the listed projects. Note: the plan's size estimate (about 226 Basic and 243 Advanced public methods, regex counts) counted overloads and helper methods separately; D16 counts give the lower totals here.

Totals: 64 classes, 450 operations (Engines.Basic 27 classes / 205 ops, Engines.Advanced 32 / 206, Engines.Core 1 / 1, Common 3 / 15, Git 1 / 23). Paths are relative to the project folder (`RoslynSentinel.<Project>/`). "Lines" is the file's line count at the time of reading.

#### RoslynSentinel.Engines.Basic (27 classes, 205 operations)

| Class | File (lines) | Ops | Operation names |
|---|---|---|---|
| BasicRefactoringEngine | BasicRefactoringEngine.cs (2069) | 23 | FormatDocument, MoveTypeToFile, MoveAllTypesToFiles, MoveAllTypesToFilesInProject, MoveAllTypesToFilesInSolution, ExtractInterface, RenameSymbol, ConvertIndexerToMethod, ExtractConstant, ExtractLocalVariable, AnalyzeControlFlow, AnalyzeDataFlow, AddUsingDirective, RemoveUsingDirective, GetUsingDirectives, AddSummaryComment, AddSummaryCommentCore, RemoveSummaryComment, GetSummaryComment, WrapInTryCatch(x2), WrapInRegion(x2), UpdateXmlDocsFromSignature, FormatDocumentPreview |
| BuildEngine | BuildEngine.cs (413) | 3 | RunQuickBuild, ParseDiagnostics, RunFullBuild |
| ChangeNamespaceEngine (static) | ChangeNamespaceEngine.cs (381) | 2 | Plan(x2), DeclaredNamespaces |
| DeclarationModifierEngine | DeclarationModifierEngine.cs (1128) | 14 | ModifyEnum, AddEnumMember, RemoveEnumMember, ReplaceEnumMember, ApplyModifierBatch, ApplyAttributeBatch, AddModifier, RemoveModifier, AddAttribute, ReplaceAttribute, RemoveAttribute, AddBaseType, RemoveBaseType, ApplyBaseTypeBatch |
| DiagnosticEngine | DiagnosticEngine.cs (207) | 3 | GetFileDiagnostics, GetProjectDiagnostics, GetSolutionDiagnostics |
| DiscoveryEngine | DiscoveryEngine.cs (981) | 9 | FindAllThrowSites, FindObjectCreationSites, GetPublicApiSurface, FindBestInsertionPoint, FindTodoFixmeComments, PreviewRenameImpact, FindAttributeUsages, FindMethodsByReturnType, FindTypesByAttribute |
| DocTrailerEngine (static) | DocTrailerEngine.cs (1060) | 4 | ScanTrailers, ValidateId, TryFindDocPaths, CloseDoc |
| ForwarderRetargetEngine | ForwarderRetargetEngine.cs (271) | 1 | Retarget |
| InventoryEngine | InventoryEngine.cs (92) | 2 | GetCodeInventory, GetCodeInventoryAsync2 |
| MemberEditEngine | MemberEditEngine.cs (1442) | 16 | InsertMemberAfter, InsertMemberBefore, AddField, SortMembers, AddProperty, ReplaceMember, RequireContainerMatch, ReplaceMemberWithAdditions, AddMembers, AddTopLevelType, RemoveMember, RequireRemovalTarget, IsTypeRemovalTarget, IsLocalFunctionRemovalTarget, IsDeclarationStillPresent, ConvertMethodToProperty |
| MemberExtractionEngine | MemberExtractionEngine.cs (605) | 1 | Extract |
| MemberMoveEngine | MemberMoveEngine.cs (2309) | 3 | MoveMember (virtual), PreviewInstanceMoveCallSites, AddInstanceMoveStructuralEdits (static) |
| MsToolAugmentEngine | MsToolAugmentEngine.cs (1937) | 11 | EncapsulateFieldSafe, AnalyzeSwitchForPatternConversion, ConvertSwitchToPatternSafe, ConvertStringFormatToInterpolatedSmart, SortAndDeduplicateUsings, FormatDocumentSafe, AnalyzeForeachForLinqConversion, PreviewAddMissingUsings, ExtractConstantSafe, GenerateToStringSafe, ExtractMethodSafe |
| NamedArgumentsEngine | NamedArgumentsEngine.cs (502) | 2 | Convert, Rewrite |
| SolutionStructureEngine | ProjectStructureEngine.cs (1891) | 17 | FixMismatchedNamespaces, PreviewMoveFileToNamespaceFolder, FindStructuralSmells, GetPublicApiSurface, DetectBreakingChanges, ConvertToBackgroundService, FindCircularDependencies, DetectLayerViolations, FindCircularTypeReferences, FindNamespacePathMismatches, GetProjectDependencies, FindUnusedReferences, CheckPackageInconsistency, CheckConsistency, GetProjectFrameworkSummary, CreateProject, SplitProjectByFolder |
| SemanticRefactoringEngine | SemanticRefactoringEngine.cs (385) | 3 | InlineVariable, ConvertPropertyToMethods, WrapInUsing(x2) |
| SemanticReplaceEngine | SemanticReplaceEngine.cs (1547) | 9 | DescribeDeclaration (static), ValidateNewName (static), InvertBooleanAndRename, ReplaceConstruction, ReplaceInvocation, RemoveNullForgiving, ResolveBoolMember(x2), CollectSites, PlanInvertBoolean |
| SignatureEditEngine | SignatureEditEngine.cs (2435; dirty in working tree) | 12 | AddConstructorParameter, AddConstructorParameterWithCallSites, RemoveConstructorParameter, GetConstructorParameters, GetMethodParameters, AddMethodParameter, RemoveMethodParameter, ChangeAccessibility, AddRemoveParams, GetChangeSignatureTargetShape, ResolveChangeSignatureTarget, ChangeSignature |
| StaticConversionEngine | StaticConversionEngine.cs (186) | 2 | ConvertMembersToStatic, MakeMethodStatic |
| StructuralRefinementEngine | StructuralRefinementEngine.cs (470) | 2 | SyncTypeAndFilename, SafeDeleteSymbol(x3) |
| SymbolNavigationEngine | SymbolNavigationEngine.cs (3009) | 29 | LocateSymbol, GetSymbolInfo, FindAllImplementations, GetTypeMembersDetail, VerifyInterfaceCompleteness, FindExtensionMethods, FindReadonlyFieldCandidates, GetFileUsingContext, GetEnclosingTypeName, GetNamesInScope, ResolveCallGraphMethod, GetCallGraph, GetReverseCallGraph, FindCallers, FindCallersWithTarget, FindImplementationsForMember, TraceVariableLifetime, DescribeNameOnlyCandidates, BuildFindReferencesNextCall, TryGetEnumMemberContainerName, IsEnumContainer, GetContainerMembers, GetMemberSource, PreferImplementableMember, PreferClassMember, GetTypeHierarchy, FindStructuralInterfaceMatches, BuildAmbiguousCandidates, DescribeCandidateLocations |
| SyntaxUpgradeEngine | SyntaxUpgradeEngine.cs (926) | 11 | UpgradeToModernGuards, AddBraces, UpgradePatternMatching, UseNameofExpression, ConvertSwitchToExpression, ConvertSwitchExpressionToStatement, CleanupImplicitSpans, UseFieldBackedProperties, UpgradeToPrimaryConstructor, UpgradeToFileScopedNamespace, UseExceptionExpressions |
| TestCategoryApplyEngine | TestCategoryApplyEngine.cs (174) | 1 | Apply |
| TestCategoryTaggingEngine | TestCategoryTaggingEngine.cs (1007) | 3 | Plan, PlanForSolution (static), FormatAttribute (static) |
| TestRunEngine | TestRunEngine.cs (801) | 12 | Run, ClassifyOutcome, AggregateOutcome, DetectFileLock, BlameHangArguments, ParseHungTestName, ParseFixtureTearDownFailures, PrependTearDownFailures, InvalidFilterDetail, IsInvalidFilterDetail, NoTrxDetail, ParseTrx |
| ThreadSafetyEngine | ThreadSafetyEngine.cs (730) | 6 | MakeMethodThreadSafe, ConvertLockToSemaphoreSlim, FindUnsafeLazyInit, FindCasLoopWithoutBackoff, FindDoubleCheckedLocking, FindCheckThenActOnDictionary |
| TypeConsumersEngine | TypeConsumersEngine.cs (317) | 4 | Analyze, AnalyzeSolution (static), SuggestPlacement, SuggestPlacementForSolution (static) |

#### RoslynSentinel.Engines.Advanced (32 classes, 206 operations)

| Class | File (lines) | Ops | Operation names |
|---|---|---|---|
| AdvancedRefactoringEngine | AdvancedRefactoringEngine.cs (373) | 2 | OptimizeTaskWait, SyncInterfaceToImplementation |
| StructuralRefactoringEngine | AdvancedStructuralEngine.cs (2542) | 21 | ConvertAbstractClassToInterface, ReplaceConstructorWithFactory, ExtractSuperclass, InlineClass, RunMicroRefactoring, InlineField, InlineParameter, ConvertMethodToIndexer, IntroduceField, IntroduceParameter, IntroduceVariable, MoveTypeToOuterScope, ExtractMembersToPartial, ExtractMembersToPartialWithSource, RequireSyntaxRoot (static), IntroduceParameterObject, ConvertExpressionBody, InlineMethod, ConvertTupleToClass, ChangePropertyType, ConvertAnonymousToNamed |
| AntiPatternEngine | AntiPatternEngine.cs (3733) | 33 | DetectAntiPatterns, FindMutablePublicProperties, FindNamingViolations, FindStringMagicValues, FindMissingCancellationTokens, AnalyzeExceptionHandling, FindLongParameterList, FindPrimitiveObsession, FindInconsistentAsyncSuffix, FindMultipleOutParameterMethods, FindValueTypeMutationIntent, FindObsoleteCallers, GetAsyncMigrationProgress, FindLargeTypes, FindLargeMethods, FindDuplicateMethods, FindInterfaceExtractionCandidates, DetectUnreachableCode, GenerateCallTree, GenerateEqualityOverrides, AnalyzeSemaphoreUsage, FindPossibleInfiniteLoops, DetectMismatchedAwait, CheckForEmptyCatchBlocks, CountAsyncVoidMethods, FindLargeSwitchStatements, CheckForRedundantCast, DetectReflectionUsage, FindPossibleDeadlocks, FindUnboundedStaticCollections, FindUnboundedRecursion, FindMisboundOverloadChains, FindMissingGenericConstraints |
| ApiGenerationEngine | ApiGenerationEngine.cs (180) | 2 | GenerateHttpClientForController, AddValidationToPoco |
| AsyncBatchEngine | AsyncBatchEngine.cs (2301; engine class about 1860, rest is DTOs) | 5 | RunBridgeBatch, FindAllBridgeWrapperMethods, RunUpliftBatch, PropagateCancellationTokenBatch, RunUpliftBatchMulti |
| AsyncOptimizationEngine | AsyncOptimizationEngine.cs (3929) | 15 | OptimizeToValueTask, OptimizeIndependentAwaits, GenerateAsyncOverload, ConvertToAsyncBridge, ConvertEventHandlerCallerToAsyncVoid, RewriteObsoleteCallsInAsyncMethod, AddConfigureAwaitFalse, RemoveConfigureAwaitFalse, ConvertToAsyncEnumerable, AddCancellationTokenToMethod, FlagMigrationCandidate, FindMigrationCandidates, FlagCandidatesInProject, PropagateCancellationTokenInMethod, RemoveMigrationCandidates |
| AsyncAnalysisEngine | AsyncSafetyEngine.cs (1744) | 19 | DetectAsyncVoidMethods, FindTaskYieldUsage, FindTaskDelayUsage, FindTaskDelayZeroUsage, FindTaskWhenAllUsage, FindConfigureAwaitMissing, FindBlockingCallsInAsync, FindAsyncInConstructor, FindTaskRunInAsync, FindConcurrentCollectionOpportunities, FindUnsafeLazyInit, DetectValueTaskMisuse, FindAsyncOverSync, FindCancellationTokenNotForwarded, FindUnawaitedFireAndForget, FindSequentialIndependentAwaits, FindAsyncVoidWithoutTryCatch, FindUnawaitedDisposeAsync, FindUnobservedTaskInField |
| CloneDetectionEngine | CloneDetectionEngine.cs (372) | 2 | FindDuplicateBlocksInClass, FindDuplicateBlocksInHierarchy |
| CodeGenerationEngine | CodeGenerationEngine.cs (1359) | 10 | GenerateClassesFromJson, GenerateConstructor, GenerateToString, GenerateDefaultConfigJson, GenerateRepositoryInterface, GenerateFluentBuilder, GenerateDecoratorClass, ImplementInterface, ConvertPropertySafe, InterpolateString |
| CodeHealingEngine | CodeHealingEngine.cs (198) | 3 | FixThreadSleep, AddRetryPolicy, ModernizeExceptions |
| CodeStyleEngine | CodeStyleEngine.cs (576, shares the file with CodeStyleAnalysisEngine) | 8 | FixDangerousLock, ConvertPropertyToMethods, SimplifyVerbosity, UseCollectionExpressions, UseTimeProvider, SimplifyAllNames, UseIndexFromEnd, FindUseFrozenCollections |
| CodeStyleAnalysisEngine | CodeStyleEngine.cs (same file) | 1 | FindMutablePublicCollectionProperties |
| CommentingEngine | CommentingEngine.cs (852) | 3 | SeedContentHashes, FindStaleMembers, CommentFile |
| ControlFlowEngine | ControlFlowEngine.cs (543) | 5 | AnalyzePathCoverage, AnalyzeMethodControlFlow, AnalyzeMethodDataFlow, FindNonExhaustiveEnumSwitches, GetTestCoverageMap |
| DeadCodeEngine | DeadCodeEngine.cs (414) | 8 | FindUnusedPrivateMembers, DetectUnusedPrivateFields, DetectUnusedLocalVariables, FindUnusedConstructors, CheckForUnusedEventSubscriptions, FindUninstantiatedTypes, FindInternalClassesThatCouldBePrivate, FindUnusedInterfaces |
| DependencyInjectionEngine | DependencyInjectionEngine.cs (668) | 5 | AnalyzeDependencies, FindDiRegistrations, AddDependency, FindServicesNotRegistered, FindCaptiveDependencies |
| DocumentationEngine | DocumentationEngine.cs (181) | 2 | GenerateXmlDocumentationStubs, DocumentPocoFields |
| HealthOrchestrationEngine | HealthOrchestrationEngine.cs (197) | 1 | GenerateComprehensiveHealthReport |
| IDEStyleEngine | IDEStyleEngine.cs (276) | 3 | SimplifyMemberAccess, UseObjectInitializers, UseNullPropagation |
| InstrumentationEngine | InstrumentationEngine.cs (159) | 3 | AddTryCatchToMethod, AddTryCatchToClass, AddStopwatchDiagnostics |
| LogicSimplificationEngine | LogicOptimizationEngine.cs (1197) | 12 | SimplifyBooleanExpressions, AddGuardClauses, ConvertToNullCoalescing, ConvertToSwitch, ConvertIfToSwitchExpression, ConvertIfToSwitchStatement, ExtensionToStatic, ConvertStaticToExtension, ConvertForEachToFor, ConvertForToForEach, ConvertWhileToFor, ReduceBlockDepth |
| MappingEngine | MappingEngine.cs (304) | 3 | GenerateMapping, GenerateMappingFile, InvertAssignments(x2) |
| MetricsEngine | MetricsEngine.cs (353) | 2 | GetSolutionMetrics, AnalyzeTypeCohesion |
| SyntaxModernizationEngine | ModernizationEngine.cs (904) | 9 | ClassToRecord, RecordToClass, ConvertMethodToExpressionBody, ConvertToPattern, UseSpanForParsing, UseThrowExpressions, ConvertToSourceGeneratedLogging, MakeClassImmutable, ReplaceStringConcatWithInterpolation |
| OutParamRefactoringEngine | OutParamRefactoringEngine.cs (444) | 1 | ConvertOutParamsToValueTuple |
| PathDrivenTestEngine | PathDrivenTestEngine.cs (766) | 1 | GeneratePathDrivenTests |
| PerformanceEngine | PerformanceEngine.cs (1566) | 9 | AnalyzePerformance, OptimizeResourceDisposal, DetectInefficientStringComparisons, FindBoxingAllocations, FindLinqN1Patterns, FindStringFormatInLoops, FindMultipleEnumeration, FindLinqRedundantWhere, FindImplicitNullableBoxing |
| ResourceSafetyEngine | ResourceSafetyEngine.cs (238) | 2 | DetectMemoryLeaks, FindFinalizerOnDisposable |
| SecurityAndSafetyEngine | SecurityAndSafetyEngine.cs (478) | 4 | FindUnsafeTypeCasts, DetectMissingNullChecks, FindNullDereferenceChain, FindArithmeticOverflowRisks |
| SecurityEngine | SecurityEngine.cs (859) | 7 | AnalyzeSecurity, FindHardcodedPaths, CheckForSqlInjection, FindReDoSPatterns, FindUnvalidatedRegexSource, FindRegexNewInLoop, DetectJsonAntiPatterns |
| StackOverflowEngine | StackOverflowEngine.cs (1194) | 1 | AnalyzeStackOverflowRisks |
| TestingEngine | TestingEngine.cs (380) | 4 | CalculateComplexity, GenerateTestSkeleton, GenerateTestScaffold, AddBenchmarkStub |

#### Engines.Core, Common and Git (5 classes, 39 operations)

| Project | Class | File (lines) | Ops | Operation names |
|---|---|---|---|---|
| RoslynSentinel.Engines.Core | CompilationWarmupEngine | CompilationWarmup/CompilationWarmupEngine.cs (95) | 1 | Run |
| RoslynSentinel.Common | DiffEngine | Snippets/DiffEngine.cs (505) | 2 | ApplyDiff(x2), CreateDiff (static) |
| RoslynSentinel.Common | ValidationEngine | ValidationEngine.cs (346) | 6 | ValidateDiff, ValidateChanges(x3, one static), ValidateChangesWithCandidate(x2, one static), ValidateChangesAgainstBaseline (static), FindUncheckedPaths (static), BuildUncheckedFindings (static) |
| RoslynSentinel.Common | ScopedOperationLedgerEngine | ScopedOperationLedgerEngine.cs (184) | 7 | TryOpen, IsBlocked, RecordFix, RecordUndo, TryRelease, GetOpenEntries, ForceRelease |
| RoslynSentinel.Git | GitEngine | GitEngine.cs (4150) | 23 | Tag, Config, Stash, Worktree, TryGetGitRoot, StageHunks, Status, FindIdenticalContentRenames, Log, Diff, Show, Hunks, Stage, Unstage, Commit, Abort, Revert, Reset, Branch, Checkout, Push, Fetch, Pull |

Classes that are not Roslyn domain and get `none` rows under D12: `GitEngine`, `ScopedOperationLedgerEngine`, `DiffEngine`, `ValidationEngine`, `CompilationWarmupEngine`, `BuildEngine`, `TestRunEngine`, `DocTrailerEngine`, `TestCategoryApplyEngine`, `TestCategoryTaggingEngine`, `HealthOrchestrationEngine`.

### Slice partition

The 64 classes are assigned to exactly one slice each (a class split by operation-name range appears in two sub-slices). Seeds (plan Step 1a item 4) rebalanced: the Step 2 seeds measured 65 operations and the Step 4 seeds 67 (the plan estimated 66 and 71), both over the cap, so `DeclarationModifierEngine` moved from Step 2 to Step 3, `TestRunEngine` from Step 4 to Step 5, `TypeConsumersEngine` joined Step 4, and `MemberMoveEngine`, `MemberExtractionEngine`, `StructuralRefinementEngine`, `ForwarderRetargetEngine` and `ChangeNamespaceEngine` joined Step 2. Classes over about 2500 lines are split by operation-name range (SymbolNavigationEngine, StructuralRefactoringEngine, AntiPatternEngine, AsyncOptimizationEngine, GitEngine); Steps 5 and 7 are over 60 operations as whole steps and run as two sub-slices each (dispatcher judgement, see the plan's Decision log). Sub-slices are dispatched as separate agents; each writes its rows under its own "Step <n>x rows" heading.

| Step | Class (project) | Operations |
|---|---|---|
| 2 | BasicRefactoringEngine (Engines.Basic) | 23 |
| 2 | MemberEditEngine (Engines.Basic) | 16 |
| 2 | SignatureEditEngine (Engines.Basic; 2435 lines) | 12 |
| 2 | MemberMoveEngine (Engines.Basic) | 3 |
| 2 | StructuralRefinementEngine (Engines.Basic) | 2 |
| 2 | ChangeNamespaceEngine (Engines.Basic) | 2 |
| 2 | MemberExtractionEngine (Engines.Basic) | 1 |
| 2 | ForwarderRetargetEngine (Engines.Basic) | 1 |
| **2 total** | 8 classes | **60** |
| 3 | DeclarationModifierEngine (Engines.Basic) | 14 |
| 3 | MsToolAugmentEngine (Engines.Basic) | 11 |
| 3 | SyntaxUpgradeEngine (Engines.Basic) | 11 |
| 3 | SemanticReplaceEngine (Engines.Basic) | 9 |
| 3 | ThreadSafetyEngine (Engines.Basic) | 6 |
| 3 | SemanticRefactoringEngine (Engines.Basic) | 3 |
| 3 | StaticConversionEngine (Engines.Basic) | 2 |
| 3 | NamedArgumentsEngine (Engines.Basic) | 2 |
| **3 total** | 8 classes | **58** |
| 4a | SymbolNavigationEngine part a: LocateSymbol .. GetReverseCallGraph (Engines.Basic) | 13 |
| 4a | SolutionStructureEngine (Engines.Basic) | 17 |
| 4b | SymbolNavigationEngine part b: FindCallers .. DescribeCandidateLocations (Engines.Basic) | 16 |
| 4b | DiscoveryEngine (Engines.Basic) | 9 |
| 4b | TypeConsumersEngine (Engines.Basic) | 4 |
| **4 total** | 4 classes | **59** (4a 30, 4b 29) |
| 5a | TestRunEngine (Engines.Basic) | 12 |
| 5a | DocTrailerEngine (Engines.Basic) | 4 |
| 5a | BuildEngine (Engines.Basic) | 3 |
| 5a | DiagnosticEngine (Engines.Basic) | 3 |
| 5a | TestCategoryTaggingEngine (Engines.Basic) | 3 |
| 5a | InventoryEngine (Engines.Basic) | 2 |
| 5a | TestCategoryApplyEngine (Engines.Basic) | 1 |
| 5a | CompilationWarmupEngine (Engines.Core) | 1 |
| 5a | GitEngine part a: Tag .. StageHunks (Git) | 6 |
| 5b | ValidationEngine (Common) | 6 |
| 5b | ScopedOperationLedgerEngine (Common) | 7 |
| 5b | DiffEngine (Common) | 2 |
| 5b | GitEngine part b: Status .. Pull (Git) | 17 |
| **5 total** | 12 classes | **67** (5a 35, 5b 32) |
| 6a | StructuralRefactoringEngine part a: ConvertAbstractClassToInterface .. ExtractMembersToPartialWithSource (Engines.Advanced) | 14 |
| 6a | CodeGenerationEngine (Engines.Advanced) | 10 |
| 6a | AdvancedRefactoringEngine (Engines.Advanced) | 2 |
| 6a | ApiGenerationEngine (Engines.Advanced) | 2 |
| 6b | StructuralRefactoringEngine part b: RequireSyntaxRoot .. ConvertAnonymousToNamed (Engines.Advanced) | 7 |
| 6b | TestingEngine (Engines.Advanced) | 4 |
| 6b | MappingEngine (Engines.Advanced) | 3 |
| 6b | CodeHealingEngine (Engines.Advanced) | 3 |
| 6b | InstrumentationEngine (Engines.Advanced) | 3 |
| 6b | CommentingEngine (Engines.Advanced) | 3 |
| 6b | DocumentationEngine (Engines.Advanced) | 2 |
| 6b | OutParamRefactoringEngine (Engines.Advanced) | 1 |
| 6b | PathDrivenTestEngine (Engines.Advanced) | 1 |
| **6 total** | 12 classes | **55** (6a 28, 6b 27) |
| 7a | AntiPatternEngine part a: DetectAntiPatterns .. FindValueTypeMutationIntent (Engines.Advanced) | 11 |
| 7a | PerformanceEngine (Engines.Advanced) | 9 |
| 7a | SecurityEngine (Engines.Advanced) | 7 |
| 7a | SecurityAndSafetyEngine (Engines.Advanced) | 4 |
| 7a | ResourceSafetyEngine (Engines.Advanced) | 2 |
| 7a | CloneDetectionEngine (Engines.Advanced) | 2 |
| 7a | StackOverflowEngine (Engines.Advanced) | 1 |
| 7b | AntiPatternEngine part b: FindObsoleteCallers .. FindMissingGenericConstraints (Engines.Advanced) | 22 |
| 7b | DeadCodeEngine (Engines.Advanced) | 8 |
| 7b | ControlFlowEngine (Engines.Advanced) | 5 |
| 7b | DependencyInjectionEngine (Engines.Advanced) | 5 |
| 7b | MetricsEngine (Engines.Advanced) | 2 |
| 7b | HealthOrchestrationEngine (Engines.Advanced) | 1 |
| **7 total** | 12 classes | **79** (7a 36, 7b 43) |
| 8a | AsyncOptimizationEngine part a: OptimizeToValueTask .. AddCancellationTokenToMethod (Engines.Advanced) | 10 |
| 8a | AsyncBatchEngine (Engines.Advanced) | 5 |
| 8b | AsyncAnalysisEngine (Engines.Advanced) | 19 |
| 8b | AsyncOptimizationEngine part b: FlagMigrationCandidate, FindMigrationCandidates, FlagCandidatesInProject, PropagateCancellationTokenInMethod, RemoveMigrationCandidates (Engines.Advanced) | 5 |
| **8 total** | 3 classes | **39** (8a 15, 8b 24) |
| 9 | LogicSimplificationEngine (Engines.Advanced) | 12 |
| 9 | SyntaxModernizationEngine (Engines.Advanced) | 9 |
| 9 | CodeStyleEngine (Engines.Advanced) | 8 |
| 9 | IDEStyleEngine (Engines.Advanced) | 3 |
| 9 | CodeStyleAnalysisEngine (Engines.Advanced) | 1 |
| **9 total** | 5 classes | **33** |
| **Grand total** | **64 classes** | **450** |

Class-count check: partition class rows (a split class counted once) = 8 + 8 + 4 + 12 + 12 + 12 + 3 + 5 = 64 = inventory total (27 Basic + 32 Advanced + 1 Core + 3 Common + 1 Git).

## What is broken

<!-- Audit rows, one sub-heading per plan step. The dispatcher appends each slice's rows here. Row schema: see the legend in Context. -->

### Step 2 rows

Paths in the Roslyn column use the abbreviations FCS = `Features/CSharp/Portable`, FCO = `Features/Core/Portable`, ACS = `Analyzers/CSharp/CodeFixes`, ANC = `Analyzers/CSharp/Analyzers`, ANO = `Analyzers/Core/Analyzers`, WCP = `Workspaces/Core/Portable`, WSU = `Workspaces/SharedUtilitiesAndExtensions`, all relative to the pin snapshot `src` folder. Engine files are in `RoslynSentinel.Engines.Basic/`.

| # | Engine.Operation | Roslyn counterpart (type; path at pin) | Route | Gain | Loss | Effort | Confidence | Notes |
|---|---|---|---|---|---|---|---|---|
| 1 | BasicRefactoringEngine.FormatDocument (Engines.Basic/BasicRefactoringEngine.cs) | Formatter.FormatAsync; WCP/Formatting/Formatter.cs | call-public | L: already calls it | none | S | source-read | No switch to make. Source comment: dead code by owner decision, tests only. |
| 2 | BasicRefactoringEngine.MoveTypeToFile (same file) | MoveTypeCodeRefactoringProvider, AbstractMoveTypeService; FCO/CodeRefactorings/MoveType/AbstractMoveTypeService.cs | keep | M: namespace scope, partial types, generic-arity file names | Lifting a nested type to top level with `Outer.Nested` references rewritten (Roslyn makes the container partial: MoveTypeEditor.cs line 297), the already-in-own-file refusal and hint, targetFolder, orphan-region cleanup, EOL control | M | source-read | D8 probed 3 plain actions. Top-level types in multi-type files could switch alone. |
| 3 | BasicRefactoringEngine.MoveAllTypesToFiles (same file) | MoveTypeCodeRefactoringProvider; same path as row 2 | keep | L: parity | Roslyn has no all-types action: one provider run per type, re-resolved after each move. Row 2 losses also apply. | L | source-read | Loops the per-document helper. |
| 4 | BasicRefactoringEngine.MoveAllTypesToFilesInProject (same file) | MoveTypeCodeRefactoringProvider; same path as row 2 | keep | L: parity | Same as row 3, plus the project-wide loop | L | source-read | |
| 5 | BasicRefactoringEngine.MoveAllTypesToFilesInSolution (same file) | MoveTypeCodeRefactoringProvider; same path as row 2 | keep | L: parity | Same as row 3, plus the solution-wide loop | L | source-read | |
| 6 | BasicRefactoringEngine.ExtractInterface (same file) | ExtractInterfaceCodeRefactoringProvider, AbstractExtractInterfaceService, ExtractInterfaceCodeAction; FCO/ExtractInterface/AbstractExtractInterfaceService.cs | call-reflection | M: events, indexers, class type parameters and constraints, explicit implementations, same-file option | Warnings for comments dropped from signatures, usings kept byte-exact, EOL resolution, the policy of extracting only public non-static members, className targeting | M | source-read | Ours copies only MethodDeclaration and PropertyDeclaration, with no class type parameters (read in source). D8 probed ExtractInterfaceOptionsResult by reflection: 1 changed, 1 added doc, 0 errors. |
| 7 | BasicRefactoringEngine.RenameSymbol (same file) | Renamer.RenameSymbolAsync; WCP/Rename/Renamer.cs | call-public | L: already calls it | none | S | source-read | 2026-08 #1: unchanged, still correct delegation. ParameterRenameCascade and ResidualMentionScanner have no Roslyn counterpart and stay. |
| 8 | BasicRefactoringEngine.ConvertIndexerToMethod (same file) | none; no "Indexer" in FCO ReplacePropertyWithMethods, which is the nearest feature | none | - | - | - | source-read | [Obsolete]: first-match target, converts the declaration only and rewrites no callers. |
| 9 | BasicRefactoringEngine.ExtractConstant (same file) | IntroduceVariableCodeRefactoringProvider, AbstractIntroduceVariableService (constant actions); FCO/IntroduceVariable/AbstractIntroduceVariableService.cs | call-public | L: parity | Caller-chosen constantName and visibility (Roslyn: private, auto name, so a Renamer pass follows), literal targeting by snippet | M | source-read | [Obsolete], no production caller. Roslyn adds an all-occurrences variant (ours replaces every same-text literal in the type). |
| 10 | BasicRefactoringEngine.ExtractLocalVariable (same file) | IntroduceVariableCodeRefactoringProvider, AbstractIntroduceVariableService; FCO/IntroduceVariable/AbstractIntroduceVariableService.cs | call-public | H: refused cases. Ours accepts only a method body, so constructors, accessors, lambdas and expression-bodied members are refused, and any invocation is refused as a side effect. Roslyn also gives an all-occurrences action, var/explicit type per editorconfig, and query variables. | newVariableName and the returned ExtractedVariableName (Roslyn auto-names, so a Renamer pass follows); exact-expression snippet match (the span is passed to the context instead); the side-effect refusal; the AlreadyInTargetState outcome | M | source-read | 2026-08 #4: D8 changes the verdict. IntroduceVariable runs headless (2 actions, 0 errors), so "internal, MEF-only, keep" no longer holds. Action choice is by title, which is fragile. |
| 11 | BasicRefactoringEngine.AnalyzeControlFlow, AnalyzeDataFlow, GetUsingDirectives, GetSummaryComment (same file) | none; read-only analysis and listing. Flow ops already call SemanticModel.AnalyzeControlFlow and AnalyzeDataFlow (compiler API) | none | - | - | - | source-read | D12 shared row: no Roslyn Features domain. |
| 12 | BasicRefactoringEngine.AddUsingDirective (same file) | IAddImportsService, AbstractAddImportsService; WSU/Workspace/Core/LanguageServices/AddImports/IAddImportsService.cs | call-reflection | M: placement and sort per editorconfig (System first, groups, inside or outside namespace), HasExistingImport, usings inside namespaces | Static-using spelling, simplifyExisting (Simplifier already public), EOL guard, the idempotent AlreadyInTargetState outcome | M | source-read | Ours uses root.AddUsings and only checks compilation-unit usings. The public ImportAdder.AddImportsAsync needs annotated syntax, so it does not fit a named namespace. copy is also possible. |
| 13 | BasicRefactoringEngine.RemoveUsingDirective, RemoveSummaryComment, WrapInTryCatch (x2), WrapInRegion (x2) (same file) | none. Roslyn removes only unused usings (IRemoveUnnecessaryImportsService, IDE0005). No wrap-in-try, wrap-in-region or summary-removal feature found in Features. | none | - | - | - | source-read | D12 shared row: targeted text-level edits. Checked by file-name glob for Try, Region and Surround under Features. |
| 14 | BasicRefactoringEngine.AddSummaryComment, AddSummaryCommentCore (same file) | IDocumentationCommentSnippetService, AbstractDocumentationCommentSnippetService; FCO/DocumentationComments/IDocumentationCommentSnippetService.cs | keep | L: parity (scaffold only) | Targeting by name or snippet, caller summary text, pre-existing trivia kept | L | source-read | The Roslyn service is internal and driven by typing `///` at a position (ParsedDocument, options). Our BuildDocCommentText already mirrors its scaffold. |
| 15 | BasicRefactoringEngine.UpdateXmlDocsFromSignature (same file) | CSharpAddDocCommentNodesCodeFixProvider (CS1573) and CSharpRemoveDocCommentNodeCodeFixProvider (CS1571, CS1572, CS1710); ACS/DocumentationComments/ | keep | M: trivia-correct param tag edits, fix-all capable | Creating a fresh doc comment when none exists (Roslyn only fixes an existing one), placeholder text, name targeting, no dependence on the project documentation mode that raises the diagnostics | M | source-read | Add and remove branches could go call-public through CodeFixContext if the diagnostics are present. I did not verify the diagnostics fire in our workspace (hypothesis). |
| 16 | BasicRefactoringEngine.FormatDocumentPreview (same file) | Formatter.FormatAsync plus Document.GetTextChangesAsync; WCP/Formatting/Formatter.cs, WCP/Workspace/Solution/Document.cs | call-public | M: exact TextChange list instead of a positional lockstep line compare | FormatHunk shape (merged ranges with 3 context lines) must be rebuilt from the TextChanges | S | source-read | ComputeFormatHunks (private static) compares line i with line i, so one inserted or removed line marks every following line changed (read in source). Already calls Formatter.FormatAsync. |
| 17 | MemberEditEngine.InsertMemberAfter (Engines.Basic/MemberEditEngine.cs) | SyntaxGenerator.InsertMembers, SyntaxEditor; WCP/Editing/SyntaxGenerator.cs, SyntaxEditor.cs | keep | L: parity | Source-text input, container and snippet targeting, anchor ambiguity refusals, AddMemberCallBindingCheck, formatting of the insertion only | L | source-read | Roslyn's internal ICodeGenerationService (WSU/Workspace/Core/CodeGeneration/) would be a copy for declaration-order placement. |
| 18 | MemberEditEngine.InsertMemberBefore (same file) | SyntaxGenerator.InsertMembers, SyntaxEditor; same path as row 17 | keep | L: parity | Same as row 17 | L | source-read | |
| 19 | MemberEditEngine.AddField (same file) | SyntaxGenerator.FieldDeclaration, InsertMembers; WCP/Editing/SyntaxGenerator.cs | keep | L: parity | Delegates to AddMembers: snippet targeting, binding check | L | source-read | Builds source text, then AddMembers. |
| 20 | MemberEditEngine.AddProperty (same file) | SyntaxGenerator.PropertyDeclaration, InsertMembers; same path | keep | L: parity | Same as row 19 | L | source-read | |
| 21 | MemberEditEngine.AddMembers (same file) | SyntaxGenerator.InsertMembers; same path | keep | L: parity | Multi-declaration parse guards, enum refusal with hint, container targeting, binding check | L | source-read | |
| 22 | MemberEditEngine.AddTopLevelType (same file) | SyntaxGenerator.InsertMembers on a namespace or compilation unit; same path | keep | L: parity | Namespace disambiguation refusal, parse guards | L | source-read | |
| 23 | MemberEditEngine.ReplaceMember (same file) | SyntaxEditor.ReplaceNode; WCP/Editing/SyntaxEditor.cs | keep | L: parity | Local-function replace, doc-comment merge, overload narrowing, AlreadyInTargetState | L | source-read | |
| 24 | MemberEditEngine.ReplaceMemberWithAdditions (same file) | SyntaxEditor.ReplaceNode and InsertNodesAfter; same path | keep | L: parity | One atomic write for replace plus additions, guards | L | source-read | |
| 25 | MemberEditEngine.RemoveMember (same file) | SyntaxEditor.RemoveNode (SyntaxRemoveOptions); same path | keep | L: parity | Type routing to SafeDelete, constructor and preferredTarget handling, removal hints | L | source-read | Roslyn's RemoveUnused* code fixes cover unused private members only. |
| 26 | MemberEditEngine.SortMembers (same file) | none; glob for `*SortMembers*` under Features found nothing | none | - | - | - | source-read | |
| 27 | MemberEditEngine.RequireContainerMatch, RequireRemovalTarget, IsTypeRemovalTarget, IsLocalFunctionRemovalTarget, IsDeclarationStillPresent (same file) | none; target-resolution and validation helpers | none | - | - | - | source-read | D12 shared row. RequireContainerMatch and the removal-target helpers were read; IsDeclarationStillPresent and the other three predicates only by name and outline. |
| 28 | MemberEditEngine.ConvertMethodToProperty (same file) | ReplaceMethodWithPropertyCodeRefactoringProvider; FCO/ReplaceMethodWithProperty/ReplaceMethodWithPropertyCodeRefactoringProvider.cs | keep | M: Get-prefix rename (GetFoo to Foo), get/set pair merge, SyntaxEditor reference rewrite | Our refusals (method group, discarded result, implicit use, nameof/cref handling), which Roslyn does not refuse (it annotates a conflict for implicit use), and the keep-the-name behaviour | M | source-read | Roslyn's plain action would run call-public. Whether Roslyn's output compiles on our refused shapes is unverified. |
| 29 | SignatureEditEngine.AddConstructorParameter (Engines.Basic/SignatureEditEngine.cs) | ChangeSignature (FCO/ChangeSignature/AbstractChangeSignatureService.cs) plus InitializeMemberFromParameter, AddConstructorParametersFromMembers (FCS/InitializeParameter/, FCO/AddConstructorParametersFromMembers/) | keep | L: parity | Param plus backing field plus assignment in one step, field-name rules, synthesized constructor | M | source-read | No single Roslyn feature covers all three edits. |
| 30 | SignatureEditEngine.AddConstructorParameterWithCallSites (same file) | ChangeSignature; FCO/ChangeSignature/AbstractChangeSignatureService.cs | keep | M: named, params and optional call-site shapes via Roslyn | Per-site callSiteFixups map (file:line, file:*, *), UnresolvedCallSites refusal, this(...) and base(...) and implicit base() sites | M | source-read | Reflection route works per D8. |
| 31 | SignatureEditEngine.RemoveConstructorParameter (same file) | ChangeSignature; same path | keep | L: parity | Assignment removal, conditional backing-field deletion after a reference check | M | source-read | |
| 32 | SignatureEditEngine.RemoveMethodParameter (same file) | ChangeSignature (reflection); FCO/ChangeSignature/AbstractChangeSignatureService.cs | call-reflection | H: refused cases. The doc comment says only the last parameter is removable and named-arg or params call sites are refused. Roslyn handles any position plus named and params arguments (lines ~505-560). | Our still-used-in-body refusal (Roslyn check not found by me), call-binding gate, attribution of call-site edits | M | source-read | Reflection route proven by D8 (ChangeSignatureOptionsResult). The removed-parameter-still-used check is unverified on the Roslyn side (hypothesis). |
| 33 | SignatureEditEngine.AddMethodParameter (same file) | ChangeSignature; same path | keep | L: parity | Appends last only, so there are no call-site edits | S | source-read | Trivial edit. A Roslyn switch buys nothing. |
| 34 | SignatureEditEngine.ChangeAccessibility (same file) | SyntaxGenerator.WithAccessibility; WCP/Editing/SyntaxGenerator.cs | call-public | L: parity | Snippet targeting, the protected-internal and private-protected modifier combinations | S | source-read | Edits the declaration only, with no override or interface check. |
| 35 | SignatureEditEngine.GetConstructorParameters, GetMethodParameters, GetChangeSignatureTargetShape, ResolveChangeSignatureTarget (same file) | none; read-only shape listing | none | - | - | - | source-read | D12 shared row. ResolveChangeSignatureTarget currently throws NotImplementedException (TODO Step 10). |
| 36 | SignatureEditEngine.AddRemoveParams (same file) | none; ChangeSignature has no params-toggle | none | - | - | - | source-read | |
| 37 | SignatureEditEngine.ChangeSignature (same file) | AbstractChangeSignatureService, ChangeSignatureCodeAction, CSharpChangeSignatureService; FCO/ChangeSignature/AbstractChangeSignatureService.cs, ChangeSignatureCodeAction.cs | keep | M: delegate invokes, events, cascade through overrides and interface implementations, crefs, record primary constructors | oldSignature wrapper mode (keepAsDeprecatedWrapper), default-value materialization, call-binding gate, interface-pair targeting, typed refusals | L | source-read | 2026-08 #3: D8 falsifies "internal, unavoidable". It is reachable by reflection, so the verdict moves from "unavoidable" to "keep by choice" (we cover more). The 2026-08 risk about skipped mismatched-count call sites is now handled by PlanCallSiteArguments (named, omitted optional, params). Roslyn could serve as a differential check. |
| 38 | MemberMoveEngine.MoveMember (Engines.Basic/MemberMoveEngine.cs) | MoveStaticMembers provider (dialog, static only) and PullMemberUp; FCO/MoveStaticMembers/AbstractMoveStaticMembersRefactoringProvider.cs, FCO/PullMemberUp/ | keep | L: parity (static only) | Instance moves with fieldMap, forwarder keep mode, base-type mode, call-site fixups, atomic multi-file change set | L | source-read | MoveStaticMembers filters `symbol.IsStatic` (line 41). PullMemberUp gave zero actions on the D8 probe input and I did not open its source beyond a MembersPuller grep. The LS non-interactive options service (LspMoveStaticMembersOptionsService.cs) is a copy candidate. |
| 39 | MemberMoveEngine.PreviewInstanceMoveCallSites, AddInstanceMoveStructuralEdits (same file) | none; instance-member move has no Roslyn feature, and the preview binds trial text | none | - | - | - | source-read | D12 shared row. |
| 40 | StructuralRefinementEngine.SyncTypeAndFilename (Engines.Basic/StructuralRefinementEngine.cs) | MoveTypeCodeRefactoringProvider RenameFile and RenameType actions; FCO/CodeRefactorings/MoveType/AbstractMoveTypeService.cs | call-public | L: parity | Typed ambiguity candidates for multi-type files, AlreadyInTargetState outcome | M | source-read | Roslyn offers these only when no top-level type matches the file name. Ours emits a copy at the new path, so the host adapter must map a document rename. |
| 41 | StructuralRefinementEngine.SafeDeleteSymbol (3 overloads) (same file) | RemoveUnusedMembers code fix, IDE0051; ACS/RemoveUnusedMembers/ and ANO/RemoveUnusedMembers/AbstractRemoveUnusedMembersDiagnosticAnalyzer.cs | keep | L: parity | Any symbol kind and accessibility (Roslyn: private members only, analyzer line 942), solution-wide FindReferences refusal with locations, string-literal mention warnings | M | source-read | 2026-08 #12: D8 does not change it. It still delegates to public SymbolFinder, and the IDE fix covers only unused private members. The fix provider file was not opened (analyzer only). |
| 42 | ChangeNamespaceEngine.Plan (x2) (Engines.Basic/ChangeNamespaceEngine.cs) | IChangeNamespaceService (internal ILanguageService), AbstractChangeNamespaceService; WCP/ChangeNamespace/IChangeNamespaceService.cs, FCO/CodeRefactorings/SyncNamespace/AbstractChangeNamespaceService.cs | keep | M: Roslyn reference fixing (usings, qualification, alias) | Multi-file plan with one target, matchFolder, refusal facts (multi-namespace file, partial parts, invalid names), shadowing facts, nothing written until the compile gate | L | source-read | Reachable only by reflection (call-reflection), which D8 did not probe. The SyncNamespace provider gave zero actions on the probe input, and Roslyn's service works one container at a time. |
| 43 | ChangeNamespaceEngine.DeclaredNamespaces (same file) | none; syntax read | none | - | - | - | source-read | |
| 44 | MemberExtractionEngine.Extract (Engines.Basic/MemberExtractionEngine.cs) | ExtractClass provider (dialog); FCO/ExtractClass/ExtractClassOptions.cs, FCS/CodeRefactorings/ExtractClass/ | keep | L: parity | Different output: ours builds a wrapper class with forwarders, Roslyn extracts a new base class. Also errorPolicy, shared-state refusals, companion marking, Obsolete forwarders, #if warnings. | L | source-read | ExtractClass options carry no forwarding concept (grep found none). LspExtractClassOptionsService.cs is a copy source for options. |
| 45 | ForwarderRetargetEngine.Retarget (Engines.Basic/ForwarderRetargetEngine.cs) | InlineMethod provider (per call site); FCO/InlineMethod/AbstractInlineMethodRefactoringProvider.cs | keep | L: parity | Whole-solution retarget with fixups, field introduction, removeForwarders cleanup, unresolved-site report | L | source-read | InlineMethod works on one invocation node per run (ComputeRefactoringsAsync, line 82). Looping it is the only route. |

Notes: SignatureEditEngine re-check with `GetFileOutline` listed the same 12 operations as the partition (no rows added or dropped); a peer session is editing the file, so line counts differ between reads. 2026-08 verdicts changed by D8: #3 (premise falsified, now keep by choice, row 37) and #4 (now call-public, row 10); #1 and #12 unchanged (rows 7 and 41). Unread or only grepped counterparts: the PullMemberUp provider, the RemoveUnusedMembers fix provider and the InlineMethod body; CSharpChangeSignatureService cref handling was confirmed only by a match count; Roslyn's behaviour on our refused shapes (rows 15, 28, 32) is hypothesis. Rows 8 and 9 are `[Obsolete]`; row 1 is dead code per an owner comment in source.

### Step 3 rows

Same path abbreviations as Step 2 (ACS, ANC, FCS, FCO relative to the pin snapshot `src` folder); engine files are in `RoslynSentinel.Engines.Basic/`.

| # | Engine.Operation | Roslyn counterpart (type; path at pin) | Route | Gain | Loss | Effort | Confidence | Notes |
|---|---|---|---|---|---|---|---|---|
| 1 | DeclarationModifierEngine.ModifyEnum, AddEnumMember, RemoveEnumMember, ReplaceEnumMember (DeclarationModifierEngine.cs) | none (SyntaxGenerator.EnumMember, Workspaces/Core/Portable/Editing/SyntaxGenerator.cs:698, only builds a node) | none | n/a | n/a | n/a | source-read | D12 row. No enum member refactoring in catalogue A or B. Ours refuses duplicate enum values and rewrites via SyntaxFactory. |
| 2 | DeclarationModifierEngine.AddModifier, RemoveModifier, ApplyModifierBatch, AddAttribute, ReplaceAttribute, RemoveAttribute, ApplyAttributeBatch (DeclarationModifierEngine.cs) | none (SyntaxGenerator.InsertAttributes, SyntaxGenerator.cs:1146, is a node primitive) | none | n/a | n/a | n/a | source-read | D12 row. Roslyn modifier fixes are diagnostic-driven (MakeTypePartial CS0260, MakeStructReadOnly IDE0250), not name- or snippet-targeted. |
| 3 | DeclarationModifierEngine.AddBaseType, RemoveBaseType, ApplyBaseTypeBatch (DeclarationModifierEngine.cs) | SyntaxGenerator.AddBaseType and AddInterfaceType (Workspaces/Core/Portable/Editing/SyntaxGenerator.cs:1419,1424) | keep | L: parity only | Idempotency check (IsAlreadyListed), RemoveBaseType (no Roslyn remove primitive), snippet targeting, batch against one root | S | source-read | Primitives only, no operation. Ours is SyntaxFactory.SimpleBaseType plus AddBaseListTypes, so little to gain. |
| 4 | MsToolAugmentEngine.EncapsulateFieldSafe (MsToolAugmentEngine.cs) | EncapsulateFieldRefactoringProvider; Features/Core/Portable/EncapsulateField/AbstractEncapsulateFieldService.cs (updateReferences action) | call-public | H: ours renames only same-name IdentifierName nodes in this file (no semantics, no other files); Roslyn updates references solution-wide | overridePropertyName param, forced _camelCase backing name, our NotFound hint text, snippet-free by-name targeting | M | source-read | D8 probed EncapsulateField (2 actions, 0 errors). Roslyn also offers a "still use field" action. |
| 5 | MsToolAugmentEngine.AnalyzeSwitchForPatternConversion (MsToolAugmentEngine.cs) | CSharpConvertSwitchStatementToExpressionDiagnosticAnalyzer (IDE0066); Analyzers/CSharp/Analyzers/ConvertSwitchStatementToExpression/ConvertSwitchStatementToExpressionDiagnosticAnalyzer.Analyzer.cs | keep | L: IDE0066 gives a yes/no verdict only | Per-case assigned-variable list and the blocking-reason text | S | source-read | The "silent drop" it guards against is a bug of the external MS tool, not of Roslyn. Roslyn's analyzer returns default for sections that are not one assignment, return or throw. |
| 6 | MsToolAugmentEngine.ConvertSwitchToPatternSafe (MsToolAugmentEngine.cs) | ConvertSwitchStatementToExpressionCodeFixProvider (IDE0066); Analyzers/CSharp/CodeFixes/ConvertSwitchStatementToExpression/ConvertSwitchStatementToExpressionCodeFixProvider.cs | call-public | H: ours casts every non-default label to CaseSwitchLabelSyntax (pattern or when labels would throw), has no or-patterns, no trailing return/throw folding | Our TargetIneligible refusal texts, snippet targeting (adapter must map snippet to the diagnostic location) | M | source-read | The cast failure is a hypothesis from source, not run. Roslyn code fix is option-gated by the analyzer. |
| 7 | MsToolAugmentEngine.ConvertStringFormatToInterpolatedSmart (MsToolAugmentEngine.cs) | CSharpConvertPlaceholderToInterpolatedStringRefactoringProvider; Features/Core/Portable/ConvertToInterpolatedString/AbstractConvertPlaceholderToInterpolatedStringRefactoringProvider.cs | keep | L: parity only | Const-field format strings (ours uses GetConstantValue; Roslyn requires a string literal, line 201) | S | source-read | This is the one place ours covers more than Roslyn. Roslyn's verbatim and raw literal handling not compared. |
| 8 | MsToolAugmentEngine.SortAndDeduplicateUsings (MsToolAugmentEngine.cs) | OrganizeImportsCodeRefactoringProvider; Features/Core/Portable/OrganizeImports/OrganizeImportsCodeRefactoringProvider.cs (IOrganizeImportsService, Workspaces/CSharp/Portable/OrganizeImports/CSharpOrganizeImportsService.cs) | keep | M: Roslyn sort honors editorconfig options (System-first, grouping) | Duplicate removal (no Distinct in the Roslyn rewriter), writeToFile path | S | source-read | The provider has a second "remove and sort" action (IDE0005); whether it removes used duplicates is unread. Reached by call-public. |
| 9 | MsToolAugmentEngine.FormatDocumentSafe (MsToolAugmentEngine.cs) | Formatter (Workspaces/Core/Portable/Formatting/Formatter.cs:24, FormatAsync(Document) at :79) | call-public | M: ours uses Formatter.Format(root, new AdhocWorkspace), which gets default workspace options; the Document overload reads document options (editorconfig effect not probed) | The no-solution-loaded path (parse and format a bare file), preview-without-write | S | source-read | Already calls the public Formatter, so this is the Document-overload question only. |
| 10 | MsToolAugmentEngine.AnalyzeForeachForLinqConversion (MsToolAugmentEngine.cs) | CSharpConvertForEachToLinqQueryProvider; Features/CSharp/Portable/ConvertLinq/ConvertForEachToLinqQuery/ToToListConverter.cs | keep | L: the pre-flight exists for an external MS tool | The analysis DTO (CollectionVariableName, StatementsBeforeForeach) | S | source-read | Roslyn replaces the initializer only when it is an empty new List (ToToListConverter.cs:28-34), otherwise emits list.AddRange (line 46). The "silently drops earlier elements" premise does not apply to it. |
| 11 | MsToolAugmentEngine.PreviewAddMissingUsings (MsToolAugmentEngine.cs) | CSharpAddImportCodeFixProvider; Features/CSharp/Portable/AddImport/CSharpAddImportCodeFixProvider.cs (base Features/Core/Portable/AddImport/AbstractAddImportCodeFixProvider.cs) | call-public | H: ours scans every solution project incl. unreferenced ones, stops at the first project with a match, ignores ambiguity and extension methods | UsingsToAdd/Warning DTO shape, preview-only contract (CodeAction ChangedSolution gives preview for free) | M | source-read | D8 probed CS0246 to using. Ours inserts via AddUsings without sorting. Only CS0246 and CS0103 are used. |
| 12 | MsToolAugmentEngine.ExtractConstantSafe (MsToolAugmentEngine.cs) | IntroduceVariableCodeRefactoringProvider (Introduce constant, all occurrences); Features/Core/Portable/IntroduceVariable/AbstractIntroduceVariableService.cs:114-135 | call-public | H: ours matches literals file-wide by kind and ValueText and re-finds the type by simple name (two TODOs in source); Roslyn is semantic and scope-aware | Caller-chosen constantName (Roslyn emits a rename annotation), snippet targeting, our literal-kind refusals | M | source-read | D8 probed IntroduceVariable (2 actions). Roslyn places the constant by its own rules; ours inserts at member index 0. |
| 13 | MsToolAugmentEngine.GenerateToStringSafe (MsToolAugmentEngine.cs) | none | none | n/a | n/a | n/a | source-read | Features has no ToString generator (only GenerateEqualsAndGetHashCode, GenerateOverrides). The MS-bug premise (CS8086) concerns an external tool. |
| 14 | MsToolAugmentEngine.ExtractMethodSafe (MsToolAugmentEngine.cs) | ExtractMethodCodeRefactoringProvider; Features/Core/Portable/CodeRefactorings/ExtractMethod/AbstractExtractMethodCodeRefactoringProvider.cs | call-public | H: the header comment lists 3 historical "compiles but wrong" extractions (nullable noise, loop sibling dropped, stranded accumulator) plus async; Roslyn uses its own data-flow service | Caller-chosen newMethodName (Roslyn emits NewMethod plus rename annotation), contextSnippet/extractEntireBody targeting, our actionable refusals, our async wrapping | M | source-read | 2026-08 #2 (verdict was "Duplicate (unavoidable), keep"): D8 changes the premise, since the provider ran headless with 0 errors (method and local function). The snippet-to-span adapter stays ours. Step 10 should probe the 3 historical shapes. ExtractMethodSafe body past line 1560 not read. |
| 15 | SyntaxUpgradeEngine.UpgradeToModernGuards, UseExceptionExpressions (SyntaxUpgradeEngine.cs) | none in IDE set (IDE0016 UseThrowExpression is a different transform) | none | n/a | n/a | n/a | source-read | D12 row. These emit ArgumentNullException.ThrowIfNull and the ArgumentOutOfRange helpers. The only counterpart is the SDK CA15xx family (D13, not in clone, not read). Ours matches type names as text and strips nameof( by string replace. |
| 16 | SyntaxUpgradeEngine.UseNameofExpression, CleanupImplicitSpans, ConvertSwitchExpressionToStatement (SyntaxUpgradeEngine.cs) | none (IDE0280 UseNameofInAttribute and IDE0082 typeof to nameof cover other shapes; unread) | none | n/a | n/a | n/a | source-read | D12 row. UseNameofExpression is [Obsolete] with no production caller. ConvertSwitchExpressionToStatement is a stub that throws ToolNotImplementedException. CleanupImplicitSpans (AsSpan removal) has no IDE analyzer. |
| 17 | SyntaxUpgradeEngine.AddBraces (SyntaxUpgradeEngine.cs) | CSharpAddBracesCodeFixProvider (IDE0011); Analyzers/CSharp/CodeFixes/AddBraces/CSharpAddBracesCodeFixProvider.cs, analyzer ANC/AddBraces/CSharpAddBracesDiagnosticAnalyzer.cs | call-public | M: ours handles only IfStatement and else (BracesRewriter); Roslyn covers if, for, foreach, while, do, using, lock, fixed | Whole-file unconditional behavior: the analyzer is gated by PreferBraces, so a repo with the option off yields nothing | M | source-read | Whole-file needs the code fix's FixAll through public FixAllProvider. The option default with no editorconfig is unverified. |
| 18 | SyntaxUpgradeEngine.UpgradePatternMatching (SyntaxUpgradeEngine.cs) | CSharpIsAndCastCheckCodeFixProvider (IDE0020), CSharpAsAndNullCheckCodeFixProvider (IDE0019); Analyzers/CSharp/CodeFixes/UsePatternMatching/ | call-public | M: ours handles only an if whose first body statement is var x = (T)y (PatternMatchingRewriter); Roslyn handles more shapes with semantic checks | Whole-file single pass without options | M | source-read | Textual match of cast type and operand in ours. Roslyn IDE0038 (no-name variant) is a separate provider. |
| 19 | SyntaxUpgradeEngine.ConvertSwitchToExpression (SyntaxUpgradeEngine.cs) | ConvertSwitchStatementToExpressionCodeFixProvider (IDE0066); Analyzers/CSharp/CodeFixes/ConvertSwitchStatementToExpression/ConvertSwitchStatementToExpressionCodeFixProvider.cs | call-public | H: ours takes the first switch of a method, uses only the first label per section, turns any pattern or when label into _, and falls back to default when no return statement exists, all silently | methodName targeting (first switch of method), our NotFound hint with GetMethodSource call | M | source-read | Silent-miscompile reading is from source (label is CaseSwitchLabelSyntax else DiscardPattern, Labels.FirstOrDefault); not run. |
| 20 | SyntaxUpgradeEngine.UseFieldBackedProperties (SyntaxUpgradeEngine.cs) | CSharpUseAutoPropertyCodeFixProvider (IDE0032); Analyzers/CSharp/CodeFixes/UseAutoProperty/CSharpUseAutoPropertyCodeFixProvider.cs | call-public | H: ours matches field to property by the name convention _ plus camelCase and removes the field without rewriting other uses of the field in the class | Whole-file batch behavior without FixAll, tool wording | M | source-read | The name suggests the C# 14 field keyword; the code collapses to an auto-property. Roslyn's handling of other field uses was not opened beyond the provider head. |
| 21 | SyntaxUpgradeEngine.UpgradeToPrimaryConstructor (SyntaxUpgradeEngine.cs) | CSharpUsePrimaryConstructorCodeFixProvider (IDE0290); Analyzers/CSharp/CodeFixes/UsePrimaryConstructor/CSharpUsePrimaryConstructorCodeFixProvider.cs | call-public | H: ours rewrites identifiers by name (FieldToParamRewriter) and counts assignments textually; Roslyn is semantic, has a custom FixAllProvider | className targeting, our TargetIneligible refusals | M | source-read | Roslyn analyzer conditions not compared line by line. |
| 22 | SyntaxUpgradeEngine.UpgradeToFileScopedNamespace (SyntaxUpgradeEngine.cs) | ConvertNamespaceCodeFixProvider (IDE0161) and ConvertNamespaceCodeRefactoringProvider; Analyzers/CSharp/CodeFixes/ConvertNamespace/ConvertNamespaceCodeFixProvider.cs | call-public | M: ours converts the first namespace and ignores any others in the file; Roslyn checks eligibility | AlreadyInTargetState message | S | source-read | Analyzer eligibility rules not read. |
| 23 | ThreadSafetyEngine.MakeMethodThreadSafe, ConvertLockToSemaphoreSlim, FindUnsafeLazyInit, FindCasLoopWithoutBackoff, FindDoubleCheckedLocking, FindCheckThenActOnDictionary (ThreadSafetyEngine.cs) | none (IDE0330 UseSystemThreadingLock converts object locks to Lock, the opposite direction; Analyzers/CSharp/Analyzers/UseSystemThreadingLock/) | none | n/a | n/a | n/a | source-read | D12 row. No IDE analyzer for the Find* patterns. MakeMethodThreadSafe returns the message "Lock statement converted to SemaphoreSlim pattern." (copy slip). SDK CA coverage not checked. |
| 24 | SemanticRefactoringEngine.InlineVariable (SemanticRefactoringEngine.cs) | CSharpInlineTemporaryCodeRefactoringProvider; Features/CSharp/Portable/CodeRefactorings/InlineTemporary/InlineTemporaryCodeRefactoringProvider.cs | call-public | H: ours replaces every same-name IdentifierName in the method body textually (member names and named args included), with no side-effect or ordering check; Roslyn is semantic | Name/container/snippet targeting, field-versus-local redirect hint | M | source-read | 2026-08 #5 (verdict "Duplicate, keep", premise "internal, MEF-only"): D8 changes it, since InlineTemporary produced 0-error actions headless. Unread: counterpart file named from the catalogue, not opened. |
| 25 | SemanticRefactoringEngine.ConvertPropertyToMethods (SemanticRefactoringEngine.cs) | ReplacePropertyWithMethodsCodeRefactoringProvider; Features/Core/Portable/ReplacePropertyWithMethods/ReplacePropertyWithMethodsCodeRefactoringProvider.cs | call-public | H: ours invents a lower-cased field, ignores the accessor bodies and rewrites no callers; Roslyn updates references via SymbolFinder (line 85) | className and propertyName targeting | S | source-read | Ours is [Obsolete] with no production caller. |
| 26 | SemanticRefactoringEngine.WrapInUsing (SemanticRefactoringEngine.cs, 2 overloads) | CSharpIntroduceUsingStatementCodeRefactoringProvider; Features/Core/Portable/IntroduceUsingStatement/AbstractIntroduceUsingStatementCodeRefactoringProvider.cs | keep | L: Roslyn already checks IDisposable | Caller-chosen statement range (Roslyn picks surrounded statements itself, GetStatementsToSurround), line-range targeting, refusal texts | S | source-read | The snippet overload covers only the statement containing the snippet (existing TODO). Roslyn also has an expression-statement form. |
| 27 | StaticConversionEngine.ConvertMembersToStatic, MakeMethodStatic (StaticConversionEngine.cs) | none (CSharpMakeMemberStaticCodeFixProvider fixes only CS0708; the make-member-static analyzer CA1822 is SDK-only) | none | n/a | n/a | n/a | source-read | D12 row. Per D13 CA1822 is named, not in clone. CSharpMakeMemberStatic provider not opened. Caller rewrite is ours (collector). MakeMethodStatic has no caller rewrite (existing TODO). |
| 28 | SemanticReplaceEngine.DescribeDeclaration, ValidateNewName, ResolveBoolMember (both overloads) (SemanticReplaceEngine.cs) | none | none | n/a | n/a | n/a | source-read | D12 row. Helpers specific to the invert-boolean tool. Roslyn rename has no public conflict pre-check. |
| 29 | SemanticReplaceEngine.InvertBooleanAndRename, CollectSites, PlanInvertBoolean (SemanticReplaceEngine.cs) | Renamer (Workspaces/Core/Portable/Rename/Renamer.cs) for the rename leg only | keep | L: Renamer would do the rename but not flip polarity | Combined rename plus negation plan in one edit set, per-site roles and Unsupported reasons, ordering of zero-length insertions | L | source-read | There is no invert-boolean refactoring in Features (only InvertIf, InvertLogical, InvertConditional). Ours already uses SymbolFinder.FindReferencesAsync (CollectSitesAsync). |
| 30 | SemanticReplaceEngine.ReplaceConstruction, ReplaceInvocation (SemanticReplaceEngine.cs) | none | none | n/a | n/a | n/a | source-read | D12 row. No ctor-to-factory or call-redirect provider in catalogue A or B. |
| 31 | SemanticReplaceEngine.RemoveNullForgiving (SemanticReplaceEngine.cs) | CSharpRemoveUnnecessaryNullableWarningSuppressionsDiagnosticAnalyzer (IDE0370) and code fix; Analyzers/CSharp/Analyzers/RemoveUnnecessarySuppressions/UnnecessaryNullableWarningSuppressionsUtilities.cs | keep | L: IDE0370 verifies each removal by speculative analysis | Symbol-targeted removal driven by one member's declared type, project and file filters, refusal for nullable members | M | source-read | IDE0370 is not symbol-scoped (it scans every ! in a file). Could serve as a post-check. |
| 32 | NamedArgumentsEngine.Convert, Rewrite (NamedArgumentsEngine.cs) | CSharpUseNamedArgumentsCodeRefactoringProvider; Features/Core/Portable/UseNamedArguments/AbstractUseNamedArgumentsCodeRefactoringProvider.cs | keep | L: parity only | Project or file scope bulk rewrite, MinParameters/LiteralArgumentsOnly options, attribute, ctor-initializer and primary-ctor-base targets, generated-file skip | S | source-read | Roslyn's action is per-argument or "including trailing arguments" at the caret (lines 111-130). Rewrite is a static pure method with no Async suffix. |

Notes: 2026-08 name map #2 ExtractMethodSafe (row 14) and #5 InlineVariable (row 24) both change under D8: ExtractMethod and InlineTemporary ran headless with 0 errors, so the old premise "Features services are internal and MEF-only" no longer holds; the snippet-resolution part stays ours. `GetFileOutline` operation lists match the partition for all classes except SemanticReplaceEngine, whose other public-looking methods (for example AssessDefaultValue, FindReadBeforeStaticInitializationAsync) were not verified for accessibility, so the 9 partition operations were kept. Not checked: any probe (Step 10), the IDE0005 duplicate-using behaviour, the SDK CAxxxx analyzers (named from memory), the ExtractMethodSafe body past line 1560, and the analyzer eligibility rules for IDE0161, IDE0290 and IDE0032. Hypotheses from source only, not run: the CaseSwitchLabelSyntax cast failure (row 6), the silent label and return drops (row 19), the field-reference gap in UseFieldBackedProperties (row 20).

### Step 4a rows

Same path abbreviations as Step 2 (ACS, ANC, ANO, FCS, FCO, WCP, WSU relative to the pin snapshot `src` folder); engine files are in `RoslynSentinel.Engines.Basic/`. `SymbolNavigationEngine.cs` and `ProjectStructureEngine.cs` were read from a working tree with peer edits.

| # | Engine.Operation | Roslyn counterpart (type; path at pin) | Route | Gain | Loss | Effort | Confidence | Notes |
|---|---|---|---|---|---|---|---|---|
| 1 | SymbolNavigationEngine.LocateSymbol (SymbolNavigationEngine.cs) | SymbolFinder.FindSourceDeclarationsAsync (name, predicate and SymbolFilter overloads) and FindSourceDeclarationsWithPatternAsync; WCP/FindSymbols/SymbolFinder_Declarations_SourceDeclarations.cs:20,67 and SymbolFinder_Declarations_CustomQueries.cs:28,34 | keep | L: parity. Roslyn uses its declaration index, so no per-project compilation. | Positional-record-property pass (SyntaxTargetResolver.WithPositionalRecordProperties), fine kind filter (class, record, constructor, parameter), containingType/namespace/filePath/includeTests scoping, DocCommentId and context snippet in the DTO | M | source-read | The name leg could call the public predicate overload and keep our post-filters. Whether the index returns positional record properties is unread. |
| 2 | SymbolNavigationEngine.GetSymbolInfo (SymbolNavigationEngine.cs) | QuickInfoService.GetQuickInfoAsync(Document, int); FCO/QuickInfo/QuickInfoService.cs:18,34 | keep | L: parity. Ours already uses SymbolFinder.FindSymbolAtPositionAsync as its fallback. | Snippet-to-symbol resolution, the structured DTO (Modifiers, DefinedAtLine, ContainingNamespace) and the error hints. QuickInfo returns display sections, not fields. | M | source-read | QuickInfoService is a public abstract class with a public overload. Doc summary is regex-extracted from XML in ours. |
| 3 | SymbolNavigationEngine.FindAllImplementations (SymbolNavigationEngine.cs) | SymbolFinder.FindImplementationsAsync, FindDerivedClassesAsync, FindDerivedInterfacesAsync; WCP/FindSymbols/SymbolFinder_Hierarchy.cs:230,266,302 | call-public | M: ours already calls the first two. For an interface target it never calls FindDerivedInterfacesAsync, so derived interfaces are missing (the Roslyn overload returns class and struct types only). | Nothing material | S | source-read | The type is resolved by simple name and the first match across projects wins, with no ambiguity refusal. Both Roslyn calls filter to accessible types. |
| 4 | SymbolNavigationEngine.VerifyInterfaceCompleteness (SymbolNavigationEngine.cs) | CSharpImplementInterfaceCodeFixProvider (CS0535, CS0737, CS0738); ACS/ImplementInterface/ | keep | L: the code fix repairs the gap, it does not report it. | The per-implementor, per-member coverage report. Ours uses FindImplementationForInterfaceMember, which is public compiler API. | S | source-read | Unread: provider file not opened, only the catalogue row. Implementors come from SymbolFinder.FindImplementationsAsync, which is accessible-only and class/struct-only. Compiling code is always complete, so the report mostly confirms that. |
| 5 | SymbolNavigationEngine.FindExtensionMethods (SymbolNavigationEngine.cs) | ExtensionMemberImportCompletionHelper; FCO/Completion/Providers/ImportCompletionProvider/ExtensionMemberImportCompletionHelper.cs (internal static) | keep | L: parity. The helper is caret-driven and works on a receiver type at a position, within a project cone, for unimported namespaces. | Whole-solution search by type name, receiver matching through the base and interface chain, DefiningClass and Line in the DTO | L | source-read | Only the head of the helper was read. Ours matches receivers by simple name text and scans only static class declarations with a `this` parameter. The Roslyn helper's name suggests extension-member coverage, hypothesis from the name. |
| 6 | SymbolNavigationEngine.FindReadonlyFieldCandidates (SymbolNavigationEngine.cs) | CSharpMakeFieldReadonlyDiagnosticAnalyzer (IDE0044); ANC/MakeFieldReadonly/CSharpMakeFieldReadonlyDiagnosticAnalyzer.cs, base ANO/MakeFieldReadonly/AbstractMakeFieldReadonlyDiagnosticAnalyzer.cs | call-public | H: ours is syntactic, per file. It counts an assignment inside any constructor as safe, including a lambda in a ctor. It misses `++`, ref and out writes and writes through another instance. It skips static fields and fields without an explicit `private`. Roslyn uses operation data-flow (IsFieldWrite at lines 253-270) and also excludes mutable structs, ThreadStatic, DataMember and InlineArray fields. | The unconditional run. The analyzer is gated by the PreferReadonly option (lines 221-227). Ours also returns ClassName and FieldType in one DTO. | M | source-read | Run through CompilationWithAnalyzers. Roslyn scans the whole compilation, so a file-scoped result needs a location filter. The analyzer has a matching code fix, CSharpMakeFieldReadonlyCodeFixProvider (ACS/MakeFieldReadonly/). Hypothesis from source: the misses listed in Gain were not run. |
| 7 | SymbolNavigationEngine.GetNamesInScope (SymbolNavigationEngine.cs) | Recommender.GetRecommendedSymbolsAtPositionAsync; WCP/Recommendations/Recommender.cs:35,45 | keep | L: ours already uses SemanticModel.LookupSymbols. Roslyn would add context filtering (viable symbols only). | Unfiltered name list for the closest-name hint, position clamping against a committed model, a cheap call | S | source-read | Unread: the Recommender body. Using it would change the candidate set that feeds the CS0103 hint. |
| 8 | SymbolNavigationEngine.GetTypeMembersDetail, GetFileUsingContext, GetEnclosingTypeName (SymbolNavigationEngine.cs) | none | none | n/a | n/a | n/a | source-read | D12 row: read-only data helpers with no Features operation. GetTypeMembersDetail walks GetMembers up the BaseType chain. GetFileUsingContext collects usings and `global using` directives by syntax. GetEnclosingTypeName takes the first TypeDeclarationSyntax ancestor. The only internal counterpart is IAddImportsService (WSU/Workspace/Core/LanguageServices/AddImports/), not read beyond the file head. SemanticModel.GetImportScopes (compiler API) is unread because the snapshot has no Compilers folder. |
| 9 | SymbolNavigationEngine.ResolveCallGraphMethod (public overload taking candidates) (SymbolNavigationEngine.cs) | none | none | n/a | n/a | n/a | source-read | Snippet and overload disambiguation with retry hints, which is our own tool contract. Roslyn call hierarchy starts from a caret symbol. |
| 10 | SymbolNavigationEngine.GetCallGraph (SymbolNavigationEngine.cs) | AbstractCallHierarchyService.SearchOutgoingCallsAsync; FCO/CallHierarchy/AbstractCallHierarchyService.cs:218-270 (service interface ICallHierarchyService is internal) | copy | M: ours follows only InvocationExpressionSyntax whose target is a method. Roslyn walks IOperation roots and also reports object creations (constructors), property, event and field references, and operation roots outside the body syntax. | Snippet-resolved root, depth-limited tree DTO with visited-set cycle guard, in-source-only callee filter | M | source-read | The copy is about 60 lines (GetOperationRootsAsync, GetReferencedSymbol). The alternative is call-reflection on ICallHierarchyService, which is MEF-exported by CSharpCallHierarchyService (FCS/CallHierarchy/). The recursion stays ours. |
| 11 | SymbolNavigationEngine.GetReverseCallGraph (SymbolNavigationEngine.cs) | SymbolFinder.FindCallersAsync; WCP/FindSymbols/SymbolFinder_Callers.cs:23,32 | call-public | M: ours is a hand-rolled FindReferences plus GetEnclosingSymbol walk with a manual interface-member pass. It keeps only callers that are IMethodSymbol, so field-initializer callers are dropped. Roslyn returns SymbolCallerInfo with an IsDirect flag. | Per-level dedupe by display string, our depth recursion (one FindCallersAsync call per level), interface-union semantics in the DTO | M | source-read | CallingSymbol can be a field, which the DTO would have to represent or skip. Unread: FindReferencingSymbolsAsync (the helper behind FindCallersAsync). |
| 12 | SolutionStructureEngine.FixMismatchedNamespaces (ProjectStructureEngine.cs) | CSharpChangeNamespaceToMatchFolderCodeFixProvider (IDE0130); ACS/MatchFolderAndNamespace/CSharpChangeNamespaceToMatchFolderCodeFixProvider.cs, base Analyzers/Core/CodeFixes/MatchFolderAndNamespace/AbstractChangeNamespaceToMatchFolderCodeFixProvider.cs:40-64 | call-public | H: ours rewrites only the first namespace name and updates no using directives or qualified names elsewhere, so consumers break. The Roslyn fix goes through public Renamer.RenameDocumentAsync (WCP/Rename/Renamer.cs) with new folders, which syncs the namespace and updates references. | Single-document DocumentEditResult with chokepoint EOL and formatting, our ToolTargetIneligible refusal and hint, expected namespace from path relative to the project dir. The fix needs an applicable diagnostic: the analyzer is option-gated and skips nested or multiple namespaces. | M | source-read | The result is a multi-document Solution change, so the response shape and write path change. The analyzer's expected-namespace rule (TryBuildNamespaceFromFolders) is internal and was not opened. |
| 13 | SolutionStructureEngine.PreviewMoveFileToNamespaceFolder (ProjectStructureEngine.cs) | MoveFileCodeAction in CSharpSyncNamespaceCodeRefactoringProvider; FCO/CodeRefactorings/SyncNamespace/AbstractSyncNamespaceCodeRefactoringProvider.MoveFileCodeAction.cs:26-122 (provider FCS/CodeRefactorings/SyncNamespace/CSharpSyncNamespaceCodeRefactoringProvider.cs) | call-public | M: ours strips the default namespace with a plain StartsWith (no segment boundary) and uses the first namespace. Roslyn offers existing-folder candidates (A.B as well as A/B) and skips generated code and MiscellaneousFiles. | The MOVE_REQUIRED message with an absolute expected path, no-namespace and project-dir refusal texts, preview-only contract | M | source-read | The Roslyn action yields folders and a remove-plus-add document, not a disk path. Unread: State.CreateAsync (eligibility). A sibling provider action, change namespace, is the row 12 route. |
| 14 | SolutionStructureEngine.FindStructuralSmells (ProjectStructureEngine.cs) | IDE0090 CSharpUseImplicitObjectCreationDiagnosticAnalyzer (ANC/UseImplicitObjectCreation/), IDE0300 CSharpUseCollectionExpressionForArrayDiagnosticAnalyzer (ANC/UseCollectionExpression/), IDE0074 CSharpUseCompoundCoalesceAssignmentDiagnosticAnalyzer (ANC/UseCompoundAssignment/) | keep | M: three of the Verbosity sub-rules (target-typed new, empty array, `??=`) would become semantic. Ours compares type text (`vds.Type.ToString() == oce.Type.ToString()`) and matches `x == null` as text. | The other rules have no counterpart (MULTI_TYPE, NAME_MISMATCH, NAMEOF_CANDIDATE, LEGACY_GUARD, THREAD_SAFETY, TIME_ABSTRACTION, GENERIC_EXCEPTION). Also the line-text report format, IsRuleEnabled config, per-rule filter enum and project and file scoping. | M | source-read | Only the three analyzer class headers were opened. The legacy guard and generic Exception rules map to SDK analyzers CA1510 to CA1512 and CA2201 (D13, named from memory, not in the clone). IDE0082 and IDE0280 cover other nameof shapes and are unread. |
| 15 | SolutionStructureEngine.GetPublicApiSurface, DetectBreakingChanges (ProjectStructureEngine.cs) | none in the IDE set (PublicApiAnalyzers RS0016, RS0017 and RS0037 are a separate package) | none | n/a | n/a | n/a | source-read | D12 row. A grep for RS0016 over the snapshot src found nothing, so the counterpart is outside D2 and is only named here. Ours is syntax-only (modifier text per declaration) and diffs by `Type\|Signature` string key. The Roslyn analyzer uses PublicAPI.Shipped.txt files, which is a different baseline model. |
| 16 | SolutionStructureEngine.ConvertToBackgroundService (ProjectStructureEngine.cs) | none (ImportAdder, WCP/Editing/ImportAdder.cs, could replace the hand-built `using Microsoft.Extensions.Hosting`) | none | n/a | n/a | n/a | source-read | Features has no host-service conversion. CSharpImplementAbstractClassCodeFixProvider (ACS/ImplementAbstractClass/, CS0534) is catalogue-only and unopened. It could stub the ExecuteAsync override but would emit a throw body, not our loop. Ours already refuses a base class that is not an interface. |
| 17 | SolutionStructureEngine.FindCircularDependencies, FindCircularTypeReferences, DetectLayerViolations (ProjectStructureEngine.cs) | none | none | n/a | n/a | n/a | source-read | D12 row: graph cycle and layer-rule analyses, no IDE analyzer for any of them. FindCircularDependencies is a type-level Tarjan SCC over symbols. FindCircularTypeReferences matches ctor-parameter types by simple class name, so same-named types in different namespaces merge. DetectLayerViolations reads using directives against a hardcoded namespace-segment table. The XML doc of FindCircularTypeReferences says FindCircularDependencies checks project references, but its code builds a type graph. |
| 18 | SolutionStructureEngine.FindNamespacePathMismatches (ProjectStructureEngine.cs) | CSharpMatchFolderAndNamespaceDiagnosticAnalyzer (IDE0130); ANC/MatchFolderAndNamespace/CSharpMatchFolderAndNamespaceDiagnosticAnalyzer.cs, base ANO/MatchFolderAndNamespace/AbstractMatchFolderAndNamespaceDiagnosticAnalyzer.cs:53-129 | keep | L: parity on the core check. Ours already shares FolderNamespace with the namespace tools. | Ours reports more: DuplicateTypeAtMismatchedPath errors, GlobalNamespace, PartialClassAcrossNamespaces, MultipleNamespacesInFile and the solution-wide summary. The analyzer is gated by PreferNamespaceAndFolderMatchStructure, needs ProjectDir and RootNamespace global options, and skips nested or multi-namespace files. | M | source-read | It could serve as a cross-check of the expected-namespace rule. The rule itself (PathMetadataUtilities.TryBuildNamespaceFromFolders) is internal and was not opened. |
| 19 | SolutionStructureEngine.FindUnusedReferences (ProjectStructureEngine.cs) | UnusedReferencesRemover.GetUnusedReferencesAsync; FCO/UnusedReferences/UnusedReferencesRemover.cs:25-62 (internal static; service IUnusedReferenceAnalysisService is internal) | copy | H: ours only reports CompilationReference (project) entries, despite the summary saying NuGet packages, so unused packages are never found. Used assemblies come from a per-node GetSymbolInfo scan. Roslyn uses Compilation.GetUsedAssemblyReferences and handles transitive project, package and assembly references (lines 20-23, 73-83). | No-restore operation: the package leg needs obj/project.assets.json. Ours returns bare assembly names for project references only. | M | source-read | A minimal swap of the used-assembly set for compilation.GetUsedAssemblyReferences fixes the project-reference leg at effort S (compiler API, public, but not opened in the snapshot, which has no Compilers). The ProjectAssetsReader (FCO/UnusedReferences/ProjectAssets/ProjectAssetsReader.cs) is internal and was only grepped. |
| 20 | SolutionStructureEngine.GetProjectDependencies, CheckPackageInconsistency, CheckConsistency, GetProjectFrameworkSummary, CreateProject, SplitProjectByFolder (ProjectStructureEngine.cs) | none | none | n/a | n/a | n/a | source-read | D12 row: csproj XML or regex reads (PackageReference, TargetFramework), `dotnet new` and `dotnet sln add` child processes, and a project-name prefix heuristic. This is MSBuild and NuGet domain, outside the Features, Analyzers and Workspaces catalogue. ProjectReferences are already read from Roslyn Project. SplitProjectByFolder is a stub that always throws ToolNotImplementedException (the TODO is in source). |

Notes: all 30 operations appear. Rows 10, 11, 14 and 15 rest on opened class headers or partial reads of the counterpart (stated per row). Not opened: Features ImplementInterface provider bodies, FindReferencingSymbolsAsync, the Recommender body, QuickInfo providers, the PreferReadonly and PreferNamespaceAndFolderMatchStructure option defaults. Not verified: whether `ProjectStructureEngine.cs` has other public members beyond the 17 listed (private helpers' accessibility was not checked). Hypotheses from source, not run: row 6 misses (`++`, ref/out, other-instance writes, static and implicit-private fields), row 3 missing derived interfaces, row 10 invocation-only walk, row 11 field-initializer callers dropped. No SDK (CAxxxx) or PublicApiAnalyzers counterpart is in the clone; they are named in Notes only (D13).

### Step 4b rows

Same path abbreviations as Step 2 (WCP, WSU, FCO relative to the pin snapshot `src` folder); engine files are in `RoslynSentinel.Engines.Basic/`. `SymbolNavigationEngine.cs` was read from a working tree with peer edits.

| # | Engine.Operation | Roslyn counterpart (type; path at pin) | Route | Gain | Loss | Effort | Confidence | Notes |
|---|---|---|---|---|---|---|---|---|
| 1 | SymbolNavigationEngine.FindCallers, FindCallersWithTarget (Engines.Basic/SymbolNavigationEngine.cs) | SymbolFinder.FindCallersAsync; WCP/FindSymbols/SymbolFinder_Callers.cs | keep | L: parity (ours already calls SymbolFinder.FindReferencesAsync) | Type targets (Roslyn returns [] unless the symbol is event, method, property or field, lines 81-94), per-site line snippet, nearest-member attribution, file:line dedupe, typed not-found with candidates | S | source-read | Gain would be indirect-call info (isDirect) only. FindCallers is a wrapper over FindCallersWithTarget, so one row. |
| 2 | SymbolNavigationEngine.FindImplementationsForMember (same file) | AbstractFindUsagesService.FindSourceAndMetadataImplementationsAsync (private static); FCO/FindUsages/AbstractFindUsagesService_FindImplementations.cs:169-221 | copy | M: adds overrides of every interface-member implementation (lines 186-193) and drops the abstract base from an override result (lines 154-164) | Typed ToolTargetIneligible refusals (sealed/static/non-implementable), did-you-mean not-found detail, ImplementationInfo shape | S | source-read | Ours unions FindImplementationsAsync, FindOverridesAsync and FindDerivedClassesAsync by hand, but skips overrides for an interface-member target. Roslyn method is private, so copy not call. |
| 3 | SymbolNavigationEngine.TraceVariableLifetime (same file) | ReferenceLocation.SymbolUsageInfo and IsWrittenTo (internal), SymbolUsageInfo, ValueUsageInfo; WCP/FindSymbols/ReferenceLocation.cs:45-50, WSU/Compiler/Core/Extensions/SymbolUsageInfo.cs, ValueUsageInfo.cs | call-reflection | M: semantic read/write/ref/out classification; ours DetermineAccessKind compares assignment LHS text, so `x += 1` and `x++` are not Write and any reference under a return is "Return" | Capture, Return and Declaration labels, ContextStack, IsInLoop/IsInConditional, line-neighbourhood declaration targeting and ambiguity warning | M | source-read | Ours already uses SymbolFinder.FindReferencesAsync and AnalyzeDataFlow. Only the access-kind leg has a counterpart. Unread: the ValueUsageInfo computation; the compound-assignment gap is a hypothesis from source. |
| 4 | SymbolNavigationEngine.GetTypeHierarchy (same file) | AbstractTypeHierarchyService (internal) over public SymbolFinder.FindDerivedClassesAsync, FindDerivedInterfacesAsync, FindImplementationsAsync; FCO/TypeHierarchy/AbstractTypeHierarchyService.cs, WCP/FindSymbols/SymbolFinder_Hierarchy.cs:212-331 | call-public | M: derived interfaces of an interface target (ours lists implementers only); IsAccessible filter | By-name resolution with projectName scope, did-you-mean NotFound, BaseClassChain and AllInterfaces, IsAbstract/IsSealed flags in the report | S | source-read | Ours resolves the type with GetSymbolsWithName(...).FirstOrDefault, so a type name declared twice silently takes the first. Already calls SymbolFinder for derived and implementing types. |
| 5 | SymbolNavigationEngine.GetContainerMembers (same file) | AbstractNavigationBarItemService (internal navbar model); FCO/NavigationBar/AbstractNavigationBarItemService.cs | keep | L: parity | Signature text per member, container targeting by name and snippet, enum member listing, 1-based line ranges, typed not-found | L | source-read | The Roslyn item is an editor dropdown model with spans; only the abstract base was opened, not the C# service (unread). |
| 6 | SymbolNavigationEngine.GetMemberSource (same file) | none; no Roslyn feature returns one member's source by name | none | - | - | - | source-read | Name, container and snippet resolution plus a 200-line cap, over syntax only. |
| 7 | SymbolNavigationEngine.FindStructuralInterfaceMatches (same file) | none; no IDE analyzer or feature finds classes that match an interface without declaring it | none | - | - | - | source-read | ImplementInterface (generation) was not opened. Uses compiler API GetSymbolsWithName and a 5000-class cap. |
| 8 | SymbolNavigationEngine.DescribeNameOnlyCandidates, BuildFindReferencesNextCall, TryGetEnumMemberContainerName, IsEnumContainer, PreferImplementableMember, PreferClassMember, BuildAmbiguousCandidates, DescribeCandidateLocations (same file) | none; target-resolution helpers and message builders | none | - | - | - | source-read | D12 shared row. Read: the first six and BuildAmbiguousCandidates (a forwarder to UsageTargetResolver). DescribeCandidateLocations only by header and outline. |
| 9 | DiscoveryEngine.FindAllThrowSites (Engines.Basic/DiscoveryEngine.cs) | none; no Features or IDE feature lists throw sites | none | - | - | - | source-read | Syntax walk. The exception type is the expression text (`throw ex` gives "ex") and a bare rethrow is skipped. IThrowOperation is compiler API, not Features. |
| 10 | DiscoveryEngine.FindObjectCreationSites (same file) | SymbolFinder.FindReferencesAsync on the constructors; ConstructorSymbolReferenceFinder (internal, lines 84-89, 148 handle implicit `new()`); WCP/FindSymbols/FindReferences/Finders/ConstructorSymbolReferenceFinder.cs | call-public | H: ours matches the type name by substring, so `Foo` hits `FooBar`, and resolves implicit `new()` only for a typed declaration or an assignment (not arguments, returns, initializers); Roslyn is semantic, alias-aware and includes collection constructors | Substring and any-namespace matching, sortByFrequency, filePath/projectName scope, the ArgumentCount field | M | source-read | A switch needs the typeName resolved to a symbol first (SymbolFinder.FindSourceDeclarationsAsync), which changes the contract from substring to exact type. |
| 11 | DiscoveryEngine.GetPublicApiSurface (same file) | none in Features or IDE; RS0016/RS0017 PublicApiAnalyzers are a separate NuGet, not in the pin (D13) | none | - | - | - | source-read | Known gaps in ours (from source): interface members carry no modifiers so they are skipped; enums, delegates, fields, events and nested types are not reported; a protected-internal type is not matched (hypotheses, not run). A semantic walk of INamespaceSymbol is compiler API, not Features. |
| 12 | DiscoveryEngine.FindBestInsertionPoint (same file) | CSharpDeclarationComparer and CodeGenerationHelpers.GetInsertionIndex (internal); WSU/Workspace/CSharp/CodeGeneration/CSharpDeclarationComparer.cs, WSU/Workspace/Core/CodeGeneration/CodeGenerationHelpers.cs:188 | copy | L: parity; Roslyn also orders indexers, operators, conversions, delegates, and only auto-places when the members are already grouped | Line-number result, empty-type brace rule, memberKind validation and hint, single-container refusal | M | source-read | Ours: fields, constructors, destructors, properties, events, methods, nested types. Roslyn comparer differs slightly (indexer before property, nested types by kind). |
| 13 | DiscoveryEngine.FindTodoFixmeComments (same file) | none; the pin has no TodoComments service (a grep of src found only a test file and FunctionId.cs) | none | - | - | - | source-read | Trivia walk with a keyword whole-word regex. |
| 14 | DiscoveryEngine.PreviewRenameImpact (same file) | Renamer.RenameSymbolAsync (public, throws ArgumentException on an unresolved conflict) and internal ConflictResolution (RelatedLocations, ErrorMessage); WCP/Rename/Renamer.cs:41-65, 153, WCP/Rename/ConflictResolution.cs | call-public | M: the affected-file set and conflict failure come from the real rename engine (override and interface cascade, conflicts); ours counts raw references | Needs a newName (ours has none, so a placeholder is used), docCommentId resolution path, reference and test-file counts, cost (a full rewrite) | M | source-read | Structured conflict kinds need call-reflection on the internal ConflictResolution. Ours already calls SymbolFinder.FindReferencesAsync. |
| 15 | DiscoveryEngine.FindAttributeUsages (same file) | SymbolFinder.FindReferencesAsync on the attribute type, as FindTypesByAttribute here already does; WCP/FindSymbols/SymbolFinder_FindReferences_Current.cs | call-public | M: ours matches the last name segment as text, so same-named attributes in other namespaces match and aliased or global-using spellings are missed; the owner kind is "Unknown" for assembly and other targets | The hasAttribute co-filter, no-compilation speed, the LocateSymbol enrichment (DocCommentId, project), Parameter owner kind | M | source-read | Ours also calls LocateSymbolAsync once per attribute site (N+1). The attribute type must be resolved first (ResolveAttributeTypes already does). |
| 16 | DiscoveryEngine.FindMethodsByReturnType (same file) | SymbolFinder.FindSourceDeclarationsAsync(Solution, Func<string,bool>, SymbolFilter); WCP/FindSymbols/SymbolFinder_Declarations_CustomQueries.cs:34 | call-public | L: parity; replaces a per-project GetSymbolsWithName walk | SearchResult shape, file:line dedupe across multi-target projects, source-only filter | S | source-read | Return-type test stays ours (substring on name or display string). The doc comment mentions a syntax-walk fallback that no longer exists in the code. |
| 17 | DiscoveryEngine.FindTypesByAttribute (same file) | SymbolFinder.FindReferencesAsync; WCP/FindSymbols/SymbolFinder_FindReferences_Current.cs | keep | L: already calls it | Namespace-qualified and metadata attribute resolution (ResolveAttributeTypes), real-application filter (AttributeSyntax name span), project scope | S | source-read | Roslyn's FindSourceDeclarationsAsync finds source types only, so it cannot replace the attribute-type resolver. |
| 18 | TypeConsumersEngine.Analyze, AnalyzeSolution (static) (Engines.Basic/TypeConsumersEngine.cs) | SymbolFinder.FindReferencesAsync per declared type; WCP/FindSymbols/SymbolFinder_FindReferences_Current.cs | keep | L: parity | One parallel semantic walk per project instead of one FindReferences per type, production/test split, UsedByTypes, multi-target twin skip, progress, the TypePlacementPlanner | L | source-read | The planning leg (PlacementGraph, TypePlacementPlanner) has no counterpart. |
| 19 | TypeConsumersEngine.SuggestPlacement, SuggestPlacementForSolution (static) (same file) | none; GenerateType only adds a project reference to a destination the caller chose (FCO/GenerateType/AbstractGenerateTypeService.Editor.cs:368-379) | none | - | - | - | source-read | The narrowest-project search is a project-graph query (PlacementGraph.Narrowest). MoveTypeToFile and SyncNamespace were not opened for this row, only the GenerateType file. |

Notes: all 29 operations appear (SymbolNavigationEngine part b rows 1-8, with FindCallers and FindCallersWithTarget sharing row 1 and eight helpers in row 8; DiscoveryEngine rows 9-17; TypeConsumersEngine rows 18-19). Oversized private helpers of SymbolNavigationEngine (SameType, SameParameters, DeclaresPublicInstanceMatch) were excluded as non-public. Not opened: the C# navbar service (row 5), the ImplementInterface provider (row 7), the DescribeCandidateLocations body (row 8), the `ValueUsageInfo` computation (row 3), and how `Renamer` surfaces conflict kinds beyond `ConflictResolution`'s field list (row 14). Unchecked hypotheses from source only: the row 11 gaps and the row 3 compound-assignment gap.

### Step 5a rows

Same path abbreviations as Step 2 (FCS, FCO, ANC, ANO, WCP, WSU relative to the pin snapshot `src` folder). Engine files are in the project folder named in each row (`RoslynSentinel.Engines.Basic/` unless shown).

| # | Engine.Operation | Roslyn counterpart (type; path at pin) | Route | Gain | Loss | Effort | Confidence | Notes |
|---|---|---|---|---|---|---|---|---|
| 1 | TestRunEngine.Run (Engines.Basic/TestRunEngine.cs) | RunTestsHandler, VsTestRunner, DotnetCliHelper; `LanguageServer/Microsoft.CodeAnalysis.LanguageServer/Testing/RunTestsHandler.cs`, `DotnetCliHelper.cs` | keep | L: parity | Per-project `dotnet test` with its own TRX, scope/filter/suite handling, BuildGate, worktree remap, typed refusals (scope=file, no test projects) | L | source-read | Roslyn's handler takes one document, runs `dotnet build` (line 165), then drives vstest through VsTestRunner. It is a language-server app type, so it could only be copied. I opened the handler by grep only and did not open VsTestRunner. |
| 2 | TestRunEngine.ClassifyOutcome, AggregateOutcome, DetectFileLock, BlameHangArguments, ParseHungTestName, ParseFixtureTearDownFailures, PrependTearDownFailures, InvalidFilterDetail, IsInvalidFilterDetail, NoTrxDetail, ParseTrx (same file) | none; no TRX, blame-hang or test-outcome helper in Features (`*Trx*`, `*TestRun*`, `*Git*` globs under Features: no hits) | none | - | - | - | source-read | D12 shared row: test-run result parsing, no Roslyn domain. These helpers were read by name and outline only; the bodies of 10 of them are unread. |
| 3 | DocTrailerEngine.ScanTrailers, ValidateId, TryFindDocPaths, CloseDoc (Engines.Basic/DocTrailerEngine.cs) | none; repo-doc and git-trailer bookkeeping (markdown close/move, link rewrite) | none | - | - | - | source-read | D12 shared row. Only the outline was read, so the method bodies are unread. |
| 4 | BuildEngine.RunQuickBuild (Engines.Basic/BuildEngine.cs) | IDiagnosticAnalyzerService.ForceRunCodeAnalysisDiagnosticsAsync (internal workspace service, "Run Code Analysis"); FCO/Diagnostics/IDiagnosticAnalyzerService.cs, FCO/Diagnostics/Service/DiagnosticAnalyzerService_ForceCodeAnalysisDiagnostics.cs | keep | M: analyzer and IDE diagnostics, source-generated documents (line 46), editorconfig severities | The compile-only verdict that matches `dotnet build` (it wraps DiagnosticEngine), the zero-projects refusals with facts, the Succeeded/Failed mapping, error and warning summaries | M | source-read | The call route would be call-reflection (internal service). Same trade-off as rows 7-9, so I did not split the verdict. |
| 5 | BuildEngine.ParseDiagnostics (same file) | none; Roslyn parses no MSBuild console output (`Workspaces/MSBuild/BuildHost/MSBuild/Logging/` uses a logger, not text parsing) | none | - | - | - | source-read | Static regex parse of `dotnet build` stdout. |
| 6 | BuildEngine.RunFullBuild (same file) | none; ProjectBuildManager at `Workspaces/MSBuild/BuildHost/Build/ProjectBuildManager.cs` only does a design-time build (line 31 DesignTimeBuild, line 49 SkipCompilerExecution=true, targets Compile and CoreCompile) | none | - | - | - | source-read | We run a real `dotnet build` (child process, BuildGate, isolation, artifacts path). Roslyn's MSBuild host evaluates projects and never compiles. |
| 7 | DiagnosticEngine.GetFileDiagnostics (Engines.Basic/DiagnosticEngine.cs) | IDiagnosticAnalyzerService.GetDiagnosticsForSpanAsync, GetDiagnosticsForIdsAsync; FCO/Diagnostics/IDiagnosticAnalyzerService.cs, FCO/Diagnostics/Service/DiagnosticAnalyzerService_GetDiagnosticsForSpan.cs | keep | M: analyzer, IDE and editorconfig-severity diagnostics, which ours never produces. Ours is compiler diagnostics plus DiagnosticSuppressor handling only | Raw `SemanticModel.GetDiagnostics` per tree, which matches the build verdict. Also the DiagnosticInfo shape (Roslyn returns DiagnosticData) and the missing-file typed error. | M | source-read | Reachable only by reflection (call-reflection). I read the interface in full and grepped the span file only. |
| 8 | DiagnosticEngine.GetProjectDiagnostics (same file) | IDiagnosticAnalyzerService.GetDiagnosticsForIdsAsync, GetProjectDiagnosticsForIdsAsync; same path as row 7 | keep | M: same as row 7, plus project-level diagnostics with no location | Same as row 7. Also ProjectNotFound with candidates. | M | source-read | Roslyn runs compilation-end analyzers here (interface remark, lines 61-65), so cost differs a lot. |
| 9 | DiagnosticEngine.GetSolutionDiagnostics (same file) | IDiagnosticAnalyzerService.ForceRunCodeAnalysisDiagnosticsAsync per project; FCO/Diagnostics/Service/DiagnosticAnalyzerService_ForceCodeAnalysisDiagnostics.cs | keep | M: same as row 7 | Blazor generator false-positive filter (CS0234/CS0246/CS0103), errors-first cap with the SENTINEL-TRUNCATED entry, Hidden filter, ErrorFilePaths, relative paths | M | source-read | Roslyn always runs suppressors (line 76), which matches our GetCompilerDiagnosticsAsync suppressor handling. |
| 10 | TestCategoryTaggingEngine.Plan, PlanForSolution, FormatAttribute (Engines.Basic/TestCategoryTaggingEngine.cs) | none; no test-categorisation feature in Features or Analyzers | none | - | - | - | source-read | D12 shared row. PlanCoreAsync and BuildProjectPlan were read (compilation-based reference collection, share thresholds, stale-category planning). FormatAttribute builds the attribute text with a marker comment. |
| 11 | TestCategoryApplyEngine.Apply (Engines.Basic/TestCategoryApplyEngine.cs) | SyntaxGenerator.AddAttributes; WCP/Editing/SyntaxGenerator.cs (line 1157) | keep | L: parity | Same-line marker comment, removal of stale generated attributes, per-project atomic ValidateAndApply, skip reporting | M | source-read | ApplyProject builds new text via TestCategoryTextEditor.Apply (not opened) and goes through the write chokepoint. SyntaxGenerator.AddAttributes does not do text-level trivia placement or removal. |
| 12 | InventoryEngine.GetCodeInventory, GetCodeInventoryAsync2 (Engines.Basic/InventoryEngine.cs) | INavigationBarItemService (internal ILanguageService) and CSharpSolutionExplorerSymbolTreeItemProvider; FCO/NavigationBar/INavigationBarItemService.cs, FCS/SolutionExplorer/CSharpSolutionExplorerSymbolTreeItemProvider.cs | keep | M: structs, records, enums, delegates, fields and nesting (ours lists only `ClassDeclarationSyntax`, interface, method and property names) | The flat name-list report shape, syntax-only cost (no semantic model), the file-miss error with disk facts | M | source-read | Roslyn's LS `DocumentSymbolsHandler` (`LanguageServer/Protocol/Handler/Symbols/DocumentSymbolsHandler.cs`, line 61) gets the service by `project.Services.GetService`, so it would be call-reflection. The two operations have identical bodies (read), so one is a duplicate. Roslyn's solution-explorer provider was read only to line 80. |
| 13 | CompilationWarmupEngine.Run (Engines.Core/CompilationWarmup/CompilationWarmupEngine.cs) | none; the only Roslyn "warmup" hits are import-completion caches | none | - | - | - | source-read | Already uses the public `Project.GetCompilationAsync` and `ProjectDependencyGraph.GetTopologicallySortedProjects`. Pure cache priming, no Roslyn feature. |
| 14 | GitEngine.Tag, Config, Stash, Worktree, TryGetGitRoot, StageHunks (RoslynSentinel.Git/GitEngine.cs) | none; no git domain in Features, Workspaces or LanguageServer (`*Git*` glob under Features: no hits) | none | - | - | - | source-read | D12 shared row: git CLI and IO. Only TryGetGitRoot was read in full (path walk, solution-root precedence). The other five were read by outline and signature. |

Notes: DiagnosticEngine and InventoryEngine overlap no IDE analyzer in ANC or ANO: ours is compiler diagnostics plus suppressors, and inventory is a name list. The `IDiagnosticAnalyzerService` verdict (`keep`, with call-reflection as the only route) rests on reading the interface and the ForceRun file only. The span, ids and compilation-pair files were grepped, not read. There are no 2026-08 name-map rows in this slice. All 35 operations are listed (12+4+3+3+3+2+1+1+6). Row 12: GetCodeInventory and GetCodeInventoryAsync2 have identical bodies (duplicate).

### Step 5b rows

Same path abbreviations as Step 2 (FCS, FCO, ANC, ANO, WCP, WSU relative to the pin snapshot `src` folder). Engine files are in the project folder named in each row.

| # | Engine.Operation | Roslyn counterpart (type; path at pin) | Route | Gain | Loss | Effort | Confidence | Notes |
|---|---|---|---|---|---|---|---|---|
| 1 | ValidationEngine.ValidateDiff (Common/ValidationEngine.cs) | none for the diff step. The validate step is row 2. | none | - | - | - | source-read | Applies the diff through `DiffEngine.ApplyDiff`, then calls static `ValidateChanges`. Failures return RS001 (file not found) or RS003 (diff failed). Roslyn has no unified-diff parser. A grep for `unified`/`@@` under the snapshot found only the ChangeSignature `Unified*` argument types and LanguageServer UI categories. |
| 2 | ValidationEngine.ValidateChanges (3 overloads, one static), ValidateChangesWithCandidate (2 overloads, one static), ValidateChangesAgainstBaseline (static) (same file) | No validation counterpart. The nearest public APIs are `Project.GetCompilationAsync` (WCP/Workspace/Solution/Project.cs:525), `Solution.WithDocumentText` (Solution.cs:1288), `Solution.GetChanges` (Solution.cs:1702) and `ProjectDependencyGraph.GetProjectsThatTransitivelyDependOnThisProject` (ProjectDependencyGraph.cs:318). The nearest Features service is `DiagnosticAnalyzerService.GetDiagnosticsForIdsAsync` (FCO/Diagnostics/Service/DiagnosticAnalyzerService_RemoteOrLocalDispatcher.cs:154). | keep | L: parity. We already call the public Workspaces APIs. | Introduced-error delta against a baseline compilation, with a line-independent `DiagnosticKey` (Id, message, path). Transitive-dependent project expansion. New-file and removePaths candidates with project inference. Linked-document handling. A separate error baseline versus candidate base. The `ValidationCandidateResult` candidate solution. RS001/RS002 codes and the failure blob. | L | source-read | I read the engine fully and read Project.cs and the Solution.cs signatures. I read `DiagnosticAnalyzerService_RemoteOrLocalDispatcher.cs` only at the signature (grep), not its body. Roslyn's `CodeAction.GetOperationsAsync` and `Workspace.TryApplyChanges` apply changes without a compile gate. D13: no ANC/ANO overlap, because only `Severity == Error` compiler diagnostics are read and no analyzers run. |
| 3 | ValidationEngine.FindUncheckedPaths, BuildUncheckedFindings (same file) | none; "path has no document and no containing project" is our own policy. | none | - | - | - | source-read | D12 shared row. `SolutionProjectLocator.FindContainingProject` is a RoslynSentinel helper. Roslyn's `Solution.GetDocumentIdsWithFilePath` is already used. |
| 4 | ScopedOperationLedgerEngine.TryOpen, IsBlocked, RecordFix, RecordUndo, TryRelease, GetOpenEntries, ForceRelease (Common/ScopedOperationLedgerEngine.cs) | none; an in-memory, lock-guarded session ledger of call-site entries (`LedgerEntryBase`, `CallSiteLedgerEntry`). | none | - | - | - | source-read | D12 shared row. All 7 methods were read. It has no Roslyn domain, only a state machine over our own entries and messages. |
| 5 | DiffEngine.ApplyDiff (2 overloads) (Common/Snippets/DiffEngine.cs) | none for unified-diff apply. Roslyn applies `TextChange` lists with `SourceText.WithChanges`, which is in the Compilers package and not in the snapshot. Roslyn has no hunk parser, re-anchor or `DiffHunkAnalyzer`. | none | - | - | - | source-read | `SourceText.WithChanges` unread. Ours re-anchors hunks within a 60-line window, preserves mixed line endings and returns a `DiffHunkAnalyzer` report. 2026-08 consistency audit #3: `DiffEngine.CreateDiff` is the canonical diff. `ApplyDiff` is not one of the three diff producers. |
| 6 | DiffEngine.CreateDiff (static) (same file) | `Document.GetTextChangesAsync`, WCP/Workspace/Solution/Document.cs:441 (calls `SourceText.GetTextChanges` or `SyntaxTree.GetChanges`). Also `LongestCommonSubsequence`, WCP/Differencing/LongestCommonSubsequence.cs (internal), and `TextDifferenceTypes` (Line, Word, Character), WCP/Workspace/Solution/TextDifferenceTypes.cs. | keep | L: parity. Roslyn returns `TextChange` spans, not unified-diff text. | Hunk text in unified format (`--- Original`, `+++ Modified`, `@@`), line-ending-insensitive comparison, hunks with no context lines. | M | source-read | Possible `copy` (D4): Roslyn's LCS has bounded buffers and a max sequence length, so it could replace our `ComputeLcsMatches` O(n*m) table, which falls back to one big hunk above 16M cells. I read only the head of the LCS file, not its algorithm. `SourceText.GetTextChanges` is unread because it is in the Compilers package. |
| 7 | GitEngine.Diff, Show, Hunks (RoslynSentinel.Git/GitEngine.cs) | none; they wrap git CLI or libgit2 output (`_gitReader.GetPatchText`/`GetNameStatus`). `Hunks` parses a git diff into stageable hunk ids. | none | - | - | - | source-read | D12 shared row. `Diff` and `Hunks` were read; `Show` only by outline (hypothesis: same CLI wrapper). They are the fourth diff-related code path, but they only relay git's own text. |
| 8 | GitEngine.Status, FindIdenticalContentRenames, Log, Stage, Unstage, Commit, Abort, Revert, Reset, Branch, Checkout, Push, Fetch, Pull (same file) | none; git/IO operations with no Roslyn domain. | none | - | - | - | source-read | D12 shared row. Read: `FindIdenticalContentRenames` (delegates to `GitIdenticalContentRenames`). The rest were checked by outline and names only. |

Notes: the 2026-08 consistency audit #3 is in `docs/current/findings/closed/finding_roslyn_duplication_audit.md` line 108. The three diffs are `DiffEngine.CreateDiff` (canonical), `ComputeRenameHunks` (later removed from `BasicRefactoringEngine`, per a source comment) and `ComputeFormatHunks`, which is still in `BasicRefactoringEngine` (Step 2 row 16 proposes replacing it with `Document.GetTextChangesAsync`). ValidationEngine is the only Step 5b class with Roslyn-domain logic, and it already calls the public APIs, so its rows say `keep` and not `call-public`. The editor-side answer (`SourceText.GetTextChanges`, `Document.GetTextChangesAsync`, `IDocumentTextDifferencingService` at WCP/LinkedFileDiffMerging/DefaultDocumentTextDifferencingService.cs, the internal `LongestCommonSubsequence` and `EditDistance` at WSU/Compiler/Core/Utilities/EditDistance.cs) is left to Step 12. `EditDistance` is for string similarity, not line diffs, and its body was not read. Not checked: GitEngine method bodies other than Diff, Hunks and FindIdenticalContentRenames, the `Show` body, and Roslyn Compilers-package types (`SourceText`, `TextChange`).

### Step 6a rows

Same path abbreviations as Step 2 (FCS, FCO, ACS, ACO, ANC, ANO, WCP, WSU relative to the pin snapshot `src` folder). Engine files are in `RoslynSentinel.Engines.Advanced/`.

| # | Engine.Operation | Roslyn counterpart (type; path at pin) | Route | Gain | Loss | Effort | Confidence | Notes |
|---|---|---|---|---|---|---|---|---|
| 1 | StructuralRefactoringEngine.ConvertAbstractClassToInterface (Engines.Advanced/AdvancedStructuralEngine.cs) | none. The nearest is ExtractInterface (FCO/ExtractInterface/AbstractExtractInterfaceService.cs), which adds an interface and keeps the class. | none | - | - | - | source-read | Ours replaces the class with `I<Name>` and keeps only methods, with bodies nulled. Properties, fields and bodies are dropped, and derived-class base lists are not updated. |
| 2 | StructuralRefactoringEngine.ReplaceConstructorWithFactory (same file) | none. A glob for `*Factory*` and a name search under Features found only unrelated host factories. | none | - | - | - | source-read | Ours takes the first constructor (TODO in source), makes it private and adds `Create`. No `new T(...)` call sites are rewritten. |
| 3 | StructuralRefactoringEngine.ExtractSuperclass (same file) | ExtractClassWithDialogCodeAction (CodeActionWithOptions); FCO/ExtractClass/ExtractClassWithDialogCodeAction.cs. Options pattern: LanguageServer/Microsoft.CodeAnalysis.LanguageServer/Services/LspExtractClassOptionsService.cs | call-reflection | H: ours is a stub that copies public properties only and never rebases the derived class. Roslyn makes the new base class, adds it to the original type, pulls members up with type parameters, and supports a same-file option. | The `classNames[]` and `filePaths[]` shape (Roslyn takes one type), caller-chosen file path | M | source-read | Source comment: deliberately stubbed, decided 2026-10-22, "do not re-raise". This row records the route only. ExtractClassOptions (FCO/ExtractClass/ExtractClassOptions.cs) carries FileName, TypeName, SameFile and the members. |
| 4 | StructuralRefactoringEngine.InlineClass (same file) | none. No inline-class feature in Features (glob for `Inline*`: InlineMethod, InlineTemporary, InlineHints only). | none | - | - | - | source-read | 2026-08 #9 (keep, unique): D8 does not change it. The solution-wide type-reference rename uses public SymbolFinder. |
| 5 | StructuralRefactoringEngine.RunMicroRefactoring (same file) | Partial: UseImplicitTypeCodeRefactoringProvider (FCS/CodeRefactorings/UseExplicitOrImplicitType/), CSharpAddBracesCodeFixProvider (ACS/AddBraces/), IntroduceVariable constant action (FCO/IntroduceVariable/AbstractIntroduceVariableService.cs). No remove-braces or remove-unused-local action found. | keep | L: parity. Roslyn's type-to-var also covers foreach and deconstruction. | A line-number dispatcher over 5 ids. The AddBraces fix fires only when diagnostic IDE0011 is raised. Extract-constant uses a fixed name `ExtractedConstant`. | M | source-read | [Obsolete], no production caller, first-match by line. `RemoveUnusedValues` (ACO/RemoveUnusedParametersAndValues/) was only globbed. |
| 6 | StructuralRefactoringEngine.InlineField (same file) | none. InlineTemporaryCodeRefactoringProvider (FCS/CodeRefactorings/InlineTemporary/) requires a LocalDeclarationStatement (line 57), so fields are refused. | none | - | - | - | source-read | 2026-08 #6 (keep, no public API): D8 does not change it. The glob finds no field-inline action. |
| 7 | StructuralRefactoringEngine.InlineParameter (same file) | none. The nearest is InlineMethod (FCO/InlineMethod/AbstractInlineMethodRefactoringProvider.cs), which substitutes arguments per call site and does not remove a parameter. | none | - | - | - | source-read | 2026-08 #7 (keep, "not deep-read"): now read. Ours throws ToolNotImplementedException after finding the parameter, with a TODO in source, so it is a stub. D8 does not change it. |
| 8 | StructuralRefactoringEngine.ConvertMethodToIndexer (same file) | none. ReplaceMethodWithProperty (FCO/ReplaceMethodWithProperty/) is the nearest, and a glob for `*Indexer*` finds no convert action. | none | - | - | - | source-read | Ours converts the declaration only (getter only) and rewrites no callers. |
| 9 | StructuralRefactoringEngine.IntroduceField (same file) | IntroduceVariableCodeRefactoringProvider field and constant actions; FCS/IntroduceVariable/CSharpIntroduceVariableService_IntroduceField.cs, FCO/IntroduceVariable/AbstractIntroduceVariableService.cs | keep | L: parity. Roslyn offers an all-occurrences variant and insertion-order rules. | In a method body Roslyn offers a field only for constants (CreateConstantFieldActions), so our `private readonly` field for a non-constant expression has no Roslyn equivalent. Also the caller-chosen name and snippet targeting. | M | source-read | Hypothesis from reading, not run: when the expression uses a local or parameter, ours emits the field without an initializer and still replaces the expression, so the value is lost. Nearest-enclosing-expression fallback has a TODO in source. |
| 10 | StructuralRefactoringEngine.IntroduceParameter (same file) | CSharpIntroduceParameterCodeRefactoringProvider (plain CodeActions Refactor, Trampoline, Overload); FCO/IntroduceParameter/AbstractIntroduceParameterCodeRefactoringProvider.cs, IntroduceParameterDocumentRewriter.cs | call-public | H: ours edits only the containing method's parameter list, so every call site breaks. Roslyn rewrites call sites, adds trampoline and overload variants, and refuses invalid expressions (locals, attribute arguments, missing required arguments). | Caller-chosen parameter name (Roslyn auto-names, so a Renamer pass follows), snippet targeting, single-method scope | M | source-read | Provider read to line 190. The rewriter body (707 lines) was not read. Source comment admits "call sites in other files are not updated"; the in-file ones are not updated either. |
| 11 | StructuralRefactoringEngine.IntroduceVariable (same file) | IntroduceVariableCodeRefactoringProvider, AbstractIntroduceVariableService; FCO/IntroduceVariable/AbstractIntroduceVariableService.cs | call-public | M: all-occurrences action, query and expression-bodied-member contexts, constants and fields, var/explicit per editorconfig. Ours refuses a statement not directly inside a block. | `newVariableName` (Roslyn auto-names), exact-snippet targeting, paren-stripping, the AlreadyInTargetState outcome | M | source-read | Same finding as Step 2 row 10. D8 probed 2 actions with 0 errors. Ours falls back to the nearest enclosing expression (TODO in source), which Roslyn's span-based API avoids. |
| 12 | StructuralRefactoringEngine.MoveTypeToOuterScope (same file) | none. MoveTypeOperationKind has MoveType, MoveTypeNamespaceScope, RenameType and RenameFile only (FCO/CodeRefactorings/MoveType/MoveTypeOperationKind.cs). MoveType moves a nested type to a new file and makes the container partial (AbstractMoveTypeService.MoveTypeEditor.cs:299). | none | - | - | - | source-read | Same-file lift to namespace scope has no Roslyn feature. Ours does not rewrite `Outer.Nested` references. Step 2 row 2 covers the file-move case. |
| 13 | StructuralRefactoringEngine.ExtractMembersToPartial, ExtractMembersToPartialWithSource (same file) | none. Nearest: MakeTypePartial fix (ACO/MakeTypePartial/AbstractMakeTypePartialCodeFixProvider.cs, unread) and AddPartialModifiersToTypeChain in MoveTypeEditor. | none | - | - | - | source-read | 2026-08 #10 ("needs investigation, likely unique"): now resolved as none. Splitting selected members into a `.Partial.cs` is not a Roslyn feature. |
| 14 | CodeGenerationEngine.GenerateClassesFromJson (Engines.Advanced/CodeGenerationEngine.cs) | none. Features has only embedded-JSON parsing and detection (FCO/EmbeddedLanguages/Json/). | none | - | - | - | source-read | Pure string building from JsonDocument. All numbers become `double`, and property names are not checked for valid identifiers. |
| 15 | CodeGenerationEngine.GenerateConstructor (same file) | AbstractGenerateConstructorsCodeRefactoringProvider, GenerateConstructorWithDialogCodeAction, FieldDelegatingCodeAction; FCO/GenerateConstructors/AbstractGenerateConstructorsCodeRefactoringProvider.cs | call-reflection | H: ours uses private or readonly fields only and ignores auto-properties (finding #20, deferred). Roslyn picks writable fields and properties, adds null checks, and generates base-delegating constructors. | Whole-class one-call shape, `AlreadyInTargetState` when any constructor exists (Roslyn skips only an exactly matching one) | M | source-read | Intent path (lines 133-143) feeds `PickMembersResult(selectedAll: true)` to the dialog action, which is the non-interactive pattern. The dialog action returns null with no ILegacyGlobalOptionsWorkspaceService (lines 246-251). A plain call-public action exists when the span selects the fields (not probed). |
| 16 | CodeGenerationEngine.GenerateToString (same file) | none. Roslyn only has override stubs (GenerateOverridesWithDialogCodeAction, FCO/GenerateOverrides/) and AddDebuggerDisplay (FCO/AddDebuggerDisplay/). | none | - | - | - | source-read | A search for ToString under FCO/GenerateOverrides found no source match. Ours adds the sensitive-name filter and the property-based `$"..."` body. |
| 17 | CodeGenerationEngine.GenerateDefaultConfigJson (same file) | none. | none | - | - | - | source-read | A search for IConfiguration or appsettings in Features Portable folders found only unrelated names. |
| 18 | CodeGenerationEngine.GenerateRepositoryInterface (same file) | ExtractInterfaceCodeRefactoringProvider, AbstractExtractInterfaceService; FCO/ExtractInterface/AbstractExtractInterfaceService.cs | keep | L: parity for the interface text. Roslyn also handles events, indexers, class type parameters, and adds the interface to the class base list. | The DI-registration and Moq snippets, the text-only result (it writes nothing), and no dialog or options object | M | source-read | The same call-reflection route as Step 2 row 6 could produce the interface half. Ours emits public methods and properties only. |
| 19 | CodeGenerationEngine.GenerateFluentBuilder (same file) | none. | none | - | - | - | source-read | String building, no Roslyn domain. |
| 20 | CodeGenerationEngine.GenerateDecoratorClass (same file) | ImplementInterface "through member" action (ThroughMember); ACO/ImplementInterface/AbstractImplementInterfaceService.cs lines 205 and 241, ImplementInterfaceGenerator_Method.cs:49 | keep | M: the delegating members could come from Roslyn (events, indexers, ref/out, constraints). Ours emits ordinary methods and properties only. | New-file class with a constructor and `_inner` field, the `// TODO` marker per member, the prefix naming, and the cross-project interface search | M | source-read | Roslyn needs an existing class with a field of the interface type. The skeleton is still ours, so only the member generation is a switch candidate. |
| 21 | CodeGenerationEngine.ImplementInterface (same file) | CSharpImplementInterfaceCodeFixProvider (CS0535, CS0737, CS0738), AbstractImplementInterfaceService; ACO/ImplementInterface/AbstractImplementInterfaceCodeFixProvider.cs, AbstractImplementInterfaceService.cs | call-public | H: ours handles ordinary methods and properties only. It drops type parameters, ref/out/params/defaults and events, has no explicit or dispose-pattern variants, and regenerates members that a base class already implements. Roslyn has all of these. | Name-based interface targeting by string, the AlreadyInTargetState outcome, the fixed `NotImplementedException` bodies (Roslyn is options-driven) | M | source-read | D8 probed CS0535 with 3 variants and 0 errors. The "no explicit variant" and "indexer" points come from reading ours and are not run. |
| 22 | CodeGenerationEngine.ConvertPropertySafe (same file) | CSharpConvertAutoPropertyToFullPropertyCodeRefactoringProvider (FCS/ConvertAutoPropertyToFullProperty/); reverse: AbstractUseAutoPropertyCodeFixProvider (IDE0032; ACO/UseAutoProperty/) | call-public | H: ours drops the `init` accessor and rebuilds an already-full property from scratch (accessor bodies lost). ToAutoProperty removes the backing field without rewriting other uses. Roslyn handles `init`, naming rules and unique field names, and rewrites field references solution-wide (FindReferencesAsync, line 134). | The `direction` parameter, snippet targeting, and ToAuto on fields IDE0032 would not flag | M | source-read | The ToAuto route needs the IDE0032 analyzer to fire. The reverse path of the provider is unprobed. The `static` property case is a hypothesis from reading ours. |
| 23 | CodeGenerationEngine.InterpolateString (same file) | CSharpConvertPlaceholderToInterpolatedStringRefactoringProvider; FCO/ConvertToInterpolatedString/AbstractConvertPlaceholderToInterpolatedStringRefactoringProvider.cs | call-public | H: ours rebuilds text from `Token.ValueText`, so escapes such as `\n` and `\\` change meaning. It also leaves `{0,5}` alignment unconverted and does not parenthesize arguments (a conditional expression in a hole breaks). Roslyn parses the original token as `$"..."` and parenthesizes or casts arguments. | A `const` format string resolved via the semantic model (Roslyn requires a literal), the snippet-targeted invocation | S | source-read | Roslyn also handles named-argument reordering and non-`string.Format` callers, and refuses CultureInfo overloads and params arrays. Output claims for ours come from reading, not a run. |
| 24 | AdvancedRefactoringEngine.OptimizeTaskWait (Engines.Advanced/AdvancedRefactoringEngine.cs) | Make-async half only: CSharpMakeMethodAsynchronousCodeFixProvider (CS4032-4034, CS0246) and AbstractMakeMethodAsynchronousCodeFixProvider; ACO/MakeMethodAsynchronous/, ACS/MakeMethodAsynchronous/ | keep | M: the make-async step handles lambdas and local functions and fixes related signatures. Ours makes only the enclosing method async. | The `.Result`, `.Wait()` and `.GetAwaiter().GetResult()` rewrite to `await` has no Roslyn counterpart (a search for GetAwaiter in Features and Analyzers found none). | M | source-read | Ours makes the nearest enclosing method async even when the `await` lands in a lambda (hypothesis: CS4034). Two-phase use (rewrite, then apply the fix on the CS4032 diagnostic) is not probed. |
| 25 | AdvancedRefactoringEngine.SyncInterfaceToImplementation (same file) | PullMemberUp (CSharpPullMemberUpCodeRefactoringProvider; interface destination); FCO/PullMemberUp/AbstractPullMemberUpRefactoringProvider.cs, PullMembersUpOptionsBuilder.cs | keep | L: parity. Roslyn also handles fields, events and indexers, and widens the original member to public. | The bulk "add every missing public member" sync with signature dedupe, the cross-file interface search, and a trivia-free interface member | L | source-read | 2026-08 #14 (keep, unread): now read, still keep. D8's zero PullMemberUp actions: the provider returns early when IPullMemberUpOptionsService is absent (lines 30-32), and D9 lists no Lsp service for it, so a dialog-backed PullMemberUp would be call-reflection with our own options service. |
| 26 | ApiGenerationEngine.GenerateHttpClientForController (Engines.Advanced/ApiGenerationEngine.cs) | none. A search for HttpClient in Features Portable folders found no files. | none | - | - | - | source-read | Ours emits stub bodies (`return default;`) and no routes, verbs or parameters. |
| 27 | ApiGenerationEngine.AddValidationToPoco (same file) | none. A search for DataAnnotations or StringLength in Features Portable folders found no files. | none | - | - | - | source-read | It uses AnnotatedInsertionHelper for the using and the attributes. |

Notes: all 28 operations appear (14 + 10 + 2 + 2); row 13 shares ExtractMembersToPartial and ExtractMembersToPartialWithSource. The 2026-08 name-map verdicts (#6, #7, #9, #10, #14) are all unchanged by D8 (some "keep" verdicts become `none` or keep with a sharper reason). Only ExtractSuperclass and GenerateConstructor take `call-reflection` (dialog actions; Lsp options pattern at FCO/ExtractClass); rows 10, 11, 21, 22 and 23 are plain-action `call-public` and need no options service. Claims about ours derived by reading and not run: rows 9, 21, 22, 23 and 24; the PullMemberUp early-return reading (row 25) is source only. Not opened: IntroduceParameterDocumentRewriter body, AbstractMakeTypePartialCodeFixProvider, the RemoveUnusedValues fix, the ImplementInterfaceGenerator body beyond grep lines, and the GenerateOverrides provider (grepped only).

### Step 6b rows

Same path abbreviations as Step 2 (FCS, FCO, ACS, ACO, ANC, ANO, WCP, WSU relative to the pin snapshot `src` folder). Engine files are in `RoslynSentinel.Engines.Advanced/`.

| # | Engine.Operation | Roslyn counterpart (type; path at pin) | Route | Gain | Loss | Effort | Confidence | Notes |
|---|---|---|---|---|---|---|---|---|
| 1 | StructuralRefactoringEngine.RequireSyntaxRoot (Engines.Advanced/AdvancedStructuralEngine.cs) | none; a null-root guard. Its comment says it is public only so a test can reach the null branch of IntroduceParameterObject. | none | - | - | - | source-read | Read the whole method. It throws ToolInvalidArgumentException with a GetDiagnostics hint. |
| 2 | StructuralRefactoringEngine.IntroduceParameterObject (same file) | none. Nearest is AbstractIntroduceParameterCodeRefactoringProvider (turns an expression into a parameter, with trampoline and overload variants); FCO/IntroduceParameter/AbstractIntroduceParameterCodeRefactoringProvider.cs, IntroduceParameterDocumentRewriter.cs | none | - | - | - | source-read | 2026-08 #11 (`keep`, "needs investigation, likely unique"): confirmed unique, no D8 change. No Roslyn feature groups parameters into a record. Ours updates the declaration and interface implementers and leaves call sites as a "TODO: Update call sites" comment (read in source). `ParamToPropertyRewriter` (nested private; its only user is `RewriteMethodForParameterObject`, called from here) calls `SyntaxFactory.ParseExpression(...)` at two sites in `VisitIdentifierName` (the bound and unbound branches), so 2026-08 #16 still holds. It is not a defect: the input is `request.` plus a capitalized identifier, trivia is kept by `WithTriviaFrom`, and the model-bound branch skips named-argument labels. The IntroduceParameter folder has 0 `ParseExpression` or `ParseName` hits, but it has no counterpart rewriter either. |
| 3 | StructuralRefactoringEngine.ConvertExpressionBody (same file) | UseExpressionBodyCodeRefactoringProvider, UseExpressionBodyCodeFixProvider, UseExpressionBodyHelper; FCS/UseExpressionBody/UseExpressionBodyCodeRefactoringProvider.cs, ACS/UseExpressionBody/UseExpressionBodyCodeFixProvider.cs, ANC/UseExpressionBody/Helpers/ | call-public | H: refused and broken cases. Ours handles only methods and properties, so constructors are refused. Block conversion of a non-void `=> throw ...` emits `return throw ...;`, and `async Task M() => await X();` emits `return await X();` (both traced in source, not probed). Roslyn also covers indexers, operators, accessors and local functions, and handles throw expressions in its helper (`UseExpressionBodyHelper`1.cs` lines 247, 340). | Name and snippet targeting. An explicit direction independent of the editorconfig preference (the refactoring provider was opened only to line ~125; how Roslyn picks the direction is not confirmed). The ToolTargetIneligible messages. | M | source-read | D8 probed UseExpressionBody with 0 errors. The action is chosen by equivalence key (`<Helper>_UseExpressionBody` or `_UseBlockBody`, lines 52-53), not by title. The source has a TODO: the documented direction "ToExpression" never matches the compared "ToExpressionBody", so it silently converts to a block. The UseExpressionBody analyzer under ANC overlaps this rule (D13). |
| 4 | StructuralRefactoringEngine.InlineMethod (same file) | AbstractInlineMethodRefactoringProvider (InlineContext, MethodParametersInfo); FCO/InlineMethod/AbstractInlineMethodRefactoringProvider.cs | keep | M: extension methods, `await` and `throw` special cases (lines 91, 105-170). Useful as a differential check. | Public and internal methods (Roslyn returns unless the callee is Private, `DeclaredAccessibility != Private`). One action per invocation, with no solution-wide all-call-sites run. Our refusals and hints. Declaration removal together with every call site in one change set. | L | source-read | 2026-08 #8 (`keep`, "internal, MEF-only"): D8 changes the premise. The provider runs headless (3 actions: inline, inline and keep, 0 errors), so the verdict is now "keep by choice" (we cover more), as in Step 2 row 37. Ours refuses extension, generic, async, ref/out/in, params and optional methods, and non-plain-call references (read in source). The Roslyn provider was read only to line ~200; InlineContext and MethodParametersInfo are unread. |
| 5 | StructuralRefactoringEngine.ConvertTupleToClass (same file) | AbstractConvertTupleToStructCodeRefactoringProvider (scopes ContainingMember, ContainingType, ContainingProject, DependentProjects; struct or record struct); FCO/ConvertTupleToStruct/AbstractConvertTupleToStructCodeRefactoringProvider.cs | call-public | H: ours changes only the return type text and writes the class file. `return (a, b);` and every caller are left unchanged, so the result will not compile (traced in source, not probed). Roslyn rewrites tuple expressions, types and deconstructions across the chosen scope and adds a rename annotation. | A class output (Roslyn emits struct or record struct). Method-name targeting (Roslyn needs the tuple node's span, which the adapter must compute from the return type). A separate new file next to the source (Roslyn keeps the type in the same document). | M | source-read | [Obsolete], no production caller. Plain actions, no dialog: the scope is picked as a child action (lines 124-155, equivalence key = scope name). Roslyn offers an in-process fallback when no remote host exists (lines 227-246). D8 did not probe it. Only lines 36-260 of the Roslyn file were read. |
| 6 | StructuralRefactoringEngine.ChangePropertyType (same file) | none; no feature that retypes a property declaration. Glob and grep for ChangeType and PropertyType file names found nothing. Nearest are the FixReturnType and DeclareAsNullable fixes (not read). | none | - | - | - | source-read | [Obsolete]. It swaps the declared type text with `ParseTypeName`, does no formatting and rewrites no references. Persisting goes through `Solution.WithDocumentSyntaxRoot`. |
| 7 | StructuralRefactoringEngine.ConvertAnonymousToNamed (same file) | AbstractConvertAnonymousTypeToClassCodeRefactoringProvider, CSharpConvertAnonymousTypeToClassCodeRefactoringProvider; FCO/ConvertAnonymousType/AbstractConvertAnonymousTypeToClassCodeRefactoringProvider.cs, FCS/ConvertAnonymousType/ | call-public | H: ours PascalCases the property names (`id` becomes `Id`) but never updates later `x.id` reads, which will not compile (traced, not probed). It also converts only the first anonymous object in the file (source TODO). Roslyn runs `ReplacePropertyReferencesAsync` and `ReplaceMatchingAnonymousTypesAsync` over the containing member, then generates a constructor and Equals/GetHashCode. It offers class and record actions. | The caller-chosen class name (Roslyn names it `NewClass` with a rename annotation, so a Renamer pass follows). A new file beside the source (Roslyn inserts into the same container). The settable properties plus object-initializer output shape. Our `object` fallback and `ToMinimalDisplayString` type spelling. | M | source-read | The class action is chosen by equivalence key `nameof(FeaturesResources.Convert_to_class)` (line 75). D8 did not probe it. Lines 36-146 and the grep hits were read; the bodies of the two replace helpers are unopened. |
| 8 | TestingEngine.CalculateComplexity (Engines.Advanced/TestingEngine.cs) | none; a grep for Complexity and CyclomaticComplexity under Features and Workspaces in the snapshot found no code-metrics feature (code metrics live in roslyn-analyzers, outside the pin). | none | - | - | - | source-read | Counts if, while, for, foreach, `case` labels, catch, `?:` and `&&`/`\|\|`. It misses `do`, `CasePatternSwitchLabel`, switch-expression arms and `??` (read in source). It does not use a semantic model. |
| 9 | TestingEngine.GenerateTestSkeleton, GenerateTestScaffold, AddBenchmarkStub (same file) | none; a grep for GenerateTest and BenchmarkDotNet under Features found nothing. FCO/GenerateType is the nearest (type generation from an unresolved name) and does not cover test text. | none | - | - | - | source-read | D12 shared row. All three build text with `StringBuilder` and return new-file content. Scaffold and path-driven tests use only the first constructor and treat `I`-prefixed names as interfaces. |
| 10 | MappingEngine.GenerateMapping, GenerateMappingFile, InvertAssignments (2 overloads) (Engines.Advanced/MappingEngine.cs) | none. Nearest are the InvertConditional, InvertIf and InvertLogical refactorings (FCS/InvertConditional/, FCS/InvertIf/, FCS/InvertLogical/), which invert conditions, not assignments. They were not opened. | none | - | - | - | source-read | D12 shared row. The mapping matches same-name, same-type properties only, with `FirstOrDefault`. The assignment inversion swaps operands and keeps leading trivia. |
| 11 | CodeHealingEngine.FixThreadSleep (Engines.Advanced/CodeHealingEngine.cs) | none; no Thread.Sleep rule in ANC/ANO or Features (grep found no hit under Features; the Analyzers hit list was only two files with unrelated name matches, not opened). The CA1849 style rule lives in NetAnalyzers, outside the snapshot. | none | - | - | - | source-read | D13: no ANC/ANO analyzer overlap found. It matches by `ToString()` text (`Thread.Sleep`) and replaces only inside an `async` method declaration. It adds no `using System.Threading.Tasks`, and it ignores lambdas or local functions that are not themselves async methods. |
| 12 | CodeHealingEngine.AddRetryPolicy, ModernizeExceptions (same file) | none; ModernizeExceptions generates an exception class file, and the nearest is GenerateType (FCO/GenerateType/AbstractGenerateTypeService.cs; the code fix needs an unresolved name, and only the file list was read). | none | - | - | - | source-read | D12 shared row. Both are [Obsolete]. AddRetryPolicy wraps the first method's body in `while(true) try/catch` and ignores the line range if nothing matches. ModernizeExceptions writes the class with hard-coded `\n`. |
| 13 | InstrumentationEngine.AddTryCatchToMethod, AddTryCatchToClass, AddStopwatchDiagnostics (Engines.Advanced/InstrumentationEngine.cs) | none; a glob for `*Surround*` over the snapshot found nothing, and no try/catch wrap feature exists in Features. | none | - | - | - | source-read | D12 shared row. D13: no ANC/ANO analyzer overlap found. All three are [Obsolete]. The Stopwatch variant emits `Console.WriteLine` through `ParseExpression`. |
| 14 | CommentingEngine.SeedContentHashes, FindStaleMembers (Engines.Advanced/CommentingEngine.cs) | none; a `[ContentHash]` staleness tag has no Roslyn domain. | none | - | - | - | source-read | D12 shared row. Both were read fully. The hash helpers (`ComputeStableContentHash`, `InjectAttributeClassIfMissing`) were only seen by name. |
| 15 | CommentingEngine.CommentFile (same file) | CopilotDocumentationCommentGenerator (internal static; builds the doc-comment shell, calls ICopilotCodeAnalysisService, returns edits) and IDocumentationCommentSnippetService; FCO/DocumentationComments/CopilotDocumentationCommentGenerator.cs, IDocumentationCommentSnippetService.cs | keep | L: parity (LLM-written summaries) | Our ILlmClient and parallelism, member re-location, `[ContentHash]` stamping, and the Step 2 row 14 targeting. | L | source-read | Roslyn's generator needs the Copilot service (not available headless). Only the shell builder was seen (grep). Per member it calls `BasicRefactoringEngine.AddSummaryCommentCore`, which Step 2 row 14 already covers. |
| 16 | DocumentationEngine.GenerateXmlDocumentationStubs (Engines.Advanced/DocumentationEngine.cs) | CSharpDocumentationCommentSnippetService.GetDocumentationCommentStubLines (internal ILanguageService, position-driven); FCS/DocumentationComments/CSharpDocumentationCommentSnippetService.cs, FCO/DocumentationComments/AbstractDocumentationCommentSnippetService.cs | keep | M: Roslyn adds `typeparam`, `exception` tags (from `throw` sites) and indexers, delegates, operators and constructors. Ours covers public methods only, with no `typeparam`. Ours also adds `<returns>` for any non-`void` non-`Task` type. | Bulk run over every undocumented public method in a file. The TODO placeholder text. The EOL handling. | M | source-read | Reachable only by reflection (call-reflection), not probed. Roslyn derives a stub for one member at a caret and needs `ParsedDocument` plus options. Copy is the cheaper path for the stub-line logic. Overlaps Step 2 row 14. |
| 17 | DocumentationEngine.DocumentPocoFields (same file) | none; it adds `[Description]` from the member name. AddInheritdocCodeFixProvider (CS1591; ACS/AddInheritdoc/AddInheritdocCodeFixProvider.cs) is the nearest doc-comment fix and does a different thing. | none | - | - | - | source-read | Read fully. It skips multi-variable fields and static, const and non-public fields, and reports AlreadyInTargetState. |
| 18 | OutParamRefactoringEngine.ConvertOutParamsToValueTuple (Engines.Advanced/OutParamRefactoringEngine.cs) | none; no out-to-tuple feature (a grep for ConvertOutParam and ToValueTuple under Features found nothing). AssignOutParameters (ACS/AssignOutParameters/) only fixes CS0177 and is unrelated. | none | - | - | - | source-read | 2026-08 #15 (`todo`, "avoidable"): D8 has no bearing, since no Features counterpart exists. The Task<List<int>> corruption bug is gone (comment says async methods cannot have out parameters). The text-parse pattern remains: `ParseTypeName(tupleType)`, `ParseStatement` in `BuildDeconstruction`, `ReturnRewriter` and local declarations, and `BlockFromExpressionBody`. The verdict still stands for those sites. |
| 19 | PathDrivenTestEngine.GeneratePathDrivenTests (Engines.Advanced/PathDrivenTestEngine.cs) | none; a test generator walking decision points has no Roslyn domain. | none | - | - | - | source-read | Only the entry method (lines 13-135) and the helper outline were read. Overload choice falls back to `methods[0]` when `disambiguateLine` matches nothing. |

Notes: all 27 operations appear (7 + 4 + 3 + 3 + 3 + 3 + 2 + 1 + 1). The 2026-08 name-map verdicts: #8 InlineMethod changes (premise falsified, keep by choice, row 4); #11, #15 and #16 are unchanged (`ParamToPropertyRewriter` is covered in row 2 only). ConvertTupleToClass and ConvertAnonymousToNamed were judged from source reading only; neither ours nor Roslyn's output was compiled. Unread or only grepped: `GenerateType`, `FixReturnType`, `InvertIf` and the other nearest-feature candidates (names only); the InlineMethod `InlineContext` and `MethodParametersInfo`; the ConvertTupleToStruct helpers beyond line ~260; `ReplacePropertyReferencesAsync` and `ReplaceMatchingAnonymousTypesAsync`; the CommentingEngine hash helpers; `PathDrivenTestEngine` beyond its entry method. D13: only the `UseExpressionBody` analyzer under ANC overlaps (row 3). The tests and mapping engine families were closed with Features and Workspaces greps and glob checks, not by opening candidate files.

### Step 7a rows

### Step 7b rows

### Step 8a rows

### Step 8b rows

### Step 9 rows

## Root cause

### Roslyn catalogue at the pin (Step 1b)

**Path legend** (everything is relative to the snapshot `src`; `*` marks a C# and VB shared export):
- `FCS` = `Features/CSharp/Portable/`
- `FCO` = `Features/Core/Portable/`
- `ACS` = `Analyzers/CSharp/CodeFixes/`
- `ACO` = `Analyzers/Core/CodeFixes/`
- `ANC` = `Analyzers/CSharp/Analyzers/`
- `ANO` = `Analyzers/Core/Analyzers/`
- `WCP` = `Workspaces/Core/Portable/`
- `WSU` = `Workspaces/SharedUtilitiesAndExtensions/`

In the path column the file is `<class>.cs` unless a file name is shown. A "what it does" cell of `=` means the constant or class name says it.

#### A. C# refactoring providers (81)

Every row is `[ExportCodeRefactoringProvider(LanguageNames.CSharp[, LanguageNames.VisualBasic], Name = PredefinedCodeRefactoringProviderNames.X), Shared]`. The names constant file is `FCO/CodeRefactorings/PredefinedCodeRefactoringProviderNames.cs`. It has 83 constants: `RenameTracking` (its provider lives in EditorFeatures, not in the snapshot) and `InvertMultiLineIf` (VB) have no export here.

Dialog column: `Y` means the provider's only action is a `CodeActionWithOptions`, so the `call-reflection` case applies. `Y(p)` means the provider offers a dialog action plus direct non-dialog actions. The dialog classes are listed after the table.

| # | const | class | dir | L | what | dlg |
|---|---|---|---|---|---|---|
| 1 | AddDebuggerDisplay | CSharpAddDebuggerDisplayCodeRefactoringProvider | FCS/AddDebuggerDisplay/ | | = | |
| 2 | AddFileBanner | CSharpAddFileBannerCodeRefactoringProvider | FCS/AddFileBanner/ | | = | |
| 3 | AddImport | CSharpAddImportCodeRefactoringProvider | FCS/AddImport/ | | add using for unresolved name | |
| 4 | AddAwait | CSharpAddAwaitCodeRefactoringProvider | FCS/CodeRefactorings/AddAwait/ | | = | |
| 5 | AddMissingImports | CSharpAddMissingImportsRefactoringProvider | FCS/CodeRefactorings/AddMissingImports/ | | add missing imports (paste) | |
| 6 | ConvertLocalFunctionToMethod | CSharpConvertLocalFunctionToMethodCodeRefactoringProvider | FCS/CodeRefactorings/ConvertLocalFunctionToMethod/ | | = | |
| 7 | EnableNullable | EnableNullableCodeRefactoringProvider | FCS/CodeRefactorings/EnableNullable/ | | enable nullable reference types (project-level change) | |
| 8 | ExtractClass | CSharpExtractClassCodeRefactoringProvider | FCS/CodeRefactorings/ExtractClass/ | | = | Y |
| 9 | InlineMethod | CSharpInlineMethodRefactoringProvider | FCS/CodeRefactorings/InlineMethod/ | | = | |
| 10 | InlineTemporary | CSharpInlineTemporaryCodeRefactoringProvider | FCS/CodeRefactorings/InlineTemporary/InlineTemporaryCodeRefactoringProvider.cs | | inline local variable | |
| 11 | MoveStaticMembers | CSharpMoveStaticMembersRefactoringProvider | FCS/CodeRefactorings/MoveStaticMembers/ | | move static members to another type | Y |
| 12 | PullMemberUp | CSharpPullMemberUpCodeRefactoringProvider | FCS/CodeRefactorings/PullMemberUp/ | | pull member to base type/interface | Y(p) |
| 13 | SyncNamespace | CSharpSyncNamespaceCodeRefactoringProvider | FCS/CodeRefactorings/SyncNamespace/ | | sync namespace with folder | |
| 14 | UseExplicitType | UseExplicitTypeCodeRefactoringProvider | FCS/CodeRefactorings/UseExplicitOrImplicitType/ | | var to explicit type | |
| 15 | UseImplicitType | UseImplicitTypeCodeRefactoringProvider | FCS/CodeRefactorings/UseExplicitOrImplicitType/ | | explicit type to var | |
| 16 | UseRecursivePatterns | UseRecursivePatternsCodeRefactoringProvider | FCS/CodeRefactorings/UseRecursivePatterns/ | | = | |
| 17 | ConvertAnonymousTypeToClass | CSharpConvertAnonymousTypeToClassCodeRefactoringProvider | FCS/ConvertAnonymousType/ | | = | |
| 18 | ConvertAnonymousTypeToTuple | CSharpConvertAnonymousTypeToTupleCodeRefactoringProvider | FCS/ConvertAnonymousType/ | | = | |
| 19 | ConvertAutoPropertyToFullProperty | CSharpConvertAutoPropertyToFullPropertyCodeRefactoringProvider | FCS/ConvertAutoPropertyToFullProperty/ | | = | |
| 20 | ConvertBetweenRegularAndVerbatimInterpolatedString | ConvertBetweenRegularAndVerbatimInterpolatedStringCodeRefactoringProvider | FCS/ConvertBetweenRegularAndVerbatimString/ | | = | |
| 21 | ConvertBetweenRegularAndVerbatimString | ConvertBetweenRegularAndVerbatimStringCodeRefactoringProvider | FCS/ConvertBetweenRegularAndVerbatimString/ | | = | |
| 22 | ConvertDirectCastToTryCast | CSharpConvertDirectCastToTryCastCodeRefactoringProvider | FCS/ConvertCast/ | | (T)x to x as T | |
| 23 | ConvertTryCastToDirectCast | CSharpConvertTryCastToDirectCastCodeRefactoringProvider | FCS/ConvertCast/ | | x as T to (T)x | |
| 24 | ConvertForEachToFor | CSharpConvertForEachToForCodeRefactoringProvider | FCS/ConvertForEachToFor/ | | = | |
| 25 | ConvertForToForEach | CSharpConvertForToForEachCodeRefactoringProvider | FCS/ConvertForToForEach/ | | = | |
| 26 | ConvertIfToSwitch | CSharpConvertIfToSwitchCodeRefactoringProvider | FCS/ConvertIfToSwitch/ | | = | |
| 27 | ConvertLinqQueryToForEach | CSharpConvertLinqQueryToForEachProvider | FCS/ConvertLinq/ | | = | |
| 28 | ConvertForEachToLinqQuery | CSharpConvertForEachToLinqQueryProvider | FCS/ConvertLinq/ConvertForEachToLinqQuery/ | | = | |
| 29 | ConvertNamespace | ConvertNamespaceCodeRefactoringProvider | FCS/ConvertNamespace/ | | block/file-scoped namespace | |
| 30 | ConvertNumericLiteral | CSharpConvertNumericLiteralCodeRefactoringProvider | FCS/ConvertNumericLiteral/ | | dec/hex/bin literal | |
| 31 | ConvertPrimaryToRegularConstructor | ConvertPrimaryToRegularConstructorCodeRefactoringProvider | FCS/ConvertPrimaryToRegularConstructor/ | | = | |
| 32 | ConvertToProgramMain | ConvertToProgramMainCodeRefactoringProvider | FCS/ConvertProgram/ | | top-level statements to Program.Main | |
| 33 | ConvertToTopLevelStatements | ConvertToTopLevelStatementsCodeRefactoringProvider | FCS/ConvertProgram/ | | = | |
| 34 | ConvertToExtension | ConvertToExtensionCodeRefactoringProvider | FCS/ConvertToExtension/ | | extension-method to extension block | |
| 35 | ConvertConcatenationToInterpolatedString | CSharpConvertConcatenationToInterpolatedStringRefactoringProvider | FCS/ConvertToInterpolatedString/ | | = | |
| 36 | ConvertPlaceholderToInterpolatedString | CSharpConvertPlaceholderToInterpolatedStringRefactoringProvider | FCS/ConvertToInterpolatedString/ | | string.Format to interpolation | |
| 37 | ConvertToRawString | ConvertStringToRawStringCodeRefactoringProvider | FCS/ConvertToRawString/ | | = | |
| 38 | ConvertToRecord | CSharpConvertToRecordRefactoringProvider | FCS/ConvertToRecord/ | | class/struct to record | |
| 39 | ConvertTupleToStruct | CSharpConvertTupleToStructCodeRefactoringProvider | FCS/ConvertTupleToStruct/ | | = (scope choice, not a dialog) | |
| 40 | GenerateConstructorFromMembers | CSharpGenerateConstructorsCodeRefactoringProvider | FCS/GenerateConstructors/ | | = | Y(p) |
| 41 | ImplementInterfaceExplicitly | CSharpImplementExplicitlyCodeRefactoringProvider | FCS/ImplementInterface/ | | = | |
| 42 | ImplementInterfaceImplicitly | CSharpImplementImplicitlyCodeRefactoringProvider | FCS/ImplementInterface/ | | = | |
| 43 | AddParameterCheck | CSharpAddParameterCheckCodeRefactoringProvider | FCS/InitializeParameter/ | | null check for parameter | |
| 44 | InitializeMemberFromParameter | CSharpInitializeMemberFromParameterCodeRefactoringProvider | FCS/InitializeParameter/ | | = | |
| 45 | InitializeMemberFromPrimaryConstructorParameter | CSharpInitializeMemberFromPrimaryConstructorParameterCodeRefactoringProvider | FCS/InitializeParameter/ | | = | |
| 46 | IntroduceParameter | CSharpIntroduceParameterCodeRefactoringProvider | FCS/IntroduceParameter/ | | expression to parameter | |
| 47 | IntroduceUsingStatement | CSharpIntroduceUsingStatementCodeRefactoringProvider | FCS/IntroduceUsingStatement/ | | = | |
| 48 | IntroduceLocalForExpression | CSharpIntroduceLocalForExpressionCodeRefactoringProvider | FCS/IntroduceVariable/ | | = | |
| 49 | InvertConditional | CSharpInvertConditionalCodeRefactoringProvider | FCS/InvertConditional/ | | = | |
| 50 | InvertIf | CSharpInvertIfCodeRefactoringProvider | FCS/InvertIf/ | | = | |
| 51 | InvertLogical | CSharpInvertLogicalCodeRefactoringProvider | FCS/InvertLogical/ | | De Morgan | |
| 52 | MakeLocalFunctionStatic | MakeLocalFunctionStaticCodeRefactoringProvider | FCS/MakeLocalFunctionStatic/ | | = | |
| 53 | MoveDeclarationNearReference | CSharpMoveDeclarationNearReferenceCodeRefactoringProvider | FCS/MoveDeclarationNearReference/ | | = | |
| 54 | NameTupleElement | CSharpNameTupleElementCodeRefactoringProvider | FCS/NameTupleElement/ | | = | |
| 55 | ReplaceConditionalWithStatements | CSharpReplaceConditionalWithStatementsCodeRefactoringProvider | FCS/ReplaceConditionalWithStatements/ | | = | |
| 56 | ReplaceDocCommentTextWithTag | CSharpReplaceDocCommentTextWithTagCodeRefactoringProvider | FCS/ReplaceDocCommentTextWithTag/ | | = | |
| 57 | ReverseForStatement | CSharpReverseForStatementCodeRefactoringProvider | FCS/ReverseForStatement/ | | = | |
| 58 | MergeConsecutiveIfStatements | CSharpMergeConsecutiveIfStatementsCodeRefactoringProvider | FCS/SplitOrMergeIfStatements/ | | = | |
| 59 | MergeNestedIfStatements | CSharpMergeNestedIfStatementsCodeRefactoringProvider | FCS/SplitOrMergeIfStatements/ | | = | |
| 60 | SplitIntoConsecutiveIfStatements | CSharpSplitIntoConsecutiveIfStatementsCodeRefactoringProvider | FCS/SplitOrMergeIfStatements/ | | = | |
| 61 | SplitIntoNestedIfStatements | CSharpSplitIntoNestedIfStatementsCodeRefactoringProvider | FCS/SplitOrMergeIfStatements/ | | = | |
| 62 | UseExpressionBodyForLambda | UseExpressionBodyForLambdaCodeRefactoringProvider | FCS/UseExpressionBodyForLambda/ | | = | |
| 63 | UseExpressionBody | UseExpressionBodyCodeRefactoringProvider | FCS/UseExpressionBody/ | | expression body vs block body | |
| 64 | UseNamedArguments | CSharpUseNamedArgumentsCodeRefactoringProvider | FCS/UseNamedArguments/ | | = | |
| 65 | Wrapping | CSharpWrappingCodeRefactoringProvider | FCS/Wrapping/ | | wrap/unwrap args, params, binary exprs | |
| 66 | AddConstructorParametersFromMembers | AddConstructorParametersFromMembersCodeRefactoringProvider | FCO/AddConstructorParametersFromMembers/ | VB | = | |
| 67 | ChangeSignature | ChangeSignatureCodeRefactoringProvider | FCO/ChangeSignature/AbstractChangeSignatureCodeRefactoringProvider.cs | VB | = | Y |
| 68 | ExtractMethod | ExtractMethodCodeRefactoringProvider | FCO/CodeRefactorings/ExtractMethod/AbstractExtractMethodCodeRefactoringProvider.cs | VB | = | |
| 69 | MoveTypeToFile | MoveTypeCodeRefactoringProvider | FCO/CodeRefactorings/MoveType/ | VB | = | |
| 70 | ConvertToInterpolatedString | ConvertRegularStringToInterpolatedStringRefactoringProvider | FCO/ConvertToInterpolatedString/ | VB | = | |
| 71 | EncapsulateField | EncapsulateFieldRefactoringProvider | FCO/EncapsulateField/ | VB | = | |
| 72 | ExtractInterface | ExtractInterfaceCodeRefactoringProvider | FCO/ExtractInterface/ | VB | = | Y |
| 73 | GenerateComparisonOperators | GenerateComparisonOperatorsCodeRefactoringProvider | FCO/GenerateComparisonOperators/ | VB | = | |
| 74 | GenerateEqualsAndGetHashCodeFromMembers | GenerateEqualsAndGetHashCodeFromMembersCodeRefactoringProvider | FCO/GenerateEqualsAndGetHashCodeFromMembers/ | VB | = | Y(p) |
| 75 | GenerateOverrides | GenerateOverridesCodeRefactoringProvider | FCO/GenerateOverrides/ | VB | = | Y |
| 76 | ImplementInterface | ImplementInterfaceCodeRefactoringProvider | FCO/ImplementInterface/ | VB | = | |
| 77 | IntroduceVariable | IntroduceVariableCodeRefactoringProvider | FCO/IntroduceVariable/ | VB | introduce local/field/constant/query variable | |
| 78 | MoveToNamespace | MoveToNamespaceCodeActionProvider | FCO/MoveToNamespace/ | | = (CS only) | Y |
| 79 | OrganizeImports | OrganizeImportsCodeRefactoringProvider | FCO/OrganizeImports/ | VB | sort + remove usings | |
| 80 | ReplaceMethodWithProperty | ReplaceMethodWithPropertyCodeRefactoringProvider | FCO/ReplaceMethodWithProperty/ | VB | = | |
| 81 | ReplacePropertyWithMethods | ReplacePropertyWithMethodsCodeRefactoringProvider | FCO/ReplacePropertyWithMethods/ | VB | = | |

Dialog-backed classes, all `: CodeActionWithOptions`:
- `ChangeSignatureCodeAction`: `FCO/ChangeSignature/ChangeSignatureCodeAction.cs:14`, via `IChangeSignatureOptionsService`.
- `ExtractClassWithDialogCodeAction`: `FCO/ExtractClass/ExtractClassWithDialogCodeAction.cs:33`, via `IExtractClassOptionsService`.
- `ExtractInterfaceCodeAction`: `FCO/ExtractInterface/ExtractInterfaceCodeAction.cs:17`, via `IExtractInterfaceOptionsService`.
- `GenerateConstructorWithDialogCodeAction`: `FCO/GenerateConstructors/AbstractGenerateConstructorsCodeRefactoringProvider.GenerateConstructorWithDialogCodeAction.cs:29`, via `IPickMembersService`.
- `GenerateEqualsAndHashWithDialogCodeAction`: `FCO/GenerateEqualsAndGetHashCodeFromMembers/GenerateEqualsAndHashWithDialogCodeAction.cs:29`.
- `GenerateOverridesWithDialogCodeAction`: `FCO/GenerateOverrides/GenerateOverridesWithDialogCodeAction.cs:28`, via `IPickMembersService`.
- `MoveStaticMembersWithDialogCodeAction`: `FCO/MoveStaticMembers/MoveStaticMembersWithDialogCodeAction.cs:29`, via `IMoveStaticMembersOptionsService`.
- `MoveToNamespaceCodeAction`: `FCO/MoveToNamespace/MoveToNamespaceCodeAction.cs:20`, via `IMoveToNamespaceOptionsService`.
- `PullMemberUpWithDialogCodeAction`: `FCO/PullMemberUp/Dialog/PullMemberUpWithDialogCodeAction.cs:21`, via `IPullMemberUpOptionsService`.
- One code fix, `GenerateTypeCodeActionWithOption` at `FCO/GenerateType/AbstractGenerateTypeService.CodeAction.cs:82`, is also a `CodeActionWithOptions`. It uses `IGenerateTypeOptionsService` (row 158 in table B).

`CodeActionWithOptions` itself is public (`WCP/CodeActions/CodeActionWithOptions.cs:19`). There are no other subclasses outside test folders.

#### B. C# code fix providers (169)

Rows 1-140 come from `ACS`, 141-154 from `ACO`, and 155-169 from Features. The "what it fixes" column is the `PredefinedCodeFixProviderNames` constant (`Analyzers/Core/CodeFixes/PredefinedCodeFixProviderNames.cs`), plus the ids. The ids column has these notes:
- `(base)` means the concrete class does not declare `FixableDiagnosticIds`. I took the id from its abstract base (an `Analyzers/Core/CodeFixes/.../Abstract*.cs`) or from the analyzer, so treat it as inferred.
- `(ctor arg)` means the id is passed to the base constructor.
- `IDEnnnn` was resolved from `IDEDiagnosticIds.cs`.

| # | class | dir | FixableDiagnosticIds | name constant |
|---|---|---|---|---|
| 1 | CSharpAddOrRemoveAccessibilityModifiersCodeFixProvider | ACS/AddAccessibilityModifiers/CSharpAddAccessibilityModifiersCodeFixProvider.cs | (base) IDE0040 | AddOrRemoveAccessibilityModifiers |
| 2 | CSharpAddAnonymousTypeMemberNameCodeFixProvider | ACS/AddAnonymousTypeMemberName/ | CS0746 | AddAnonymousTypeMemberName |
| 3 | CSharpAddBracesCodeFixProvider | ACS/AddBraces/ | IDE0011 | AddBraces |
| 4 | CSharpAddExplicitCastCodeFixProvider | ACS/AddExplicitCast/ | CS0266, CS1503 | AddExplicitCast |
| 5 | AddInheritdocCodeFixProvider | ACS/AddInheritdoc/ | CS1591 | AddInheritdoc |
| 6 | CSharpAddObsoleteAttributeCodeFixProvider | ACS/AddObsoleteAttribute/ | CS0612, CS0618, CS0672, CS1062, CS1064 | AddObsoleteAttribute |
| 7 | CSharpAddParameterCodeFixProvider | ACS/AddParameter/ | CS1501, CS1503, CS1660, CS1729, CS1739 | AddParameter |
| 8 | CSharpAliasAmbiguousTypeCodeFixProvider | ACS/AliasAmbiguousType/ | CS0104 | AliasAmbiguousType |
| 9 | AssignOutParametersAboveReturnCodeFixProvider | ACS/AssignOutParameters/ | (base) CS0177 | AssignOutParametersAboveReturn |
| 10 | AssignOutParametersAtStartCodeFixProvider | ACS/AssignOutParameters/ | (base) CS0177 | AssignOutParametersAtStart |
| 11 | CSharpAddParenthesesAroundConditionalExpressionInInterpolatedStringCodeFixProvider | ACS/ConditionalExpressionInStringInterpolation/ | CS8361 | AddParenthesesAroundConditionalExpressionInInterpolatedString |
| 12 | CSharpResolveConflictMarkerCodeFixProvider | ACS/ConflictMarkerResolution/ | CS8300 (ctor arg) | ConflictMarkerResolution |
| 13 | ConvertNamespaceCodeFixProvider | ACS/ConvertNamespace/ | IDE0160, IDE0161 | ConvertNamespace |
| 14 | ConvertSwitchStatementToExpressionCodeFixProvider | ACS/ConvertSwitchStatementToExpression/ | IDE0066 | ConvertSwitchStatementToExpression |
| 15 | CSharpConvertToAsyncMethodCodeFixProvider | ACS/ConvertToAsync/ | CS4008 | ConvertToAsync |
| 16 | CSharpConvertToRecordCodeFixProvider | ACS/ConvertToRecord/ | CS8865 | ConvertToRecord |
| 17 | CSharpConvertTypeOfToNameOfCodeFixProvider | ACS/ConvertTypeOfToNameOf/ | (base) IDE0082 | ConvertTypeOfToNameOf |
| 18 | CSharpDisambiguateSameVariableCodeFixProvider | ACS/DisambiguateSameVariable/ | CS1717, CS1718 | DisambiguateSameVariable |
| 19 | CSharpAddDocCommentNodesCodeFixProvider | ACS/DocumentationComments/ | CS1573 | AddDocCommentNodes |
| 20 | CSharpRemoveDocCommentNodeCodeFixProvider | ACS/DocumentationComments/ | CS1571, CS1572, CS1710 | RemoveDocCommentNode |
| 21 | CSharpFileHeaderCodeFixProvider | ACS/FileHeaders/ | (base) IDE0073 | FileHeader |
| 22 | CSharpFixIncorrectConstraintCodeFixProvider | ACS/FixIncorrectConstraint/ | CS9010, CS9011 | FixIncorrectConstraint |
| 23 | CSharpFixReturnTypeCodeFixProvider | ACS/FixReturnType/ | CS0127, CS1997, CS0201 | FixReturnType |
| 24 | CSharpForEachCastCodeFixProvider | ACS/ForEachCast/ | (base) IDE0220 | ForEachCast |
| 25 | CSharpFormattingCodeFixProvider | ACS/Formatting/ | (base) FormattingDiagnosticId (IDE0055, not re-read) | FixFormatting |
| 26 | GenerateConstructorCodeFixProvider | ACS/GenerateConstructor/ | GenerateConstructorDiagnosticIds.AllDiagnosticIds | GenerateConstructor |
| 27 | CSharpGenerateDefaultConstructorsCodeFixProvider | ACS/GenerateDefaultConstructors/ | CS1729, CS7036, CS8983 | GenerateDefaultConstructors |
| 28 | GenerateEnumMemberCodeFixProvider | ACS/GenerateEnumMember/ | CS0117, CS1061 | GenerateEnumMember |
| 29 | GenerateConversionCodeFixProvider | ACS/GenerateMethod/ | CS0029, CS0030 | GenerateConversion |
| 30 | GenerateDeconstructMethodCodeFixProvider | ACS/GenerateMethod/ | CS8129 | GenerateDeconstructMethod |
| 31 | GenerateMethodCodeFixProvider | ACS/GenerateMethod/ | GenerateMethodDiagnosticIds.FixableDiagnosticIds = CS0103, CS0117, CS0118, CS0122, CS0305, CS0308, CS0539, CS1061, CS1501, CS1503, CS1660, CS1739, CS7036, CS1955, CS0123 | GenerateMethod |
| 32 | CSharpGenerateVariableCodeFixProvider | ACS/GenerateVariable/ | CS1061, CS0103, CS0117, CS0539, CS0246, CS0120, CS0118 | GenerateVariable |
| 33 | CSharpHiddenExplicitCastCodeFixProvider | ACS/HiddenExplicitCast/ | IDE0221 | HiddenExplicitCast |
| 34 | HideBaseCodeFixProvider | ACS/HideBase/ | CS0108 | AddNew |
| 35 | CSharpImplementAbstractClassCodeFixProvider | ACS/ImplementAbstractClass/ | CS0534 (ctor arg) | ImplementAbstractClass |
| 36 | CSharpImplementInterfaceCodeFixProvider | ACS/ImplementInterface/ | CS0535, CS0737, CS0738 | ImplementInterface |
| 37 | CSharpInlineDeclarationCodeFixProvider | ACS/InlineDeclaration/ | IDE0018 | InlineDeclaration |
| 38 | InvokeDelegateWithConditionalAccessCodeFixProvider | ACS/InvokeDelegateWithConditionalAccess/ | IDE1005 | InvokeDelegateWithConditionalAccess |
| 39 | CSharpAddYieldCodeFixProvider | ACS/Iterator/ | CS0029, CS0266 | ChangeToYield |
| 40 | CSharpChangeToIEnumerableCodeFixProvider | ACS/Iterator/ | CS1624 | ChangeReturnType |
| 41 | CSharpMakeAnonymousFunctionStaticCodeFixProvider | ACS/MakeAnonymousFunctionStatic/ | IDE0320 | MakeAnonymousFunctionStatic |
| 42 | CSharpMakeFieldReadonlyCodeFixProvider | ACS/MakeFieldReadonly/ | (base) IDE0044 | MakeFieldReadonly |
| 43 | MakeLocalFunctionStaticCodeFixProvider | ACS/MakeLocalFunctionStatic/ | IDE0062 | MakeLocalFunctionStatic |
| 44 | PassInCapturedVariablesAsArgumentsCodeFixProvider | ACS/MakeLocalFunctionStatic/ | CS8421 | PassInCapturedVariables |
| 45 | CSharpMakeMemberRequiredCodeFixProvider | ACS/MakeMemberRequired/ | CS8618 | MakeMemberRequired |
| 46 | CSharpMakeMemberStaticCodeFixProvider | ACS/MakeMemberStatic/ | CS0708 | MakeMemberStatic |
| 47 | CSharpMakeMethodAsynchronousCodeFixProvider | ACS/MakeMethodAsynchronous/ | CS4032, CS4033, CS4034, CS0246 | AddAsync |
| 48 | CSharpMakeMethodSynchronousCodeFixProvider | ACS/MakeMethodSynchronous/ | IDE0390, IDE0391 | MakeMethodSynchronous |
| 49 | MakeRefStructCodeFixProvider | ACS/MakeRefStruct/ | CS8345 | MakeRefStruct |
| 50 | CSharpMakeStatementAsynchronousCodeFixProvider | ACS/MakeStatementAsynchronous/ | CS8414, CS8418 | MakeStatementAsynchronous |
| 51 | CSharpMakeStructFieldsWritableCodeFixProvider | ACS/MakeStructFieldsWritable/ | const MakeStructFieldsWritable (IDE0064 per analyzer) | MakeStructFieldsWritable |
| 52 | CSharpMakeStructMemberReadOnlyCodeFixProvider | ACS/MakeStructMemberReadOnly/ | IDE0251 | MakeStructMemberReadOnly |
| 53 | CSharpMakeStructReadOnlyCodeFixProvider | ACS/MakeStructReadOnly/ | IDE0250 | MakeStructReadOnly |
| 54 | CSharpMakeTypeAbstractCodeFixProvider | ACS/MakeTypeAbstract/ | CS0513 | MakeTypeAbstract |
| 55 | CSharpMakeTypePartialCodeFixProvider | ACS/MakeTypePartial/ | CS0260 | MakeTypePartial |
| 56 | CSharpChangeNamespaceToMatchFolderCodeFixProvider | ACS/MatchFolderAndNamespace/ | (base) IDE0130 | ChangeNamespaceToMatchFolder |
| 57 | MisplacedUsingDirectivesCodeFixProvider | ACS/MisplacedUsingDirectives/ | IDE0065 | MoveMisplacedUsingDirectives |
| 58 | ArrowExpressionClausePlacementCodeFixProvider | ACS/NewLines/ArrowExpressionClausePlacement/ | IDE2006 | ArrowExpressionClausePlacement |
| 59 | ConditionalExpressionPlacementCodeFixProvider | ACS/NewLines/ConditionalExpressionPlacement/ | IDE2005 | ConditionalExpressionPlacement |
| 60 | ConsecutiveBracePlacementCodeFixProvider | ACS/NewLines/ConsecutiveBracePlacement/ | IDE2002 | ConsecutiveBracePlacement |
| 61 | ConstructorInitializerPlacementCodeFixProvider | ACS/NewLines/ConstructorInitializerPlacement/ | IDE2004 | ConstructorInitializerPlacement |
| 62 | EmbeddedStatementPlacementCodeFixProvider | ACS/NewLines/EmbeddedStatementPlacement/ | IDE2001 | EmbeddedStatementPlacement |
| 63 | CSharpDeclareAsNullableCodeFixProvider | ACS/Nullable/ | CS8603, CS8600, CS8625, CS8618 | DeclareAsNullable |
| 64 | CSharpOrderModifiersCodeFixProvider | ACS/OrderModifiers/ | (base) IDE0036 + CS0267 (FixableCompilerErrorIds) | OrderModifiers |
| 65 | CSharpPopulateSwitchExpressionCodeFixProvider | ACS/PopulateSwitch/ | (base ctor arg, not read; IDE0072 per analyzer) | PopulateSwitchExpression |
| 66 | CSharpPopulateSwitchStatementCodeFixProvider | ACS/PopulateSwitch/ | (base ctor arg, not read; IDE0010 per analyzer) | PopulateSwitch |
| 67 | CSharpQualifyMemberAccessCodeFixProvider | ACS/QualifyMemberAccess/ | (base) IDE0009 | QualifyMemberAccess |
| 68 | CSharpRemoveAsyncModifierCodeFixProvider | ACS/RemoveAsyncModifier/ | IDE0390, IDE0391 | RemoveAsyncModifier |
| 69 | CSharpRemoveConfusingSuppressionCodeFixProvider | ACS/RemoveConfusingSuppression/ | IDE0080 | RemoveConfusingSuppression |
| 70 | RemoveInKeywordCodeFixProvider | ACS/RemoveInKeyword/ | CS1615 | RemoveIn |
| 71 | RemoveNewModifierCodeFixProvider | ACS/RemoveNewModifier/ | CS0109 | RemoveNew |
| 72 | CSharpRemoveUnnecessaryUnsafeModifierCodeFixProvider | ACS/RemoveUnneccessaryUnsafeModifier/ (sic, double c) | const RemoveUnnecessaryUnsafeModifier (IDE0380 per analyzer) | RemoveUnnecessaryUnsafeModifier |
| 73 | CSharpRemoveUnnecessaryCastCodeFixProvider | ACS/RemoveUnnecessaryCast/ | IDE0004 | RemoveUnnecessaryCast |
| 74 | CSharpRemoveUnnecessaryDiscardDesignationCodeFixProvider | ACS/RemoveUnnecessaryDiscardDesignation/ | IDE0110 | RemoveUnnecessaryDiscardDesignation |
| 75 | CSharpRemoveUnnecessaryImportsCodeFixProvider | ACS/RemoveUnnecessaryImports/ | (base) RemoveUnnecessaryImportsConstants.DiagnosticFixableId | RemoveUnnecessaryImports |
| 76 | CSharpRemoveUnnecessaryLambdaExpressionCodeFixProvider | ACS/RemoveUnnecessaryLambdaExpression/ | IDE0200 | RemoveUnnecessaryLambdaExpression |
| 77 | CSharpRemoveUnnecessaryNullableDirectiveCodeFixProvider | ACS/RemoveUnnecessaryNullableDirective/ | IDE0240, IDE0241 | RemoveUnnecessaryNullableDirective |
| 78 | CSharpRemoveUnnecessaryParenthesesCodeFixProvider | ACS/RemoveUnnecessaryParentheses/ | (base) IDE0047 | RemoveUnnecessaryParentheses |
| 79 | CSharpRemoveUnnecessaryNullableWarningSuppressionsCodeFixProvider | ACS/RemoveUnnecessarySuppressions/ | const RemoveUnnecessaryNullableWarningSuppression (IDE0370 per analyzer) | RemoveUnnecessaryNullableWarningSuppressions |
| 80 | CSharpRemoveUnreachableCodeCodeFixProvider | ACS/RemoveUnreachableCode/ | IDE0035 | RemoveUnreachableCode |
| 81 | CSharpRemoveUnusedLocalFunctionCodeFixProvider | ACS/RemoveUnusedLocalFunction/ | CS8321 | RemoveUnusedLocalFunction |
| 82 | CSharpRemoveUnusedMembersCodeFixProvider | ACS/RemoveUnusedMembers/ | (base) IDE0051 | RemoveUnusedMembers |
| 83 | CSharpRemoveUnusedValuesCodeFixProvider | ACS/RemoveUnusedParametersAndValues/ | (base) IDE0058, IDE0059 | RemoveUnusedValues |
| 84 | CSharpReplaceDefaultLiteralCodeFixProvider | ACS/ReplaceDefaultLiteral/ | CS8313, CS8505 | ReplaceDefaultLiteral |
| 85 | CSharpSimplifyInterpolationCodeFixProvider | ACS/SimplifyInterpolation/ | (base) IDE0071 | SimplifyInterpolation |
| 86 | CSharpSimplifyLinqTypeCheckAndCastCodeFixProvider | ACS/SimplifyLinqExpression/ | IDE0121 | SimplifyLinqTypeCheckAndCast |
| 87 | CSharpSimplifyPropertyAccessorCodeFixProvider | ACS/SimplifyPropertyAccessor/ | IDE0360 | SimplifyPropertyAccessor |
| 88 | CSharpSimplifyPropertyPatternCodeFixProvider | ACS/SimplifyPropertyPattern/ | IDE0170 | SimplifyPropertyPattern |
| 89 | CSharpTransposeRecordKeywordCodeFixProvider | ACS/TransposeRecordKeyword/ | CS9012 | TransposeRecordKeyword |
| 90 | CSharpUnsealClassCodeFixProvider | ACS/UnsealClass/ | CS0509 | UnsealClass |
| 91 | CSharpUpdateProjectToAllowUnsafeCodeFixProvider | ACS/UpdateProjectToAllowUnsafe/ | CS0227 (project-file change) | UpdateProjectToAllowUnsafe |
| 92 | CSharpUpgradeProjectCodeFixProvider | ACS/UpgradeProject/ | CS8022, CS8023, CS8024, CS8025, CS8026, CS8059, CS8107, CS8302, ... (longer language-version list, tail not read; project-file change) | UpgradeProject |
| 93 | CSharpUseAutoPropertyCodeFixProvider | ACS/UseAutoProperty/ | (base) IDE0032 | UseAutoProperty |
| 94 | CSharpUseCoalesceExpressionForIfNullStatementCheckCodeFixProvider | ACS/UseCoalesceExpression/ | (base) IDE0270 | UseCoalesceExpressionForIfNullStatementCheck |
| 95 | CSharpUseCollectionExpressionForArrayCodeFixProvider | ACS/UseCollectionExpression/ | IDE0300 | UseCollectionExpressionForArray |
| 96 | CSharpUseCollectionExpressionForBuilderCodeFixProvider | ACS/UseCollectionExpression/ | IDE0304 | UseCollectionExpressionForBuilder |
| 97 | CSharpUseCollectionExpressionForCreateCodeFixProvider | ACS/UseCollectionExpression/ | IDE0303 | UseCollectionExpressionForCreate |
| 98 | CSharpUseCollectionExpressionForEmptyCodeFixProvider | ACS/UseCollectionExpression/ | IDE0301 | UseCollectionExpressionForEmpty |
| 99 | CSharpUseCollectionExpressionForFluentCodeFixProvider | ACS/UseCollectionExpression/ | IDE0305 | UseCollectionExpressionForFluent |
| 100 | CSharpUseCollectionExpressionForNewCodeFixProvider | ACS/UseCollectionExpression/ | IDE0306 | UseCollectionExpressionForNew |
| 101 | CSharpUseCollectionExpressionForStackAllocCodeFixProvider | ACS/UseCollectionExpression/ | IDE0302 | UseCollectionExpressionForStackAlloc |
| 102 | CSharpUseCollectionInitializerCodeFixProvider | ACS/UseCollectionInitializer/ | (base) IDE0028 | UseCollectionInitializer |
| 103 | CSharpUseCompoundAssignmentCodeFixProvider | ACS/UseCompoundAssignment/ | (base) IDE0054 | UseCompoundAssignment |
| 104 | CSharpUseCompoundCoalesceAssignmentCodeFixProvider | ACS/UseCompoundAssignment/ | IDE0074 | UseCompoundCoalesceAssignment |
| 105 | CSharpUseConditionalExpressionForAssignmentCodeFixProvider | ACS/UseConditionalExpression/ | (base, not read; IDE0045 per analyzer) | UseConditionalExpressionForAssignment |
| 106 | CSharpUseConditionalExpressionForReturnCodeFixProvider | ACS/UseConditionalExpression/ | (base, not read; IDE0046 per analyzer) | UseConditionalExpressionForReturn |
| 107 | CSharpUseDeconstructionCodeFixProvider | ACS/UseDeconstruction/ | IDE0042 | UseDeconstruction |
| 108 | CSharpUseDefaultLiteralCodeFixProvider | ACS/UseDefaultLiteral/ | IDE0034 | UseDefaultLiteral |
| 109 | CSharpUseExplicitArrayInExpressionTreeCodeFixProvider | ACS/UseExplicitArrayInExpressionTree/ | CS9226 | UseExplicitArrayInExpressionTree |
| 110 | UseExplicitTypeForConstCodeFixProvider | ACS/UseExplicitTypeForConst/ | CS0822 | UseExplicitTypeForConst |
| 111 | UseExpressionBodyForLambdaCodeFixProvider | ACS/UseExpressionBodyForLambda/ | IDE0053 | UseExpressionBodyForLambda |
| 112 | UseExpressionBodyCodeFixProvider | ACS/UseExpressionBody/ | `s_helpers.SelectAsArray(h => h.DiagnosticId)` = IDE0021-IDE0027, IDE0061 | UseExpressionBody |
| 113 | CSharpUseImplicitObjectCreationCodeFixProvider | ACS/UseImplicitObjectCreation/ | IDE0090 | UseImplicitObjectCreation |
| 114 | UseExplicitTypeCodeFixProvider | ACS/UseImplicitOrExplicitType/ | IDE0008 | UseExplicitType |
| 115 | UseImplicitTypeCodeFixProvider | ACS/UseImplicitOrExplicitType/ | IDE0007 | UseImplicitType |
| 116 | CSharpUseImplicitlyTypedLambdaExpressionCodeFixProvider | ACS/UseImplicitlyTypedLambdaExpression/CSharpUseImplicitObjectCreationCodeFixProvider.cs | IDE0350 | UseImplicitlyTypedLambdaExpression |
| 117 | CSharpUseIndexOperatorCodeFixProvider | ACS/UseIndexOrRangeOperator/ | IDE0056 | UseIndexOperator |
| 118 | CSharpUseRangeOperatorCodeFixProvider | ACS/UseIndexOrRangeOperator/ | IDE0057 | UseRangeOperator |
| 119 | CSharpUseInferredMemberNameCodeFixProvider | ACS/UseInferredMemberName/ | (base) IDE0037 | UseInferredMemberName |
| 120 | CSharpUseInterpolatedVerbatimStringCodeFixProvider | ACS/UseInterpolatedVerbatimString/ | CS8401 | UseInterpolatedVerbatimString |
| 121 | CSharpUseIsNullCheckForCastAndEqualityOperatorCodeFixProvider | ACS/UseIsNullCheck/ | IDE0041 | UseIsNullCheckForCastAndEqualityOperator |
| 122 | CSharpUseIsNullCheckForReferenceEqualsCodeFixProvider | ACS/UseIsNullCheck/ | (base) IDE0041 | UseIsNullCheckForReferenceEquals |
| 123 | CSharpUseNullCheckOverTypeCheckCodeFixProvider | ACS/UseIsNullCheck/ | IDE0150 | UseNullCheckOverTypeCheck |
| 124 | CSharpUseLabeledJumpStatementsCodeFixProvider | ACS/UseLabeledJumpStatements/ | IDE0410 | UseLabeledJumpStatements |
| 125 | CSharpUseLocalFunctionCodeFixProvider | ACS/UseLocalFunction/ | IDE0039 | UseLocalFunction |
| 126 | CSharpUseNameofInAttributeCodeFixProvider | ACS/UseNameofInAttribute/ | IDE0280 | UseNameofInAttribute |
| 127 | CSharpUseNullPropagationCodeFixProvider | ACS/UseNullPropagation/ | (base) IDE0031 | UseNullPropagation |
| 128 | CSharpUseObjectInitializerCodeFixProvider | ACS/UseObjectInitializer/ | (base) IDE0017 | UseObjectInitializer |
| 129 | CSharpUsePatternCombinatorsCodeFixProvider | ACS/UsePatternCombinators/ | IDE0078 | UsePatternCombinators |
| 130 | CSharpAsAndMemberAccessCodeFixProvider | ACS/UsePatternMatching/ | IDE0260 | UsePatternMatchingAsAndMemberAccess |
| 131 | CSharpAsAndNullCheckCodeFixProvider | ACS/UsePatternMatching/ | IDE0019 | UsePatternMatchingAsAndNullCheck |
| 132 | CSharpIsAndCastCheckCodeFixProvider | ACS/UsePatternMatching/ | IDE0020 | UsePatternMatchingIsAndCastCheck |
| 133 | CSharpUseNotPatternCodeFixProvider | ACS/UsePatternMatching/ | IDE0083 | UseNotPattern |
| 134 | CSharpUsePrimaryConstructorCodeFixProvider | ACS/UsePrimaryConstructor/ | IDE0290 | UsePrimaryConstructor |
| 135 | UseSimpleUsingStatementCodeFixProvider | ACS/UseSimpleUsingStatement/ | IDE0063 | UseSimpleUsingStatement |
| 136 | CSharpUseSystemThreadingLockCodeFixProvider | ACS/UseSystemThreadingLock/ | IDE0330 | UseSystemThreadingLock |
| 137 | UseThrowExpressionCodeFixProvider | ACS/UseThrowExpression/ | IDE0016 | UseThrowExpression |
| 138 | CSharpUseTupleSwapCodeFixProvider | ACS/UseTupleSwap/ | IDE0180 | UseTupleSwap |
| 139 | CSharpUseUnboundGenericTypeInNameOfCodeFixProvider | ACS/UseUnboundGenericTypeInNameOf/ | IDE0340 | UseUnboundGenericTypeInNameOf |
| 140 | UseUtf8StringLiteralCodeFixProvider | ACS/UseUtf8StringLiteral/ | IDE0230 | UseUtf8StringLiteral |
| 141 | AddRequiredParenthesesCodeFixProvider* | ACO/AddRequiredParentheses/ | IDE0048 | AddRequiredParentheses |
| 142 | NamingStyleCodeFixProvider* | ACO/NamingStyle/ | IDE1006 (const NamingRuleId) | ApplyNamingStyle |
| 143 | ConsecutiveStatementPlacementCodeFixProvider* | ACO/NewLines/ConsecutiveStatementPlacement/ | IDE2003 | ConsecutiveStatementPlacement |
| 144 | MultipleBlankLinesCodeFixProvider* | ACO/NewLines/MultipleBlankLines/AbstractMultipleBlankLinesCodeFixProvider.cs | IDE2000 | RemoveBlankLines |
| 145 | RemoveRedundantEqualityCodeFixProvider* | ACO/RemoveRedundantEquality/ | IDE0100 | RemoveRedundantEquality |
| 146 | RemoveUnnecessaryAttributeSuppressionsCodeFixProvider* | ACO/RemoveUnnecessarySuppressions/ | IDE0076 | RemoveUnnecessaryAttributeSuppressions |
| 147 | RemoveUnnecessaryInlineSuppressionsCodeFixProvider* | ACO/RemoveUnnecessarySuppressions/RemoveUnnecessaryPragmaSuppressionsCodeFixProvider.cs | IDE0079 | RemoveUnnecessaryPragmaSuppressions |
| 148 | SimplifyConditionalCodeFixProvider* | ACO/SimplifyBooleanExpression/ | IDE0075 | SimplifyConditionalExpression |
| 149 | SimplifyLinqExpressionCodeFixProvider* | ACO/SimplifyLinqExpression/ | IDE0120 | SimplifyLinqExpression |
| 150 | UpdateLegacySuppressionsCodeFixProvider* | ACO/UpdateLegacySuppressions/ | IDE0077 | UpdateLegacySuppressions |
| 151 | UseCoalesceExpressionForNullableTernaryConditionalCheckCodeFixProvider* | ACO/UseCoalesceExpression/ | IDE0030 | UseCoalesceExpressionForNullableTernaryConditionalCheck |
| 152 | UseCoalesceExpressionForTernaryConditionalCheckCodeFixProvider* | ACO/UseCoalesceExpression/ | IDE0029 | UseCoalesceExpressionForTernaryConditionalCheck |
| 153 | UseExplicitTupleNameCodeFixProvider* | ACO/UseExplicitTupleName/ | IDE0033 | UseExplicitTupleName |
| 154 | UseSystemHashCodeCodeFixProvider* | ACO/UseSystemHashCode/ | const UseSystemHashCode (IDE0070) | UseSystemHashCode |
| 155 | CSharpAddImportCodeFixProvider | FCS/AddImport/ | `=> AddImportDiagnosticIds.FixableDiagnosticIds` (compiler-error list: CS0103, CS0117, ...); also a public static field with the same list | AddImport |
| 156 | CSharpAddMissingReferenceCodeFixProvider | FCS/AddMissingReference/ | CS0012 (project reference change) | AddMissingReference |
| 157 | CSharpAddSpecificPackageCodeFixProvider | FCS/AddPackage/ | CS8179 (package installer service, not a pure document diff; hypothesis from class name) | AddPackage |
| 158 | GenerateTypeCodeFixProvider | FCS/CodeFixes/GenerateType/ | CS0103, CS0117, CS0234, CS0246, CS0305, CS0308, CS0426, CS0616, CS1574, IDE1007 | GenerateType. **Dialog-backed**: `GenerateTypeCodeActionWithOption : CodeActionWithOptions` |
| 159 | ConvertToProgramMainCodeFixProvider | FCS/ConvertProgram/ | IDE0211 | ConvertToProgramMain |
| 160 | ConvertToTopLevelStatementsCodeFixProvider | FCS/ConvertProgram/ | IDE0210 | ConvertToTopLevelStatements |
| 161 | CSharpImplementNotImplementedExceptionFixProvider | FCS/Copilot/ | IDE3000 (Copilot-backed) | CopilotImplementNotImplementedException |
| 162 | CSharpJsonDetectionCodeFixProvider | FCS/EmbeddedLanguages/ | not shown (base `AbstractJsonDetectionCodeFixProvider`; analyzer id JSON002) | JsonDetection |
| 163 | CSharpFullyQualifyCodeFixProvider | FCS/FullyQualify/ | CS0103, CS0104, CS0246, CS0305, CS0308, CS1574, IDE1007 | FullyQualify |
| 164 | CSharpRemoveUnusedVariableCodeFixProvider | FCS/RemoveUnusedVariable/ | CS0168, CS0219 | RemoveUnusedVariable |
| 165 | CSharpSimplifyThisOrMeCodeFixProvider | FCS/SimplifyThisOrMe/ | not shown (base `AbstractSimplifyThisOrMeCodeFixProvider`) | SimplifyThisOrMe |
| 166 | SimplifyTypeNamesCodeFixProvider | FCS/SimplifyTypeNames/ | not shown (base `AbstractSimplifyTypeNamesCodeFixProvider`) | SimplifyNames |
| 167 | CSharpSpellCheckCodeFixProvider | FCS/SpellCheck/CSharpSpellcheckCodeFixProvider.cs | `GetFixableDiagnosticIds()`: AddImport ids + GenerateMethod ids minus CS0539 + CS0426 + more (tail not read) | SpellCheck |
| 168 | CSharpIsAndCastCheckWithoutNameCodeFixProvider | FCS/UsePatternMatching/ | IDE0038 | UsePatternMatchingIsAndCastCheckWithoutName |
| 169 | PreferFrameworkTypeCodeFixProvider* | FCO/PreferFrameworkType/ | IDE0049 | PreferFrameworkType |

The only dialog-backed code fix is row 158. Rows 91, 92, 156 and 157 change project or package state rather than one document. I read that from the class names and ids, so it is a hypothesis.

#### C. IDE analyzers (`[DiagnosticAnalyzer]`)

There are 121 attributes in 120 files:
- `ANC` (Analyzers/CSharp/Analyzers) has 109 attributes in 108 files. All are `LanguageNames.CSharp` only.
- `ANO` (Analyzers/Core/Analyzers) has 2, both `LanguageNames.CSharp, LanguageNames.VisualBasic`: rows 110 and 111.
- Features has 10, all under `FCS`. There are none in `FCO`.
- `ANC` row 39 and row 40 share one file (`CSharpMakeMethodSynchronousDiagnosticAnalyzer.cs`).

A `~` after an id means it was taken from the same-named `Analyzers/Core/Analyzers/<folder>` base or the id list, not from the class's own file. Where a folder carries several ids, the per-class assignment is partly inferred from the class and `IDEDiagnosticIds.cs` names. The file is `<class>.cs` unless shown.

| # | IDE id | class | dir (ANC unless noted) | flags |
|---|---|---|---|---|
| 1 | IDE0040 ~ | CSharpAddOrRemoveAccessibilityModifiersDiagnosticAnalyzer | AddAccessibilityModifiers/CSharpAddAccessibilityModifiersDiagnosticAnalyzer.cs | missing/redundant accessibility modifiers |
| 2 | IDE0011 | CSharpAddBracesDiagnosticAnalyzer | AddBraces/ | missing braces |
| 3 | IDE0048 ~ | CSharpAddRequiredExpressionParenthesesDiagnosticAnalyzer | AddRequiredParentheses/ | clarifying parentheses (expressions) |
| 4 | IDE0048 ~ | CSharpAddRequiredPatternParenthesesDiagnosticAnalyzer | AddRequiredParentheses/ | clarifying parentheses (patterns) |
| 5 | IDE0160 | ConvertToBlockScopedNamespaceDiagnosticAnalyzer | ConvertNamespace/ | prefer block-scoped namespace |
| 6 | IDE0161 | ConvertToFileScopedNamespaceDiagnosticAnalyzer | ConvertNamespace/ | prefer file-scoped namespace |
| 7 | IDE0211 | ConvertToProgramMainDiagnosticAnalyzer | ConvertProgram/ | prefer Program.Main |
| 8 | IDE0210 | ConvertToTopLevelStatementsDiagnosticAnalyzer | ConvertProgram/ | prefer top-level statements |
| 9 | IDE0066 | ConvertSwitchStatementToExpressionDiagnosticAnalyzer | ConvertSwitchStatementToExpression/ | switch statement to expression |
| 10 | IDE0082 ~ | CSharpConvertTypeOfToNameOfDiagnosticAnalyzer | ConvertTypeofToNameof/ | typeof(T).Name to nameof |
| 11 | IDE0073 ~ | CSharpFileHeaderDiagnosticAnalyzer | FileHeaders/ | file header mismatch |
| 12 | IDE0220 ~ | CSharpForEachCastDiagnosticAnalyzer | ForEachCast/ | foreach explicit cast |
| 13 | IDE0055 ~ (FormattingDiagnosticId) | CSharpFormattingAnalyzer | Formatting/ | formatting violations |
| 14 | IDE0221 | CSharpHiddenExplicitCastDiagnosticAnalyzer | HiddenExplicitCast/ | hidden explicit cast (hidden severity) |
| 15 | IDE0018 | CSharpInlineDeclarationDiagnosticAnalyzer | InlineDeclaration/ | inline out/pattern variable declaration |
| 16 | IDE1005 | InvokeDelegateWithConditionalAccessAnalyzer | InvokeDelegateWithConditionalAccess/ | use `?.Invoke` |
| 17 | IDE0320 | MakeAnonymousFunctionStaticDiagnosticAnalyzer | MakeAnonymousFunctionStatic/ | anonymous function can be static |
| 18 | IDE0044 ~ | CSharpMakeFieldReadonlyDiagnosticAnalyzer | MakeFieldReadonly/ | field can be readonly |
| 19 | IDE0062 | MakeLocalFunctionStaticDiagnosticAnalyzer | MakeLocalFunctionStatic/ | local function can be static |
| 20 | IDE0064 | CSharpMakeStructFieldsWritableDiagnosticAnalyzer | MakeStructFieldsWritable/ | struct fields should be writable |
| 21 | IDE0251 | CSharpMakeStructMemberReadOnlyDiagnosticAnalyzer | MakeStructMemberReadOnly/CSharpMakeStructMemberReadOnlyAnalyzer.cs | struct member can be readonly |
| 22 | IDE0250 | CSharpMakeStructReadOnlyDiagnosticAnalyzer | MakeStructReadOnly/ | struct can be readonly |
| 23 | IDE0130 ~ | CSharpMatchFolderAndNamespaceDiagnosticAnalyzer | MatchFolderAndNamespace/ | namespace does not match folder |
| 24 | IDE0065 | MisplacedUsingDirectivesDiagnosticAnalyzer | MisplacedUsingDirectives/ | using placement |
| 25 | IDE1006 ~ | CSharpNamingStyleDiagnosticAnalyzer | NamingStyle/ | naming rule violations |
| 26 | IDE2006 | ArrowExpressionClausePlacementDiagnosticAnalyzer | NewLines/ArrowExpressionClausePlacement/ | `=>` placement |
| 27 | IDE2005 | ConditionalExpressionPlacementDiagnosticAnalyzer | NewLines/ConditionalExpressionPlacement/ | `?:` placement |
| 28 | IDE2002 | ConsecutiveBracePlacementDiagnosticAnalyzer | NewLines/ConsecutiveBracePlacement/ | blank line between braces |
| 29 | IDE2003 ~ | CSharpConsecutiveStatementPlacementDiagnosticAnalyzer | NewLines/ConsecutiveStatementPlacement/ | blank line after block |
| 30 | IDE2004 | ConstructorInitializerPlacementDiagnosticAnalyzer | NewLines/ConstructorInitializerPlacement/ | `: base()` placement |
| 31 | IDE2001 | EmbeddedStatementPlacementDiagnosticAnalyzer | NewLines/EmbeddedStatementPlacement/ | embedded statement on same line |
| 32 | IDE2000 ~ | CSharpMultipleBlankLinesDiagnosticAnalyzer | NewLines/MultipleBlankLines/ | multiple blank lines |
| 33 | IDE0036 ~ | CSharpOrderModifiersDiagnosticAnalyzer | OrderModifiers/ | modifier order |
| 34 | IDE0072 ~ | CSharpPopulateSwitchExpressionDiagnosticAnalyzer | PopulateSwitch/ | switch expression missing cases |
| 35 | IDE0010 ~ | CSharpPopulateSwitchStatementDiagnosticAnalyzer | PopulateSwitch/ | switch statement missing cases |
| 36 | IDE0009 ~ | CSharpQualifyMemberAccessDiagnosticAnalyzer | QualifyMemberAccess/ | `this.` qualification |
| 37 | IDE0080 | CSharpRemoveConfusingSuppressionDiagnosticAnalyzer | RemoveConfusingSuppression/ | `!` in is-expression |
| 38 | IDE0100 ~ | CSharpRemoveRedundantEqualityDiagnosticAnalyzer | RemoveRedundantEquality/ | `== true` |
| 39 | IDE0390 ~ | CSharpRemoveUnnecessaryAsyncModifierDiagnosticAnalyzer | RemoveUnnecessaryAsyncModifier/CSharpMakeMethodSynchronousDiagnosticAnalyzer.cs | unnecessary async |
| 40 | IDE0391 ~ | CSharpRemoveUnnecessaryAsyncModifierInterfaceImplementationOrOverrideDiagnosticAnalyzer | same file as 39 | same, interface impl/override |
| 41 | IDE0004 ~ | CSharpRemoveUnnecessaryCastDiagnosticAnalyzer | RemoveUnnecessaryCast/ | unnecessary cast |
| 42 | IDE0110 | CSharpRemoveUnnecessaryDiscardDesignationDiagnosticAnalyzer | RemoveUnnecessaryDiscardDesignation/ | unnecessary discard |
| 43 | IDE0005 (+ IDE0005_gen) ~ | CSharpRemoveUnnecessaryImportsDiagnosticAnalyzer | RemoveUnnecessaryImports/ | unused usings |
| 44 | IDE0200 | CSharpRemoveUnnecessaryLambdaExpressionDiagnosticAnalyzer | RemoveUnnecessaryLambdaExpression/ | unnecessary lambda |
| 45 | IDE0240 | CSharpRemoveRedundantNullableDirectiveDiagnosticAnalyzer | RemoveUnnecessaryNullableDirective/ | redundant `#nullable` |
| 46 | IDE0241 | CSharpRemoveUnnecessaryNullableDirectiveDiagnosticAnalyzer | RemoveUnnecessaryNullableDirective/ | unnecessary `#nullable` |
| 47 | IDE0047 ~ | CSharpRemoveUnnecessaryExpressionParenthesesDiagnosticAnalyzer | RemoveUnnecessaryParentheses/ | unnecessary parens (expressions) |
| 48 | IDE0047 ~ | CSharpRemoveUnnecessaryPatternParenthesesDiagnosticAnalyzer | RemoveUnnecessaryParentheses/ | unnecessary parens (patterns) |
| 49 | IDE0076/IDE0077 ~ | CSharpRemoveUnnecessaryAttributeSuppressionsDiagnosticAnalyzer | RemoveUnnecessarySuppressions/ | invalid / legacy `SuppressMessage` |
| 50 | IDE0370 | CSharpRemoveUnnecessaryNullableWarningSuppressionsDiagnosticAnalyzer | RemoveUnnecessarySuppressions/ | unnecessary `!` |
| 51 | IDE0079 ~ | CSharpRemoveUnnecessaryInlineSuppressionsDiagnosticAnalyzer | RemoveUnnecessarySuppressions/CSharpRemoveUnnecessaryPragmaSuppressionsDiagnosticAnalyzer.cs | unnecessary `#pragma` suppression |
| 52 | IDE0380 | CSharpRemoveUnnecessaryUnsafeModifierDiagnosticAnalyzer | RemoveUnnecessaryUnsafeModifier/ | unnecessary `unsafe` |
| 53 | IDE0035 | CSharpRemoveUnreachableCodeDiagnosticAnalyzer | RemoveUnreachableCode/ | unreachable code |
| 54 | IDE0051/IDE0052 ~ | CSharpRemoveUnusedMembersDiagnosticAnalyzer | RemoveUnusedMembers/ | unused / unread private members |
| 55 | IDE0058/IDE0059/IDE0060 ~ | CSharpRemoveUnusedParametersAndValuesDiagnosticAnalyzer | RemoveUnusedParametersAndValues/ | unused expression value / assignment / parameter |
| 56 | IDE0075 ~ | CSharpSimplifyConditionalDiagnosticAnalyzer | SimplifyBooleanExpression/ | simplify conditional |
| 57 | IDE0071 ~ | CSharpSimplifyInterpolationDiagnosticAnalyzer | SimplifyInterpolation/ | simplify interpolation |
| 58 | IDE0120 ~ | CSharpSimplifyLinqExpressionDiagnosticAnalyzer | SimplifyLinqExpression/ | simplify LINQ |
| 59 | IDE0121 | CSharpSimplifyLinqTypeCheckAndCastDiagnosticAnalyzer | SimplifyLinqExpression/ | LINQ OfType simplification |
| 60 | IDE0360 | CSharpSimplifyPropertyAccessorDiagnosticAnalyzer | SimplifyPropertyAccessor/ | simplify accessor |
| 61 | IDE0170 | CSharpSimplifyPropertyPatternDiagnosticAnalyzer | SimplifyPropertyPattern/ | extended property pattern |
| 62 | IDE0032 ~ | CSharpUseAutoPropertyAnalyzer | UseAutoProperty/ | use auto-property |
| 63 | IDE0270 ~ | CSharpUseCoalesceExpressionForIfNullStatementCheckDiagnosticAnalyzer | UseCoalesceExpression/ | `??` for if-null |
| 64 | IDE0030 ~ | CSharpUseCoalesceExpressionForNullableTernaryConditionalCheckDiagnosticAnalyzer | UseCoalesceExpression/ | `??` for nullable ternary |
| 65 | IDE0029 ~ | CSharpUseCoalesceExpressionForTernaryConditionalCheckDiagnosticAnalyzer | UseCoalesceExpression/ | `??` for ternary |
| 66 | IDE0300 | CSharpUseCollectionExpressionForArrayDiagnosticAnalyzer | UseCollectionExpression/ | collection expression, array |
| 67 | IDE0304 | CSharpUseCollectionExpressionForBuilderDiagnosticAnalyzer | UseCollectionExpression/ | builder |
| 68 | IDE0303 | CSharpUseCollectionExpressionForCreateDiagnosticAnalyzer | UseCollectionExpression/ | `Create` |
| 69 | IDE0301 | CSharpUseCollectionExpressionForEmptyDiagnosticAnalyzer | UseCollectionExpression/ | `Empty` |
| 70 | IDE0305 | CSharpUseCollectionExpressionForFluentDiagnosticAnalyzer | UseCollectionExpression/ | fluent `.ToList()` etc. |
| 71 | IDE0306 | CSharpUseCollectionExpressionForNewDiagnosticAnalyzer | UseCollectionExpression/ | `new` |
| 72 | IDE0302 | CSharpUseCollectionExpressionForStackAllocDiagnosticAnalyzer | UseCollectionExpression/ | `stackalloc` |
| 73 | IDE0028 ~ | CSharpUseCollectionInitializerDiagnosticAnalyzer | UseCollectionInitializer/ | collection initializer |
| 74 | IDE0054 ~ | CSharpUseCompoundAssignmentDiagnosticAnalyzer | UseCompoundAssignment/ | `+=` |
| 75 | IDE0074 | CSharpUseCompoundCoalesceAssignmentDiagnosticAnalyzer | UseCompoundAssignment/ | `??=` |
| 76 | IDE0045 ~ | CSharpUseConditionalExpressionForAssignmentDiagnosticAnalyzer | UseConditionalExpression/ | ternary for assignment |
| 77 | IDE0046 ~ | CSharpUseConditionalExpressionForReturnDiagnosticAnalyzer | UseConditionalExpression/ | ternary for return |
| 78 | IDE0042 | CSharpUseDeconstructionDiagnosticAnalyzer | UseDeconstruction/ | deconstruct tuple |
| 79 | IDE0034 | CSharpUseDefaultLiteralDiagnosticAnalyzer | UseDefaultLiteral/ | `default` literal |
| 80 | IDE0053 | UseExpressionBodyForLambdaDiagnosticAnalyzer | UseExpressionBodyForLambda/ | lambda expression body |
| 81 | IDE0021-IDE0027, IDE0061 ~ | UseExpressionBodyDiagnosticAnalyzer | UseExpressionBody/ | expression body per member kind (one analyzer, many ids) |
| 82 | IDE0090 | CSharpUseImplicitObjectCreationDiagnosticAnalyzer | UseImplicitObjectCreation/ | target-typed new |
| 83 | IDE0008 | CSharpUseExplicitTypeDiagnosticAnalyzer | UseImplicitOrExplicitType/ | use explicit type |
| 84 | IDE0007 | CSharpUseImplicitTypeDiagnosticAnalyzer | UseImplicitOrExplicitType/ | use var |
| 85 | IDE0350 | CSharpUseImplicitlyTypedLambdaExpressionDiagnosticAnalyzer | UseImplicitlyTypedLambdaExpression/ | implicit lambda params |
| 86 | IDE0056 | CSharpUseIndexOperatorDiagnosticAnalyzer | UseIndexOrRangeOperator/ | `^` index |
| 87 | IDE0057 | CSharpUseRangeOperatorDiagnosticAnalyzer | UseIndexOrRangeOperator/ | range `..` |
| 88 | IDE0037 ~ | CSharpUseInferredMemberNameDiagnosticAnalyzer | UseInferredMemberName/ | inferred tuple/anon member name |
| 89 | IDE0041 | CSharpUseIsNullCheckForCastAndEqualityOperatorDiagnosticAnalyzer | UseIsNullCheck/ | `is null` |
| 90 | IDE0041 ~ | CSharpUseIsNullCheckForReferenceEqualsDiagnosticAnalyzer | UseIsNullCheck/ | `ReferenceEquals(x, null)` |
| 91 | IDE0150 | CSharpUseNullCheckOverTypeCheckDiagnosticAnalyzer | UseIsNullCheck/ | `is not null` over type check |
| 92 | IDE0410 | CSharpUseLabeledJumpStatementsDiagnosticAnalyzer | UseLabeledJumpStatements/ | labeled break/continue |
| 93 | IDE0039 | CSharpUseLocalFunctionDiagnosticAnalyzer | UseLocalFunction/ | local function over delegate |
| 94 | IDE0280 | CSharpUseNameofInAttributeDiagnosticAnalyzer | UseNameofInNullableAttribute/CSharpUseNameofInNullableAttributeDiagnosticAnalyzer.cs | nameof in attribute |
| 95 | IDE0031 ~ | CSharpUseNullPropagationDiagnosticAnalyzer | UseNullPropagation/ | `?.` |
| 96 | IDE0017 ~ | CSharpUseObjectInitializerDiagnosticAnalyzer | UseObjectInitializer/ | object initializer |
| 97 | IDE0078 | CSharpUsePatternCombinatorsDiagnosticAnalyzer | UsePatternCombinators/ | `and`/`or`/`not` patterns |
| 98 | IDE0260 | CSharpAsAndMemberAccessDiagnosticAnalyzer | UsePatternMatching/ | `as` + member access |
| 99 | IDE0019 | CSharpAsAndNullCheckDiagnosticAnalyzer | UsePatternMatching/ | `as` + null check |
| 100 | IDE0020 | CSharpIsAndCastCheckDiagnosticAnalyzer | UsePatternMatching/ | `is` + cast |
| 101 | IDE0083 | CSharpUseNotPatternDiagnosticAnalyzer | UsePatternMatching/ | `is not` |
| 102 | IDE0290 | CSharpUsePrimaryConstructorDiagnosticAnalyzer | UsePrimaryConstructor/ | primary constructor |
| 103 | IDE0063 | UseSimpleUsingStatementDiagnosticAnalyzer | UseSimpleUsingStatement/ | simple using |
| 104 | IDE0330 | CSharpUseSystemThreadingLockDiagnosticAnalyzer | UseSystemThreadingLock/ | `System.Threading.Lock` |
| 105 | IDE0016 ~ | CSharpUseThrowExpressionDiagnosticAnalyzer | UseThrowExpression/ | throw expression |
| 106 | IDE0180 | CSharpUseTupleSwapDiagnosticAnalyzer | UseTupleSwap/ | tuple swap |
| 107 | IDE0340 | CSharpUseUnboundGenericTypeInNameOfDiagnosticAnalyzer | UseUnboundGenericTypeInNameOf/ | unbound generic in nameof |
| 108 | IDE0230 | UseUtf8StringLiteralDiagnosticAnalyzer | UseUtf8StringLiteral/ | `"..."u8` |
| 109 | IDE0043 ~ | CSharpValidateFormatStringDiagnosticAnalyzer | ValidateFormatString/ | invalid format string |
| 110 | IDE0033 | UseExplicitTupleNameDiagnosticAnalyzer (CS+VB) | ANO/UseExplicitTupleName/ | explicit tuple name |
| 111 | IDE0070 | UseSystemHashCodeDiagnosticAnalyzer (CS+VB) | ANO/UseSystemHashCode/ | `HashCode.Combine` |
| 112 | IDE3000 | CSharpImplementNotImplementedExceptionDiagnosticAnalyzer | FCS/Copilot/ | NotImplementedException (Copilot) |
| 113 | IDE0049 | CSharpPreferFrameworkTypeDiagnosticAnalyzer | FCS/Diagnostics/Analyzers/ | prefer `int` vs `Int32` |
| 114 | IDE0001/IDE0002 ~ | CSharpSimplifyTypeNamesDiagnosticAnalyzer | FCS/Diagnostics/Analyzers/ | simplify names / member access |
| 115 | IDE1007 | CSharpUnboundIdentifiersDiagnosticAnalyzer | FCS/Diagnostics/Analyzers/ | unbound identifier |
| 116 | "FileBasedPrograms" (const `DiagnosticId`, not an IDE id) | FileLevelDirectiveDiagnosticAnalyzer | FCS/Diagnostics/Analyzers/FileBasedPrograms/ | file-level directives |
| 117 | JSON002 | CSharpJsonDetectionAnalyzer | FCS/EmbeddedLanguages/ | JSON string detection |
| 118 | JSON001 | CSharpJsonDiagnosticAnalyzer | FCS/EmbeddedLanguages/ | JSON syntax errors |
| 119 | RE0001 | CSharpRegexDiagnosticAnalyzer | FCS/EmbeddedLanguages/ | regex errors |
| 120 | IDE0003 ~ | CSharpSimplifyThisOrMeDiagnosticAnalyzer | FCS/SimplifyThisOrMe/ | remove `this.` |
| 121 | IDE0038 | CSharpIsAndCastCheckWithoutNameDiagnosticAnalyzer | FCS/UsePatternMatching/ | `is` + cast without name |

IDE ids with no analyzer export in the snapshot are the VB-only and EditorFeatures ones (for example IDE0012-0015, deprecated) and the commented-out ones in `IDEDiagnosticIds.cs`. I did not check for other abstract or internal analyzers without the attribute.

#### D. Public Workspaces API families

All paths are at the pin and public unless marked `internal`.

| Family | type, path |
|---|---|
| Simplifier | `public static partial class Simplifier`, `WCP/Simplification/Simplifier.cs`. `ISimplificationService` is internal: `WSU/Workspace/Core/Simplification/ISimplificationService.cs`. |
| Formatter | `public static class Formatter`, `WCP/Formatting/Formatter.cs`. Options: `public static partial class FormattingOptions`, `WCP/Formatting/FormattingOptions.cs`. `IFormattingService` is internal: `WCP/Formatting/IFormattingService.cs`. |
| ImportAdder | `public static class ImportAdder`, `WCP/Editing/ImportAdder.cs` (add imports for annotated syntax). |
| SyntaxGenerator | `public abstract class SyntaxGenerator : ILanguageService`, `WCP/Editing/SyntaxGenerator.cs`. |
| Renamer | `public static partial class Renamer`, `WCP/Rename/Renamer.cs`. Also `Renamer.RenameDocumentAction*.cs`, `Renamer.SyncNamespaceDocumentAction.cs`, `RenameOptions.cs`, `RenameLocation.cs`. |
| SymbolFinder | `public static partial class SymbolFinder`, `WCP/FindSymbols/SymbolFinder.cs`. Partials: `SymbolFinder_Callers.cs`, `_Declarations_*.cs`, `_FindReferences_Current.cs`, `_FindReferences_Legacy.cs`, `_FindLiteralReferences.cs`, `_FindRenamableReferences.cs`, `_Hierarchy.cs`. `ReferencedSymbol` is public: `WCP/FindSymbols/ReferencedSymbol.cs`. |
| Editing | `public class SyntaxEditor`, `DocumentEditor : SyntaxEditor`, `SolutionEditor`, `public sealed class SymbolEditor`, `public static class SymbolEditorExtensions`; all in `WCP/Editing/`. |
| CodeAction | `public abstract partial class CodeAction`, `WCP/CodeActions/CodeAction.cs` and `CodeAction_Cleanup.cs`. Also `CodeActionWithOptions`, `CodeActionOperation`, `ApplyChangesOperation` and `CodeActionPriority`, all public, in `WCP/CodeActions/`. |
| Provider bases | `public abstract class CodeFixProvider`: `WCP/CodeFixes/CodeFixProvider.cs`. `public abstract class CodeRefactoringProvider`: `WCP/CodeRefactorings/CodeRefactoringProvider.cs`. `FixAllProvider`, `FixAllContext` and `WellKnownFixAllProviders` are public in `WCP/CodeFixes/FixAllOccurrences/`; `BatchFixAllProvider` there is internal. |
| Recommender | `public static class Recommender`, `WCP/Recommendations/Recommender.cs`. |
| Classifier | `public static class Classifier`, `WCP/Classification/Classifier.cs`. |
| Workspace hosts | `public abstract partial class Workspace`: `WCP/Workspace/Workspace.cs`. `public sealed class AdhocWorkspace`: `WCP/Workspace/AdhocWorkspace.cs`. `public sealed class MSBuildWorkspace`: `Workspaces/MSBuild/Core/MSBuild/MSBuildWorkspace.cs`. |

Types an engine might bypass that are internal, so `call-reflection` or `copy` applies:
- `CodeCleaner` is `internal static class`: `WCP/CodeCleanup/CodeCleaner.cs`. Its service `ICodeCleanerService` is internal at `WCP/CodeCleanup/ICodeCleanerService.cs`. The options type is `WSU/Compiler/Core/CodeCleanup/CodeCleanupOptions.cs`.
- `CodeGenerator` is `internal static class`: `WSU/Workspace/Core/CodeGeneration/CodeGenerator.cs`. `CodeGenerationSymbolFactory` and `ICodeGenerationService` are internal in the same folder.
- Organize imports has no public `Organizer` type in `Workspaces`. Only `internal interface IOrganizeImportsService` exists, at `WCP/OrganizeImports/IOrganizeImportsService.cs`.
- Import services, all internal under `WSU/Workspace/Core/LanguageServices/`: `IAddImportsService` (`AddImports/`), `IRemoveUnnecessaryImportsService` (`RemoveUnnecessaryImports/`), `ISyntaxFactsService` (`SyntaxFactsService/`).
- Shared internals: `DocumentExtensions` (`WCP/Shared/Extensions/`), `SyntaxGeneratorExtensions` (in `WSU/Workspace/Core/Extensions/` and `WCP/Shared/Extensions/`), `SemanticModelExtensions`, `SymbolEquivalenceComparer`, `DocumentationComment` (`WCP/Shared/Utilities/`).
- Feature services, all internal `ILanguageService` interfaces:
  - `IMoveTypeService`: `FCO/CodeRefactorings/MoveType/IMoveTypeService.cs`
  - `IEncapsulateFieldService`: `FCO/EncapsulateField/IEncapsulateFieldService.cs`
  - `IExtractMethodService`: `FCO/ExtractMethod/IExtractMethodService.cs`
  - `IGenerateTypeService`: `FCO/GenerateType/IGenerateTypeService.cs`
  - `IMoveToNamespaceService`: `FCO/MoveToNamespace/AbstractMoveToNamespaceService.cs`
  - `IReplaceMethodWithPropertyService`: `FCO/ReplaceMethodWithProperty/IReplaceMethodWithPropertyService.cs`
- Dialog options services, internal: `IChangeSignatureOptionsService`, `IExtractClassOptionsService`, `IExtractInterfaceOptionsService`, `IGenerateTypeOptionsService`, `IMoveStaticMembersOptionsService`, `IMoveToNamespaceOptionsService`, `IPickMembersService`, `IPullMemberUpOptionsService`. Each is in its feature folder under `FCO/`.

#### E. Counts

Method: `Grep` (`output_mode: content`, with `-A 1`, and a multiline `-o` pass for the refactoring attribute) over `src/Features` and `src/Analyzers` (`.cs` only). I counted line-start `[ExportCodeFixProvider(` lines in the saved Grep output with PowerShell on the `.txt` result, not on the `.cs` files. I checked that every attribute's first line contains `LanguageNames.CSharp`, including the multi-line ones, where the first line is `[ExportCodeRefactoringProvider(LanguageNames.CSharp,` and the continuation line is `Name = ...`.

| Item | raw Grep | table rows | diff |
|---|---|---|---|
| `[ExportCodeRefactoringProvider(` with `LanguageNames.CSharp`, Features | 81 (81 files, 1 per file) | 81 | 0 |
| same, Analyzers | 0 | 0 | 0 |
| `[ExportCodeFixProvider(` with `LanguageNames.CSharp`, Analyzers | 154 (`ACS` 140, `ACO` 14) | 154 | 0 |
| same, Features | 15 (14 in `FCS`, 1 in `FCO`) | 15 | 0 |
| code fix total | 169 | 169 | 0 |

The refactoring count (81) and code fix count (169) match the D8 runtime counts. The D9 inventory has 83 entries. Without `NonSourceFileRefactoring` (test-only, `Workspaces/TestAnalyzerReference/NonSourceFileRefactoring.cs`) and `RenameTracking` (EditorFeatures, not in the snapshot) it matches the 81 here. The only `ExportCodeRefactoringProvider` or `ExportCodeFixProvider` hit in `Workspaces`, `LanguageServer` and `CodeStyle` is that test file.

#### Catalogue notes: odd things

- **Hook block.** My first PowerShell call used `Select-String` on the snapshot `.cs` files and the dog-fooding hook blocked it. I switched to `Grep` and post-processed the saved `.txt` Grep outputs with PowerShell.
- **Scratch files.** I wrote three scratch files outside the repo (under the Claude project directory) and one under `tool-results`, and deleted all four. Only harness-generated `tool-results` `.txt` files remain.
- **Names that differ from file names:**
  - ChangeSignature (row 67) and ExtractMethod (row 68): the class is not `Abstract...` but the file is.
  - MultipleBlankLines code fix (row 144): same.
  - Row 116: `CSharpUseImplicitlyTypedLambdaExpressionCodeFixProvider` is in a file named `CSharpUseImplicitObjectCreationCodeFixProvider.cs`.
  - Rows 147, 51: the class names (`...InlineSuppressions...`) differ from the file names (`...PragmaSuppressions...`).
  - Row 167: the class is `CSharpSpellCheckCodeFixProvider` in file `CSharpSpellcheckCodeFixProvider.cs`.
  - Folder `RemoveUnneccessaryUnsafeModifier` is misspelt in the pin.
  - Row 94's analyzer folder is `UseNameofInNullableAttribute`.
  - The `CSharpInlineTemporaryCodeRefactoringProvider` class is in `InlineTemporaryCodeRefactoringProvider.cs`.
- **Fix-all behaviour.** `CSharpIsAndCastCheckWithoutNameCodeFixProvider` passes `supportsFixAll: false`.
- **Code fixes outside a single document.** Rows 91, 92 (project file), 156 (project reference) and 157 (package install) change project or package state rather than one document's text. This is a hypothesis from the class names and ids.
- **Unresolved ids.** Rows 65, 66, 105, 106 give the id from the matching analyzer, not from the code fix. Row 25 and analyzer 13 give IDE0055 by convention; I did not re-read `FormattingDiagnosticIds`.

#### Catalogue notes: not checked

- The `.vb` files, so VB-only exports are excluded by construction.
- The `FixableDiagnosticIds` tails for row 92 (UpgradeProject), row 167 (SpellCheck) and row 155 (the `AddImportDiagnosticIds` list).
- The base-class id lists for rows 162, 165 and 166.
- The IDE-id-to-class pairing inside multi-id folders (rows marked `~`).
- Whether each dialog action's `GetOptions` can be satisfied without UI. That is for the `call-reflection` slices.
- The EditorFeatures and VisualStudio folders, which are not in the snapshot.
agentId: a0ee3954cb5b2a1c5 (use SendMessage with to: 'a0ee3954cb5b2a1c5', summary: '<5-10 word recap>' to continue this agent)
<usage>subagent_tokens: 296744
tool_uses: 56
duration_ms: 749200</usage>

### 2026-08 name map

Current home of each operation named in findings #1-#17 of `docs/current/findings/closed/finding_roslyn_duplication_audit.md` (class and method at `67afdf11`; methods carry an `Async` suffix in source).

| # | Old name (class) | Current class.method (file) | Status |
|---|---|---|---|
| 1 | RenameSymbol (RefactoringEngine) | BasicRefactoringEngine.RenameSymbolAsync (Engines.Basic/BasicRefactoringEngine.cs) | Exists. The `ComputeRenameHunks` helper is removed; a comment in `RenameSymbolAsync` says so. |
| 2 | ExtractMethodSafe (MsToolAugmentEngine) | MsToolAugmentEngine.ExtractMethodSafeAsync (Engines.Basic/MsToolAugmentEngine.cs) | Same class, same name. |
| 3 | ChangeSignature (RefactoringEngine) | SignatureEditEngine.ChangeSignatureAsync (Engines.Basic/SignatureEditEngine.cs) | Moved. |
| 4 | ExtractLocalVariable (RefactoringEngine) | BasicRefactoringEngine.ExtractLocalVariableAsync (Engines.Basic/BasicRefactoringEngine.cs) | Moved. |
| 5 | InlineVariable (SemanticRefactoringLibrary) | SemanticRefactoringEngine.InlineVariableAsync (Engines.Basic/SemanticRefactoringEngine.cs) | Class renamed from Library to Engine. |
| 6 | InlineField (GranularRefactoringEngine) | StructuralRefactoringEngine.InlineFieldAsync (Engines.Advanced/AdvancedStructuralEngine.cs) | Folded in by commit c38af654. |
| 7 | InlineParameter (GranularRefactoringEngine) | StructuralRefactoringEngine.InlineParameterAsync (same file) | Folded in by c38af654. |
| 8 | InlineMethod (RefinementEngine) | StructuralRefactoringEngine.InlineMethodAsync (same file) | Folded in by c38af654. |
| 9 | InlineClass (AdvancedStructuralEngine) | StructuralRefactoringEngine.InlineClassAsync (same file) | The file name is unchanged; the class is `StructuralRefactoringEngine`. |
| 10 | ExtractMembersToPartial (GranularRefactoringEngine) | StructuralRefactoringEngine.ExtractMembersToPartialAsync and ExtractMembersToPartialWithSourceAsync (same file) | Folded in. |
| 11 | IntroduceParameterObject (GranularRefactoringEngine) | StructuralRefactoringEngine.IntroduceParameterObjectAsync (same file) | Folded in. |
| 12 | SafeDeleteUnusedSymbol (StructuralRefinementEngine, Advanced) | StructuralRefinementEngine.SafeDeleteSymbolAsync, 3 overloads (Engines.Basic/StructuralRefinementEngine.cs) | The class moved from Advanced to Basic and the method was renamed. |
| 13 | PullUpMember and PushMembersDown stubs (StructuralRefinementEngine) | Removed | `Search(symbol)` finds no such symbol in any project, tests included. Only a stale doc comment in `MemberMoveEngine.MoveMemberAsync` mentions "PullUpMember". |
| 14 | SyncInterface (RefactoringEngine) | AdvancedRefactoringEngine.SyncInterfaceToImplementationAsync (Engines.Advanced/AdvancedRefactoringEngine.cs) | Moved. |
| 15 | ConvertOutParamsToValueTuple (OutParamRefactoringEngine) | OutParamRefactoringEngine.ConvertOutParamsToValueTupleAsync (Engines.Advanced/OutParamRefactoringEngine.cs) | Same class, new project name. |
| 16 | ParamToPropertyRewriter (GranularRefactoringEngine) | StructuralRefactoringEngine nested private `ParamToPropertyRewriter` (Engines.Advanced/AdvancedStructuralEngine.cs) | Exists. `VisitIdentifierName` still calls `SyntaxFactory.ParseExpression(...)` at two sites. |
| 17 | LogLevel expression (ModernLoggingEngine) | SyntaxModernizationEngine.ConvertToSourceGeneratedLoggingAsync (Engines.Advanced/ModernizationEngine.cs) | `ModernLoggingEngine` was folded in by commit 2fd0e375. The `ParseExpression($"LogLevel.{levelStr}")` call is still present. |

Extra rows from the 2026-08 doc's second table: `ComputeRenameHunks` is removed; `ComputeFormatHunks` still exists as a private static in `BasicRefactoringEngine.cs`, used by `FormatDocumentPreviewAsync`. The rename of `RefactoringEngine` and `SemanticRefactoringLibrary` was not traced to a specific commit (the old `RefactoringEngine.cs` path was last touched before commit 354158ec, the project reorganisation). The MCP tool names in findings #1-#17 were not re-mapped, only the engine methods.

## Why it matters

### Ranking

<!-- Step 10 fills this section (top candidates by gain, then effort, with probe results). -->

### VS Code prior art

<!-- Step 12 fills this section. -->

## Recommendation

<!-- Step 13 fills this section (ranked leverage: host adapter proposal first, then the top candidates). -->

## Out of scope

- Any code change or package reference change (follow-up plans per verdict).
- Compiler internals (plan D2).
- .NET SDK analyzers (CAxxxx) as a route (plan D13); a counterpart that exists only there is named in Notes with route `none`.
- Follow-up proposals per candidate, except the host adapter (plan D15).
- Tool-layer logic in `Tools.*` and `Services.*` that has no engine operation behind it.
- VB-only and test-only Roslyn exports (excluded from the catalogue).

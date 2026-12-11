# Finding: 156 baselined symbol picks (209 picks) are reachable from a writing tool

**Status:** OPEN 2026-12-11. No fix steps here: Advanced and Experimental write picks are the approved D6 exception (resolver plan 4, Q9); Basic write picks belong to plan 5 (`plan_resolver_write_residue`).

## Context

Step 20 of [plan_resolver_reads_and_ratchet](../plans/closed/plan_resolver_reads_and_ratchet.md) added `SymbolPicks_AreOnlyInTheBaseline`; its baseline `docs/known-symbol-picks.txt` holds 262 picks in 201 members. This lists which of them a writing tool can reach.

Method: a temporary probe (not committed) loaded the solution and walked `SymbolFinder.FindReferencesAsync` from each member holding a pick up to methods marked `[McpServerTool]`, skipping test projects, `nameof` and doc comments. A writing tool is one without `ReadOnly = true`. Limits:

- It is a call graph, not a data flow: a listed pick may sit on a read or refusal path of the tool (error text, candidate rows, result paging), or be guarded by a count check. Listed does not mean the pick chooses what is written.
- A tool with several operations is listed if any operation reaches the member.
- Reflection and string-keyed dispatch are not followed.

## What is broken

| Group | Members | Picks |
| --- | --- | --- |
| Reached by a Basic writing tool (some also by Advanced or Experimental) | 89 | 123 |
| Reached only by Advanced or Experimental writing tools | 67 | 86 |
| Server request filters (below) | 2 | 2 |
| Reached only by read-only tools (not listed) | 22 | 24 |
| Not traced to any tool (below) | 21 | 27 |

### Basic writing tools (plan 5 territory)

| Member | Picks | Tool set |
| --- | --- | --- |
| `Common/DocumentLookup.cs::TryResolveUniqueBareName` | 1 | S22 |
| `Common/ProjectLookup.cs::FindProject` | 1 | S23 |
| `Common/ResultPager.cs::Fit` | 1 | S24 |
| `Common/ResultPager.cs::LargestOf` | 1 | S24 |
| `Common/SymbolNotFoundDetail.cs::FindContainerFileAsync` | 1 | S25 |
| `Engines.Basic/AddMemberCallBindingCheck.cs::LocateNewMembersAsync` | 2 | S26 |
| `Engines.Basic/AttributeTextEditBuilder.cs::ParseAttributeList` | 1 | S27 |
| `Engines.Basic/BasicRefactoringEngine.cs::ResolveSummaryTargetAsync` | 1 | S28 |
| `Engines.Basic/CallBindingCheck.cs::CaptureDocumentAsync` | 1 | S29 |
| `Engines.Basic/CallBindingCheck.cs::Describe` | 1 | S29 |
| `Engines.Basic/ChangeNamespaceEngine.cs::ShadowingFactsAsync` | 1 | S30 |
| `Engines.Basic/ChangeSignaturePrimaryConstructor.cs::FindTypeWithPrimaryConstructor` | 1 | S31 |
| `Engines.Basic/CompilerErrorLookupHelper.cs::DescribeCallArityAsync` | 2 | S32 |
| `Engines.Basic/CompilerErrorLookupHelper.cs::DescribeCs0122Async` | 1 | S32 |
| `Engines.Basic/CompilerErrorLookupHelper.cs::DescribeDuplicateDefinitionAsync` | 2 | S32 |
| `Engines.Basic/CompilerErrorLookupHelper.cs::DescribeMissingMemberAsync` | 1 | S32 |
| `Engines.Basic/CopyAndObsoleteCallerRewrite.cs::CollectUsedTypes` | 1 | S30 |
| `Engines.Basic/CopyAndObsoleteCallerRewrite.cs::FindNameConflicts` | 1 | S30 |
| `Engines.Basic/CopyAndObsoleteCallerRewrite.cs::LeftIsOldNamespace` | 1 | S30 |
| `Engines.Basic/CopyAndObsoleteCallerRewrite.cs::NamespaceExists` | 1 | S30 |
| `Engines.Basic/CopyAndObsoleteCallerRewrite.cs::PlanFileEditsAsync` | 2 | S30 |
| `Engines.Basic/CopyAndObsoleteEdits.cs::CollectUsings` | 1 | S30 |
| `Engines.Basic/CopyAndObsoleteMigration.cs::FirstReferenceLineAsync` | 1 | S33 |
| `Engines.Basic/CopyAndObsoleteMigration.cs::ReferencedRewrittenAsync` | 1 | S33 |
| `Engines.Basic/CrefQualifier.cs::QualifyDocumentAsync` | 2 | S34 |
| `Engines.Basic/DeclarationModifierEngine.cs::AddAttributeAsync` | 1 | S27 |
| `Engines.Basic/DeclarationModifierEngine.cs::ReplaceAttributeAsync` | 1 | S27 |
| `Engines.Basic/DocTrailerEngine.cs::CloseDocCore` | 1 | S35 |
| `Engines.Basic/EditImpactSymbolDiff.cs::FindTakenMember` | 1 | S36 |
| `Engines.Basic/EditImpactSymbolDiff.cs::PairRenames` | 2 | S36 |
| `Engines.Basic/ExtractionSolutionOps.cs::AddImplDocumentAsync` | 1 | S37 |
| `Engines.Basic/ExtractionSolutionOps.cs::ForwardMethodsAsync` | 1 | S37 |
| `Engines.Basic/FixtureFieldIntroducer.cs::FindInitializationSourceAsync` | 1 | S38 |
| `Engines.Basic/FixtureFieldIntroducer.cs::TryAddPlanAsync` | 1 | S38 |
| `Engines.Basic/ForwarderSiteRetargeter.cs::ResolveInstanceReceiver` | 1 | S38 |
| `Engines.Basic/MemberEditEngine.cs::BuildRemovalCandidates` | 1 | S39 |
| `Engines.Basic/MemberEditEngine.cs::IsDeclarationStillPresentAsync` | 1 | S39 |
| `Engines.Basic/MemberEditEngine.cs::ReplaceMemberWithAdditionsAsync` | 1 | S39 |
| `Engines.Basic/MemberEditEngine.cs::ResolveInsertAnchorIndex` | 1 | S39 |
| `Engines.Basic/MemberEditEngine.cs::ResolveReplaceTargetAsync` | 1 | S39 |
| `Engines.Basic/MemberExtractionEngine.cs::LoadClassAsync` | 1 | S37 |
| `Engines.Basic/MemberExtractionEngine.cs::RefuseSharedMutableState` | 1 | S37 |
| `Engines.Basic/MemberExtractionEngine.cs::RenameSentinelBackAsync` | 1 | S37 |
| `Engines.Basic/MemberExtractionEngine.cs::ResolveRoots` | 2 | S37 |
| `Engines.Basic/MemberMoveEngine.cs::CompanionDisplayName` | 1 | S40 |
| `Engines.Basic/MemberMoveEngine.cs::MoveInstanceMembersAsync` | 2 | S40 |
| `Engines.Basic/MemberMoveEngine.cs::MoveMembersToBaseTypeAsync` | 1 | S40 |
| `Engines.Basic/MemberMoveEngine.cs::PreviewInstanceMoveCallSitesAsync` | 1 | S40 |
| `Engines.Basic/MemberMoveEngine.cs::RequireNoUnmovedDependencies` | 2 | S40 |
| `Engines.Basic/MemberMoveEngine.cs::SymbolsReferencedBy` | 1 | S40 |
| `Engines.Basic/MemberMoveEngine.cs::ValidateFieldMap` | 2 | S40 |
| `Engines.Basic/MoveMemberCallBindingCheck.cs::BuildPlanAsync` | 2 | S40 |
| `Engines.Basic/MoveMemberUsings.cs::BuildMissingUsingsEdit` | 1 | S40 |
| `Engines.Basic/MoveSetEdgeAnalyzer.cs::AnalyzeCoreAsync` | 1 | S33 |
| `Engines.Basic/MoveSetPlanner.cs::KeptNamespace` | 1 | S33 |
| `Engines.Basic/MsToolAugmentEngine.cs::ExtractMethodSafeAsync` | 2 | S41 |
| `Engines.Basic/SemanticReplaceEngine.cs::CollectSitesAsync` | 2 | S42 |
| `Engines.Basic/SemanticReplaceEngine.cs::DescribeDeclaration` | 2 | S42 |
| `Engines.Basic/SemanticReplaceEngine.cs::GetInverseAliasTargets` | 1 | S42 |
| `Engines.Basic/SemanticReplaceEngine.cs::GetRecordPrimaryParameter` | 1 | S42 |
| `Engines.Basic/SemanticReplaceEngine.cs::IsPassThrough` | 1 | S42 |
| `Engines.Basic/SemanticReplaceEngine.cs::ResolveBoolMemberAsync` | 3 | S42 |
| `Engines.Basic/SignatureEditEngine.cs::BuildCrefParameterList` | 2 | S31 |
| `Engines.Basic/SignatureEditEngine.cs::FindInterfaceDeclarationOfPairAsync` | 1 | S31 |
| `Engines.Basic/SignatureEditEngine.cs::RemoveConstructorParameterAsync` | 3 | S43 |
| `Engines.Basic/SnippetSymbolLocator.cs::FindNamedSymbolInSnippetAsync` | 1 | S44 |
| `Engines.Basic/SnippetSymbolLocator.cs::MapRecordParameterToProperty` | 1 | S44 |
| `Engines.Basic/StaticConversionEdits.cs::FindInstanceStateUses` | 1 | S45 |
| `Engines.Basic/StructuralRefinementEngine.cs::SafeDeleteSymbolAsync` | 4 | S46 |
| `Engines.Basic/SymbolNavigationEngine.cs::DescribeReadSelection` | 1 | S39 |
| `Engines.Basic/SymbolNavigationEngine.cs::GetFileUsingContextAsync` | 1 | S32 |
| `Engines.Basic/SymbolNavigationEngine.cs::GetMemberSourceAsync` | 1 | S39 |
| `Engines.Basic/TestCategoryTaggingEngine.cs::Resolve` | 1 | S47 |
| `Engines.Basic/TestCategoryTaggingEngine.cs::TryGetCategoryName` | 1 | S47 |
| `Engines.Core/Resolution/DocCommentIdResolver.cs::RequireSingle` | 1 | S42 |
| `Engines.Core/Resolution/NameTargetLookup.cs::RequireSingleCore` | 4 | S48 |
| `Engines.Core/Resolution/SyntaxTargetResolver.cs::BuildHintForCandidates` | 1 | S49 |
| `Engines.Core/Resolution/SyntaxTargetResolver.cs::PreferKind` | 1 | S50 |
| `Engines.Core/Resolution/SyntaxTargetResolver.cs::ResolveBySnippetWithWarning` | 3 | S51 |
| `Engines.Core/Resolution/SyntaxTargetResolver.cs::SelectForRead` | 1 | S39 |
| `Engines.Core/Resolution/TypeNameLookup.cs::BuildRowsAsync` | 1 | S52 |
| `Engines.Core/Resolution/TypeNameLookup.cs::MatchAsync` | 2 | S52 |
| `Engines.Core/SnippetMatching/SnippetErrorFormatter.cs::BuildAmbiguous` | 1 | S53 |
| `Engines.Core/SnippetMatching/SnippetErrorFormatter.cs::BuildLooser` | 1 | S53 |
| `Git/GitProcess.cs::ResolveGitExecutablePath` | 1 | S54 |
| `Services.Basic/Docs/DocumentationService.cs::ReadFile` | 6 | S35 |
| `Services.Basic/FileEdits/WholeFileWriteService.cs::ComposeNamespaceUpdateAsync` | 2 | S33 |
| `Services.Basic/GitOps/GitStatusRenameHints.cs::ReadMovePairsFromBlob` | 1 | S55 |
| `Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs::ResolveSolutionPathForRestore` | 1 | S56 |

### Advanced and Experimental writing tools only (Q9 exception)

| Member | Picks | Tool set |
| --- | --- | --- |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ConvertAnonymousToNamedAsync` | 1 | S1 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ConvertExpressionBodyAsync` | 1 | S2 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ConvertMethodToIndexerAsync` | 1 | S2 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ExtractMembersToPartialAsync` | 2 | S3 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ExtractMembersToPartialWithSourceAsync` | 1 | S3 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::InlineParameterAsync` | 1 | S4 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::IntroduceParameterObjectAsync` | 2 | S5 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ReplaceConstructorWithFactoryAsync` | 1 | S6 |
| `Engines.Advanced/AntiPatternEngine.cs::AnalyzeSemaphoreUsageAsync` | 1 | S7 |
| `Engines.Advanced/AntiPatternEngine.cs::FindMissingCancellationTokensAsync` | 1 | S7 |
| `Engines.Advanced/AntiPatternEngine.cs::FindUnboundedRecursionAsync` | 1 | S7 |
| `Engines.Advanced/AsyncBatchEngine.cs::RewriteCallerAsyncBodyAsync` | 1 | S8 |
| `Engines.Advanced/AsyncBatchEngine.cs::SemanticBridgeCallRewriteAsync` | 1 | S8 |
| `Engines.Advanced/AsyncBatchEngine.cs::TryTransformCallerAsync` | 2 | S8 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::AddCancellationTokenToMethodAsync` | 1 | S9 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::ConvertToAsyncBridgeAsync` | 1 | S10 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::ConvertToAsyncEnumerableAsync` | 1 | S2 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::DetectNamespace` | 2 | S11 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::FlagCandidatesInProjectAsync` | 1 | S12 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::FlagMigrationCandidateAsync` | 1 | S13 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::FlagMultipleMigrationCandidatesAsync` | 1 | S12 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::NarrowByContainingType` | 1 | S14 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::OptimizeIndependentAwaitsAsync` | 1 | S2 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::OptimizeToValueTaskAsync` | 1 | S2 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::PropagateCancellationTokenInFileAsync` | 2 | S15 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::PropagateCancellationTokenInSourceAsync` | 1 | S10 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::ResolveMethodByNameAsync` | 1 | S16 |
| `Engines.Advanced/AsyncSafetyEngine.cs::DetectValueTaskMisuseAsync` | 1 | S7 |
| `Engines.Advanced/CodeGenerationEngine.cs::BuildAutoProperty` | 1 | S6 |
| `Engines.Advanced/CodeGenerationEngine.cs::ConvertPropertySafeAsync` | 2 | S6 |
| `Engines.Advanced/CodeGenerationEngine.cs::GenerateFluentBuilderAsync` | 1 | S17 |
| `Engines.Advanced/CodeGenerationEngine.cs::GenerateRepositoryInterfaceAsync` | 1 | S17 |
| `Engines.Advanced/CodeGenerationEngine.cs::ImplementInterfaceAsync` | 1 | S18 |
| `Engines.Advanced/CodeStyleEngine.cs::ConvertPropertyToMethodsAsync` | 1 | S6 |
| `Engines.Advanced/CodeStyleEngine.cs::UseTimeProviderAsync` | 3 | S19 |
| `Engines.Advanced/CommentingEngine.cs::FindEquivalentMemberByName` | 1 | S20 |
| `Engines.Advanced/ControlFlowEngine.cs::FindNonExhaustiveEnumSwitchesAsync` | 1 | S7 |
| `Engines.Advanced/LogicOptimizationEngine.cs::AddGuardClausesAsync` | 1 | S2 |
| `Engines.Advanced/LogicOptimizationEngine.cs::ConvertStaticToExtensionAsync` | 1 | S2 |
| `Engines.Advanced/LogicOptimizationEngine.cs::ExtensionToStaticAsync` | 1 | S2 |
| `Engines.Advanced/LogicOptimizationEngine.cs::ReduceBlockDepthAsync` | 1 | S2 |
| `Engines.Advanced/MetricsEngine.cs::AnalyzeTypeCohesionAsync` | 2 | S7 |
| `Engines.Advanced/ModernizationEngine.cs::RecordToClassAsync` | 1 | S6 |
| `Engines.Advanced/OutParamRefactoringEngine.cs::ConvertOutParamsToValueTupleAsync` | 1 | S2 |
| `Engines.Advanced/PathDrivenTestEngine.cs::GeneratePathDrivenTestsAsync` | 1 | S17 |
| `Engines.Advanced/ResourceSafetyEngine.cs::DetectMemoryLeaksAsync` | 2 | S7 |
| `Engines.Advanced/ResourceSafetyEngine.cs::FindFinalizerOnDisposableAsync` | 1 | S7 |
| `Engines.Advanced/StackOverflowEngine.cs::DetectArgumentNotDecreasing` | 1 | S7 |
| `Engines.Advanced/StackOverflowEngine.cs::DetectDirectRecursion` | 1 | S7 |
| `Engines.Advanced/StackOverflowEngine.cs::DetectInFileInheritanceCycles` | 1 | S7 |
| `Engines.Advanced/StackOverflowEngine.cs::DetectMisboundOverloadChains` | 2 | S7 |
| `Engines.Advanced/TestingEngine.cs::GenerateTestScaffoldAsync` | 1 | S17 |
| `Engines.Basic/BasicRefactoringEngine.cs::UpdateXmlDocsFromSignatureAsync` | 3 | S2 |
| `Engines.Basic/MemberEditEngine.cs::RequireNoDependentDeclarationsAsync` | 1 | S2 |
| `Engines.Basic/MsToolAugmentEngine.cs::ExtractConstantSafeAsync` | 2 | S21 |
| `Engines.Basic/ProjectStructureEngine.cs::DetectLayerViolationsAsync` | 1 | S7 |
| `Engines.Basic/ProjectStructureEngine.cs::FindNamespacePathMismatchesAsync` | 2 | S7 |
| `Engines.Basic/ProjectStructureEngine.cs::FixMismatchedNamespacesAsync` | 1 | S19 |
| `Engines.Basic/StaticConversionEngine.cs::MakeMethodStaticAsync` | 1 | S2 |
| `Engines.Basic/SyntaxUpgradeEngine.cs::ConvertSwitchToExpressionAsync` | 3 | S2 |
| `Engines.Basic/SyntaxUpgradeEngine.cs::UpgradeToFileScopedNamespaceAsync` | 1 | S19 |
| `Engines.Basic/SyntaxUpgradeEngine.cs::UpgradeToPrimaryConstructorAsync` | 1 | S6 |
| `Engines.Basic/SyntaxUpgradeEngine.cs::UseExceptionExpressionsAsync` | 1 | S2 |
| `Engines.Basic/ThreadSafetyEngine.cs::ConvertLockToSemaphoreSlimAsync` | 1 | S2 |
| `Engines.Basic/ThreadSafetyEngine.cs::FindDoubleCheckedLockingAsync` | 2 | S7 |
| `Engines.Basic/ThreadSafetyEngine.cs::MakeMethodThreadSafeAsync` | 2 | S2 |
| `Engines.Core/Resolution/SyntaxTargetResolver.cs::ResolveBySnippetTrustingSingleCandidate` | 1 | S2 |

### Server request filters

Reached from the call-tool filter registrations, not from a tool method (read from the probe roots).

- `Server.Advanced/AgentIdentityCapture.cs::MoveMemberTerm` - runs for `MoveMember` calls.
- `Server.Advanced/ToolArgumentValidator.cs::NormalizeEnumCase` - runs for enum arguments of any tool, writing ones included.

### Not traced to any tool

The walk ended at a member with no production reference: dead engine methods, tool-class methods without `[McpServerTool]`, or test-only helpers. The column names where it ended.

| Member | Picks | Walk ended at |
| --- | --- | --- |
| `Common/SymbolValidator.cs::IsValidSymbolId` | 1 | `SymbolValidator.IsValidSymbolId` |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ApplyExtractConstant` | 1 | `StructuralRefactoringEngine.RunMicroRefactoringAsync` |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ConvertTupleToClassAsync` | 1 | `StructuralRefactoringEngine.ConvertTupleToClassAsync` |
| `Engines.Advanced/AsyncOptimizationEngine.cs::PropagateCancellationTokenInMethodAsync` | 3 | `AsyncOptimizationEngine.PropagateCancellationTokenInMethodAsync` |
| `Engines.Advanced/CodeHealingEngine.cs::ModernizeExceptionsAsync` | 2 | `CodeHealingEngine.ModernizeExceptionsAsync` |
| `Engines.Advanced/DependencyInjectionEngine.cs::AddDependencyAsync` | 1 | `DependencyInjectionEngine.AddDependencyAsync` |
| `Engines.Advanced/DependencyInjectionEngine.cs::AnalyzeDependenciesAsync` | 1 | `DependencyInjectionEngine.AnalyzeDependenciesAsync` |
| `Engines.Advanced/DependencyInjectionEngine.cs::FindCaptiveDependenciesAsync` | 1 | `DependencyInjectionEngine.FindCaptiveDependenciesAsync` |
| `Engines.Advanced/InstrumentationEngine.cs::AddStopwatchDiagnosticsAsync` | 2 | `InstrumentationEngine.AddStopwatchDiagnosticsAsync` |
| `Engines.Advanced/InstrumentationEngine.cs::AddTryCatchToMethodAsync` | 1 | `InstrumentationEngine.AddTryCatchToMethodAsync` |
| `Engines.Advanced/LogicOptimizationEngine.cs::ConvertIfToSwitchExpressionAsync` | 2 | `LogicSimplificationEngine.ConvertIfToSwitchExpressionAsync` |
| `Engines.Advanced/LogicOptimizationEngine.cs::ConvertIfToSwitchStatementAsync` | 2 | `LogicSimplificationEngine.ConvertIfToSwitchStatementAsync` |
| `Engines.Advanced/MappingEngine.cs::GenerateMappingFileAsync` | 1 | `GenerationTools.GenerateMapping` |
| `Engines.Advanced/MappingEngine.cs::ResolveType` | 1 | `GenerationTools.GenerateMapping` |
| `Engines.Advanced/ModernizationEngine.cs::ConvertMethodToExpressionBodyAsync` | 1 | `SyntaxModernizationEngine.ConvertMethodToExpressionBodyAsync` |
| `Engines.Advanced/ModernizationEngine.cs::UseSpanForParsingAsync` | 1 | `SyntaxModernizationEngine.UseSpanForParsingAsync` |
| `Engines.Basic/BasicRefactoringEngine.cs::ConvertIndexerToMethodAsync` | 1 | `BasicRefactoringEngine.ConvertIndexerToMethodAsync` |
| `Engines.Basic/BasicRefactoringEngine.cs::ExtractConstantAsync` | 1 | `BasicRefactoringEngine.ExtractConstantAsync` |
| `Engines.Basic/SyntaxUpgradeEngine.cs::UseNameofExpressionAsync` | 1 | `SyntaxUpgradeEngine.UseNameofExpressionAsync` |
| `Engines.Core/SnippetMatching/SnippetMatchResult.cs::Single` | 1 | `SnippetMatchResult.Single` |
| `Engines.Core/SnippetMatching/SnippetMatchResult.cs::TryGetSingle` | 1 | `SnippetMatchResult.TryGetSingle` |

### Tool sets

- **S1** Advanced: ConvertAnonymousToNamed
- **S2** Experimental: ApplyMethodCodeTransform
- **S3** Advanced: ExtractMembers
- **S4** Advanced: Inline
- **S5** Advanced: IntroduceParameterObject
- **S6** Experimental: ApplyClassCodeTransform
- **S7** Advanced: RunScanDetector
- **S8** Advanced: Asyncify, AsyncifyLoop, UpliftCallers
- **S9** Advanced: Asyncify, AsyncifyLoop, BridgeAsyncMethods
- **S10** Advanced: Asyncify, AsyncifyLoop, BridgeAsyncMethods, EventHandlersToAsync, UpliftCallers
- **S11** Advanced: Asyncify, AsyncifyLoop, PropagateCancellationToken, ScanAsyncMigrationCandidates, UpliftCallers
- **S12** Advanced: Asyncify, AsyncifyLoop, ScanAsyncMigrationCandidates
- **S13** Advanced: Asyncify, AsyncifyLoop, PropagateCancellationToken, UpliftCallers
- **S14** Advanced: Asyncify, AsyncifyLoop, BridgeAsyncMethods, ClearAsyncMigrationCandidateFlags, EventHandlersToAsync, PropagateCancellationToken, UpliftCallers; Experimental: ApplyMethodCodeTransform
- **S15** Advanced: Asyncify, AsyncifyLoop, PropagateCancellationToken
- **S16** Advanced: Asyncify, AsyncifyLoop, BridgeAsyncMethods, EventHandlersToAsync, UpliftCallers; Experimental: ApplyMethodCodeTransform
- **S17** Experimental: Generate
- **S18** Advanced: SyncInterface
- **S19** Experimental: ApplyFileCodeTransform
- **S20** Advanced: BulkComment
- **S21** Advanced: Introduce
- **S22** Advanced: ConvertAnonymousToNamed, ExtractMembers, Inline, InlineClass, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, SyncInterface, WrapRange; Basic: ChangeAccessibility, ChangeSignature, ConstructorParameter, Declaration, DeleteUnusedSymbol, ExtractLocalVariable, ExtractMethod, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveMember, ParameterEdit, RenameSymbol, SummaryComment, SyncTypeAndFilename, TypedMember, UsingDirective, WriteFile
- **S23** Advanced: Asyncify, AsyncifyLoop, ClearAsyncMigrationCandidateFlags, ConvertAnonymousToNamed, ExtractMembers, GenerateDefaultConfigJson, GetPublicApiSurface, Inline, InlineClass, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, RunScanDetector, SyncInterface, WrapRange; Basic: ApplyDiff, ApplyUnifiedDiff, Build, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, Declaration, DeleteUnusedSymbol, EditSnippets, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, McpServerControl, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, ParameterEdit, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, RunTest, SplitProjectByFolder, SummaryComment, SyncTypeAndFilename, TypedMember, UndoChange, UsingDirective, WriteFile; Experimental: ApplyMethodCodeTransform
- **S24** Advanced: AddCancellationToken, Asyncify, AsyncifyLoop, BridgeAsyncMethods, BulkComment, ClearAsyncMigrationCandidateFlags, ConvertAnonymousToNamed, EventHandlersToAsync, ExtractEventHandlers, ExtractMembers, GenerateClassesFromJson, GenerateDefaultConfigJson, GenerateHttpClient, GetPublicApiSurface, Inline, InlineClass, InterpolateString, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, PropagateCancellationToken, RunScanDetector, ScanAsyncMigrationCandidates, SubAgent, SubAgentEval, SyncInterface, UpliftCallers, WrapRange; Basic: AnalyzerRules, ApplyDiff, ApplyUnifiedDiff, Build, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, CreateProject, Declaration, DeleteFile, DeleteUnusedSymbol, EditSnippets, ExternalFileDrift, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, LoadSolution, McpServerControl, McpToolsetControl, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, NamedArguments, ParameterEdit, ProjectDoc, QualifyCrefs, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, RetryFailedChanges, RunTest, SemanticFindReplace, SplitProjectByFolder, SummaryComment, SyncTypeAndFilename, TagTestCategories, TypedMember, UndoChange, UsingDirective, WriteFile; Experimental: ApplyClassCodeTransform, ApplyFileCodeTransform, ApplyMethodCodeTransform, Generate
- **S25** Advanced: ConvertAnonymousToNamed, ExtractMembers, Inline, InlineClass, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, SyncInterface, WrapRange; Basic: ApplyDiff, ApplyUnifiedDiff, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, Declaration, DeleteUnusedSymbol, EditSnippets, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, NamedArguments, ParameterEdit, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, SemanticFindReplace, SummaryComment, SyncTypeAndFilename, TypedMember, UndoChange, UsingDirective, WriteFile
- **S26** Basic: Member, TypedMember
- **S27** Basic: Declaration, ModifyAttribute
- **S28** Advanced: BulkComment; Basic: SummaryComment
- **S29** Basic: ChangeSignature, Member, MoveMember, TypedMember
- **S30** Basic: ChangeNamespace, MoveFile
- **S31** Basic: ChangeSignature
- **S32** Advanced: ConvertAnonymousToNamed, ExtractMembers, Inline, InlineClass, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, SyncInterface, WrapRange; Basic: ApplyDiff, ApplyUnifiedDiff, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, Declaration, EditSnippets, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, ParameterEdit, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, SummaryComment, SyncTypeAndFilename, TypedMember, UndoChange, UsingDirective, WriteFile
- **S33** Basic: MoveFile
- **S34** Basic: MoveMember, QualifyCrefs
- **S35** Basic: ProjectDoc
- **S36** Advanced: ConvertAnonymousToNamed, ExtractMembers, Inline, InlineClass, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, SyncInterface, WrapRange; Basic: ApplyDiff, ApplyUnifiedDiff, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, Declaration, EditSnippets, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, ParameterEdit, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, SummaryComment, SyncTypeAndFilename, TypedMember, UndoChange, UsingDirective, WriteFile; Experimental: ApplyMethodCodeTransform
- **S37** Basic: ExtractClassWithForwarders
- **S38** Basic: RetargetForwarderCallers
- **S39** Basic: Member
- **S40** Basic: MoveMember
- **S41** Advanced: Asyncify, AsyncifyLoop, ExtractEventHandlers; Basic: ExtractMethod
- **S42** Basic: SemanticFindReplace
- **S43** Basic: ConstructorParameter, ParameterEdit
- **S44** Basic: RenameSymbol
- **S45** Basic: Declaration, ModifyModifier, MoveMember
- **S46** Basic: DeleteUnusedSymbol, Member
- **S47** Basic: TagTestCategories
- **S48** Advanced: Asyncify, AsyncifyLoop, BridgeAsyncMethods, EventHandlersToAsync, ExtractMembers, GenerateHttpClient, Inline, InlineClass, IntroduceParameterObject, MoveType, PropagateCancellationToken, ScanAsyncMigrationCandidates, SyncInterface, UpliftCallers; Basic: ChangeSignature, ConstructorParameter, DeleteUnusedSymbol, ExtractClassWithForwarders, Member, MoveMember, ParameterEdit, RetargetForwarderCallers, SyncTypeAndFilename; Experimental: ApplyClassCodeTransform, ApplyMethodCodeTransform, Generate
- **S49** Advanced: BulkComment, Inline; Basic: ChangeAccessibility, ChangeSignature, ConstructorParameter, Declaration, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, ParameterEdit, SummaryComment, TypedMember; Experimental: ApplyMethodCodeTransform
- **S50** Advanced: BulkComment; Basic: Member, SummaryComment
- **S51** Advanced: BulkComment, Inline; Basic: ChangeAccessibility, ChangeSignature, ConstructorParameter, Declaration, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveMember, ParameterEdit, SummaryComment, TypedMember; Experimental: ApplyMethodCodeTransform
- **S52** Advanced: ConvertAnonymousToNamed, ExtractMembers, Inline, InlineClass, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, RunScanDetector, SyncInterface, WrapRange; Basic: ApplyDiff, ApplyUnifiedDiff, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, Declaration, EditSnippets, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, ParameterEdit, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, SummaryComment, SyncTypeAndFilename, TypedMember, UndoChange, UsingDirective, WriteFile; Experimental: Generate
- **S53** Advanced: Asyncify, AsyncifyLoop, BridgeAsyncMethods, BulkComment, ConvertAnonymousToNamed, EventHandlersToAsync, ExtractEventHandlers, ExtractMembers, GenerateHttpClient, Inline, InlineClass, InterpolateString, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, PropagateCancellationToken, RunScanDetector, ScanAsyncMigrationCandidates, SyncInterface, UpliftCallers, WrapRange; Basic: ApplyDiff, ApplyUnifiedDiff, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, Declaration, DeleteUnusedSymbol, EditSnippets, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, ParameterEdit, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, SummaryComment, SyncTypeAndFilename, TypedMember, UndoChange, UsingDirective, WriteFile; Experimental: ApplyClassCodeTransform, ApplyMethodCodeTransform, Generate
- **S54** Basic: Git, GitRemote
- **S55** Basic: Git
- **S56** Basic: LoadSolution

## Root cause

Not traced per entry. The picks predate the rule; the older ratchet only matched name-keyed `First`/`Single` lambdas.

## Why it matters

A positional pick on a write path can edit the first of several matches without telling the caller.

## Recommendation

Decided: plan 5 takes the open Basic write sites its "Plan 5 inputs" name; Advanced and Experimental stay baselined (Q9). Open: whether plan 5 reads the rest of the Basic table for further real write picks (recommended: yes, one read-only classification pass before it is written).

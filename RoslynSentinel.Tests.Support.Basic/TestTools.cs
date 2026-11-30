// Construction factories for the Tools.Basic classes that Tests.Tools.Basic builds by hand; the engine counterpart is
// TestEngines (see its header for the ActivatorUtilities + fresh-container design). The workspace manager is always a
// parameter, never created here, so several constructions in one test keep sharing the manager the test owns.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Battery.Basic;

public static class TestTools
{
    public static WorkspaceReadNavigationImpl WorkspaceReadNavigationImpl(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<WorkspaceReadNavigationImpl>(TestEngines.CreateProvider(workspaceManager), workspaceManager);

    public static WorkspaceReadNavigationImpl WorkspaceReadNavigationImpl(IWorkspaceManager workspaceManager, ILogger<WorkspaceReadNavigationImpl> logger) =>
        ActivatorUtilities.CreateInstance<WorkspaceReadNavigationImpl>(TestEngines.CreateProvider(workspaceManager), workspaceManager, logger);

    /// <summary>
    /// Short form: only the workspace manager is explicit; the engines and helpers the 13-parameter constructor needs
    /// resolve from the fresh container, which shares the caller's manager (see TestEngines.CreateProvider).
    /// </summary>
    public static WorkspaceTools WorkspaceTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<WorkspaceTools>(TestEngines.CreateProvider(workspaceManager), workspaceManager);

    /// <summary>
    /// The shape the BuildTools-style helpers use: all 12 required constructor arguments explicit, so the test's own engines are
    /// the ones the tool class holds.
    /// </summary>
    public static WorkspaceTools WorkspaceTools(
        IWorkspaceManager workspaceManager, ValidationEngine validationEngine, DiffEngine diffEngine, DiagnosticEngine diagnosticEngine, StructuralRefinementEngine structuralRefinementEngine, SentinelConfiguration config, ILogger<WorkspaceTools> logger, BuildEngine buildEngine, SymbolNavigationEngine symbolNavigationEngine, TestRunEngine testRunEngine, WorkspaceReadNavigationImpl readNav, WriteToolAdviceHelper writeAdvice) =>
        ActivatorUtilities.CreateInstance<WorkspaceTools>(
            TestEngines.CreateProvider(workspaceManager),
            workspaceManager, validationEngine, diffEngine, diagnosticEngine,
            structuralRefinementEngine, config, logger, buildEngine,
            symbolNavigationEngine, testRunEngine, readNav, writeAdvice);

    /// <summary>
    /// The only shape the tests use: all six constructor arguments explicit, so the test's own tool class and engines
    /// are the ones WholeFileWriteTools holds.
    /// </summary>
    public static WholeFileWriteTools WholeFileWriteTools(
        IWorkspaceManager workspaceManager, WorkspaceTools workspaceTools, ValidationEngine validationEngine,
        DiffEngine diffEngine, ILogger<WholeFileWriteTools> logger, SymbolNavigationEngine symbolNavigationEngine) =>
        ActivatorUtilities.CreateInstance<WholeFileWriteTools>(
            TestEngines.CreateProvider(workspaceManager),
            workspaceManager, workspaceTools, validationEngine, diffEngine, logger, symbolNavigationEngine);

    public static WorkspaceHealthMiscImpl WorkspaceHealthMiscImpl(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<WorkspaceHealthMiscImpl>(TestEngines.CreateProvider(workspaceManager), workspaceManager);

    public static WorkspaceHealthMiscImpl WorkspaceHealthMiscImpl(IWorkspaceManager workspaceManager, SentinelConfiguration config) =>
        ActivatorUtilities.CreateInstance<WorkspaceHealthMiscImpl>(TestEngines.CreateProvider(workspaceManager), workspaceManager, config);

    /// <summary>
    /// All nine constructor arguments explicit (the only shape the tests use); the manager is the seventh argument.
    /// </summary>
    public static RefactoringStructuralImpl RefactoringStructuralImpl(
        BasicRefactoringEngine refactoringEngine, MemberEditEngine memberEditEngine,
        DeclarationModifierEngine declarationModifierEngine, StaticConversionEngine staticConversionEngine,
        StructuralRefinementEngine structuralRefinementEngine, SymbolNavigationEngine symbolNavigationEngine,
        IWorkspaceManager workspaceManager, ValidationEngine validationEngine, ILogger logger) =>
        ActivatorUtilities.CreateInstance<RefactoringStructuralImpl>(
            TestEngines.CreateProvider(workspaceManager),
            refactoringEngine, memberEditEngine, declarationModifierEngine, staticConversionEngine,
            structuralRefinementEngine, symbolNavigationEngine,
            workspaceManager, validationEngine, logger);

    public static RefactoringStructuralTools RefactoringStructuralTools(RefactoringStructuralImpl impl) =>
        ActivatorUtilities.CreateInstance<RefactoringStructuralTools>(TestEngines.CreateProvider(), impl);

    public static TestCategoryTaggingTools TestCategoryTaggingTools(TestCategoryTaggingImpl impl) =>
        ActivatorUtilities.CreateInstance<TestCategoryTaggingTools>(TestEngines.CreateProvider(), impl);

    /// <summary>
    /// Short form: only the manager is explicit; the engines resolve from the fresh container, which shares the caller's
    /// manager. The non-generic ILogger parameter is not registered, so a NullLogger is passed.
    /// </summary>
    public static RefactoringStructuralImpl RefactoringStructuralImpl(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<RefactoringStructuralImpl>(
            TestEngines.CreateProvider(workspaceManager), workspaceManager, NullLogger<RefactoringStructuralImpl>.Instance);

    /// <summary>Short form: the tool class over a short-form impl (see <see cref="RefactoringStructuralImpl(IWorkspaceManager)"/>).</summary>
    public static RefactoringStructuralTools RefactoringStructuralTools(IWorkspaceManager workspaceManager) =>
        RefactoringStructuralTools(RefactoringStructuralImpl(workspaceManager));

    public static RefactoringExtractionDocsImpl RefactoringExtractionDocsImpl(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<RefactoringExtractionDocsImpl>(
            TestEngines.CreateProvider(workspaceManager), workspaceManager, NullLogger<RefactoringExtractionDocsImpl>.Instance);

    public static RefactoringSignatureImpl RefactoringSignatureImpl(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<RefactoringSignatureImpl>(
            TestEngines.CreateProvider(workspaceManager), workspaceManager, NullLogger<RefactoringSignatureImpl>.Instance);

    /// <summary>Short form: the caller's workspace tools and manager are explicit; the engines resolve from the container.</summary>
    public static WholeFileWriteTools WholeFileWriteTools(IWorkspaceManager workspaceManager, WorkspaceTools workspaceTools) =>
        ActivatorUtilities.CreateInstance<WholeFileWriteTools>(
            TestEngines.CreateProvider(workspaceManager), workspaceManager, workspaceTools);

    public static SymbolRelationshipImpl SymbolRelationshipImpl(
        DiscoveryEngine discoveryEngine, SymbolNavigationEngine symbolNavigationEngine,
        IWorkspaceManager workspaceManager, ILogger logger) =>
        ActivatorUtilities.CreateInstance<SymbolRelationshipImpl>(
            TestEngines.CreateProvider(workspaceManager), discoveryEngine, symbolNavigationEngine, workspaceManager, logger);

    public static TestCategoryTaggingImpl TestCategoryTaggingImpl(
        TestCategoryTaggingEngine engine, TestCategoryApplyEngine applyEngine,
        IWorkspaceManager workspaceManager, ILogger logger) =>
        ActivatorUtilities.CreateInstance<TestCategoryTaggingImpl>(
            TestEngines.CreateProvider(workspaceManager), engine, applyEngine, workspaceManager, logger);

    /// <summary>
    /// The manager is passed explicitly so the tool class shares the caller's workspace manager; the engines resolve from the fresh container.
    /// </summary>
    public static CoreRefactoringTools CoreRefactoringTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<CoreRefactoringTools>(TestEngines.CreateProvider(workspaceManager), workspaceManager);

    /// <summary>Short form: the tool class over the short-form signature impl (see <see cref="RefactoringSignatureImpl(IWorkspaceManager)"/>).</summary>
    public static RefactoringSignatureTools RefactoringSignatureTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<RefactoringSignatureTools>(TestEngines.CreateProvider(workspaceManager), RefactoringSignatureImpl(workspaceManager));

    /// <summary>Short form: the tool class over the short-form extraction-docs impl (see <see cref="RefactoringExtractionDocsImpl(IWorkspaceManager)"/>).</summary>
    public static RefactoringExtractionDocsTools RefactoringExtractionDocsTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<RefactoringExtractionDocsTools>(TestEngines.CreateProvider(workspaceManager), RefactoringExtractionDocsImpl(workspaceManager));

    /// <summary>Short form: the tool class over the short-form structural impl (see <see cref="RefactoringStructuralImpl(IWorkspaceManager)"/>).</summary>
    public static TypedMemberTools TypedMemberTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<TypedMemberTools>(TestEngines.CreateProvider(workspaceManager), RefactoringStructuralImpl(workspaceManager));

    /// <summary>Short form: the impl (SymbolRelationshipImpl) is resolved from the fresh container, which shares the caller's manager.</summary>
    public static SymbolRelationshipTools SymbolRelationshipTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<SymbolRelationshipTools>(TestEngines.CreateProvider(workspaceManager));

    public static TypePlacementTools TypePlacementTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<TypePlacementTools>(TestEngines.CreateProvider(workspaceManager));

    /// <summary>Short form: the impl (SymbolNavigationImpl) is resolved from the fresh container, which shares the caller's manager.</summary>
    public static SymbolNavigationTools SymbolNavigationTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<SymbolNavigationTools>(TestEngines.CreateProvider(workspaceManager));
}

// Construction factories for the engine classes that Tests.Tools.Basic builds by hand (pilot:
// docs/current/plans/plan_test_construction_factories_pilot.md). One static NON-GENERIC method per class, named after it,
// so SemanticFindReplace(operation: replaceConstruction) can rewrite `new X(...)` to `TestEngines.X(...)`.
//
// Every factory is ActivatorUtilities.CreateInstance<T>(provider, <explicit args>): the arguments a call site passes are
// explicit (matched by runtime type) and every other constructor parameter resolves from a FRESH container built per call
// from the production registration methods, so a new constructor parameter is absorbed here once and no state is shared
// between tests (SymbolNavigationEngine is the exception, see its factory). The container is not disposed: ActivatorUtilities does not track the instance it creates, and what the
// container itself resolves (default engines, loggers) holds nothing that needs disposing in a test process.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Basic.Queries;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Engines.Basic.TestCategorization;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Support.Basic;

public static class TestEngines
{
    static TestEngines()
    {
        // Tests must not leave reusable MSBuild nodes holding pipes or orphaned after the test host exits; spawned dotnet build/test children inherit this.
        Environment.SetEnvironmentVariable("MSBUILDDISABLENODEREUSE", "1");
    }

    /// <summary>
    /// Fresh container for one factory call. When a workspace manager is passed it replaces the registered one for
    /// every workspace role interface the instance implements, so every engine the container resolves for the
    /// parameters the call site did NOT pass shares the caller's manager rather than a second PersistentWorkspaceManager.
    /// </summary>
    internal static ServiceProvider CreateProvider(IWorkspaceManager? workspaceManager = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRoslynSentinelEnginesBasic();
        // TODO: AddRoslynSentinelToolServicesBasic lives in Tools.Basic, so Tests.Services.Basic depends on the tool layer transitively.
        services.AddRoslynSentinelToolServicesBasic();
        if (workspaceManager != null)
        {
            // AddWorkspaceRoles (instance mode) registers every role the instance implements; the last registration wins.
            services.AddWorkspaceRoles(workspaceManager);
        }

        return services.BuildServiceProvider();
    }

    // solutionPath (optional): when set, assigned to SolutionPath before the manager is returned.
    public static PersistentWorkspaceManager PersistentWorkspaceManager(ILogger<IWorkspaceManager> logger, string? solutionPath = null)
    {
        var manager = ActivatorUtilities.CreateInstance<PersistentWorkspaceManager>(CreateProvider(), logger);
        // 120 s: the 30 s product default flakes with SolutionLoadTimeoutException under full/parallel runs (punchlist F1); same value as TestSolutionFixture.LoadTimeout.
        manager.DefaultLoadTimeout = TimeSpan.FromSeconds(120);
        if (solutionPath is not null)
        {
            manager.SolutionPath = solutionPath;
        }

        return manager;
    }

    public static SentinelConfiguration SentinelConfiguration() =>
        ActivatorUtilities.CreateInstance<SentinelConfiguration>(CreateProvider());

    public static DiffEngine DiffEngine() =>
        ActivatorUtilities.CreateInstance<DiffEngine>(CreateProvider());

    public static SymbolNavigationEngine SymbolNavigationEngine(IWorkspaceManager workspaceManager) =>
        new SymbolNavigationEngine(workspaceManager, NullLogger<SymbolNavigationEngine>.Instance);

    public static SymbolNavigationEngine SymbolNavigationEngine(IWorkspaceManager workspaceManager, ILogger<SymbolNavigationEngine> logger) =>
        new SymbolNavigationEngine(workspaceManager, logger);

    public static ValidationEngine ValidationEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<ValidationEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static ValidationEngine ValidationEngine(IWorkspaceManager workspaceManager, DiffEngine diffEngine, ILogger<ValidationEngine> logger) =>
        ActivatorUtilities.CreateInstance<ValidationEngine>(CreateProvider(workspaceManager), workspaceManager, diffEngine, logger);

    public static ValidateAndApplyService ValidateAndApplyService(IWorkspaceManager workspaceManager) =>
        new ValidateAndApplyService(
            workspaceManager as IEditAttributionLedgerProvider,
            new ValidationRejectionDescriber(SymbolNavigationEngine(workspaceManager), activeToolSurface: null));

    public static StructuralRefinementEngine StructuralRefinementEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<StructuralRefinementEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static StructuralRefinementEngine StructuralRefinementEngine(IWorkspaceManager workspaceManager, SentinelConfiguration config) =>
        ActivatorUtilities.CreateInstance<StructuralRefinementEngine>(CreateProvider(workspaceManager), workspaceManager, config);

    public static DiagnosticEngine DiagnosticEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<DiagnosticEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static BuildEngine BuildEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<BuildEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static BuildEngine BuildEngine(IWorkspaceManager workspaceManager, DiagnosticEngine diagnosticEngine) =>
        ActivatorUtilities.CreateInstance<BuildEngine>(CreateProvider(workspaceManager), workspaceManager, diagnosticEngine);

    public static TestRunEngine TestRunEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<TestRunEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static BasicRefactoringEngine BasicRefactoringEngine(IWorkspaceManager workspaceManager, ILogger<BasicRefactoringEngine> logger, SentinelConfiguration config) =>
        ActivatorUtilities.CreateInstance<BasicRefactoringEngine>(CreateProvider(workspaceManager), workspaceManager, logger, config);

    public static StaticConversionEngine StaticConversionEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<StaticConversionEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static AttributeEditEngine AttributeEditEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<AttributeEditEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static SignatureEditEngine SignatureEditEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<SignatureEditEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static SignatureEditEngine SignatureEditEngine(IWorkspaceManager workspaceManager, SentinelConfiguration config) =>
        ActivatorUtilities.CreateInstance<SignatureEditEngine>(CreateProvider(workspaceManager), workspaceManager, config);

    public static MemberEditEngine MemberEditEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<MemberEditEngine>(CreateProvider(workspaceManager), workspaceManager, StructuralRefinementEngine(workspaceManager));

    public static MemberEditEngine MemberEditEngine(IWorkspaceManager workspaceManager, SentinelConfiguration config) =>
        ActivatorUtilities.CreateInstance<MemberEditEngine>(CreateProvider(workspaceManager), workspaceManager, StructuralRefinementEngine(workspaceManager, config));

    public static MemberMoveEngine MemberMoveEngine(IWorkspaceManager workspaceManager, ValidationEngine validationEngine) =>
        ActivatorUtilities.CreateInstance<MemberMoveEngine>(CreateProvider(workspaceManager), workspaceManager, validationEngine);

    public static ForwarderRetargetEngine ForwarderRetargetEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<ForwarderRetargetEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static MsToolAugmentEngine MsToolAugmentEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<MsToolAugmentEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static DiscoveryEngine DiscoveryEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<DiscoveryEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static UsageQueryEngine UsageQueryEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<UsageQueryEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static UsageQueryEngine UsageQueryEngine(IWorkspaceManager workspaceManager, SymbolNavigationEngine symbolNavigationEngine) =>
        ActivatorUtilities.CreateInstance<UsageQueryEngine>(CreateProvider(workspaceManager), workspaceManager, symbolNavigationEngine);

    public static MetricsEngine MetricsEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<MetricsEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static ControlFlowEngine ControlFlowEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<ControlFlowEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static TestCategoryTaggingEngine TestCategoryTaggingEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<TestCategoryTaggingEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static TestCategoryApplyEngine TestCategoryApplyEngine(IWorkspaceManager workspaceManager, ValidationEngine validationEngine) =>
        ActivatorUtilities.CreateInstance<TestCategoryApplyEngine>(CreateProvider(workspaceManager), workspaceManager, validationEngine);

    // Basic-engine types the Advanced test projects construct heavily (Step 5 survey).
    public static SolutionStructureEngine SolutionStructureEngine(IWorkspaceManager workspaceManager, SentinelConfiguration config) =>
        ActivatorUtilities.CreateInstance<SolutionStructureEngine>(CreateProvider(workspaceManager), workspaceManager, config);

    public static SyntaxUpgradeEngine SyntaxUpgradeEngine(IWorkspaceManager workspaceManager, SentinelConfiguration config) =>
        ActivatorUtilities.CreateInstance<SyntaxUpgradeEngine>(CreateProvider(workspaceManager), workspaceManager, config);

    public static ThreadSafetyEngine ThreadSafetyEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<ThreadSafetyEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static SemanticRefactoringEngine SemanticRefactoringEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<SemanticRefactoringEngine>(CreateProvider(workspaceManager), workspaceManager);

    public static ImpactAnalyzer ImpactAnalyzer(IWorkspaceManager workspaceManager, ILogger<ImpactAnalyzer> logger) =>
        ActivatorUtilities.CreateInstance<ImpactAnalyzer>(CreateProvider(workspaceManager), workspaceManager, logger);

    public static InventoryEngine InventoryEngine(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<InventoryEngine>(CreateProvider(workspaceManager), workspaceManager);
}

// Builds the services the WorkspaceTools class holds, for tests that call them directly. Kept out of TestTools, whose
// factory methods must be named after their return type (see TestFactoryResolveTests).

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Basic.ProjectAdmin;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Support.Basic;

public static class WorkspaceServiceSetFactory
{
    /// <summary>
    /// The services the 11-argument <c>WorkspaceTools</c> factory's tool class would hold, built the way its
    /// constructor builds them, so the test's own engines, config and logger are the ones the services use.
    /// <paramref name="diffEngine"/> is unused (as in the tool constructor) and kept so call sites pass the same list.
    /// </summary>
    public static WorkspaceServiceSet Create(
        IWorkspaceManager workspaceManager, ValidationEngine validationEngine, DiffEngine diffEngine, DiagnosticEngine diagnosticEngine, StructuralRefinementEngine structuralRefinementEngine, SentinelConfiguration config, ILogger<WorkspaceTools> logger, BuildEngine buildEngine, SymbolNavigationEngine symbolNavigationEngine, TestRunEngine testRunEngine, WorkspaceReadNavigationService readNav) =>
        // Not disposed, same as the TestTools factories (see TestEngines).
        Build(TestEngines.CreateProvider(workspaceManager), workspaceManager, validationEngine, diagnosticEngine, structuralRefinementEngine, config, logger, buildEngine, symbolNavigationEngine, testRunEngine, readNav);

    /// <summary>
    /// The same set with every constructor argument taken from <paramref name="provider"/>, for a test that shares the
    /// provider's engines and SentinelConfiguration with other tools.
    /// </summary>
    public static WorkspaceServiceSet Create(IServiceProvider provider, IWorkspaceManager workspaceManager) =>
        Build(
            provider,
            workspaceManager,
            provider.GetRequiredService<ValidationEngine>(),
            provider.GetRequiredService<DiagnosticEngine>(),
            provider.GetRequiredService<StructuralRefinementEngine>(),
            provider.GetRequiredService<SentinelConfiguration>(),
            provider.GetRequiredService<ILogger<WorkspaceTools>>(),
            provider.GetRequiredService<BuildEngine>(),
            provider.GetRequiredService<SymbolNavigationEngine>(),
            provider.GetRequiredService<TestRunEngine>(),
            provider.GetRequiredService<WorkspaceReadNavigationService>());

    private static WorkspaceServiceSet Build(
        IServiceProvider provider, IWorkspaceManager workspaceManager, ValidationEngine validationEngine, DiagnosticEngine diagnosticEngine, StructuralRefinementEngine structuralRefinementEngine, SentinelConfiguration config, ILogger<WorkspaceTools> logger, BuildEngine buildEngine, SymbolNavigationEngine symbolNavigationEngine, TestRunEngine testRunEngine, WorkspaceReadNavigationService readNav)
    {
        var editEffects = provider.GetService<RoslynSentinel.Common.OperationLedger.IEditEffectIndexProvider>();
        var attribution = provider.GetService<RoslynSentinel.Common.OperationLedger.IEditAttributionLedgerProvider>();
        var symbolNavigation = new RoslynSentinel.Services.Core.Navigation.SymbolNavigationService(
            symbolNavigationEngine, new ImpactAnalyzer(workspaceManager), workspaceManager, logger);
        var symbolRelationship = new RoslynSentinel.Services.Basic.Navigation.SymbolRelationshipService(
            new DiscoveryEngine(workspaceManager), new RoslynSentinel.Engines.Analysis.UsageQueryEngine(workspaceManager), symbolNavigationEngine, workspaceManager);

        return new WorkspaceServiceSet(
            new RoslynSentinel.Services.Basic.BuildTest.WorkspaceBuildTestService(workspaceManager, diagnosticEngine, buildEngine, testRunEngine, logger, editAttributionLedgerProvider: attribution),
            new RoslynSentinel.Services.Basic.FileEdits.WorkspaceFileEditService(workspaceManager, readNav, logger, validationEngine, symbolNavigationEngine, editEffectIndexProvider: editEffects, editAttributionLedgerProvider: attribution),
            new RoslynSentinel.Services.Basic.Navigation.SearchService(readNav, symbolNavigation, symbolRelationship, new RoslynSentinel.Services.Core.Navigation.SearchRetryProbe(readNav, symbolNavigation, workspaceManager)),
            readNav,
            new RoslynSentinel.Services.Basic.ProjectAdmin.WorkspaceHealthMiscService(workspaceManager, config, logger),
            new RoslynSentinel.Services.Basic.ProjectAdmin.WorkspaceProjectManagementService(workspaceManager, logger, new RoslynSentinel.Engines.Basic.ProjectStructure.ProjectSetupEngine(workspaceManager),
                backgroundReloadSource: provider.GetService<IBackgroundReloadSource>()),
            ActivatorUtilities.CreateInstance<CoreRefactoringService>(provider, workspaceManager, structuralRefinementEngine, logger),
            new RoslynSentinel.Services.Basic.ProjectAdmin.ProjectManagementService(workspaceManager, logger,
                new RoslynSentinel.Engines.Basic.ProjectStructure.ProjectSetupEngine(workspaceManager)));
    }
}

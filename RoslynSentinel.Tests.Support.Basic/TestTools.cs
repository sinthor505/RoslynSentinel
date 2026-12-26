// Construction factories for the Tools.Basic classes that Tests.Tools.Basic builds by hand; the engine counterpart is
// TestEngines (see its header for the ActivatorUtilities + fresh-container design). The workspace manager is always a
// parameter, never created here, so several constructions in one test keep sharing the manager the test owns.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Basic.TestCategorization;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Snippets;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Basic.ProjectAdmin;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Support.Basic;

public static class TestTools
{
    /// <summary>
    /// One instance from its own <see cref="ToolContainer"/>, for a test that needs a single object. The container is not
    /// disposed (see TestEngines for why that is safe), and two calls share nothing: use ToolContainer to share engines.
    /// </summary>
    public static T Create<T>(IWorkspaceManager workspaceManager, Action<IServiceCollection>? configure = null)
        where T : notnull =>
        ToolContainer(workspaceManager, configure).GetRequiredService<T>();

    /// <summary>
    /// One container for a whole test: the server's engine, tool-service and tool-class registrations over the caller's
    /// workspace manager, so everything resolved from it shares the same singletons. Dispose it; the manager stays the
    /// caller's to dispose. The manager is required so no test gets the real one by omission (see
    /// RealWorkspaceManagerRatchetTests, which does not see callers of a wrapping helper). ToolsetControlTools also needs a
    /// ToolsetService, which is host state: add one through <paramref name="configure"/> to resolve it.
    /// </summary>
    public static ServiceProvider ToolContainer(IWorkspaceManager workspaceManager, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelToolServicesBasic();
        services.AddRoslynSentinelToolClassesBasic();
        services.AddWorkspaceRoles(workspaceManager);
        configure?.Invoke(services);

        return services.BuildServiceProvider();
    }

    public static WorkspaceReadNavigationService WorkspaceReadNavigationService(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<WorkspaceReadNavigationService>(TestEngines.CreateProvider(workspaceManager), workspaceManager);

    public static WorkspaceReadNavigationService WorkspaceReadNavigationService(IWorkspaceManager workspaceManager, ILogger<WorkspaceReadNavigationService> logger) =>
        ActivatorUtilities.CreateInstance<WorkspaceReadNavigationService>(TestEngines.CreateProvider(workspaceManager), workspaceManager, logger);

    /// <summary>
    /// Short form: only the workspace manager is explicit; the engines and helpers the constructor needs
    /// resolve from the fresh container, which shares the caller's manager (see TestEngines.CreateProvider).
    /// </summary>
    public static WorkspaceTools WorkspaceTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<WorkspaceTools>(TestEngines.CreateProvider(workspaceManager));

    /// <summary>
    /// The shape the BuildTools-style helpers use: the engines explicit, so the test's own engines are the ones the
    /// services behind the tool class hold.
    /// </summary>
    public static WorkspaceTools WorkspaceTools(
        IWorkspaceManager workspaceManager, ValidationEngine validationEngine, DiagnosticEngine diagnosticEngine, ILogger<WorkspaceTools> logger, BuildEngine buildEngine, SymbolNavigationEngine symbolNavigationEngine, TestRunEngine testRunEngine, WorkspaceReadNavigationService readNav)
    {
        var provider = TestEngines.CreateProvider(workspaceManager);
        ILogger serviceLogger = logger;
        var fileEdit = ActivatorUtilities.CreateInstance<WorkspaceFileEditService>(provider, workspaceManager, readNav, serviceLogger, validationEngine, symbolNavigationEngine);
        var buildTest = ActivatorUtilities.CreateInstance<WorkspaceBuildTestService>(provider, workspaceManager, diagnosticEngine, buildEngine, testRunEngine, serviceLogger);
        var projects = ActivatorUtilities.CreateInstance<ProjectManagementService>(provider, workspaceManager, serviceLogger);
        var symbolNavigation = ActivatorUtilities.CreateInstance<SymbolNavigationService>(provider, symbolNavigationEngine, workspaceManager, serviceLogger);
        var relationship = ActivatorUtilities.CreateInstance<SymbolRelationshipService>(provider, symbolNavigationEngine, workspaceManager);
        var probe = ActivatorUtilities.CreateInstance<SearchRetryProbe>(provider, readNav, symbolNavigation, workspaceManager);
        var search = ActivatorUtilities.CreateInstance<SearchService>(provider, readNav, symbolNavigation, relationship, probe);

        return ActivatorUtilities.CreateInstance<WorkspaceTools>(provider, projects, buildTest, fileEdit, search, readNav);
    }

    /// <summary>
    /// All arguments explicit, so the test's own tool class and engines are the ones WholeFileWriteTools holds.
    /// </summary>
    public static WholeFileWriteTools WholeFileWriteTools(
        IWorkspaceManager workspaceManager, WorkspaceTools workspaceTools, ValidationEngine validationEngine,
        DiffEngine diffEngine, ILogger<WholeFileWriteTools> logger, SymbolNavigationEngine symbolNavigationEngine)
    {
        var provider = TestEngines.CreateProvider(workspaceManager);
        ILogger serviceLogger = logger;
        var service = ActivatorUtilities.CreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(
            provider, workspaceManager, validationEngine, diffEngine, serviceLogger, symbolNavigationEngine);

        return ActivatorUtilities.CreateInstance<WholeFileWriteTools>(provider, service, workspaceTools, logger);
    }

    public static WorkspaceHealthMiscService WorkspaceHealthMiscService(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<WorkspaceHealthMiscService>(TestEngines.CreateProvider(workspaceManager), workspaceManager);

    public static WorkspaceHealthMiscService WorkspaceHealthMiscService(IWorkspaceManager workspaceManager, SentinelConfiguration config) =>
        ActivatorUtilities.CreateInstance<WorkspaceHealthMiscService>(TestEngines.CreateProvider(workspaceManager), workspaceManager, config);

    /// <summary>
    /// All nine constructor arguments explicit (the only shape the tests use); the manager is the seventh argument.
    /// </summary>
    public static RefactoringStructuralService RefactoringStructuralService(
        BasicRefactoringEngine refactoringEngine, MemberEditEngine memberEditEngine,
        AttributeEditEngine attributeEditEngine, StaticConversionEngine staticConversionEngine,
        StructuralRefinementEngine structuralRefinementEngine, SymbolNavigationEngine symbolNavigationEngine,
        IWorkspaceManager workspaceManager, ValidationEngine validationEngine, ILogger logger) =>
        ActivatorUtilities.CreateInstance<RefactoringStructuralService>(
            TestEngines.CreateProvider(workspaceManager),
            refactoringEngine, memberEditEngine, attributeEditEngine, staticConversionEngine,
            structuralRefinementEngine, symbolNavigationEngine,
            workspaceManager, validationEngine, logger);

    public static RefactoringStructuralTools RefactoringStructuralTools(RefactoringStructuralService impl) =>
        ActivatorUtilities.CreateInstance<RefactoringStructuralTools>(TestEngines.CreateProvider(), impl);

    public static TestCategoryTaggingTools TestCategoryTaggingTools(TestCategoryTaggingService impl) =>
        ActivatorUtilities.CreateInstance<TestCategoryTaggingTools>(TestEngines.CreateProvider(), impl);

    /// <summary>
    /// Short form: only the manager is explicit; the engines resolve from the fresh container, which shares the caller's
    /// manager. The non-generic ILogger parameter is not registered, so a NullLogger is passed.
    /// </summary>
    public static RefactoringStructuralService RefactoringStructuralService(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<RefactoringStructuralService>(
            TestEngines.CreateProvider(workspaceManager), workspaceManager, NullLogger<RefactoringStructuralService>.Instance);

    /// <summary>Short form: the tool class over a short-form impl (see <see cref="RefactoringStructuralService(IWorkspaceManager)"/>).</summary>
    public static RefactoringStructuralTools RefactoringStructuralTools(IWorkspaceManager workspaceManager) =>
        RefactoringStructuralTools(RefactoringStructuralService(workspaceManager));

    public static RefactoringExtractionDocsService RefactoringExtractionDocsService(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<RefactoringExtractionDocsService>(
            TestEngines.CreateProvider(workspaceManager), workspaceManager, NullLogger<RefactoringExtractionDocsService>.Instance);

    public static RefactoringSignatureService RefactoringSignatureService(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<RefactoringSignatureService>(
            TestEngines.CreateProvider(workspaceManager), workspaceManager, NullLogger<RefactoringSignatureService>.Instance);

    /// <summary>Short form: the caller's workspace tools and manager are explicit; the engines resolve from the container.</summary>
    public static WholeFileWriteTools WholeFileWriteTools(IWorkspaceManager workspaceManager, WorkspaceTools workspaceTools) =>
        ActivatorUtilities.CreateInstance<WholeFileWriteTools>(
            TestEngines.CreateProvider(workspaceManager), workspaceTools);

    public static SymbolRelationshipService SymbolRelationshipService(
        DiscoveryEngine discoveryEngine, SymbolNavigationEngine symbolNavigationEngine,
        IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<SymbolRelationshipService>(
            TestEngines.CreateProvider(workspaceManager), discoveryEngine, symbolNavigationEngine, workspaceManager);

    public static TestCategoryTaggingService TestCategoryTaggingService(
        TestCategoryTaggingEngine engine, TestCategoryApplyEngine applyEngine,
        IWorkspaceManager workspaceManager, ILogger logger) =>
        ActivatorUtilities.CreateInstance<TestCategoryTaggingService>(
            TestEngines.CreateProvider(workspaceManager), engine, applyEngine, workspaceManager, logger);

    /// <summary>
    /// The manager is passed explicitly so the tool class shares the caller's workspace manager; the engines resolve from the fresh container.
    /// </summary>
    public static CoreRefactoringTools CoreRefactoringTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<CoreRefactoringTools>(TestEngines.CreateProvider(workspaceManager));

    /// <summary>Short form: the tool class over the short-form signature impl (see <see cref="RefactoringSignatureService(IWorkspaceManager)"/>).</summary>
    public static RefactoringSignatureTools RefactoringSignatureTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<RefactoringSignatureTools>(TestEngines.CreateProvider(workspaceManager), RefactoringSignatureService(workspaceManager));

    /// <summary>Short form: the tool class over the short-form extraction-docs impl (see <see cref="RefactoringExtractionDocsService(IWorkspaceManager)"/>).</summary>
    public static RefactoringExtractionDocsTools RefactoringExtractionDocsTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<RefactoringExtractionDocsTools>(TestEngines.CreateProvider(workspaceManager), RefactoringExtractionDocsService(workspaceManager));

    /// <summary>Short form: the tool class over the short-form structural impl (see <see cref="RefactoringStructuralService(IWorkspaceManager)"/>).</summary>
    public static TypedMemberTools TypedMemberTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<TypedMemberTools>(TestEngines.CreateProvider(workspaceManager), RefactoringStructuralService(workspaceManager));

    /// <summary>The service behind CoreRefactoringTools; engines resolve from the fresh container, which shares the caller's manager.</summary>
    public static CoreRefactoringService CoreRefactoringService(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<CoreRefactoringService>(
            TestEngines.CreateProvider(workspaceManager), workspaceManager, NullLogger<CoreRefactoringService>.Instance);

    /// <summary>The service behind WholeFileWriteTools; engines resolve from the fresh container, which shares the caller's manager.</summary>
    public static RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService WholeFileWriteService(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(
            TestEngines.CreateProvider(workspaceManager), workspaceManager, NullLogger<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>.Instance);
}

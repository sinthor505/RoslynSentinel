using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Services.Basic.Docs;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.GitOps;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Basic.ProjectAdmin;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Tool-layer DI registration for the Basic flavor. Lives in Tools.Basic (namespace
/// <c>Microsoft.Extensions.DependencyInjection</c> so callers need no extra using) so a project that cannot
/// reference a Server project -- chiefly test projects -- can register and resolve the real tool graph.
/// Everything here is <c>TryAdd*</c>: a registration the host made earlier or later wins, whichever order the
/// calls come in. Mode gating (<c>activeToolClasses</c>) and the startup tool population
/// (ToolSurfaceStartupPopulation, filled from the DeclaredToolCatalog type lists) are host
/// concepts and stay in the Server project.
/// </summary>
public static class ToolServiceCollectionExtensionsBasic
{
    /// <summary>
    /// Registers the dependencies of the Basic tool classes: the <c>*Service</c> helpers (shared between several
    /// classes, hence unconditional) and the plain <see cref="ILogger"/> they take. Requires <c>AddLogging</c> (an
    /// <see cref="ILoggerFactory"/>) and the engines (<c>AddRoslynSentinelEnginesBasic</c>).
    /// </summary>
    public static IServiceCollection AddRoslynSentinelToolServicesBasic(this IServiceCollection services)
    {
        // The *Service classes take a plain (non-generic) ILogger, not ILogger<T>; nothing else
        // (including AddLogging) registers it, so without this every one of them throws at first resolution.
        services.TryAddSingleton(sp => sp.GetRequiredService<ILoggerFactory>().CreateLogger("RoslynSentinel"));

        services.AddRoslynSentinelEnginesBuildTest();
        services.AddRoslynSentinelEnginesAnalysis();
        services.AddRoslynSentinelEnginesModernization();

        // TODO: a Services.Core registration extension should register the moved services
        services.TryAddSingleton<WorkspaceReadNavigationService>();
        services.TryAddSingleton<SymbolNavigationService>();
        services.TryAddSingleton<SearchRetryProbe>();
        services.TryAddSingleton<SearchService>();
        services.TryAddSingleton<SymbolRelationshipService>();
        services.TryAddSingleton<WorkspaceFileEditService>();
        services.TryAddSingleton<WorkspaceBuildTestService>();
        services.TryAddSingleton<WorkspaceManagementService>();
        services.TryAddSingleton<ProjectManagementService>();
        services.TryAddSingleton<WorkspaceHealthMiscService>();
        services.TryAddSingleton<TestCategoryTaggingService>();
        services.TryAddSingleton<TypePlacementService>();
        services.TryAddSingleton<QualifyCrefsService>();
        services.TryAddSingleton<RefactoringSignatureService>();
        services.TryAddSingleton<RefactoringStructuralService>();
        services.TryAddSingleton<DeclarationService>();
        services.TryAddSingleton<ExternalFileDriftService>();
        services.TryAddSingleton<RefactoringExtractionDocsService>();

        // Services with one tool class each. Factories: each takes a plain ILogger and logs under that class's category.
        AddToolService<CoreRefactoringService, CoreRefactoringTools>(services);
        AddToolService<DocumentationService, DocumentationTools>(services);
        AddToolService<GitRemoteService, GitRemoteTools>(services);
        AddToolService<GitService, GitTools>(services);
        AddToolService<NamedArgumentsService, NamedArgumentsTools>(services);
        AddToolService<SemanticFindReplaceService, SemanticFindReplaceTools>(services);
        AddToolService<WholeFileWriteService, WholeFileWriteTools>(services);

        return services;
    }

    // Transient: one service per tool instance, as when the tool constructors built them.
    private static void AddToolService<TService, TTool>(IServiceCollection services)
        where TService : class =>
        services.TryAddTransient(sp => ActivatorUtilities.CreateInstance<TService>(sp, sp.GetRequiredService<ILogger<TTool>>()));

    /// <summary>
    /// Registers every <c>[McpServerToolType]</c> class in Tools.Basic (one <c>TryAddSingleton</c> each), with
    /// no mode gating. A host registers only its active classes itself so a mode still validates only what it
    /// serves; a test calls this to get all of them. A new Tools.Basic tool class must be added here --
    /// <c>ToolClassRegistrationTests</c> (Tests.Tools.Basic) fails loudly when one is missing.
    /// </summary>
    public static IServiceCollection AddRoslynSentinelToolClassesBasic(this IServiceCollection services)
    {
        services.TryAddSingleton<AdminTools>();
        services.TryAddSingleton<CoreRefactoringTools>();
        services.TryAddSingleton<DeclarationTools>();
        services.TryAddSingleton<EditSnippetsTools>();
        services.TryAddSingleton<DocumentationTools>();
        services.TryAddSingleton<GitRemoteTools>();
        services.TryAddSingleton<GitTools>();
        services.TryAddSingleton<NamedArgumentsTools>();
        services.TryAddSingleton<ParameterEditTools>();
        services.TryAddSingleton<QualifyCrefsTools>();
        services.TryAddSingleton<RefactoringExtractionDocsTools>();
        services.TryAddSingleton<RefactoringSignatureTools>();
        services.TryAddSingleton<RefactoringStructuralTools>();
        services.TryAddSingleton<SemanticFindReplaceTools>();
        services.TryAddSingleton<SymbolNavigationTools>();
        services.TryAddSingleton<SymbolRelationshipTools>();
        services.TryAddSingleton<TestCategoryTaggingTools>();
        services.TryAddSingleton<TypePlacementTools>();
        services.TryAddSingleton<TypedMemberTools>();
        services.TryAddSingleton<WholeFileWriteTools>();
        services.TryAddSingleton<WorkspaceReadNavigationTools>();
        services.TryAddSingleton<SearchTools>();
        services.TryAddSingleton<WorkspaceTools>();
        services.TryAddSingleton<WorkspaceManagementTools>();

        return services;
    }
}

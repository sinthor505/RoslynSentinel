using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.RepoQuery;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.Extraction;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Engines.Basic.NamedArguments;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Basic.Queries;
using RoslynSentinel.Engines.Basic.SemanticReplace;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Engines.Basic.TestCategorization;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Git;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Engine-layer DI registration for the Basic flavor. Lives in the Engines.Basic project (namespace
/// <c>Microsoft.Extensions.DependencyInjection</c> so callers need no extra using) so any project that
/// references Engines.Basic -- including test projects that cannot reference a Server project -- can
/// register the real engine graph.
/// </summary>
public static class EngineServiceCollectionExtensionsBasic
{
    /// <summary>
    /// Registers all Roslyn analysis engine singletons into the DI container.
    /// </summary>
    /// <remarks>
    /// Engines that only the Advanced tool classes need are registered by
    /// <c>AddRoslynSentinelEnginesAdvanced</c> (Engines.Advanced), which calls this method first.
    /// Don't also register one of those here -- that would register the same engine type in both flavors.
    /// </remarks>
    public static IServiceCollection AddRoslynSentinelEnginesBasic(this IServiceCollection services)
    {
        services.AddSingleton<SentinelConfiguration>();
        // Defaults to Production. TryAdd (not Add) so a host that called
        // AddRoslynSentinelHostOptions first keeps its own value -> registering unconditionally
        // here would make the last-wins order depend on which extension the host called last.
        services.TryAddSingleton(new SentinelHostOptions());
        services.AddSingleton<DiagnosticEngine>();
        services.AddSingleton<DiffEngine>();
        services.AddSingleton<DiscoveryEngine>();
        services.AddSingleton<ImpactAnalyzer>();
        services.AddSingleton<InventoryEngine>();
        services.AddPersistentWorkspace();
        services.AddSingleton<MsToolAugmentEngine>();
        services.AddSingleton<IRepoProbe>(_ => GitBackendWarmup.Shared);
        // Process-wide static installed here so both production hosts and the shared test host (TestEngines.CreateProvider calls this extension) install it in one place; a test that swaps it must restore it.
        RepoQueryProvider.Current = GitReaders.Default;
        services.AddSingleton<SolutionStructureEngine>();
        services.AddSingleton<BasicRefactoringEngine>();
        services.AddSingleton<SemanticRefactoringEngine>();
        services.AddSingleton<SemanticReplaceEngine>();
        services.AddSingleton<NamedArgumentsEngine>();
        services.AddSingleton<TestCategoryTaggingEngine>();
        services.AddSingleton<TypeConsumersEngine>();
        services.AddSingleton<TestCategoryApplyEngine>();
        services.AddSingleton<StaticConversionEngine>();
        services.AddSingleton<DeclarationModifierEngine>();
        services.AddSingleton<EnumMemberEditEngine>();
        services.AddSingleton<ModifierEditEngine>();
        services.AddSingleton<BaseTypeEditEngine>();
        services.AddSingleton<SignatureEditEngine>();
        services.AddSingleton<ChangeSignatureEngine>();
        services.AddSingleton<MemberEditEngine>();
        services.AddSingleton<MemberMoveEngine>();
        services.AddSingleton<MemberExtractionEngine>();
        services.AddSingleton<ForwarderRetargetEngine>();
        services.AddSingleton<StructuralRefinementEngine>();
        // Explicit factory: the callable predicate comes from ActiveToolSurface when the host registered one (null in test hosts = every tool callable).
        services.AddSingleton<SymbolNavigationEngine>(sp => new SymbolNavigationEngine(
            sp.GetRequiredService<IWorkspaceManager>(),
            sp.GetService<ILogger<SymbolNavigationEngine>>() ?? NullLogger<SymbolNavigationEngine>.Instance,
            sp.GetService<ActiveToolSurface>() is { } surface ? surface.IsCallable : null));
        services.AddSingleton<SyntaxUpgradeEngine>();
        services.AddSingleton<ThreadSafetyEngine>();
        services.AddSingleton<ValidationEngine>();
        services.AddSingleton<IValidationRejectionDescriber>(sp => new ValidationRejectionDescriber(
            sp.GetRequiredService<SymbolNavigationEngine>(),
            sp.GetService<ActiveToolSurface>()));
        services.AddSingleton(sp => new ValidateAndApplyService(
            sp.GetService<IEditAttributionLedgerProvider>(),
            sp.GetRequiredService<IValidationRejectionDescriber>()));
        // TryAdd only so a caller that already registered StoppedByScriptMarker (e.g., ServerStdio.cs
        // or ServerHttp.cs from a real host) is not overwritten. Test fixtures without that context
        // get this default stub.
        services.TryAddSingleton(new StoppedByScriptMarker(WasFound: false, Details: null));

        return services;
    }

    /// <summary>
    /// Workspace role interfaces that <see cref="PersistentWorkspaceManager"/> serves through the container by a type test
    /// on the manager (IsInstanceOfType). The accessor roles, including IScopedOperationLedger and ISymbolResolver,
    /// are listed in AccessorRoleTypes instead.
    /// </summary>
    private static readonly System.Type[] WorkspaceRoleTypes = new System.Type[]
    {
        typeof(IWorkspaceManager),
        typeof(ISolutionProvider),
        typeof(IWorkspaceReader),
        typeof(IWorkspaceMutator),
        typeof(IWorkspaceHealthReporter),
        typeof(IWorkspaceReloadFailureProvider),
        typeof(IEditAttributionLedgerProvider),
        typeof(IEditEffectIndexProvider),
        typeof(IEdgeGateLeaseSource),
        typeof(IBackgroundReloadSource),
    };

    /// <summary>
    /// Workspace roles served by an accessor object of IWorkspaceManager instead of a type test: a role resolves
    /// to <c>select(manager)</c>. Because these roles never pass an IsInstanceOfType check, a manager that stops
    /// implementing one cannot silently resolve it to null.
    /// </summary>
    private static readonly (System.Type Role, System.Func<IWorkspaceManager, object> Select)[] AccessorRoleTypes =
    {
        (typeof(IManualCircuitBreaker), m => m.Breakers.Manual),
        (typeof(IAutomaticCircuitBreaker), m => m.Breakers.Orientation),
        (typeof(IUnrecoverableBreaker), m => m.Breakers.Unrecoverable),
        (typeof(IRateLimiter), m => m.RateLimiter),
        (typeof(IObservedContentLedger), m => m.ObservedContent),
        (typeof(IScopedOperationLedger), m => m.OperationLedger),
        (typeof(ISymbolResolver), m => m.Symbols),
    };

    /// <summary>
    /// Registers every workspace role interface as a forward to <paramref name="source"/>. A role resolves to
    /// the source instance when that instance implements the role, otherwise to null.
    /// The seven accessor roles (IManualCircuitBreaker, IAutomaticCircuitBreaker, IUnrecoverableBreaker, IRateLimiter,
    /// IObservedContentLedger, IScopedOperationLedger, ISymbolResolver) resolve from the manager's Breakers, RateLimiter,
    /// ObservedContent, OperationLedger and Symbols accessors instead.
    /// </summary>
    public static IServiceCollection AddWorkspaceRoles(this IServiceCollection services, System.Func<System.IServiceProvider, IWorkspaceManager> source)
    {
        foreach (var type in WorkspaceRoleTypes)
        {
            // type is a per-iteration local, so each registration's closure keeps its own role.
            // null! is intended: it is the result when the instance lacks the role.
            services.AddSingleton(type, sp => source(sp) is { } m && type.IsInstanceOfType(m) ? m : null!);
        }
        foreach (var (role, select) in AccessorRoleTypes)
        {
            // role and select are per-iteration locals, so each registration's closure keeps its own.
            services.AddSingleton(role, sp => source(sp) is { } m ? select(m) : null!);
        }
        return services;
    }

    /// <summary>
    /// Registers every workspace role interface against a fixed <paramref name="instance"/>. A role the instance
    /// does not implement is registered as null.
    /// The seven accessor roles (IManualCircuitBreaker, IAutomaticCircuitBreaker, IUnrecoverableBreaker, IRateLimiter,
    /// IObservedContentLedger, IScopedOperationLedger, ISymbolResolver) are registered from the instance's Breakers,
    /// RateLimiter, ObservedContent, OperationLedger and Symbols accessors.
    /// </summary>
    public static IServiceCollection AddWorkspaceRoles(this IServiceCollection services, IWorkspaceManager instance)
    {
        foreach (var type in WorkspaceRoleTypes)
        {
            // Last registration wins: a test container that also called AddRoslynSentinelEnginesBasic() must not
            // fall through to the production factory and a second real PWM, so every role is re-registered here.
            // AddSingleton(Type, object) rejects a null instance, hence the factory; null is intended when the
            // instance lacks the role.
            if (type.IsInstanceOfType(instance))
            {
                services.AddSingleton(type, instance);
            }
            else
            {
                services.AddSingleton(type, _ => null!);
            }
        }
        foreach (var (role, select) in AccessorRoleTypes)
        {
            // Same last-registration-wins rule: the accessor roles are re-registered against this instance.
            services.AddSingleton(role, select(instance));
        }
        return services;
    }

    /// <summary>
    /// Registers <see cref="PersistentWorkspaceManager"/> and every workspace role interface as a forward to that singleton.
    /// </summary>
    public static IServiceCollection AddPersistentWorkspace(this IServiceCollection services)
    {
        services.AddSingleton<PersistentWorkspaceManager>();
        return services.AddWorkspaceRoles(sp => sp.GetRequiredService<PersistentWorkspaceManager>());
    }
}

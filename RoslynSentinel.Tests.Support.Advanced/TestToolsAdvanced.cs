// Construction factories for the Tools.Advanced classes whose constructors chain many engines (the inline
// `new QualityTools(new TestingEngine(wm), new ControlFlowEngine(wm), ...)` blocks and helper methods in the Advanced
// test projects). Each takes only the workspace manager: every engine, logger and ledger parameter resolves from a fresh
// container (TestEnginesAdvanced.CreateProvider) that shares the caller's manager. See TestEnginesAdvanced for the design.
//
// Rewriting the inline chains onto these is a hand edit (a call site passes 8-9 engine arguments, which does not match the
// one-argument overload), so replaceConstruction will not rewrite them; they exist to collapse helper bodies.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Tools.Advanced;

namespace RoslynSentinel.Tests.Support.Advanced;

public static class TestToolsAdvanced
{
    /// <summary>Advanced counterpart of TestTools.Create: one instance from its own, undisposed container.</summary>
    public static T Create<T>(IWorkspaceManager workspaceManager, Action<IServiceCollection>? configure = null)
        where T : notnull =>
        ToolContainer(workspaceManager, configure).GetRequiredService<T>();

    /// <summary>
    /// Advanced counterpart of TestTools.ToolContainer: the Basic and Advanced engine, tool-service and tool-class
    /// registrations, plus the SubAgent tool classes, over the caller's workspace manager. Dispose it; the manager stays the caller's to dispose.
    /// ILlmClient is host state: add a fake through <paramref name="configure"/> to resolve a type that needs it.
    /// </summary>
    public static ServiceProvider ToolContainer(IWorkspaceManager workspaceManager, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();
        services.AddRoslynSentinelToolServicesBasic();
        services.AddRoslynSentinelToolServicesAdvanced();
        services.AddRoslynSentinelToolClassesBasic();
        services.AddRoslynSentinelToolClassesAdvanced();
        services.AddRoslynSentinelToolClassesSubAgent();
        services.AddWorkspaceRoles(workspaceManager);
        configure?.Invoke(services);

        return services.BuildServiceProvider();
    }

    // The factories resolve each class's DI constructor from the container, so only the manager (and the logger for
    // GenerationTools) is passed explicitly; the rest have a single constructor.
    public static AdvancedRefactoringTools AdvancedRefactoringTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<AdvancedRefactoringTools>(TestEnginesAdvanced.CreateProvider(workspaceManager), workspaceManager);

    public static GenerationTools GenerationTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<GenerationTools>(TestEnginesAdvanced.CreateProvider(workspaceManager), workspaceManager);

    public static GenerationTools GenerationTools(IWorkspaceManager workspaceManager, ILogger<GenerationTools> logger) =>
        ActivatorUtilities.CreateInstance<GenerationTools>(TestEnginesAdvanced.CreateProvider(workspaceManager), workspaceManager, logger);

    public static QualityTools QualityTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<QualityTools>(TestEnginesAdvanced.CreateProvider(workspaceManager));

    public static ScanTools ScanTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<ScanTools>(TestEnginesAdvanced.CreateProvider(workspaceManager));

    public static IntelligenceTools IntelligenceTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<IntelligenceTools>(TestEnginesAdvanced.CreateProvider(workspaceManager));

    public static AsyncifyTools AsyncifyTools(IWorkspaceManager workspaceManager) =>
        ActivatorUtilities.CreateInstance<AsyncifyTools>(TestEnginesAdvanced.CreateProvider(workspaceManager));
}

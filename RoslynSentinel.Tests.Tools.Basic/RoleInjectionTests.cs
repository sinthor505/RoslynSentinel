// Resolves the Tools.Basic consumers from the production registration (Engines.Basic + ToolServicesBasic + ToolClassesBasic)
// and walks their private instance fields by TYPE: every role-typed field reached must be the container's
// PersistentWorkspaceManager, and every consumer service must expose at least one role-typed field.

using System.Reflection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Server;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Workspace;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.GitOps;
using RoslynSentinel.Services.Basic.ProjectAdmin;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Tools.Basic;

[TestFixture]
[Category("RoleInjection")]
public class RoleInjectionTests
{
    private ServiceCollection _services = null!;
    private ServiceProvider _provider = null!;

    private static readonly Type[] RoleTypes =
    {
        typeof(IWorkspaceReloadFailureProvider),
        typeof(IEditAttributionLedgerProvider),
        typeof(IEditEffectIndexProvider),
        typeof(IEdgeGateLeaseSource),
        typeof(IBackgroundReloadSource),
    };

    private static readonly Type[] ConsumerTypes =
    {
        typeof(WorkspaceFileEditService),
        typeof(WorkspaceProjectManagementService),
        typeof(WorkspaceBuildTestService),
        typeof(WholeFileWriteService),
        typeof(GitService),
    };

    [SetUp]
    public void Setup()
    {
        _services = new ServiceCollection();
        _services.AddLogging();
        _services.AddRoslynSentinelEnginesBasic();
        _services.AddRoslynSentinelToolServicesBasic();
        _services.AddRoslynSentinelToolClassesBasic();

        // Host state, not registered by the flat methods: ToolsetControlTools needs a ToolsetService, which a real
        // host builds from the live McpServerOptions and the claude-lean on-demand class set. A stand-in over empty
        // options is enough to prove the class itself is constructible (no allowlist entry needed).
        _services.AddSingleton(sp => new ToolsetService(new ToolSurfaceController(Options.Create(new McpServerOptions())), sp, new HashSet<string>()));

        // ValidateOnBuild checks every registered constructor graph up front, the same check the server enables.
        _provider = _services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    [TearDown]
    public void TearDown() => _provider?.Dispose();

    private static IEnumerable<FieldInfo> InstanceFields(Type type) =>
        type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic);

    // Records, per owner type, how many role-typed fields it holds, and a mismatch for each one that is not the manager.
    private static void CollectRoleFields(object owner, Dictionary<Type, int> counts, List<string> mismatches, object manager)
    {
        var ownerType = owner.GetType();
        foreach (var field in InstanceFields(ownerType).Where(f => RoleTypes.Contains(f.FieldType)))
        {
            counts[ownerType] = counts.GetValueOrDefault(ownerType) + 1;
            var value = field.GetValue(owner);
            if (!ReferenceEquals(value, manager))
            {
                mismatches.Add($"{ownerType.Name} field of type {field.FieldType.Name} holds " +
                               (value is null ? "null" : value.GetType().Name) + ", not the container's PersistentWorkspaceManager");
            }
        }
    }

    [Test]
    public void ProductionContainer_InjectsRolesIntoBasicConsumers()
    {
        var manager = _provider.GetRequiredService<PersistentWorkspaceManager>();

        var none = new HashSet<string>();
        var activeSurface = new ActiveToolSurface("test", none, none, new HashSet<string>(), new HashSet<string>(), null);
        var toolInstances = new object[]
        {
            _provider.GetRequiredService<WorkspaceTools>(),
            _provider.GetRequiredService<WholeFileWriteTools>(),
            _provider.GetRequiredService<GitTools>(),
            ActivatorUtilities.CreateInstance<ServerStatusTools>(_provider, activeSurface, new StoppedByScriptMarker(WasFound: false, Details: null)),
        };

        var roleFieldCounts = new Dictionary<Type, int>();
        var mismatches = new List<string>();
        var visitedConsumers = new HashSet<Type>();

        foreach (var tool in toolInstances)
        {
            CollectRoleFields(tool, roleFieldCounts, mismatches, manager);

            foreach (var field in InstanceFields(tool.GetType()).Where(f => ConsumerTypes.Contains(f.FieldType)))
            {
                var service = field.GetValue(tool);
                if (service is null)
                {
                    mismatches.Add($"{tool.GetType().Name} consumer field of type {field.FieldType.Name} is null");
                    continue;
                }

                visitedConsumers.Add(field.FieldType);
                CollectRoleFields(service, roleFieldCounts, mismatches, manager);
            }
        }

        Assert.That(mismatches, Is.Empty,
            "Role fields not wired to the container's PersistentWorkspaceManager:\n" + string.Join("\n", mismatches));

        foreach (var consumer in ConsumerTypes)
        {
            Assert.That(visitedConsumers, Does.Contain(consumer),
                $"{consumer.Name} was not reached from the resolved Tools.Basic tool classes");
            Assert.That(roleFieldCounts.GetValueOrDefault(consumer), Is.GreaterThanOrEqualTo(1),
                $"{consumer.Name} has no role-typed field, so no role reached it from the container");
        }

        Assert.That(roleFieldCounts.GetValueOrDefault(typeof(ServerStatusTools)), Is.GreaterThanOrEqualTo(1),
            "ServerStatusTools has no role-typed field");
    }
}

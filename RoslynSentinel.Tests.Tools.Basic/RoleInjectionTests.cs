// Resolves the Tools.Basic consumers from the production registration (Engines.Basic + ToolServicesBasic + ToolClassesBasic)
// and walks their private instance fields by TYPE: every role-typed field reached must be the container's
// PersistentWorkspaceManager, and every consumer service must expose at least one role-typed field.

using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.GitOps;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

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
        typeof(IWorkspaceDrift),
        typeof(IWorkspaceStatusReporter),
        typeof(ISolutionCandidateSource),
    };

    private static readonly Type[] ConsumerTypes =
    {
        typeof(WorkspaceFileEditService),
        typeof(WorkspaceManagementService),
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

        // ValidateOnBuild checks every registered constructor graph up front, the same check the server enables.
        _provider = _services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    [TearDown]
    public void TearDown() => _provider?.Dispose();

    private static IEnumerable<FieldInfo> InstanceFields(Type type) =>
        type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic);

    // Records, per owner type, how many role-typed fields it holds, and a mismatch for each one that is not the manager.
    private static void CollectRoleFields(object owner, Dictionary<Type, int> counts, List<string> mismatches, IWorkspaceManager manager)
    {
        var ownerType = owner.GetType();
        foreach (var field in InstanceFields(ownerType).Where(f => RoleTypes.Contains(f.FieldType)))
        {
            counts[ownerType] = counts.GetValueOrDefault(ownerType) + 1;
            var value = field.GetValue(owner);
            if (value is null || !ReferenceEquals(value, RoleHolder.For(field.FieldType, manager)))
            {
                mismatches.Add($"{ownerType.Name} field of type {field.FieldType.Name} holds " +
                               (value is null ? "null" : value.GetType().Name) + ", not the manager's role holder");
            }
        }
    }

    [Test]
    public void ProductionContainer_InjectsRolesIntoBasicConsumers()
    {
        var manager = _provider.GetRequiredService<PersistentWorkspaceManager>();

        // NOTE: stays on the tool classes: this test reflects over the tool instances, so plan_tool_tests_codemod_retarget did not retarget it.
        var toolInstances = new object[]
        {
            _provider.GetRequiredService<WorkspaceTools>(),
            _provider.GetRequiredService<WholeFileWriteTools>(),
            _provider.GetRequiredService<GitTools>(),
            _provider.GetRequiredService<WorkspaceManagementTools>(),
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
                $"{consumer.Name} was not reached from the resolved tool classes");
            Assert.That(roleFieldCounts.GetValueOrDefault(consumer), Is.GreaterThanOrEqualTo(1),
                $"{consumer.Name} has no role-typed field, so no role reached it from the container");
        }
    }
}

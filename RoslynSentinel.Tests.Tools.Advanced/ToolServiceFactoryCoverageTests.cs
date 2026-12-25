// Coverage for the service factory (RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<T>): every
// *Service that a Tools.Advanced or Tools.SubAgent tool class holds in a field must build. The set is found by reflection, so a new tool
// field is covered without editing this file. Plan: docs/current/plans/plan_tool_tests_to_services.md, Step 3 and T6.

using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Server;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Tools.Advanced;

public class ToolServiceFactoryCoverageTests
{
    [Test]
    public void EveryAdvancedToolServiceIsConstructible()
    {
        using var workspace = InMemoryWorkspace.Create();

        // CommentingService needs an ILlmClient, which is host state: a fake is passed through configure.
        Action<IServiceCollection> configure = s => s.AddSingleton<RoslynSentinel.Common.Llm.ILlmClient>(new RoslynSentinel.Tests.Engines.Advanced.FakeLlmClient());

        // One direct call in the fully qualified form, so that form is compiled in this project.
        var scan = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Scan.ScanService>(workspace.Manager, configure);
        Assert.That(scan, Is.Not.Null);

        List<Type> serviceTypes = ToolHeldServiceTypes(typeof(RoslynSentinel.Tools.Advanced.AsyncifyTools).Assembly)
            .Concat(ToolHeldServiceTypes(typeof(RoslynSentinel.Tools.SubAgent.SubAgentTools).Assembly))
            .ToList();
        MethodInfo create = typeof(RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced).GetMethod(nameof(RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create))!;
        var failures = new List<string>();

        foreach (Type serviceType in serviceTypes)
        {
            try
            {
                object? instance = create.MakeGenericMethod(serviceType).Invoke(null, new object?[] { workspace.Manager, configure });
                if (instance is null)
                {
                    failures.Add(serviceType.FullName + ": factory returned null");
                }
            }
            catch (TargetInvocationException ex)
            {
                Exception cause = ex.InnerException ?? ex;
                failures.Add(serviceType.FullName + ": " + cause.GetType().FullName + ": " + cause.Message);
            }
        }

        Assert.That(serviceTypes, Is.Not.Empty, "No tool-held service types were found in Tools.Advanced or Tools.SubAgent.");
        Assert.That(failures, Is.Empty, string.Join(Environment.NewLine, failures));
    }

    private static List<Type> ToolHeldServiceTypes(Assembly toolAssembly) =>
        toolAssembly.GetTypes()
            .Where(t => t.IsClass && Attribute.IsDefined(t, typeof(McpServerToolTypeAttribute)))
            .SelectMany(t => t.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Select(f => f.FieldType)
            .Where(IsServiceType)
            .Distinct()
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();

    private static bool IsServiceType(Type type) =>
        type.IsClass
        && type.Name.EndsWith("Service", StringComparison.Ordinal)
        && (type.Assembly.GetName().Name ?? string.Empty).StartsWith("RoslynSentinel.Services.", StringComparison.Ordinal);
}

// Coverage for the service factory (TestServices.Create<T>): every *Service that a Tools.Basic tool class holds in a
// field must build. The set is found by reflection, so a new tool field is covered without editing this file.
// Plan: docs/current/plans/plan_tool_tests_to_services.md, Step 3 and T5.

using System.Reflection;

using ModelContextProtocol.Server;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Tools.Basic;

public class ToolServiceFactoryCoverageTests
{
    // NOTE: DeclarationTools coverage here stays on the tool class (reflects over tool types) for plan_tool_tests_codemod_retarget.
    [Test]
    public void EveryBasicToolServiceIsConstructible()
    {
        using var workspace = InMemoryWorkspace.Create();

        // One direct call in the fully qualified form, so that form is compiled in this project.
        var declaration = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.DeclarationService>(workspace.Manager);
        Assert.That(declaration, Is.Not.Null);

        List<Type> serviceTypes = ToolHeldServiceTypes(typeof(RoslynSentinel.Tools.Basic.DeclarationTools).Assembly)
            .Union(ToolHeldServiceTypes(typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly))
            .ToList();
        MethodInfo create = typeof(RoslynSentinel.Tests.Support.Basic.TestServices).GetMethod(nameof(RoslynSentinel.Tests.Support.Basic.TestServices.Create))!;
        var failures = new List<string>();

        foreach (Type serviceType in serviceTypes)
        {
            try
            {
                object? instance = create.MakeGenericMethod(serviceType).Invoke(null, new object?[] { workspace.Manager, null });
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

        Assert.That(serviceTypes, Is.Not.Empty, "No tool-held service types were found in Tools.Basic and Tools.Core.");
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

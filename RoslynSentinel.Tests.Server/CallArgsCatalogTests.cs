using System.Reflection;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class CallArgsCatalogTests
{
    [Test]
    public void EveryCallArgsType_MatchesCatalog()
    {
        // Load the Tools.* assemblies explicitly so the catalog and the scan below do not depend on earlier tests.
        foreach (var name in new[] { "RoslynSentinel.Tools.Core", "RoslynSentinel.Tools.Basic", "RoslynSentinel.Tools.Advanced", "RoslynSentinel.Tools.Experimental", "RoslynSentinel.Tools.SubAgent", "RoslynSentinel.Server.Advanced" })
        {
            Assembly.Load(name);
        }

        var catalog = ToolSignatureCatalogReflection.FromLoadedAssemblies();

        var callArgTypes = ToolAssemblies()
            .SelectMany(LoadableTypes)
            .Where(type => type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters && typeof(IToolCallArgs).IsAssignableFrom(type))
            .ToList();
        Assert.That(callArgTypes, Does.Contain(typeof(ProjectDocCallArgs)), "the scan did not find ProjectDocCallArgs, so it is looking in the wrong assemblies");
        Assert.That(callArgTypes, Does.Contain(typeof(GetMethodSourceCallArgs)), "the scan did not find GetMethodSourceCallArgs, so it is looking in the wrong assemblies");
        Assert.That(callArgTypes, Does.Contain(typeof(McpServerControlCallArgs)), "the scan did not find McpServerControlCallArgs, so it is looking in the wrong assemblies");

        var mismatches = new List<string>();
        foreach (var type in callArgTypes)
        {
            CheckCallArgsType(type, catalog, mismatches);
        }

        Assert.That(mismatches, Is.Empty, $"{mismatches.Count} call-args mismatch(es) against the tool signature catalog:\n" + string.Join("\n", mismatches));
    }

    private static void CheckCallArgsType(Type type, ToolSignatureCatalog catalog, List<string> mismatches)
    {
        var toolName = type.GetProperty("ToolName", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as string;
        if (string.IsNullOrEmpty(toolName))
        {
            mismatches.Add($"{type.FullName}: no public static ToolName string");
            return;
        }

        if (!catalog.TryGetParameters(toolName, out var toolParameters))
        {
            mismatches.Add($"{type.FullName}: tool '{toolName}' is not in the tool signature catalog");
            return;
        }

        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            var returnType = method.ReturnType;
            if (!returnType.IsGenericType || returnType.GetGenericTypeDefinition() != typeof(CallArg<>))
            {
                continue;
            }

            if (returnType.GetGenericArguments()[0] != type)
            {
                mismatches.Add($"{type.FullName}.{method.Name} returns CallArg<{returnType.GetGenericArguments()[0].Name}>, not CallArg<{type.Name}>");
                continue;
            }

            var parameters = method.GetParameters();
            var argumentSets = ArgumentSets(parameters);
            if (argumentSets is null)
            {
                mismatches.Add($"{type.FullName}.{method.Name} has a parameter type this test cannot supply");
                continue;
            }

            var enumIndex = Array.FindIndex(parameters, parameter => parameter.ParameterType.IsEnum);
            foreach (var arguments in argumentSets)
            {
                var label = $"{type.FullName}.{method.Name}({string.Join(", ", arguments.Select(argument => argument.ToString()))})";

                object? result;
                try
                {
                    result = method.Invoke(null, arguments);
                }
                catch (TargetInvocationException ex)
                {
                    mismatches.Add($"{label} threw {ex.InnerException?.GetType().Name}");
                    continue;
                }

                if (result is null)
                {
                    mismatches.Add($"{label} returned null");
                    continue;
                }

                var name = result.GetType().GetProperty("Name")?.GetValue(result) as string;
                var value = result.GetType().GetProperty("Value")?.GetValue(result) as string;
                var matched = toolParameters.FirstOrDefault(parameter => parameter.Name == name);
                if (matched is null)
                {
                    mismatches.Add($"{label} returns argument '{name}', which is not a parameter of '{toolName}'");
                    continue;
                }

                // Assumes at most one enum parameter per factory, which holds for every current CallArg factory.
                if (enumIndex >= 0 && (matched.EnumValues is null || !matched.EnumValues.Contains(value, StringComparer.Ordinal)))
                {
                    mismatches.Add($"{label} returns value '{value}' for '{name}', which the catalog does not allow");
                }
            }
        }
    }

    // Each string parameter gets "x"; each enum parameter gets every one of its values. Null when a parameter type is not supported.
    private static List<object[]>? ArgumentSets(ParameterInfo[] parameters)
    {
        var sets = new List<object[]> { Array.Empty<object>() };
        foreach (var parameter in parameters)
        {
            object[] choices;
            if (parameter.ParameterType == typeof(string))
            {
                choices = new object[] { "x" };
            }
            else if (parameter.ParameterType.IsEnum)
            {
                choices = Enum.GetValues(parameter.ParameterType).Cast<object>().ToArray();
            }
            else
            {
                return null;
            }

            sets = sets.SelectMany(prefix => choices.Select(choice => prefix.Append(choice).ToArray())).ToList();
        }

        return sets;
    }

    // Every loaded RoslynSentinel.Tools.* assembly, plus the Tools.Basic anchor and the server assembly (server-control tools).
    // Test projects are named RoslynSentinel.Tests.* and do not match.
    private static IEnumerable<Assembly> ToolAssemblies() =>
        AppDomain.CurrentDomain.GetAssemblies()
            .Append(typeof(DocumentationTools).Assembly)
            .Append(typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly)
            .Where(assembly => !assembly.IsDynamic
                && (assembly.GetName().Name ?? string.Empty).StartsWith("RoslynSentinel.Tools.", StringComparison.Ordinal))
            .Append(typeof(RoslynSentinel.Server.Advanced.DeclaredToolCatalog).Assembly)
            .Distinct();

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }
}

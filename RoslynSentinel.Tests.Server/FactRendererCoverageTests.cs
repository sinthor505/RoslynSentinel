using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class FactRendererCoverageTests
{
    [Test]
    public void EveryFactType_HasExactlyOneRenderer()
    {
        var productionNames = ProductionAssemblies().Select(assembly => assembly.GetName().Name).ToHashSet();
        Assert.That(productionNames, Is.SupersetOf(new[]
        {
            "RoslynSentinel.Common",
            "RoslynSentinel.Engines.Basic",
            "RoslynSentinel.Engines.Advanced",
            "RoslynSentinel.Engines.Core",
            "RoslynSentinel.Engines.BuildTest",
            "RoslynSentinel.Engines.Analysis",
            "RoslynSentinel.Engines.Modernization",
            "RoslynSentinel.Engines.Core.Workspace",
            "RoslynSentinel.Services.Core",
            "RoslynSentinel.Services.Basic",
            "RoslynSentinel.Services.Advanced",
            "RoslynSentinel.Services.SubAgent",
            "RoslynSentinel.Rendering",
        }), "the production assembly walk is missing an expected assembly");

        var factTypes = ProductionAssemblies()
            .SelectMany(LoadableTypes)
            .Where(type => type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters && typeof(IEngineHint).IsAssignableFrom(type))
            .ToHashSet();
        Assert.That(factTypes, Is.Not.Empty, "the scan found no IEngineHint type, so it is looking in the wrong assemblies");

        var provider = new ServiceCollection().AddRendering().BuildServiceProvider();
        var renderers = provider.GetServices<IFactRenderer>().ToList();

        var duplicates = renderers
            .GroupBy(renderer => renderer.FactType)
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key.FullName} has {group.Count()} renderers")
            .ToList();
        Assert.That(duplicates, Is.Empty, "every fact type needs exactly one IFactRenderer:\n" + string.Join("\n", duplicates));

        var rendererTypes = renderers.Select(renderer => renderer.FactType).ToHashSet();
        var withoutRenderer = factTypes.Where(type => !rendererTypes.Contains(type)).Select(type => type.FullName).ToList();
        var withoutFact = rendererTypes.Where(type => !factTypes.Contains(type)).Select(type => type.FullName).ToList();
        Assert.That(withoutRenderer, Is.Empty, "production fact types with no renderer:\n" + string.Join("\n", withoutRenderer));
        Assert.That(withoutFact, Is.Empty, "renderers for types that are not production fact types:\n" + string.Join("\n", withoutFact));

        Assert.That(provider.GetRequiredService<FactRenderDispatcher>(), Is.Not.Null);
    }

    [Test]
    public void AddRendering_CalledTwice_StillResolvesTheDispatcher()
    {
        using var provider = new ServiceCollection().AddRendering().AddRendering().BuildServiceProvider();

        Assert.That(provider.GetRequiredService<FactRenderDispatcher>(), Is.Not.Null);
    }

    // Production assemblies are loaded by name, not scanned from AppDomain, so the result does not depend on which earlier tests ran.
    // Walks RoslynSentinel.* references transitively from the server plus the Tools and Rendering roots (the compiler may drop
    // unused references). RoslynSentinel.Tests* assemblies are excluded so test fakes such as FakeFact are never counted.
    private static IEnumerable<Assembly> ProductionAssemblies()
    {
        var pending = new Queue<string>(new[]
        {
            "RoslynSentinel.Server.Advanced",
            "RoslynSentinel.Tools.Experimental",
            "RoslynSentinel.Tools.Advanced",
            "RoslynSentinel.Tools.SubAgent",
            "RoslynSentinel.Rendering",
        });
        var found = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        while (pending.Count > 0)
        {
            var assembly = Assembly.Load(pending.Dequeue());
            var name = assembly.GetName().Name ?? string.Empty;
            if (!found.TryAdd(name, assembly))
            {
                continue;
            }

            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                var referenceName = reference.Name ?? string.Empty;
                if (referenceName.StartsWith("RoslynSentinel.", StringComparison.Ordinal)
                    && !referenceName.StartsWith("RoslynSentinel.Tests", StringComparison.Ordinal))
                {
                    pending.Enqueue(referenceName);
                }
            }
        }

        return found.Values;
    }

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

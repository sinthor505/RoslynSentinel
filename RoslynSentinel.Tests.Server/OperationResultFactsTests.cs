using System.Reflection;
using System.Text.Json.Serialization;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Tests.Server;

// Step 7 (D27, D38): reflection over the production assemblies. Assemblies are loaded by name, as in FactRendererCoverageTests,
// so the result does not depend on which earlier tests ran.
[TestFixture]
[Category("Ratchet")]
public class OperationResultFactsTests
{
    [Test]
    public void WrapperResults_OverrideFacts()
    {
        var factTypes = ProductionAssemblies()
            .SelectMany(LoadableTypes)
            .Where(type => IsConcreteClass(type) && typeof(IHasFacts).IsAssignableFrom(type))
            .ToList();
        Assert.That(factTypes, Is.Not.Empty, "the scan found no IHasFacts type, so it is looking in the wrong assemblies");

        // A wrapper holds an inner result (a property, or a collection element) that declares its own Facts; the wrapper must
        // declare its own Facts too, so the inner facts are forwarded rather than silently dropped.
        var offenders = new List<string>();
        foreach (var wrapper in factTypes.Where(type => !DeclaresFacts(type)))
        {
            foreach (var property in PublicInstanceProperties(wrapper))
            {
                if (UnwrapGenerics(property.PropertyType).Any(IsFactsDeclarer))
                {
                    offenders.Add($"{wrapper.FullName}.{property.Name}");
                }
            }
        }

        Assert.That(offenders, Is.Empty, "a wrapper of a Facts-declaring result must declare its own Facts:\n" + string.Join("\n", offenders));
    }

    [Test]
    public void NoFactsMemberReachableFromWireSchema()
    {
        // Roots: every concrete production type implementing IHasFacts.
        var roots = ProductionAssemblies()
            .SelectMany(LoadableTypes)
            .Where(type => IsConcreteClass(type) && typeof(IHasFacts).IsAssignableFrom(type))
            .ToHashSet();
        Assert.That(roots, Is.Not.Empty, "the scan found no IHasFacts type, so it is looking in the wrong assemblies");

        // One level down: the Roslyn property types of the roots, so a fact list held by a wire DTO's member is reached too.
        var members = new HashSet<Type>(roots);
        foreach (var root in roots)
        {
            foreach (var property in PublicInstanceProperties(root))
            {
                foreach (var inner in UnwrapGenerics(property.PropertyType).Where(IsRoslynType))
                {
                    members.Add(inner);
                }
            }
        }

        var offenders = new List<string>();
        foreach (var member in members)
        {
            foreach (var property in PublicInstanceProperties(member))
            {
                if (CarriesEngineHint(property.PropertyType) && property.GetCustomAttribute<JsonIgnoreAttribute>() is null)
                {
                    offenders.Add($"{member.FullName}.{property.Name}");
                }
            }
        }

        Assert.That(offenders, Is.Empty, "fact members must be [JsonIgnore] so they never reach the wire:\n" + string.Join("\n", offenders));
    }

    // Production assemblies are loaded by name, not scanned from AppDomain. Walks RoslynSentinel.* references transitively from
    // the server plus the Tools and Rendering roots. RoslynSentinel.Tests* assemblies are excluded so test fakes are never counted.
    private static IEnumerable<Assembly> ProductionAssemblies()
    {
        var pending = new Queue<string>(new[]
        {
            "RoslynSentinel.Server.Advanced",
            "RoslynSentinel.Tools.Experimental",
            "RoslynSentinel.Tools.Advanced",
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

    private static bool IsConcreteClass(Type type) => type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters;

    // A class that declares its own Facts member, as opposed to inheriting one.
    private static bool DeclaresFacts(Type type) => type.GetProperty("Facts", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) is not null;

    private static bool IsFactsDeclarer(Type type) => IsConcreteClass(type) && typeof(IHasFacts).IsAssignableFrom(type) && DeclaresFacts(type);

    private static IEnumerable<PropertyInfo> PublicInstanceProperties(Type type) => type.GetProperties(BindingFlags.Public | BindingFlags.Instance);

    // Task<T>, SentinelCallToolResult<T>, IReadOnlyList<T>, arrays and similar reduce to their type arguments, recursively.
    private static IEnumerable<Type> UnwrapGenerics(Type type)
    {
        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                foreach (var inner in UnwrapGenerics(argument))
                {
                    yield return inner;
                }
            }
        }
        else if (type.HasElementType)
        {
            foreach (var inner in UnwrapGenerics(type.GetElementType()!))
            {
                yield return inner;
            }
        }
        else
        {
            yield return type;
        }
    }

    private static bool IsRoslynType(Type type) => type.Assembly.GetName().Name?.StartsWith("RoslynSentinel", StringComparison.Ordinal) == true;

    // True when the type is an IEngineHint or holds one (a list of them, an array of them).
    private static bool CarriesEngineHint(Type type) =>
        typeof(IEngineHint).IsAssignableFrom(type)
        || (type.IsGenericType && type.GetGenericArguments().Any(CarriesEngineHint))
        || (type.HasElementType && CarriesEngineHint(type.GetElementType()!));
}

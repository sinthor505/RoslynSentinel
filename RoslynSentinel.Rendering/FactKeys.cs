using System.Collections.Concurrent;
using System.Reflection;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Rendering;

/// <summary>Names the key of an engine fact: the value of its enum-typed Key property, or a fixed name for a fact without one.</summary>
public static class FactKeys
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo?> KeyProperties = new();

    /// <summary>Returns the key of one fact instance.</summary>
    /// <param name="fact">The fact to name.</param>
    /// <returns>The key name; never null.</returns>
    public static string KeyOf(IEngineHint fact)
    {
        var factType = fact.GetType();
        var property = KeyPropertyOf(factType);
        return property is null ? factType.Name : property.GetValue(fact)!.ToString()!;
    }

    /// <summary>Returns every key a fact type can carry, taken from the enum type of its Key property.</summary>
    /// <param name="factType">The fact type to inspect.</param>
    /// <returns>The key names in declaration order, without "None"; the single key <c>factType.Name</c> for a fact type without a Key property.</returns>
    public static IReadOnlyList<string> SampleKeys(Type factType)
    {
        var property = KeyPropertyOf(factType);
        if (property is null)
        {
            return new[] { factType.Name };
        }

        return Enum.GetNames(property.PropertyType).Where(name => name != "None").ToArray();
    }

    private static PropertyInfo? KeyPropertyOf(Type factType)
    {
        return KeyProperties.GetOrAdd(factType, static type =>
        {
            var property = type.GetProperty("Key", BindingFlags.Public | BindingFlags.Instance);
            return property is not null && property.PropertyType.IsEnum ? property : null;
        });
    }
}

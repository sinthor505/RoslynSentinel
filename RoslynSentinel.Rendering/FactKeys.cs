using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Rendering;

/// <summary>Names the key of an engine fact: the value of its enum-typed Key property, or a fixed name for a fact without one.</summary>
public static class FactKeys
{
    /// <summary>Returns the key of one fact instance.</summary>
    /// <param name="fact">The fact to name.</param>
    /// <returns>The key name; never null.</returns>
    public static string KeyOf(IEngineHint fact)
    {
        throw new NotImplementedException(); // TODO: implement (Step 4b)
    }

    /// <summary>Returns every key a fact type can carry, taken from the enum type of its Key property.</summary>
    /// <param name="factType">The fact type to inspect.</param>
    /// <returns>The key names; a single entry for a fact type without a Key property.</returns>
    public static IReadOnlyList<string> SampleKeys(Type factType)
    {
        throw new NotImplementedException(); // TODO: implement (Step 4b)
    }
}

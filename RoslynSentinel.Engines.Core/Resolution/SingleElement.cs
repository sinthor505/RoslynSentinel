using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>Reduces a sequence to its single element, failing when more than one element matches.</summary>
public static class SingleElement
{
    /// <summary>Returns null for no items, the item for exactly one, and throws ToolAmbiguousMatchException for two or more.</summary>
    public static T? OrAmbiguous<T>(IEnumerable<T> items, string kind, string name) where T : class
    {
        var list = items.ToList();
        if (list is [])
        {
            return null;
        }

        if (list is [var only])
        {
            return only;
        }

        throw new ToolAmbiguousMatchException($"{kind} '{name}' matches {list.Count} declarations.");
    }
}

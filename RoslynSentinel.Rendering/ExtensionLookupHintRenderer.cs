using System.Collections.Generic;
using System.Text.RegularExpressions;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="ExtensionLookupHint"/> into a QuerySymbolRelationships call for the type's extension methods.</summary>
public sealed class ExtensionLookupHintRenderer : FactRenderer<ExtensionLookupHint>
{
    /// <summary>Purpose text for the call that lists the extension methods.</summary>
    public const string Purpose = "to list the extension methods of the type.";

    /// <summary>Purpose text for the text search that stands in when QuerySymbolRelationships is not callable.</summary>
    public const string TextSearchPurpose = "to find the extension methods of the type by text. The match misses extension methods declared on base types and interfaces.";

    /// <summary>One sample: a type (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<ExtensionLookupHint> SampleFacts =>
    [
        new ExtensionLookupHint("Worker"),
    ];

    /// <summary>Renders the lookup call; a text search when QuerySymbolRelationships is not callable, empty when neither is.</summary>
    /// <param name="fact">The extension-lookup fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(ExtensionLookupHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(
            context,
            Purpose,
            QuerySymbolRelationshipsCallArgs.Name(fact.TypeName),
            QuerySymbolRelationshipsCallArgs.SearchKind(FindUsagesSearchKind.extensionsFor))
            ?? CallBuilder.Call(
                context,
                TextSearchPurpose,
                SearchCallArgs.Mode("text"),
                SearchCallArgs.Query(ExtensionTextQuery(fact.TypeName)));
        return hint is null ? [] : [hint];
    }

    /// <summary>Builds the text pattern that finds extension methods declared on the type, matched by its simple name.</summary>
    /// <param name="typeName">The type name from the fact; a namespace, type arguments and an arity suffix are dropped.</param>
    private static string ExtensionTextQuery(string typeName)
    {
        var simpleName = typeName.Split('<', '`')[0];
        var dot = simpleName.LastIndexOf('.');
        if (dot >= 0)
        {
            simpleName = simpleName[(dot + 1)..];
        }

        var name = KeywordAliases.TryGetValue(simpleName, out var alias)
            ? $"(?:{Regex.Escape(simpleName)}|{alias})"
            : Regex.Escape(simpleName);
        return $@"this\s+(\S+\.)?{name}\b";
    }

    /// <summary>Framework type names mapped to the C# keyword that extensions are usually written with.</summary>
    private static readonly Dictionary<string, string> KeywordAliases = new()
    {
        ["Boolean"] = "bool",
        ["Byte"] = "byte",
        ["SByte"] = "sbyte",
        ["Char"] = "char",
        ["Decimal"] = "decimal",
        ["Double"] = "double",
        ["Single"] = "float",
        ["Int16"] = "short",
        ["UInt16"] = "ushort",
        ["Int32"] = "int",
        ["UInt32"] = "uint",
        ["Int64"] = "long",
        ["UInt64"] = "ulong",
        ["Object"] = "object",
        ["String"] = "string",
    };
}

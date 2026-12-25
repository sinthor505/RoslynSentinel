using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SemanticReplaceOperation
{
    /// <summary>Rename a bool property or field and invert its polarity at every site.</summary>
    invertBoolean,

    /// <summary>Rewrite object-creation expressions of a type (or constructor) into calls to a static factory method.</summary>
    replaceConstruction,

    /// <summary>Delete the redundant postfix null-forgiving operator (!) from every use of a non-nullable property or field.</summary>
    removeNullForgiving,

    /// <summary>Rewrite calls of one static method into calls of another static method with a matching parameter list.</summary>
    replaceInvocation
}

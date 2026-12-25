using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

/// <summary>
/// Actions on a method's parameter list. Separate from <see cref="AddRemoveViewAction"/>, which constructor, using-directive and
/// summary edits share and which has no params actions. The first three values match it by name and order.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MethodParameterAction
{
    add, remove, view, addParams, removeParams
}

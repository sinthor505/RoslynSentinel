using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.Core.Vocabulary;

// Deliberately excludes accessibility keywords (public/private/internal/protected/...) so it is
// impossible to pass one as a modifier; accessibility is set with AccessibilityLevel instead.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NonAccessibilityModifier
{
    @virtual, @abstract, @sealed, @static, @readonly, @override, @partial, @async, @new, @extern, @unsafe, @volatile
}

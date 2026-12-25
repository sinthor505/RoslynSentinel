using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.Core.Vocabulary;

/// <summary>
/// What happens to the old signature: remove it (all-or-nothing), always keep it as an [Obsolete] wrapper, or auto (the default):
/// remove it when every call site migrates, otherwise keep the wrapper for the call sites that cannot be migrated (refuse like remove when a wrapper is not possible).
/// auto is declared last so the numeric values of the earlier members do not change.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ChangeSignatureOldSignature
{
    remove,
    keepAsDeprecatedWrapper,
    auto
}

using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Engines.Basic.SignatureEdit;

/// <summary>
/// Outcome of ChangeSignatureAsync. In oldSignature keepAsDeprecatedWrapper mode, <paramref name="SkippedCallSites"/> are the call sites LEFT on the
/// wrapper (not an error), <paramref name="MigratedCallSites"/> are the ones rewritten to the new signature (Line is 1-based in the ORIGINAL text),
/// <paramref name="WrapperSignature"/> is the kept old signature and <paramref name="ReplacementSignature"/> the new one. All three are null when the old signature was removed.
/// <paramref name="OldSignatureOutcome"/> is what actually happened to the old signature (remove or keepAsDeprecatedWrapper, never auto): oldSignature auto resolves to one
/// of them from the planned call sites before anything is written, so a dry run and the real apply report the same outcome. A refusal throws instead of returning a result.
/// <paramref name="ReflectiveConstructionSites"/> (constructor changes only; null otherwise) lists calls such as ActivatorUtilities.CreateInstance that name the changed
/// constructor's type and pass its arguments for runtime resolution: they are neither rewritten nor skipped call sites (they compile and fail at runtime), so they are
/// reported for a manual check. LineNumber is 1-based in the ORIGINAL text; Reason names the API.
/// </summary>
public record ChangeSignatureResult(DocumentChangeSet Changes, List<SkippedCallSite> SkippedCallSites, List<RewrittenCallSite>? MigratedCallSites = null, string? WrapperSignature = null, string? ReplacementSignature = null, ChangeSignatureOldSignature? OldSignatureOutcome = null, List<SkippedCallSite>? ReflectiveConstructionSites = null) : IOperationResult
{
    /// <summary>A refusal is thrown, so a returned result always succeeded.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatus.Success;
}

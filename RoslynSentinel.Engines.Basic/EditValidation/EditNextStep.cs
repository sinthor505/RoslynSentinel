using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Basic.EditValidation;

/// <summary>Which shape of symbol change a rejected edit's <see cref="EditNextStep"/> describes.</summary>
public enum EditNextStepKey
{
    /// <summary>A rename leaves uses of the old name behind.</summary>
    RenameBreaksUses,

    /// <summary>A type is renamed to a name another file already declares.</summary>
    RenameOntoTakenType,

    /// <summary>A member is renamed to a name its container already declares.</summary>
    RenameOntoTakenMember,

    /// <summary>The parameter list gained, lost or reordered parameters and callers use the old one.</summary>
    SignatureParametersChanged,

    /// <summary>A parameter or return type changed, or a broken use is in the declaring file.</summary>
    SignatureRetyped,

    /// <summary>The accessibility changed and code still uses the symbol.</summary>
    AccessibilityChanged,

    /// <summary>A declaration was removed and code still uses it.</summary>
    Removed,

    /// <summary>A name that only another, unapplied edit declares.</summary>
    Unapplied,

    /// <summary>A local or local function was renamed or removed with uses outside the edit.</summary>
    Local,

    /// <summary>The uses of a member could not be checked because its type no longer binds.</summary>
    Unverified,
}

/// <summary>
/// An engine fact: what one symbol change of a rejected edit needs next. The Rendering layer turns it into calls;
/// the fact itself carries no wording.
/// </summary>
/// <param name="Key">The shape of the change.</param>
/// <param name="Container">Namespace and type path of the declaration; empty at the top level.</param>
/// <param name="OldName">The name before the edit.</param>
/// <param name="NewName">The new name of a rename; otherwise null.</param>
/// <param name="NewAccessibility">For a rename that also changed the accessibility: the new one; otherwise null.</param>
/// <param name="OldAccessibilityOrSignature">The accessibility or rendered signature before the edit, when known.</param>
/// <param name="UseFileCount">How many files hold broken uses.</param>
/// <param name="ProjectName">Project of the symbol handle, when the old declaration resolved.</param>
/// <param name="DocCommentId">Doc comment id of the symbol handle, when the old declaration resolved.</param>
/// <param name="DeclarationFile">Full path of the changed document that declares the symbol; null when unknown.</param>
/// <param name="TakenInFile">The file that already declares the new name; null when the name is free.</param>
/// <param name="SignatureToolsFit">True when a parameter-list tool can carry the signature change.</param>
/// <param name="AlsoRenamed">The other renames of the same edit, in the order to report them; null or empty when none.</param>
public sealed record EditNextStep(
    EditNextStepKey Key,
    string Container,
    string OldName,
    string? NewName = null,
    string? NewAccessibility = null,
    string? OldAccessibilityOrSignature = null,
    int UseFileCount = 0,
    string? ProjectName = null,
    string? DocCommentId = null,
    string? DeclarationFile = null,
    string? TakenInFile = null,
    bool SignatureToolsFit = false,
    IReadOnlyList<EditRename>? AlsoRenamed = null) : IEngineHint;

/// <summary>One further rename that a rejected edit also made.</summary>
/// <param name="OldName">The name before the edit.</param>
/// <param name="NewName">The name after the edit.</param>
/// <param name="ProjectName">Project of the symbol handle, when the old declaration resolved.</param>
/// <param name="DocCommentId">Doc comment id of the symbol handle, when the old declaration resolved.</param>
public sealed record EditRename(string OldName, string NewName, string? ProjectName = null, string? DocCommentId = null);

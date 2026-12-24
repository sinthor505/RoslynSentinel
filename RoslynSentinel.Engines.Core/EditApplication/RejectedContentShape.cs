namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>
/// The shape of content that a narrow write tool refused, used to pick advice that fits it.
/// </summary>
public enum RejectedContentShape
{
    /// <summary>Unknown shape: the generic advice applies (today's behaviour).</summary>
    Unspecified,

    /// <summary>Exactly one member declaration.</summary>
    SingleMember,

    /// <summary>Two or more member declarations and no usings or type declarations.</summary>
    MultipleMembers,

    /// <summary>Has using directives and/or type or namespace declarations: a whole-file body.</summary>
    FileLevel
}

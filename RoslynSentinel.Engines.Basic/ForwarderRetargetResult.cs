using System.Collections.Generic;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Basic;

public sealed record ForwarderRetargetResult(DocumentChangeSet Changes, IReadOnlyList<RewrittenCallSite> Retargeted, IReadOnlyList<UnresolvedSite> Unresolved, IReadOnlyList<ForwarderDisposition> Forwarders, IReadOnlyList<string> RefusedMembers, IReadOnlyList<IntroducedField> IntroducedFields, IReadOnlyList<RemovedHolderField> RemovedHolderFields);

/// <summary>A call site the retarget could not rewrite. Line is the 1-based line of the referenced name; RelatedNames are the candidate field names for Ambiguous, the missing type name for MissingInitializerTemplate, and the planned old field's name for HolderNotSupported rows from the retargeter.</summary>
public sealed record UnresolvedSite(string FilePath, int Line, string CallExpression, RetargetRefusalReason Reason, IReadOnlyList<string> RelatedNames);

public sealed record ForwarderDisposition(string ForwarderName, string TargetType, ForwarderDispositionKind Kind, int RemainingReferences, bool ObsoleteAdded);

public sealed record IntroducedField(FilePathWrapper FilePath, string HolderType, string FieldName, string FieldType);

public sealed record RemovedHolderField(FilePathWrapper FilePath, string HolderType, string FieldName);

public enum RetargetRefusalReason
{
    NoCandidateIntroducible,
    Ambiguous,
    NonSimpleReceiver,
    MethodGroup,
    NameOfUse,
    ConditionalAccess,
    DocCommentReference,
    InsideOldClass,
    HolderNotSupported,
    MissingInitializerTemplate,
    OverlappingEdit,
    InitializerNotDerivable,

    /// <summary>A property forwarder site with no propertyAccessors entry; RelatedNames holds the private holder's name.</summary>
    MissingAccessor,

    /// <summary>A property site whose receiver is not the old class or a subclass (an interface-typed receiver, a type parameter, or an object initializer with no receiver); RelatedNames is empty.</summary>
    ReceiverNotOldClass,
}

public enum ForwarderDispositionKind
{
    Removed,
    KeptUnresolvedCallers,
    KeptReferencesRemain,
    KeptRemovalNotRequested,

    /// <summary>Unreferenced, but required: it overrides, is overridden, or implements an interface member.</summary>
    KeptContractMember,
}

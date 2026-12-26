using System.Collections.Generic;
using System.Text.Json.Serialization;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.EditApplication;

using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Basic;

public sealed record ForwarderRetargetResult(DocumentChangeSet Changes, IReadOnlyList<RewrittenCallSite> Retargeted, IReadOnlyList<UnresolvedSite> Unresolved, IReadOnlyList<ForwarderDisposition> Forwarders, IReadOnlyList<string> RefusedMembers, IReadOnlyList<IntroducedField> IntroducedFields, IReadOnlyList<RemovedHolderField> RemovedHolderFields, IReadOnlyList<CopyAndObsolete.ForwarderMethod> RemovedForwarders, IReadOnlyList<RemovedHolderField> RemovedReceiverFields) : IOperationSuccess;

/// <summary>A call site the retarget could not rewrite. Line is the 1-based line of the referenced name; RelatedNames are the candidate field names for Ambiguous, the missing type name for MissingInitializerTemplate, the planned old field's name for HolderNotSupported rows from the retargeter, and the receiver's source text for ReceiverHasSideEffect. IgnoredFixupKey is the callSiteFixups key that matched a method site but was not applied, else null.</summary>
public sealed record UnresolvedSite(string FilePath, int Line, string CallExpression, RetargetRefusalReason Reason, IReadOnlyList<string> RelatedNames, string? IgnoredFixupKey = null);

public sealed record ForwarderDisposition(string ForwarderName, string TargetType, ForwarderDispositionKind Kind, int RemainingReferences, bool ObsoleteAdded);

public sealed record IntroducedField(FilePathWrapper FilePath, string HolderType, string FieldName, string FieldType);

public sealed record RemovedHolderField(FilePathWrapper FilePath, string HolderType, string FieldName)
{
    /// <summary>"Ctor(types): name" per constructor parameter that nothing reads once the field's assignments are gone; null when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? UnusedConstructorParameters { get; init; }
}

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

    /// <summary>The site's receiver is a second holder of the old class beside the planned one; RelatedNames holds the planned old field's name.</summary>
    HolderNotSupported,
    MissingInitializerTemplate,
    OverlappingEdit,
    InitializerNotDerivable,

    /// <summary>A property forwarder site with no propertyAccessors entry; RelatedNames holds the private holder's name.</summary>
    MissingAccessor,

    /// <summary>
    /// A property site, or an instance method site, whose receiver is not the old class or a subclass (an interface-typed receiver or a type parameter; for a
    /// property also an object initializer with no receiver); RelatedNames is empty. A method call through an interface the old class implements still reaches
    /// the forwarder and counts as a remaining reference.
    /// </summary>
    ReceiverNotOldClass,

    /// <summary>
    /// An instance forwarder over a static target, at a site whose receiver contains a method call, object creation, await, assignment or ++/-- that
    /// replacing the receiver with the target type would drop; RelatedNames holds the receiver's source text.
    /// </summary>
    ReceiverHasSideEffect,

    /// <summary>
    /// No receiver is chosen for this site, but a callSiteFixups value naming one resolves it: a cast, 'as', parenthesized or '!' receiver, or an
    /// unresolved site whose fixup value was 'new'. NonSimpleReceiver sites, in contrast, take no fixup.
    /// </summary>
    ReceiverNeedsFixup,

    /// <summary>No field can be introduced: the receiver is not a field (a local, parameter, property or call result). RelatedNames holds the receiver's text.</summary>
    HolderNotAField,

    /// <summary>No field can be introduced: the receiver field's type is not the old class itself (a subclass). RelatedNames holds the field's name.</summary>
    HolderFieldTypeNotOldClass,

    /// <summary>No field can be introduced: the receiver field is declared on another type than the one containing the site. RelatedNames holds the field's name.</summary>
    HolderFieldDeclaredElsewhere,

    /// <summary>
    /// No field can be introduced: the receiver field is not initialized by exactly one constructor call or factory invocation, either in its
    /// declaration or in one assignment statement. RelatedNames holds the field's name.
    /// </summary>
    HolderInitializationNotSupported,

    /// <summary>No field can be introduced: the old field's declaration or assignment shares its lines with other code. RelatedNames holds the field's name.</summary>
    HolderLineShared,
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

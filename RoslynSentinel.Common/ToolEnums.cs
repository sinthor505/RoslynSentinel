using System.Text.Json.Serialization;

namespace RoslynSentinel.Common;

// ── Git ───────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitOperation
{
    status,
    log,
    diff,
    show,
    stage,
    add,
    unstage,
    commit,
    revert,
    reset,
    abort,
    hunks
}

/// <summary>
/// Operations of the GitRemote tool: branch/remote/ref-management operations split out of the Git tool
/// so the always-loaded Git schema stays small.
/// config is declared last so the numeric values of the earlier members do not change.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitRemoteOperation
{
    branch,
    checkout,
    push,
    fetch,
    pull,
    tag,
    stash,
    worktree,

    /// <summary>Read, set or unset one git config value (action get, set or unset). get reads any key except credential-bearing ones; set and unset write only an allowlisted set of keys in the repository's local config.</summary>
    config
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MoveMemberOldMember
{
    remove,
    keepDelegator,
    keepAsDeprecatedWrapper
}

/// <summary>
/// How ChangeSignature treats the old signature: remove it (all-or-nothing), always keep it as an [Obsolete] wrapper, or auto (the default):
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

/// <summary>
/// Which block WrapRange wraps a range in.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WrapRangeWrapper
{
    tryCatch,
    @using,
    region
}

/// <summary>
/// Which files a stage/commit operation acts on. Replaces the former <c>stageAll</c> boolean, which
/// could silently override an explicit <c>files</c> list (a <c>files</c>+<c>stageAll:true</c> call
/// ran <c>git add -A</c> and staged unrelated untracked files). Scope and file list are now one
/// decision: <see cref="listed"/> is the only value that reads <c>files</c>, and combining
/// <c>files</c> with any other scope is rejected rather than silently resolved.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitStageScope
{
    /// <summary>Stage modifications/deletions of already-tracked files only (<c>git add -u</c>). New untracked files are NOT staged.</summary>
    tracked,

    /// <summary>Stage every change in the working tree, including untracked files (<c>git add -A</c>). Ignores <c>files</c> -> passing both is an error.</summary>
    all,

    /// <summary>Stage exactly the paths named in <c>files</c>, untracked ones included (<c>git add -- <paths></c>). Requires <c>files</c>.</summary>
    listed
}

// ── Workspace ─────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ToolScope
{
    file, project, solution
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AnalyzerRulesAction
{
    list, get, update
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SolutionItemsKind
{
    projects, files, dependencies, solutionItems,
    /// <summary>Aggregates projects, solutionItems, and every project's files and dependencies in one call. Ignores projectName.</summary>
    all
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProposedChangeAction
{
    apply, validate,

    // confirmationCode was removed from the live ApplyDiff tool -> it reliably caused model
    // hallucination (agents fabricated a confirmationCode and called action=confirmationCode
    // even when the real problem was unrelated; see docs/current/overnight-run-2026-08-30.md
    // section 5b) and was never used correctly in practice. Commented out (not deleted) so the
    // value can't appear in ApplyDiff's JSON schema at all, while keeping the old mechanism
    // available to reintroduce later -> see the commented-out ApplyDiffWithConfirmationCode in
    // WorkspaceTools.cs, which depends on this value and is commented out alongside it.
    // confirmationCode

}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ChangesetFormat
{
    files, diff
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WriteFileOperation
{
    CreateFile, ReplaceFile,
    // Aliases of CreateFile / ReplaceFile: models that look for a plain "Create" or "Replace" on WriteFile get the same behavior.
    Create, Replace
}

/// <summary>
/// What MoveFile does about the namespace of a moved .cs file. keep (any set): the text moves unchanged and the namespace stays as written.
/// copyAndObsolete: only for a set that expands to exactly one .cs file; it copies the file with the folder-derived namespace, marks the old types
/// [Obsolete] and migrates callers. update is declared for the signature and refused as not yet supported. Non-.cs files accept only keep.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MoveFileNamespaceHandling
{
    keep,
    update,
    copyAndObsolete
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MatchKind
{
    Literal, Regex
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NewTypeKind
{
    @class, record, @interface, @enum, @struct, staticClass
}

// ── Symbols ───────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SymbolKindFilter
{
    type, method, property, field, @event, any
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InspectSymbolAspect
{
    info, blastRadius
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FindUsagesSearchKind
{
    implementorsOf, attributeUsages, objectCreations, extensionsFor, typesWithAttribute, methodsByReturnType
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FindReferencesKind
{
    callers, implementations, all
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TypeInfoInclude
{
    hierarchy, members, both
}

// ── ListAll ───────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ListAllKind
{
    all, @namespace, @class, @interface, method, property, @struct, record, @enum,
    [JsonStringEnumMemberName("enum member")] enumMember,
    constructor, field,
}

// ── Refactoring ───────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AddRemoveAction
{
    add, remove
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AccessibilityLevel
{
    @public, @private, @internal, @protected,
    [JsonStringEnumMemberName("protected internal")] protectedInternal,
    [JsonStringEnumMemberName("private protected")] privateProtected,
}

// Operations of the Declaration tool (claude-lean, declarations toolset); each delegates to the Service of the matching
// original tool (modifier -> ModifyModifier, accessibility -> ChangeAccessibility, attribute -> ModifyAttribute,
// baseType -> ModifyBaseType).
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DeclarationOperation
{
    modifier, accessibility, attribute, baseType
}

// Operations of the ParameterEdit tool (claude-lean, declarations toolset): method -> MethodSignature, constructor -> ConstructorParameter.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ParameterEditOperation
{
    method, constructor
}

// The 'action' of the Declaration tool: add/remove for modifier, attribute and baseType; replace for attribute only.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DeclarationAction
{
    add, remove, replace
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AttributeModifyAction
{
    add, replace, remove
}

// Deliberately excludes accessibility keywords (public/private/internal/protected/...) so it is
// impossible to pass one to ModifyModifier -> use ChangeAccessibility/AccessibilityLevel instead.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NonAccessibilityModifier
{
    @virtual, @abstract, @sealed, @static, @readonly, @override, @partial, @async, @new, @extern, @unsafe, @volatile
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TypedMemberKind
{
    property, field
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AddRemoveViewAction
{
    add, remove, view
}

/// <summary>
/// Actions on a method's parameter list. Separate from <see cref="AddRemoveViewAction"/>, which constructor, using and
/// summary tools share and which has no params actions. The first three values match it by name and order.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MethodParameterAction
{
    add, remove, view, addParams, removeParams
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PreferredTarget
{
    constructor, @class
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MemberAction
{
    addMember,
    addTopLevelType,
    remove,
    replace,
    view
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExtractAsType
{
    @interface,
    @partialClass,
    @superclass
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IntroduceAsType
{
    @localVariable, @field, parameter, @constant
}

// ── Documentation ─────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DocAction
{
    read, write, append, list, trailers, validate, close
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DocType
{
    plan, handoff, completed_work, documentation, state
}

// ── Asyncify ──────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AsyncMigrationPattern
{
    AsyncBridgeCandidate, HandlerExtractCandidate, HandlerToAsyncCandidate, AsyncCallerUpliftCandidate
}

// ── Build ─────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BuildVerifyLevel
{
    // Appended last on purpose: do not renumber. fullBuildThrowaway is the Build default; it runs the
    // same full build as fullBuild but into .roslynsentinel/build/<instance>/ instead of the projects' bin/obj.
    noBuild, quickBuild, fullBuild, fullBuildThrowaway
}

// ── RunTest ───────────────────────────────────────────────────────────────────

public enum TestOutcome
{
    Passed, Failed, Skipped, NotExecuted
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestResultsFilter
{
    all, failed, skipped
}

/// <summary>RunTest suite: fast skips the [Category("OutOfProcess")] fixtures (they start git/dotnet/powershell processes); full runs everything.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestSuite
{
    fast, full
}

// ── Content hashing ───────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContentHashPurpose
{
    Comment
}
// Added by AddTopLevelType (expected - used for diagnostics)
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InsertionMemberKind
{
    field, constructor, destructor, property, @event, method, nestedtype
}
// Added by AddTopLevelType (expected - used for diagnostics)
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SyncInterfaceAction
{
    implement, sync, verify
}
// Added by AddTopLevelType (expected - used for diagnostics)
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InlineKind
{
    method, variable, field, parameter
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CodeTransformKind
{
    add_benchmark_stub, generate_constructor, generate_decorator_class, generate_equality_overrides,
    generate_fluent_builder, generate_path_driven_tests, generate_repository_interface,
    generate_test_scaffold, generate_test_skeleton, generate_to_string_safe
}
// Added by AddTopLevelType (expected - used for diagnostics)
/// <summary>
/// How far a <c>reset</c> operation unwinds history. Deliberately excludes <c>hard</c> -- that mode
/// discards working-tree changes irrecoverably, matching <c>UnstageAsync</c>'s existing precedent of
/// never exposing a destructive git mode through this tool.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitResetMode
{
    /// <summary>Move HEAD/branch only; the index and working tree are untouched, so everything the moved-past commit(s) changed reappears as staged. (git reset --soft)</summary>
    soft,

    /// <summary>Move HEAD/branch and reset the index to match, but leave the working tree untouched, so those changes reappear as unstaged modifications. (git reset --mixed)</summary>
    mixed
}

/// <summary>
/// Action for the tag, stash, worktree and config operations. Required for those four operations (no default),
/// so a destructive action can never be reached by omission. Each member lists the operation(s) that use it.
/// get, set and unset are declared last so the numeric values of the earlier members do not change.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitAction
{
    /// <summary>List entries. Used by tag, stash and worktree.</summary>
    list,

    /// <summary>Create a tag. Used by tag.</summary>
    create,

    /// <summary>Delete a local tag. Used by tag.</summary>
    delete,

    /// <summary>Stash the working tree changes. Used by stash.</summary>
    push,

    /// <summary>Apply a stash entry and drop it on success. Used by stash.</summary>
    pop,

    /// <summary>Apply a stash entry and keep it. Used by stash.</summary>
    apply,

    /// <summary>Add a worktree. Used by worktree.</summary>
    add,

    /// <summary>Remove a worktree. Used by worktree.</summary>
    remove,

    /// <summary>Read one git config value. Used by config.</summary>
    get,

    /// <summary>Set one allowlisted git config key in the repository's local config. Used by config.</summary>
    set,

    /// <summary>Remove one allowlisted git config key from the repository's local config. Used by config.</summary>
    unset
}
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SearchMode
{
    text, symbol, references, callers, implementations, attribute, all, @namespace, @class, @interface, method, property, @struct, record, @enum,
    [JsonStringEnumMemberName("enum member")] enumMember,
    constructor, field,
}

// ── SemanticFindReplace ────────────────────────────────────────────────────────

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

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SemanticReplaceMode
{
    /// <summary>List the sites (before/after text) without writing anything.</summary>
    preview,

    /// <summary>Apply the changes to the source files.</summary>
    apply
}

// -- NamedArguments ------------------------------------------------------------

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NamedArgumentsScope
{
    /// <summary>Every project in the loaded solution.</summary>
    solution,

    /// <summary>One project, selected by scopeName.</summary>
    project,

    /// <summary>One file, selected by scopeName.</summary>
    file
}

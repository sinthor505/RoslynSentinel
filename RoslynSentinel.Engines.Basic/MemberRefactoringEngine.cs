using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic;

public class MemberRefactoringEngine
{

    public MemberRefactoringEngine(IWorkspaceManager workspaceManager, SymbolNavigationEngine symbolNavigationEngine, ValidationEngine validationEngine, SentinelConfiguration? config = null)
    {
        _staticConversionEngine = new StaticConversionEngine(workspaceManager);
        _declarationModifierEngine = new DeclarationModifierEngine(workspaceManager, symbolNavigationEngine);
        _signatureEditEngine = new SignatureEditEngine(workspaceManager, config);
        _memberEditEngine = new MemberEditEngine(workspaceManager, new StructuralRefinementEngine(workspaceManager, config ?? new SentinelConfiguration()));
        _memberMoveEngine = new MemberMoveEngine(workspaceManager, validationEngine);
    }

    [Obsolete("Use SignatureEditEngine.AddConstructorParameterAsync")]
    public Task<DocumentEditResult> AddConstructorParameterAsync(FilePathWrapper filePath, string className, string paramName, string paramType, string? fieldName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default, string? defaultValue = null, bool nullDefault = false) => _signatureEditEngine.AddConstructorParameterAsync(filePath, className, paramName, paramType, fieldName, contextSnippet, lineBefore, lineAfter, cancellationToken, defaultValue, nullDefault);

    /// <summary>
    /// <see cref="AddConstructorParameterAsync"/> plus the new argument at every call site of the target constructor
    /// (object creation, target-typed new, <c>: this(...)</c>, <c>: base(...)</c>, and - for a parameterless target - the
    /// implicit <c>base()</c> of derived constructors), as ONE multi-file change set. Per site the argument comes from
    /// <paramref name="callSiteFixups"/> (exact "FilePath:Line" beats "FilePath:*" beats "*"); a site with no entry is left
    /// alone when <paramref name="defaultValue"/>/<paramref name="nullDefault"/> covers it, else it is thrown as
    /// <see cref="UnresolvedCallSitesException"/> and nothing is edited. An exact key that names no
    /// real call site is rejected up front. The class is targeted exactly as <see cref="AddConstructorParameterAsync"/>
    /// targets it (its first declared constructor, or a synthesized one).
    /// </summary>
    [Obsolete("Use SignatureEditEngine.AddConstructorParameterWithCallSitesAsync")]
    public Task<AddConstructorParameterCascadeResult> AddConstructorParameterWithCallSitesAsync(FilePathWrapper filePath, string className, string paramName, string paramType, Dictionary<string, string> callSiteFixups, string? fieldName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? defaultValue = null, bool nullDefault = false, CancellationToken cancellationToken = default) => _signatureEditEngine.AddConstructorParameterWithCallSitesAsync(filePath, className, paramName, paramType, callSiteFixups, fieldName, contextSnippet, lineBefore, lineAfter, defaultValue, nullDefault, cancellationToken);

    /// <summary>
    /// Removes a DI constructor parameter and its assignment statement. The backing field is only
    /// deleted when a solution-wide reference check (SymbolFinder.FindReferencesAsync) confirms
    /// nothing outside the removed assignment reads or writes it -> otherwise the field is left in
    /// place so removal never silently breaks code that still depends on it.
    /// </summary>
    [Obsolete("Use SignatureEditEngine.RemoveConstructorParameterAsync")]
    public Task<DocumentEditResult> RemoveConstructorParameterAsync(FilePathWrapper filePath, string className, string paramName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _signatureEditEngine.RemoveConstructorParameterAsync(filePath, className, paramName, contextSnippet, lineBefore, lineAfter, cancellationToken);

    /// <summary>
    /// Lists a class's primary constructor parameters alongside their best-guess backing field,
    /// inferred from a `<field> = <paramName>;` (or `this.<field> = <paramName>;`) assignment
    /// statement in the constructor body -> the same convention AddConstructorParameterAsync writes.
    /// </summary>
    [Obsolete("Use SignatureEditEngine.GetConstructorParametersAsync")]
    public Task<(EditOutcome Outcome, string? Message, List<ConstructorParameterInfo> Parameters)> GetConstructorParametersAsync(FilePathWrapper filePath, string className, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _signatureEditEngine.GetConstructorParametersAsync(filePath, className, contextSnippet, lineBefore, lineAfter, cancellationToken);

    /// <summary>
    /// Sets an enum's complete member list in one pass -> covers add, remove, and reorder.
    /// <paramref name = "values"/> is a comma-separated "Name[=IntValue]" list (or a JSON array of
    /// such strings - both shapes are accepted) in the desired final
    /// order. Members whose name is retained keep their existing explicit value unless the caller
    /// supplies an override; members omitted from <paramref name = "values"/> are removed; names not
    /// currently present are added (in the position given). The returned DocumentEditResult.Message
    /// summarizes what was added/removed/reordered so callers can verify the diff matched intent.
    /// Members that were already explicit in the source keep their literal value regardless of new
    /// position (same as a hand-edit would); members that were implicit take the next ordinal from
    /// their predecessor in the NEW order -> same renumbering behavior as manually retyping the enum
    /// body -> so a mid-list insert or removal can shift a retained implicit member's underlying
    /// value. Pass "=N" explicitly for any member whose numeric value must not move.
    /// </summary>
    [Obsolete("Use DeclarationModifierEngine.ModifyEnumAsync")]
    public Task<DocumentEditResult> ModifyEnumAsync(FilePathWrapper filePath, string enumName, string values, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _declarationModifierEngine.ModifyEnumAsync(filePath, enumName, values, contextSnippet, lineBefore, lineAfter, cancellationToken);

    /// <summary>
    /// Enum equivalent of AddMemberAsync/InsertMemberAfterAsync/InsertMemberBeforeAsync -> enums can't
    /// use those (EnumMemberDeclarationSyntax isn't a MemberDeclarationSyntax, and enum bodies use
    /// comma-separated syntax, not the member grammar SyntaxFactory.ParseMemberDeclaration expects).
    /// <paramref name="newMemberToken"/> is a single "Name" or "Name=IntValue" token, matching one
    /// entry of ModifyEnumAsync's values list -> not a full member declaration. Internally reads the
    /// enum's current members, splices the new token at the position implied by
    /// afterMemberName/beforeMemberName (append to the end when both are null), and delegates the
    /// actual edit to ModifyEnumAsync so renumbering/collision-detection logic isn't duplicated.
    /// </summary>
    [Obsolete("Use DeclarationModifierEngine.AddEnumMemberAsync")]
    public Task<DocumentEditResult> AddEnumMemberAsync(FilePathWrapper filePath, string enumName, string newMemberToken, string? afterMemberName = null, string? beforeMemberName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _declarationModifierEngine.AddEnumMemberAsync(filePath, enumName, newMemberToken, afterMemberName, beforeMemberName, contextSnippet, lineBefore, lineAfter, cancellationToken);

    /// <summary>
    /// Enum equivalent of RemoveMemberAsync. Reads the enum's current members, drops the named one,
    /// and delegates to ModifyEnumAsync (which treats "in existing but not in the requested list" as
    /// a removal) so renumbering logic isn't duplicated.
    /// </summary>
    [Obsolete("Use DeclarationModifierEngine.RemoveEnumMemberAsync")]
    public Task<DocumentEditResult> RemoveEnumMemberAsync(FilePathWrapper filePath, string enumName, string memberName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _declarationModifierEngine.RemoveEnumMemberAsync(filePath, enumName, memberName, contextSnippet, lineBefore, lineAfter, cancellationToken);

    /// <summary>
    /// Enum equivalent of ReplaceMemberAsync. Reads the enum's current members, substitutes the named
    /// one with <paramref name="newMemberToken"/> ("Name" or "Name=IntValue") at the same position,
    /// and delegates to ModifyEnumAsync.
    /// </summary>
    [Obsolete("Use DeclarationModifierEngine.ReplaceEnumMemberAsync")]
    public Task<DocumentEditResult> ReplaceEnumMemberAsync(FilePathWrapper filePath, string enumName, string memberName, string newMemberToken, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _declarationModifierEngine.ReplaceEnumMemberAsync(filePath, enumName, memberName, newMemberToken, contextSnippet, lineBefore, lineAfter, cancellationToken);

    /// <summary>
    /// Batch form of <see cref="AddModifierAsync"/>/<see cref="RemoveModifierAsync"/>: applies every
    /// edit in <paramref name="edits"/> to <paramref name="filePath"/> against ONE original syntax root,
    /// then folds all replacements into a single <see cref="RoslynFormattingHelper.ReplaceNodesAndFormatReplacementsAsync"/>
    /// call. Calling the single-edit methods N times independently would be wrong for a multi-edit batch
    /// targeting the same file: each call resolves against its own fresh GetCurrentSolutionAsync root, so
    /// the second call's UpdatedText would silently discard the first edit instead of compounding it.
    /// Returns one <see cref="DocumentEditResult"/> for the whole file: <see cref="EditOutcome.Modified"/>
    /// with UpdatedText on full success, or a non-Modified outcome with every per-index
    /// failure joined into Message (never a partial write) when any edit in this file's group fails to
    /// resolve, or two edits collide on the same target node.
    /// </summary>
    [Obsolete("Use DeclarationModifierEngine.ApplyModifierBatchAsync")]
    public Task<DocumentEditResult> ApplyModifierBatchAsync(FilePathWrapper filePath, IReadOnlyList<(int Index, string TargetName, string Modifier, AddRemoveAction Action, string? ContextSnippet, string? LineBefore, string? LineAfter)> edits, CancellationToken cancellationToken = default) => _declarationModifierEngine.ApplyModifierBatchAsync(filePath, edits, cancellationToken);

    /// <summary>
    /// ModifyModifier add static for methods and properties: makes each requested member static and rewrites every
    /// instance-qualified caller (<c>receiver.M(...)</c> becomes <c>Type.M(...)</c>) in ONE change set made of minimal
    /// TextChanges against each document's original text. Refuses, naming each offending use, when a member still uses
    /// instance state (this/base, instance fields, properties, methods or events of its type, including through an
    /// implicit this); a member that only uses other members converted in the same call is fine. Requests the
    /// conversion does not apply to (targets that are not methods or properties, or are already static, or do not
    /// resolve) are left out of <see cref="StaticConversionResult.HandledIndexes"/> for the plain modifier path to report.
    /// </summary>
    [Obsolete("Use StaticConversionEngine.ConvertMembersToStaticAsync")]
    public Task<StaticConversionResult> ConvertMembersToStaticAsync(IReadOnlyList<StaticConversionRequest> requests, CancellationToken cancellationToken = default) => _staticConversionEngine.ConvertMembersToStaticAsync(requests, cancellationToken);

    /// <summary>
    /// Lists a method's parameters. methodName is resolved via SyntaxTargetResolver.ResolveCandidates, so
    /// contextSnippet/lineBefore/lineAfter disambiguate overloads the same way every other
    /// member-targeting tool does.
    /// </summary>
    [Obsolete("Use SignatureEditEngine.GetMethodParametersAsync")]
    public Task<(EditOutcome Outcome, string? Message, List<MethodParameterInfo> Parameters)> GetMethodParametersAsync(FilePathWrapper filePath, string methodName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _signatureEditEngine.GetMethodParametersAsync(filePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken);

    /// <summary>
    /// Appends a parameter to a method's parameter list. The new parameter always goes last ->
    /// this keeps every existing positional call site valid without rewriting it, so unlike
    /// RemoveMethodParameterAsync there is no call-site safety analysis to do: an added parameter
    /// with no default is required at every call site (an intentional break the caller opted
    /// into, same as ConstructorParameter's add), while an added parameter with a default is
    /// backward-compatible with zero call-site changes.
    ///
    /// nullDefault bypasses defaultValue entirely and forces the default straight to a null
    /// literal -> see anthropics/claude-code#81911: some MCP clients serialize the literal string
    /// "null" as an actual JSON null before it ever reaches this method, so defaultValue:"null"
    /// can silently arrive here as a C# null (the same as "no default"), producing a required
    /// parameter instead of one defaulted to null. nullDefault:true sidesteps that entirely since
    /// it never depends on a string surviving the trip.
    /// </summary>
    [Obsolete("Use SignatureEditEngine.AddMethodParameterAsync")]
    public Task<DocumentEditResult> AddMethodParameterAsync(FilePathWrapper filePath, string methodName, string paramName, string paramType, string? defaultValue = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default, bool nullDefault = false) => _signatureEditEngine.AddMethodParameterAsync(filePath, methodName, paramName, paramType, defaultValue, contextSnippet, lineBefore, lineAfter, cancellationToken, nullDefault);

    /// <summary>
    /// Removes a method's last parameter and drops the matching trailing argument from every
    /// simple-positional call site so ValidateAndApplyAsync compiles the real post-removal state
    /// (a declaration-only edit would let a still-passing caller slip past validation, since
    /// validation only recompiles files present in the changeset). Restricted to the last
    /// parameter deliberately: removing any other position would require reordering every
    /// remaining positional argument at every call site, which reintroduces the same
    /// named-argument/params-expansion ambiguity ChangeSignatureAsync already has to skip around ->
    /// here a skip can't be tolerated (see above), so those cases are refused outright instead of
    /// silently left broken.
    /// </summary>
    [Obsolete("Use SignatureEditEngine.RemoveMethodParameterAsync")]
    public Task<DocumentEditResult> RemoveMethodParameterAsync(FilePathWrapper filePath, string methodName, string paramName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _signatureEditEngine.RemoveMethodParameterAsync(filePath, methodName, paramName, contextSnippet, lineBefore, lineAfter, cancellationToken);

    /// <summary>
    /// Batch form of <see cref="AddAttributeAsync"/>/<see cref="ReplaceAttributeAsync"/>/
    /// <see cref="RemoveAttributeAsync"/>: same execution model as <see cref="ApplyModifierBatchAsync"/> ->
    /// resolve every edit's target against ONE original root, reject same-node collisions, fold all
    /// replacements into one <see cref="RoslynFormattingHelper.ReplaceNodesAndFormatReplacementsAsync"/> call.
    /// </summary>
    [Obsolete("Use DeclarationModifierEngine.ApplyAttributeBatchAsync")]
    public Task<DocumentEditResult> ApplyAttributeBatchAsync(FilePathWrapper filePath, IReadOnlyList<(int Index, string TargetName, string ExistingAttribute, AttributeModifyAction Action, string? NewAttribute, string? ContextSnippet, string? LineBefore, string? LineAfter)> edits, CancellationToken cancellationToken = default) => _declarationModifierEngine.ApplyAttributeBatchAsync(filePath, edits, cancellationToken);

    [Obsolete("Use SignatureEditEngine.ChangeAccessibilityAsync")]
    public Task<DocumentEditResult> ChangeAccessibilityAsync(FilePathWrapper filePath, string targetName, AccessibilityLevel accessibility, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _signatureEditEngine.ChangeAccessibilityAsync(filePath, targetName, accessibility, contextSnippet, lineBefore, lineAfter, cancellationToken);

    [Obsolete("Use DeclarationModifierEngine.AddModifierAsync")]
    public Task<DocumentEditResult> AddModifierAsync(FilePathWrapper filePath, string targetName, string modifier, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _declarationModifierEngine.AddModifierAsync(filePath, targetName, modifier, contextSnippet, lineBefore, lineAfter, cancellationToken);

    [Obsolete("Use DeclarationModifierEngine.RemoveModifierAsync")]
    public Task<DocumentEditResult> RemoveModifierAsync(FilePathWrapper filePath, string targetName, string modifier, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _declarationModifierEngine.RemoveModifierAsync(filePath, targetName, modifier, contextSnippet, lineBefore, lineAfter, cancellationToken);

    [Obsolete("Use DeclarationModifierEngine.AddAttributeAsync")]
    public Task<DocumentEditResult> AddAttributeAsync(FilePathWrapper filePath, string targetName, string attributeSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _declarationModifierEngine.AddAttributeAsync(filePath, targetName, attributeSource, contextSnippet, lineBefore, lineAfter, cancellationToken);

    [Obsolete("Use DeclarationModifierEngine.ReplaceAttributeAsync")]
    public Task<DocumentEditResult> ReplaceAttributeAsync(FilePathWrapper filePath, string targetName, string oldAttributeName, string newAttributeSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _declarationModifierEngine.ReplaceAttributeAsync(filePath, targetName, oldAttributeName, newAttributeSource, contextSnippet, lineBefore, lineAfter, cancellationToken);

    [Obsolete("Use DeclarationModifierEngine.RemoveAttributeAsync")]
    public Task<DocumentEditResult> RemoveAttributeAsync(FilePathWrapper filePath, string targetName, string attributeName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _declarationModifierEngine.RemoveAttributeAsync(filePath, targetName, attributeName, contextSnippet, lineBefore, lineAfter, cancellationToken);

    [Obsolete("Use MemberEditEngine.InsertMemberAfterAsync")]
    public Task<DocumentEditResult> InsertMemberAfterAsync(FilePathWrapper filePath, string containerName, string afterMemberName, string newMemberSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _memberEditEngine.InsertMemberAfterAsync(filePath, containerName, afterMemberName, newMemberSource, contextSnippet, lineBefore, lineAfter, cancellationToken);

    [Obsolete("Use MemberEditEngine.InsertMemberBeforeAsync")]
    public Task<DocumentEditResult> InsertMemberBeforeAsync(FilePathWrapper filePath, string containerName, string beforeMemberName, string newMemberSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _memberEditEngine.InsertMemberBeforeAsync(filePath, containerName, beforeMemberName, newMemberSource, contextSnippet, lineBefore, lineAfter, cancellationToken);

    [Obsolete("Use MemberEditEngine.AddFieldAsync")]
    public Task<DocumentEditResult> AddFieldAsync(FilePathWrapper filePath, string containerName, string fieldName, string fieldType, string accessibility = "private", bool isReadonly = false, bool isStatic = false, string? initializer = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, bool isConst = false, CancellationToken cancellationToken = default) => _memberEditEngine.AddFieldAsync(filePath, containerName, fieldName, fieldType, accessibility, isReadonly, isStatic, initializer, contextSnippet, lineBefore, lineAfter, isConst, cancellationToken);

    [Obsolete("Use MemberEditEngine.SortMembersAsync")]
    public Task<DocumentEditResult> SortMembersAsync(FilePathWrapper filePath, string containerName, CancellationToken cancellationToken = default) => _memberEditEngine.SortMembersAsync(filePath, containerName, cancellationToken);

    [Obsolete("Use MemberEditEngine.AddPropertyAsync")]
    public Task<DocumentEditResult> AddPropertyAsync(FilePathWrapper filePath, string containerName, string propertyName, string propertyType, string accessibility = "public", bool hasSetter = true, bool isInit = false, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _memberEditEngine.AddPropertyAsync(filePath, containerName, propertyName, propertyType, accessibility, hasSetter, isInit, contextSnippet, lineBefore, lineAfter, cancellationToken);

    [Obsolete("Use SignatureEditEngine.AddRemoveParamsAsync")]
    public Task<DocumentEditResult> AddRemoveParamsAsync(FilePathWrapper filePath, string methodName, CancellationToken cancellationToken = default) => _signatureEditEngine.AddRemoveParamsAsync(filePath, methodName, cancellationToken);

    [Obsolete("Use MemberEditEngine.ReplaceMemberAsync")]
    public Task<DocumentEditResult> ReplaceMemberAsync(FilePathWrapper filePath, string memberName, string newSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containerName = null, CancellationToken cancellationToken = default) => _memberEditEngine.ReplaceMemberAsync(filePath, memberName, newSource, contextSnippet, lineBefore, lineAfter, containerName, cancellationToken);

    /// <summary>
    /// Member(replace) for a newMemberSource that holds several declarations: exactly one declaration with the target's name AND member
    /// kind replaces the target, and the others are added after it in source order, in one write (one <c>UpdatedText</c>, so one compile
    /// gate and one changeId). Zero or two-plus same-name same-kind declarations are rejected with the multi-declaration message of
    /// <see cref="MemberSnippetParser.DetectMultipleMemberDeclarations"/>. Each declaration keeps the silent-drop guard (a malformed declaration, a stray '}'
    /// or an incomplete member rejects the whole call, nothing is written). A source with zero or one declaration takes the
    /// <see cref="ReplaceMemberAsync"/> path unchanged, so its messages and outcomes are the same as before.
    /// The anchor (contextSnippet/lineBefore/lineAfter) only resolves the target in the file as it is now, so it cannot name an added member.
    /// </summary>
    [Obsolete("Use MemberEditEngine.ReplaceMemberWithAdditionsAsync")]
    public Task<DocumentEditResult> ReplaceMemberWithAdditionsAsync(FilePathWrapper filePath, string memberName, string newSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containerName = null, CancellationToken cancellationToken = default) => _memberEditEngine.ReplaceMemberWithAdditionsAsync(filePath, memberName, newSource, contextSnippet, lineBefore, lineAfter, containerName, cancellationToken);

    // TODO fold the AddMemberAsync wrapper into callers once TypedMember callers move to AddMembersAsync
    [Obsolete("Use MemberEditEngine.AddMemberAsync")]
    public Task<DocumentEditResult> AddMemberAsync(FilePathWrapper filePath, string containerName, string newMemberSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _memberEditEngine.AddMemberAsync(filePath, containerName, newMemberSource, contextSnippet, lineBefore, lineAfter, cancellationToken);

    /// <summary>Adds one or more member declarations in one write: all new members are inserted together and bound-checked once.</summary>
    [Obsolete("Use MemberEditEngine.AddMembersAsync")]
    public Task<DocumentEditResult> AddMembersAsync(FilePathWrapper filePath, string containerName, string newMemberSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _memberEditEngine.AddMembersAsync(filePath, containerName, newMemberSource, contextSnippet, lineBefore, lineAfter, cancellationToken);

    /// <summary>
    /// Adds a brand-new top-level type declaration (enum/class/record/struct/interface) to a file,
    /// for the case AddMemberAsync can't handle: there is no existing BaseTypeDeclarationSyntax to
    /// target because the type being added doesn't exist yet. It resolves to the file's namespace
    /// (NamespaceDeclarationSyntax or FileScopedNamespaceDeclarationSyntax) when namespaceName is
    /// null and exactly one namespace is present, or to the CompilationUnitSyntax itself for a file
    /// with no namespace (global namespace). If the file has multiple namespaces and namespaceName
    /// wasn't given, that's ambiguous and reported as such rather than guessed.
    /// </summary>
    [Obsolete("Use MemberEditEngine.AddTopLevelTypeAsync")]
    public Task<DocumentEditResult> AddTopLevelTypeAsync(FilePathWrapper filePath, string newTypeSource, string? namespaceName = null, CancellationToken cancellationToken = default) => _memberEditEngine.AddTopLevelTypeAsync(filePath, newTypeSource, namespaceName, cancellationToken);

    [Obsolete("Use MemberEditEngine.RemoveMemberAsync")]
    public Task<DocumentEditResult> RemoveMemberAsync(FilePathWrapper filePath, string memberName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containerName = null, Func<string, bool>? isToolActive = null, CancellationToken cancellationToken = default) => _memberEditEngine.RemoveMemberAsync(filePath, memberName, contextSnippet, lineBefore, lineAfter, containerName, isToolActive, cancellationToken);

    /// <summary>
    /// True when RemoveMemberAsync would route <paramref name="memberName"/> to StructuralRefinementEngine.SafeDeleteSymbolAsync:
    /// no class-level member candidate survives the same filtering RemoveMemberAsync applies, and at least one
    /// Class/Interface/Struct/Record/Enum declaration of that name does. The tool layer uses this to skip its member-oriented
    /// caller/implementation precheck, since the type route has its own usage check. Never throws; false when the file or name does not resolve.
    /// </summary>
    [Obsolete("Use MemberEditEngine.IsTypeRemovalTargetAsync")]
    public Task<bool> IsTypeRemovalTargetAsync(FilePathWrapper filePath, string memberName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containerName = null, CancellationToken cancellationToken = default) => _memberEditEngine.IsTypeRemovalTargetAsync(filePath, memberName, contextSnippet, lineBefore, lineAfter, containerName, cancellationToken);

    /// <summary>
    /// True when RemoveMemberAsync would remove a local function for <paramref name="memberName"/>: the same candidate
    /// filtering and local-function precedence, and the chosen node is a LocalFunctionStatementSyntax. The tool layer
    /// uses this to skip its name-based caller/implementation precheck and to opt the post-removal lookup into local
    /// functions. Never throws; false when the file or name does not resolve.
    /// </summary>
    [Obsolete("Use MemberEditEngine.IsLocalFunctionRemovalTargetAsync")]
    public Task<bool> IsLocalFunctionRemovalTargetAsync(FilePathWrapper filePath, string memberName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containerName = null, CancellationToken cancellationToken = default) => _memberEditEngine.IsLocalFunctionRemovalTargetAsync(filePath, memberName, contextSnippet, lineBefore, lineAfter, containerName, cancellationToken);

    /// <summary>
    /// Repeats the name lookup used by RemoveMemberAsync against the committed document after a
    /// removal. Returns false when the lookup finds no declaration (removed), true when a
    /// declaration still resolves (possibly an overload or another same-named member), or null
    /// when the check cannot run. Uses all candidate kinds so removed type declarations are seen. An ambiguous lookup (several same-named declarations) counts as still present.
    /// </summary>
    [Obsolete("Use MemberEditEngine.IsDeclarationStillPresentAsync")]
    public Task<bool?> IsDeclarationStillPresentAsync(FilePathWrapper filePath, string memberName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containerName = null, CancellationToken cancellationToken = default, bool includeLocalFunctions = false) => _memberEditEngine.IsDeclarationStillPresentAsync(filePath, memberName, contextSnippet, lineBefore, lineAfter, containerName, cancellationToken, includeLocalFunctions);

    /// <summary>
    /// Moves named members from a class into a target class atomically -> one combined change set,
    /// so it validates and writes as a single unit instead of the remove-then-add sequence that
    /// otherwise fails the write-path chokepoint's per-write compiler check (source ends up with
    /// dangling references before the add lands).
    ///
    /// memberNames: each entry is a bare name (a method, property, field variable or nested type) or, for ONE overload, a signature
    /// such as "Save(int)". A bare name matching several overloads is refused as ambiguous, and an entry matching nothing as not found,
    /// before anything is written; listing every overload's signature moves the whole group. See <see cref="MemberSelection"/> for the
    /// signature rule; the dry-run preview uses the same selection.
    ///
    /// Three destination modes, chosen automatically from targetClassName:
    ///  - Existing base type of the source class: reuses PullUpMember's modifier adjustment
    ///    (removes override, adds virtual) and skips call-site rewriting -> virtual dispatch means
    ///    existing call sites keep working unchanged. Instance OR static members are both fine here.
    ///  - Existing unrelated class: moves the declaration as-is and rewrites call sites solution-wide
    ///    (ClassA.Foo() -> ClassB.Foo()). STATIC MEMBERS ONLY -> an instance member has no such
    ///    unambiguous rewrite (a call site may use the same source-class variable for other members
    ///    that stay behind, so there's no single correct receiver substitution); those are rejected
    ///    up front with a ToolNotFoundException rather than attempting a partial/guessed rewrite.
    ///  - No existing class named targetClassName: synthesizes a new class (same behavior as the
    ///    former ExtractMembers as=class). STATIC MEMBERS ONLY, same reasoning as above.
    /// </summary>
    // Virtual only so a test can subclass the engine and alter the returned Changes after the real edits are
    // computed, to prove the MoveMember tool surfaces CollateralChangeRefused unmasked (the guard compares Changes
    // with the pre-image plus AppliedEdits, and both come from this method). Deliberate deviation: the other
    // engine methods are not virtual. Do not override it in production code.

    [Obsolete("Use MemberMoveEngine.MoveMemberAsync")]
    public virtual Task<MoveMemberResult> MoveMemberAsync(FilePathWrapper filePath, string className, string[] memberNames, string targetClassName, FilePathWrapper? targetFilePath = null, CancellationToken cancellationToken = default, bool autoResolveCallSites = true, Dictionary<string, string>? callSiteFixups = null, IReadOnlyDictionary<string, string>? fieldMap = null, MoveMemberOldMember oldMember = MoveMemberOldMember.remove, string? forwarderReceiver = null) => _memberMoveEngine.MoveMemberAsync(filePath, className, memberNames, targetClassName, targetFilePath, cancellationToken, autoResolveCallSites, callSiteFixups, fieldMap, oldMember, forwarderReceiver);

    /// <summary>
    /// Adds the structural half of an instance move to <paramref name = "editsByDocument"/> (which may already hold
    /// call-site receiver edits): the moved members are cut out of the source class and appended to the existing
    /// target class (same file or not), or - only when <paramref name = "createNewClassFile"/> is set and there is no
    /// existing target - written into a brand-new class file returned in NewFiles. Everything is a TextChange against
    /// the original text, so apply and preview share one definition of "what a move edits".
    /// Texts returns the original text of every document that has edits. MovedRegions lists one region per moved member
    /// written into an existing target (empty for a brand-new class file): the data MovePositionMap needs to map
    /// source positions into the trial text.
    /// </summary>
    [Obsolete("Use MemberMoveEngine.AddInstanceMoveStructuralEditsAsync")]
    public static Task<(Dictionary<DocumentId, SourceText> Texts, DocumentChangeSet NewFiles, List<MovedMemberRegion> MovedRegions)> AddInstanceMoveStructuralEditsAsync(Dictionary<DocumentId, List<TextChange>> editsByDocument, Document sourceDocument, CompilationUnitSyntax root, ClassDeclarationSyntax classNode, List<MemberDeclarationSyntax> membersToMove, string targetClassName, Document? targetDocument, ClassDeclarationSyntax? targetClassNode, bool createNewClassFile, IEolResolver eolResolver, CancellationToken cancellationToken,
        // Deliberate deviation from the token-last rule: an existing test caller passes the token positionally, so the keep-mode parameters were appended after it instead of before.
        ISet<MemberDeclarationSyntax>? keptMembers = null, Func<MemberDeclarationSyntax, string>? forwarderText = null) => MemberMoveEngine.AddInstanceMoveStructuralEditsAsync(editsByDocument, sourceDocument, root, classNode, membersToMove, targetClassName, targetDocument, targetClassNode, createNewClassFile, eolResolver, cancellationToken, keptMembers, forwarderText);

    /// <summary>
    /// Converts a method with no parameters to a property.
    /// </summary>
    [Obsolete("Use MemberEditEngine.ConvertMethodToPropertyAsync")]
    public Task<DocumentEditResult> ConvertMethodToPropertyAsync(FilePathWrapper filePath, string methodName, CancellationToken cancellationToken = default) => _memberEditEngine.ConvertMethodToPropertyAsync(filePath, methodName, cancellationToken);

    /// <summary>
    /// Makes a method static if it doesn't access any instance members.
    /// </summary>
    [Obsolete("Use StaticConversionEngine.MakeMethodStaticAsync")]
    public Task<DocumentEditResult> MakeMethodStaticAsync(FilePathWrapper filePath, string methodName, CancellationToken cancellationToken = default) => _staticConversionEngine.MakeMethodStaticAsync(filePath, methodName, cancellationToken);

    /// <summary>
    /// Reporting-only preview for moving instance member(s) to a destination that is not an existing
    /// base type (the one case MoveMemberAsync itself still rejects outright). Does not write anything
    /// and does not lift MoveMemberAsync's static-only guard -> see
    /// docs/current/plans/closed/plan_scoped_operation_ledger.md sections 1, 5, 6.
    ///
    /// For each call site of the member(s) being moved: builds an in-memory trial change set with the
    /// member relocated but that call site NOT rewritten, maps each reference's position into that trial text
    /// (MovePositionMap, built from the engine's own edits and validated line by line) and binds it there
    /// (MoveBindCheck), so the compiler's own binder decides whether the site still resolves (rather than a
    /// hand-rolled prediction or a diagnostic line match). Sites that no longer bind are classified by scanning for
    /// in-scope fields/properties/parameters of the destination type via SemanticModel.LookupSymbols (which already
    /// respects C# shadowing). A site whose position cannot be mapped, or that binds to something unexpected, is
    /// reported Ambiguous with a note and never silently Valid.
    ///
    /// A call that bound to a moved METHOD before the move and binds to a same-named method that stays behind in the trial text
    /// (a wider, nullable, base-typed, params or optional-parameter overload, an inherited or extension method) still compiles but
    /// would run a different method. It is classified like a call that no longer binds (receiver candidates), and each such site is
    /// recorded in <paramref name="silentFallbacks"/> (file, line) -> the method it would bind to, so the caller can refuse the move
    /// when the site cannot be rewritten.
    /// </summary>
    [Obsolete("Use MemberMoveEngine.PreviewInstanceMoveCallSitesAsync")]
    public Task<List<PreviewCallSite>> PreviewInstanceMoveCallSitesAsync(FilePathWrapper filePath, string className, string[] memberNames, string targetClassName, FilePathWrapper? targetFilePath = null, CancellationToken cancellationToken = default, Dictionary<(string FilePath, int Line), string>? silentFallbacks = null) => _memberMoveEngine.PreviewInstanceMoveCallSitesAsync(filePath, className, memberNames, targetClassName, targetFilePath, cancellationToken, silentFallbacks);

    private const string CallerFixupAnnotationKind = "RoslynSentinel.MoveMember.CallerFixup";
    private readonly StaticConversionEngine _staticConversionEngine;
    private readonly DeclarationModifierEngine _declarationModifierEngine;
    private readonly SignatureEditEngine _signatureEditEngine;
    private readonly MemberEditEngine _memberEditEngine;
    private readonly MemberMoveEngine _memberMoveEngine;

    [Obsolete("Use DeclarationModifierEngine.AddBaseTypeAsync")]
    public Task<DocumentEditResult> AddBaseTypeAsync(FilePathWrapper filePath, string typeName, string baseTypeName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _declarationModifierEngine.AddBaseTypeAsync(filePath, typeName, baseTypeName, contextSnippet, lineBefore, lineAfter, cancellationToken);

    [Obsolete("Use DeclarationModifierEngine.RemoveBaseTypeAsync")]
    public Task<DocumentEditResult> RemoveBaseTypeAsync(FilePathWrapper filePath, string typeName, string baseTypeName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default) => _declarationModifierEngine.RemoveBaseTypeAsync(filePath, typeName, baseTypeName, contextSnippet, lineBefore, lineAfter, cancellationToken);

    /// <summary>
    /// Batch form of <see cref="AddBaseTypeAsync"/>/<see cref="RemoveBaseTypeAsync"/>: same execution
    /// model as <see cref="ApplyModifierBatchAsync"/>. Resolve every edit's type target via <see cref="SyntaxTargetResolver"/>
    /// against ONE original root, reject same-node collisions, then apply all edits as text spans
    /// against the original text via <see cref="AttributeTextEditBuilder.TryApply"/> (so a nested type and its containing
    /// type compose); overlapping spans are rejected with a message naming both edits. AppliedEditIndexes lists the edits applied.
    /// </summary>
    [Obsolete("Use DeclarationModifierEngine.ApplyBaseTypeBatchAsync")]
    public Task<DocumentEditResult> ApplyBaseTypeBatchAsync(FilePathWrapper filePath, IReadOnlyList<(int Index, string TypeName, string BaseTypeName, AddRemoveAction Action, string? ContextSnippet, string? LineBefore, string? LineAfter)> edits, CancellationToken cancellationToken = default) => _declarationModifierEngine.ApplyBaseTypeBatchAsync(filePath, edits, cancellationToken);
}

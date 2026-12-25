using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Engines.Core.NotFound;

namespace RoslynSentinel.Engines.Core.NotFound;

/// <summary>
/// The not-found errors of <c>MemberRefactoringEngine</c> in one place (plan_not_found_error_orientation, Step 5c). A call site hands
/// over what it has in hand (the wanted name, the syntax root or scope node, the file path) and gets back the
/// <see cref="NotFoundException"/> to throw (or, for a site that returns a result message or a <see cref="BatchEditFailure"/>,
/// the message text). The text states facts and offers prefilled options only: ranked "Did you mean 'X'? Retry with param: 'X'."
/// hints, or the no-similar-name fact plus a prefilled GetFileOutline(filePath) call. Ranking is <see cref="NameCandidates.Rank{T}"/>
/// (through <see cref="DeclarationNotFound"/> for a file-wide lookup); nothing here ranks names itself. Each exception keeps the
/// missing-target kind and name the engine always passed, so the error code and catch blocks are unchanged.
/// A call site is one line: <c>throw MemberRefactoringNotFound.Method(methodName, root, filePath);</c>
/// </summary>
public static class MemberRefactoringNotFound
{
    private const int MaxListed = 15;

    // ---- Collectors: the declared names a site passes as the candidate pool (all syntax only, null-tolerant, distinct) ----

    /// <summary>Names of the class, struct, interface, record and enum declarations under <paramref name="root"/>.</summary>
    public static IReadOnlyList<string> TypeNames(SyntaxNode? root)
        => Distinct(root?.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Select(t => t.Identifier.Text));

    /// <summary>Names of the class declarations under <paramref name="root"/>.</summary>
    public static IReadOnlyList<string> ClassNames(SyntaxNode? root)
        => Distinct(root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(c => c.Identifier.Text));

    /// <summary>Names of the enum declarations under <paramref name="root"/>.</summary>
    public static IReadOnlyList<string> EnumNames(SyntaxNode? root)
        => Distinct(root?.DescendantNodes().OfType<EnumDeclarationSyntax>().Select(e => e.Identifier.Text));

    /// <summary>Names of the methods declared under <paramref name="scope"/> (a compilation unit, or one type).</summary>
    public static IReadOnlyList<string> MethodNames(SyntaxNode? scope)
        => Distinct(scope?.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text));

    /// <summary>Names of every member, enum member and type declared under <paramref name="scope"/>: the pool for a "target" that may be any declaration.</summary>
    public static IReadOnlyList<string> MemberNames(SyntaxNode? scope)
        => Distinct(scope?.DescendantNodes()
            .Select(n => n is EnumMemberDeclarationSyntax em ? em.Identifier.Text : n is MemberDeclarationSyntax md ? SyntaxTargetResolver.GetMemberName(md) : null)
            .OfType<string>());

    /// <summary>Names of the namespaces declared under <paramref name="root"/>.</summary>
    public static IReadOnlyList<string> NamespaceNames(SyntaxNode? root)
        => Distinct(root?.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().Select(n => n.Name.ToString()));

    /// <summary>Names of the members of <paramref name="enumDecl"/>.</summary>
    public static IReadOnlyList<string> EnumMemberNames(EnumDeclarationSyntax? enumDecl)
        => Distinct(enumDecl?.Members.Select(m => m.Identifier.Text));

    /// <summary>Parameter names across every constructor of <paramref name="classDecl"/>.</summary>
    public static IReadOnlyList<string> ConstructorParameterNames(ClassDeclarationSyntax? classDecl)
        => Distinct(classDecl?.Members.OfType<ConstructorDeclarationSyntax>().SelectMany(c => c.ParameterList.Parameters).Select(p => p.Identifier.Text));

    /// <summary>Attribute names (last name segment) on <paramref name="target"/>, a member or type declaration.</summary>
    public static IReadOnlyList<string> AttributeNames(SyntaxNode? target)
        => Distinct((target as MemberDeclarationSyntax)?.AttributeLists.SelectMany(l => l.Attributes).Select(a => AttributeTextEditBuilder.GetAttributeName(a)));

    /// <summary>Base types and interfaces named in the base list of <paramref name="container"/> (empty without a base list).</summary>
    public static IReadOnlyList<string> BaseTypeNames(BaseTypeDeclarationSyntax? container)
        => Distinct(container?.BaseList?.Types.Select(t => t.Type.ToString()));

    /// <summary>Modifier keywords on <paramref name="target"/>.</summary>
    public static IReadOnlyList<string> ModifierNames(MemberDeclarationSyntax? target)
        => Distinct(target?.Modifiers.Select(m => m.Text));

    /// <summary>1-based start lines of <paramref name="nodes"/> in <paramref name="text"/>.</summary>
    public static IReadOnlyList<int> StartLines(SourceText text, IEnumerable<SyntaxNode> nodes)
        => nodes.Select(n => text.Lines.GetLineFromPosition(n.SpanStart).LineNumber + 1).Distinct().ToList();

    // ---- Exception factories: file-wide declaration lookups ----

    /// <summary>
    /// General form: a declaration of kind <paramref name="kindLabel"/> named <paramref name="wanted"/> is not among
    /// <paramref name="declaredNames"/> of the file. <paramref name="paramName"/> is the tool parameter a retry sets.
    /// </summary>
    public static NotFoundException Declaration(string kindLabel, string wanted, string paramName, IEnumerable<string> declaredNames, string filePath, string? missingTargetKind = null)
    {
        var detail = DeclarationDetail(kindLabel, wanted, paramName, declaredNames, filePath);
        return new NotFoundException(detail.Message, missingTargetKind ?? kindLabel, wanted) { Facts = detail.Facts };
    }

    /// <summary>
    /// Class lookup miss (kind "class"): ConstructorParameter class lookups, GetConstructorParameters, MoveMember and
    /// PreviewInstanceMoveCallSites class lookups, the base-class lookup. States when the name is declared in the file as a struct,
    /// interface, enum or record instead.
    /// </summary>
    public static NotFoundException Class(string className, SyntaxNode? root, string filePath, string paramName = "className")
    {
        var detail = DeclarationDetail("class", className, paramName, ClassNames(root), filePath);
        var message = detail.Message;
        var otherKind = OtherKindFact(root, className, filePath, n => n is ClassDeclarationSyntax, "a class");
        return new NotFoundException(otherKind is null ? message : message + " " + otherKind, MissingTargetKinds.Class, className) { Facts = detail.Facts };
    }

    /// <summary>Enum lookup miss (kind "enum"): ModifyEnum. States when the name is declared as another kind of type.</summary>
    public static NotFoundException Enum(string enumName, SyntaxNode? root, string filePath, string paramName = "enumName")
    {
        var detail = DeclarationDetail("enum", enumName, paramName, EnumNames(root), filePath);
        var message = detail.Message;
        var otherKind = OtherKindFact(root, enumName, filePath, n => n is EnumDeclarationSyntax, "an enum");
        return new NotFoundException(otherKind is null ? message : message + " " + otherKind, MissingTargetKinds.Enum, enumName) { Facts = detail.Facts };
    }

    /// <summary>Method lookup miss (kind "method"): MethodSignature add/remove/view, AddRemoveParams, ConvertMethodToProperty, MakeMethodStatic.</summary>
    public static NotFoundException Method(string methodName, SyntaxNode? root, string filePath, string paramName = "methodName")
        => Declaration(MissingTargetKinds.Method, methodName, paramName, MethodNames(root), filePath);

    /// <summary>Type lookup miss (kind "type"): AddBaseType, RemoveBaseType, and SortMembers' container (pass <c>paramName: "containerName"</c>).</summary>
    public static NotFoundException Type(string typeName, SyntaxNode? root, string filePath, string paramName = "typeName")
        => Declaration(MissingTargetKinds.Type, typeName, paramName, TypeNames(root), filePath);

    /// <summary>
    /// Member-or-type target miss (kind "member"): ChangeAccessibility, AddModifier, RemoveModifier, AddAttribute, ReplaceAttribute,
    /// RemoveAttribute (the six identical former "Cannot edit: target ..." sites).
    /// </summary>
    public static NotFoundException Target(string targetName, SyntaxNode? root, string filePath, string paramName = "targetName")
        => Declaration(MissingTargetKinds.Declaration, targetName, paramName, MemberNames(root), filePath, MissingTargetKinds.Member);

    /// <summary>Namespace miss (kind "namespace"): AddTopLevelType. Also lists the namespaces the file declares.</summary>
    public static NotFoundException Namespace(string namespaceName, SyntaxNode? root, string filePath, string paramName = "namespaceName")
    {
        var names = NamespaceNames(root);
        var detail = DeclarationDetail("namespace", namespaceName, paramName, names, filePath);
        var message = detail.Message;
        if (names.Count > 0)
        {
            message += $" Namespaces declared in '{filePath}': {JoinNames(names)}.";
        }

        return new NotFoundException(message, MissingTargetKinds.Namespace, namespaceName) { Facts = detail.Facts };
    }

    // ---- Exception factories: lookups inside one declaration ----

    /// <summary>Enum member miss (kind "enum member"): RemoveEnumMember, ReplaceEnumMember. Lists the members of the named enum.</summary>
    public static NotFoundException EnumMember(string memberName, string enumName, EnumDeclarationSyntax? enumDecl, string filePath, string paramName = "memberName")
        => ScopedMiss(ScopedMessage("enum member", memberName, paramName, EnumMemberNames(enumDecl), $"enum '{enumName}'", filePath), MissingTargetKinds.EnumMember, memberName);

    /// <summary>Enum member miss from a caller that holds the enum's member names rather than its syntax (RemoveEnumMember, ReplaceEnumMember read them through GetContainerMembersAsync).</summary>
    public static NotFoundException EnumMember(string memberName, string enumName, IEnumerable<string> enumMemberNames, string filePath, string paramName = "memberName")
        => ScopedMiss(ScopedMessage("enum member", memberName, paramName, enumMemberNames, $"enum '{enumName}'", filePath), MissingTargetKinds.EnumMember, memberName);

    /// <summary>Constructor parameter miss (kind "parameter"): ConstructorParameter remove. Lists the parameters of the class's constructors.</summary>
    public static NotFoundException ConstructorParameter(string paramName, string className, ClassDeclarationSyntax? classDecl, string filePath, string retryParamName = "paramName")
        => ScopedMiss(ScopedMessage("constructor parameter", paramName, retryParamName, ConstructorParameterNames(classDecl), $"the constructors of '{className}'", filePath), MissingTargetKinds.Parameter, paramName);

    /// <summary>
    /// The contextSnippet matched outside every constructor that declares <paramref name="paramName"/> (kind "parameter"): states the
    /// start lines of those constructors and reports the first one as a read target.
    /// </summary>
    public static NotFoundException SnippetOutsideConstructors(string paramName, string className, IReadOnlyList<int> constructorStartLines, string filePath)
    {
        var message = $"contextSnippet is not inside any constructor of '{className}' that declares parameter '{paramName}'.";
        if (constructorStartLines.Count == 0)
        {
            return new NotFoundException(message, MissingTargetKinds.Parameter, paramName);
        }

        message += $" Constructors declaring '{paramName}' start at line {string.Join(", ", constructorStartLines)}.";
        return new NotFoundException(message, MissingTargetKinds.Parameter, paramName) { Facts = [new ReadTargetHint(filePath, StartLine: constructorStartLines.Min())] };
    }

    /// <summary>
    /// Attribute miss on a located target (kind "attribute"): ReplaceAttribute (pass <c>paramName: "oldAttributeName"</c>) and
    /// RemoveAttribute. Lists the attributes the target carries.
    /// </summary>
    public static NotFoundException Attribute(string attributeName, string targetName, SyntaxNode? target, string filePath, string paramName = "attributeName")
        => ScopedMiss(ScopedMessage("attribute", attributeName, paramName, AttributeNames(target), $"'{targetName}'", filePath), MissingTargetKinds.Attribute, attributeName);

    // ---- Exception factories: documents and syntax that are present in the solution but unusable ----

    /// <summary>
    /// A document of the solution that gave no <paramref name="what"/> (for example "syntax root", "semantic model"): MoveMember,
    /// PreviewInstanceMoveCallSites and MoveMembersToBaseType sites. Reports the file as a read target.
    /// </summary>
    public static NotFoundException Unavailable(string what, string filePath)
        => new($"The {what} of '{filePath}' is not available: the file is a document of the loaded solution but did not produce one.", MissingTargetKinds.Document, filePath)
        {
            Facts = [new ReadTargetHint(filePath)],
        };

    /// <summary>
    /// A lookup that failed on server state rather than on a name the caller typed (for example a base class that lives in an external
    /// assembly): <paramref name="fact"/> is the stated cause; a known <paramref name="filePath"/> adds the file-outline fact.
    /// </summary>
    public static NotFoundException Unresolved(string missingTargetKind, string name, string fact, string? filePath = null)
        => new(fact, missingTargetKind, name)
        {
            Facts = string.IsNullOrEmpty(filePath) ? [] : [new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, filePath)],
        };

    /// <summary>The text of a file-wide declaration miss (see <see cref="Declaration"/>) with the facts it was built from.</summary>
    /// <param name="kindLabel">The kind of declaration looked up, for example "method".</param>
    /// <param name="wanted">The name the caller asked for.</param>
    /// <param name="paramName">The parameter a retry should set.</param>
    /// <param name="declaredNames">The names declared in the file.</param>
    /// <param name="filePath">The file the lookup searched.</param>
    /// <returns>The message and its facts.</returns>
    public static DeclarationNotFoundText DeclarationDetail(string kindLabel, string wanted, string paramName, IEnumerable<string> declaredNames, string filePath)
    {
        var names = Distinct(declaredNames);
        var text = names.Count == 0
            ? DeclarationNotFound.DescribeNoneDeclared(kindLabel, filePath)
            : DeclarationNotFound.Describe(kindLabel, paramName, wanted, names, filePath);
        return new DeclarationNotFoundText($"{Capitalize(kindLabel)} '{wanted}' was not found in '{filePath}'. {text.Message}", text.Facts);
    }

    /// <summary>
    /// The item index and name, then the declaration miss for a <see cref="BatchEditFailure"/> target that did not resolve.
    /// Each near name gets its own retry sentence (batchEdits[index].paramName), because a batch item cannot be expressed as a
    /// <see cref="RetryTargetHint"/>; those hints are therefore not reported as facts. Other facts (for example the no-similar-name one) are kept.
    /// </summary>
    /// <param name="index">The batch item index.</param>
    /// <param name="wanted">The name the caller asked for.</param>
    /// <param name="kindLabel">The kind of declaration looked up, for example "declaration".</param>
    /// <param name="paramName">The bare retry parameter name, rendered as batchEdits[index].paramName.</param>
    /// <param name="declaredNames">The names declared in the file.</param>
    /// <param name="filePath">The file the lookup searched.</param>
    /// <returns>The message and its facts.</returns>
    public static DeclarationNotFoundText BatchDetail(int index, string wanted, string kindLabel, string paramName, IEnumerable<string> declaredNames, string filePath)
    {
        var detail = DeclarationDetail(kindLabel, wanted, paramName, declaredNames, filePath);
        var message = $"batchEdits[{index}] ({wanted}): " + detail.Message;
        foreach (var hint in detail.Facts.OfType<RetryTargetHint>())
        {
            message += $" Retry with batchEdits[{index}].{paramName}: '{hint.CorrectedValue}'.";
        }

        var facts = detail.Facts.Where(fact => fact is not RetryTargetHint).ToList();
        return new DeclarationNotFoundText(message, facts);
    }

    /// <summary>
    /// Result message for RemoveModifier when the target does not carry <paramref name="modifier"/>: the modifiers it does carry and the
    /// near names, with one <see cref="RetryInputsHint"/> fact per near name that is a <see cref="NonAccessibilityModifier"/> (an
    /// accessibility keyword is not a value the parameter takes). Not a throw: the edit outcome stays AlreadyInTargetState.
    /// </summary>
    public static DeclarationNotFoundText ModifierMessage(string modifier, string targetName, MemberDeclarationSyntax? target, string paramName = "modifier")
        => NoEffectMessage("modifier", modifier, paramName, ModifierNames(target), $"'{targetName}'", name => System.Enum.IsDefined(typeof(RoslynSentinel.Common.NonAccessibilityModifier), name));

    /// <summary>
    /// Result message for RemoveBaseType when the type's base list does not name <paramref name="baseTypeName"/>: the base types it does
    /// name (or that it has none) and the near names, with one <see cref="RetryInputsHint"/> fact per near name. Not a throw: the edit
    /// outcome stays AlreadyInTargetState.
    /// </summary>
    public static DeclarationNotFoundText BaseTypeMessage(string baseTypeName, string typeName, BaseTypeDeclarationSyntax? container, string paramName = "baseTypeName")
        => NoEffectMessage("base type", baseTypeName, paramName, BaseTypeNames(container), $"the base list of '{typeName}'", _ => true);

    // A removal that found nothing to remove: the retry is the same call with the one input changed, so it is a RetryInputsHint.
    private static DeclarationNotFoundText NoEffectMessage(string kindLabel, string wanted, string paramName, IEnumerable<string> declaredNames, string scope, Func<string, bool> isAcceptedValue)
    {
        var miss = ScopedMessage(kindLabel, wanted, paramName, declaredNames, scope, null, retrySentence: false);
        var retries = miss.Facts.OfType<RetryTargetHint>()
            .Select(hint => hint.CorrectedValue!)
            .Where(name => name != wanted && isAcceptedValue(name))
            .Select(name => (RoslynSentinel.Common.EngineHints.IEngineHint)new RoslynSentinel.Common.EngineHints.RetryInputsHint(new Dictionary<string, string> { [paramName] = name }, []))
            .ToList();
        return new DeclarationNotFoundText(miss.Message, retries);
    }

    // ---- Rendering ----

    private static NotFoundException ScopedMiss(DeclarationNotFoundText miss, string missingTargetKind, string name)
        => new(miss.Message, missingTargetKind, name) { Facts = miss.Facts };

    // A lookup inside one named declaration: candidates (retry prefilled) or the no-similar-name fact, and what the scope declares.
    // retrySentence false: the text only names the near names; the caller reports the retry as facts alone.
    // TODO: the enum member, constructor parameter and attribute misses still repeat their RetryTargetHint as a "Retry with" sentence.
    private static DeclarationNotFoundText ScopedMessage(string kindLabel, string wanted, string paramName, IEnumerable<string> declaredNames, string scope, string? filePath, bool retrySentence = true)
    {
        var names = Distinct(declaredNames);
        var candidates = NameCandidates.Rank(wanted, names, name => name);
        var parts = new List<string> { $"{Capitalize(kindLabel)} '{wanted}' was not found in {scope}." };
        if (candidates.Count > 0)
        {
            parts.AddRange(candidates.Select(candidate => retrySentence
                ? $"Did you mean '{candidate.Item}'? Retry with {paramName}: '{candidate.Item}'."
                : $"Did you mean '{candidate.Item}'?"));
        }
        else if (names.Count == 0)
        {
            parts.Add($"No {kindLabel}s are declared in {scope}.");
        }
        else
        {
            parts.Add($"No {kindLabel} in {scope} has a similar name to '{wanted}'.");
        }

        if (names.Count > 0)
        {
            parts.Add($"Declared in {scope}: {JoinNames(names)}.");
            if (candidates.Count == 0)
            {
                parts.Add(SpeculativeAdvice.Resolve($"'{wanted}' is not among them, so it does not exist in {scope}."));
            }
        }

        var message = string.Join(" ", parts);
        if (candidates.Count > 0)
        {
            var retryFacts = candidates
                .Select(candidate => (RoslynSentinel.Common.EngineHints.IEngineHint)new RetryTargetHint(new RoslynSentinel.Common.Resolution.CandidateSelection { Name = candidate.Item }, FailedValue: wanted, CorrectedValue: candidate.Item))
                .ToList();
            return new DeclarationNotFoundText(message, retryFacts);
        }

        return !string.IsNullOrEmpty(filePath)
            ? new DeclarationNotFoundText(message, [new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, filePath)])
            : new DeclarationNotFoundText(message, []);
    }

    // The file declares a type of this name, but of another kind than the lookup wanted (a kind mistake, not a name mistake).
    private static string? OtherKindFact(SyntaxNode? root, string wanted, string filePath, Func<BaseTypeDeclarationSyntax, bool> isExpectedKind, string expectedKindWithArticle)
    {
        // Every same-named declaration of another kind is described (nested types in different containers can share a name),
        // so no first match is picked among several.
        var actualKinds = root?.DescendantNodes().OfType<BaseTypeDeclarationSyntax>()
            .Where(t => t.Identifier.Text == wanted && !isExpectedKind(t))
            .Select(other => other switch
            {
                ClassDeclarationSyntax => "a class",
                StructDeclarationSyntax => "a struct",
                InterfaceDeclarationSyntax => "an interface",
                EnumDeclarationSyntax => "an enum",
                RecordDeclarationSyntax => "a record",
                _ => "another kind of type",
            })
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (actualKinds is null || actualKinds.Count == 0)
        {
            return null;
        }

        return $"'{wanted}' is declared in '{filePath}' as {string.Join(" and ", actualKinds)}, not as {expectedKindWithArticle}.";
    }

    private static string JoinNames(IReadOnlyList<string> names)
        => string.Join(", ", names.Take(MaxListed)) + (names.Count > MaxListed ? $" (+{names.Count - MaxListed} more)" : string.Empty);

    private static string Capitalize(string text) => string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static IReadOnlyList<string> Distinct(IEnumerable<string>? names)
        => names?.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.Ordinal).ToList() ?? new List<string>();

    /// <summary>
    /// Not-found message for an addMember insert anchor (insertAfterMemberName / insertBeforeMemberName): names the anchor
    /// and the container, states what was searched and lists the usable anchors; the fact carries the file to outline.
    /// An anchor is always a literal member name; a value such as "after:Foo" is looked up as that exact name.
    /// </summary>
    public static NotFoundText BuildInsertAnchorNotFoundMessage(string filePath, string anchorParam, string anchorName, string containerKind, string containerName, IReadOnlyList<string> anchorNames, int unnamedMemberCount, IReadOnlyCollection<string>? newMemberNames = null)
    {
        const int listCap = 25;
        var ranked = NameCandidates.Rank(anchorName, anchorNames, n => n);
        var candidateNames = ranked.Select(r => r.Item).Distinct().ToList();
        var orderedNames = candidateNames.Concat(anchorNames.Where(n => !candidateNames.Contains(n))).ToList();
        var listed = orderedNames.Count == 0
            ? "none"
            : string.Join(", ", orderedNames.Take(listCap)) + (orderedNames.Count > listCap ? $" (+{orderedNames.Count - listCap} more)" : string.Empty);
        var similarNote = candidateNames.Count > 0
            ? string.Concat(candidateNames.Select(c => $"Did you mean '{c}'? Retry with {anchorParam}: '{c}'. "))
            : $"No member of {containerKind} '{containerName}' has a similar name to '{anchorName}'. ";
        var notFoundNote = candidateNames.Count == 0
            ? " " + SpeculativeAdvice.Resolve($"'{anchorName}' is not among those members, so it does not exist in '{containerName}'.")
            : string.Empty;
        var unnamedNote = unnamedMemberCount > 0
            ? $" {unnamedMemberCount} member(s) have no matchable name (operators, indexers, events, delegates) and cannot be an anchor."
            : string.Empty;
        var clashNote = newMemberNames is not null && newMemberNames.Contains(anchorName, StringComparer.Ordinal)
            ? $" '{anchorName}' is declared in newMemberSource; an anchor must name a member already in the container."
            : string.Empty;
        var message = $"Cannot edit: member '{anchorName}' ({anchorParam}) not found in {containerKind} '{containerName}'. "
            + $"Searched: the direct members of that {containerKind} by exact name ('{anchorName}' is taken as a literal member name, not a prefixed value such as 'after:Name'). "
            + $"Anchors available: {listed}.{unnamedNote} "
            + similarNote
            + $"Next: retry with one of them as {anchorParam}, or omit both anchors to append.{notFoundNote}{clashNote}";
        return new NotFoundText(message, [new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, filePath)], null);
    }
}

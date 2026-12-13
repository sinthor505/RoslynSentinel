using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// Plans the <c>replaceInvocation</c> operation of SemanticFindReplace: rewrites every call of one static method into a
/// call of another static method with a matching parameter list, keeping the argument list text untouched.
/// </summary>
/// <remarks>
/// A signature that differs (parameter count, type, ref kind, params, optional default, caller-info attribute, generic
/// arity or constraints, incompatible return type) refuses the whole operation, because no site could be rewritten safely.
/// Only the callee expression is replaced (for a call in extension syntax whose source and target are both extension methods,
/// only the called name, so the receiver stays untouched), so nested calls never produce overlapping edits. Each rewritten call is
/// speculatively bound at its site and must resolve to the target; every other use of the source method (method group,
/// nameof, extension syntax with a target that is not an extension method, mismatched named arguments, calls inside the target's
/// own type) is reported as skipped.
/// </remarks>
public static class InvocationReplacer
{
    /// <summary>Plans the rewrite. Rewritten sites have Role Invocation; skipped sites have Role Unsupported and an UnsupportedReason.</summary>
    /// <param name="methodHint">The caller's sentence saying what id to pass, appended to refusals about <paramref name="symbolId"/> or <paramref name="factoryId"/>.</param>
    /// <param name="retryCall">The caller's own call for a (symbol id, factory id) pair, offered when an id resolves to nothing.</param>
    /// <returns>Sites, a per-file full new text dictionary (empty when nothing can be rewritten) and an error for a refused operation.</returns>
    public static async Task<SemanticReplaceOutcome> PlanAsync(Solution solution, string symbolId, string factoryId, string? projectFilter, string methodHint, Func<string, string, string> retryCall, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(symbolId))
        {
            return Fail(ToolErrorCode.InvalidArgument, $"symbol cannot be empty. {methodHint}");
        }

        if (string.IsNullOrWhiteSpace(factoryId))
        {
            return Fail(ToolErrorCode.InvalidArgument, $"factory cannot be empty for operation replaceInvocation. {methodHint}");
        }

        var filter = ConstructionReplacer.ParseProjectFilter(projectFilter);
        var unknownFilter = ConstructionReplacer.UnknownProjectFilterMessage(solution, filter);
        if (unknownFilter is not null)
        {
            return Fail(ToolErrorCode.InvalidArgument, unknownFilter);
        }

        // Several declarations of one id (two projects declaring the same name) throw ToolAmbiguousMatchException unless projectFilter selects one.
        string? ProjectRetry(string name) => ToolCallHint.Call("SemanticFindReplace", ("operation", "replaceInvocation"), ("symbol", symbolId), ("factory", factoryId), ("mode", "preview"), ("projectFilter", name));
        var sourceDecl = await ConstructionReplacer.ResolveDeclarationAsync(solution, symbolId, filter, ProjectRetry, ct);
        if (sourceDecl is null)
        {
            return Fail(ToolErrorCode.NotFound, await UnresolvedAsync(solution, "symbol", symbolId, retryId => retryCall(retryId, factoryId), ct));
        }

        var targetDecl = await ConstructionReplacer.ResolveDeclarationAsync(solution, factoryId, filter, ProjectRetry, ct);
        if (targetDecl is null)
        {
            return Fail(ToolErrorCode.NotFound, await UnresolvedAsync(solution, "factory", factoryId, retryId => retryCall(symbolId, retryId), ct));
        }

        var sourceSymbol = sourceDecl.Symbol;
        var targetSymbol = targetDecl.Symbol;

        if (sourceSymbol is not IMethodSymbol { MethodKind: MethodKind.Ordinary } source)
        {
            return Fail(ToolErrorCode.InvalidArgument, $"symbol: '{symbolId}' resolves to a {ConstructionReplacer.DescribeKind(sourceSymbol)}, not a method. {methodHint}");
        }

        if (targetSymbol is not IMethodSymbol { MethodKind: MethodKind.Ordinary } target)
        {
            return Fail(ToolErrorCode.InvalidArgument, $"factory: '{factoryId}' resolves to a {ConstructionReplacer.DescribeKind(targetSymbol)}, not a method. {methodHint}");
        }

        var sourceId = source.OriginalDefinition.GetDocumentationCommentId();
        var targetId = target.OriginalDefinition.GetDocumentationCommentId();
        if (sourceId is null || targetId is null)
        {
            return Fail(ToolErrorCode.InvalidArgument, $"symbol and factory must both have a documentation comment id. {methodHint}");
        }

        if (sourceId == targetId)
        {
            return Fail(ToolErrorCode.InvalidArgument, $"symbol and factory both name '{source.ToDisplayString()}', so there is nothing to replace.");
        }

        foreach (var (parameter, method) in new[] { ("symbol", source), ("factory", target) })
        {
            if (!method.IsStatic || ConstructionReplacer.IsGenericContainer(method.ContainingType))
            {
                return Fail(ToolErrorCode.TargetIneligible, $"{parameter}: '{method.ToDisplayString()}' must be a static method on a non-generic type. {methodHint}");
            }
        }

        // TODO: which difference refused the request (and why a site was skipped) is message text only; no typed reason field.
        var difference = DescribeSignatureDifference(source, target)
            ?? await DescribeReturnDifferenceAsync(solution, sourceDecl, targetDecl, sourceId, targetId, source, target, ct);
        if (difference is not null)
        {
            return Fail(ToolErrorCode.TargetIneligible,
                $"factory: '{target.ToDisplayString()}' does not match '{source.ToDisplayString()}': {difference}, so no call site was rewritten. Pass a static method whose parameter list matches.");
        }

        // TODO: XML doc crefs to the source are not listed, and recursion through a helper outside the target's type is not detected.
        var targetTypeIds = new HashSet<string>(StringComparer.Ordinal);
        for (var container = target.ContainingType; container is not null; container = container.ContainingType)
        {
            var id = container.OriginalDefinition.GetDocumentationCommentId();
            if (id is not null)
            {
                targetTypeIds.Add(id);
            }
        }

        var sites = new List<SemanticReplaceSite>();
        var editsByFile = new Dictionary<string, List<(TextSpan Span, string NewText)>>(StringComparer.Ordinal);
        var textByFile = new Dictionary<string, SourceText>(StringComparer.Ordinal);
        var seen = new HashSet<(string Path, int Start)>();

        foreach (var project in solution.Projects)
        {
            ct.ThrowIfCancellationRequested();
            if (filter is not null && !filter.Contains(project.Name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var compilation = await project.GetCompilationAsync(ct);
            if (compilation is null || !sourceDecl.SeenFromProjects.Contains(project.Name, StringComparer.Ordinal))
            {
                // The project does not see the chosen declaration of the source method, so it cannot call it.
                continue;
            }

            var targetHere = targetDecl.SeenFromProjects.Contains(project.Name, StringComparer.Ordinal)
                ? ConstructionReplacer.SymbolOf(targetDecl, targetId, compilation) as IMethodSymbol
                : null;

            foreach (var document in project.Documents)
            {
                if (document.FilePath is null)
                {
                    continue;
                }

                var root = await document.GetSyntaxRootAsync(ct);
                if (root is null)
                {
                    continue;
                }

                var names = root.DescendantNodes().OfType<SimpleNameSyntax>()
                    .Where(n => n.Identifier.ValueText == source.Name)
                    .ToList();
                if (names.Count == 0)
                {
                    continue;
                }

                var model = await document.GetSemanticModelAsync(ct);
                if (model is null)
                {
                    continue;
                }

                var text = await document.GetTextAsync(ct);
                foreach (var name in names)
                {
                    var info = model.GetSymbolInfo(name, ct);
                    var matched = info.Symbol is not null
                        ? Matches(info.Symbol, sourceId)
                        : info.CandidateSymbols.Any(c => Matches(c, sourceId));
                    if (!matched || !seen.Add((document.FilePath, name.SpanStart)))
                    {
                        continue;
                    }

                    ExpressionSyntax callee = name.Parent switch
                    {
                        MemberAccessExpressionSyntax access when access.Name == name => access,
                        MemberBindingExpressionSyntax binding when binding.Name == name => binding,
                        _ => name,
                    };
                    var invocation = callee.Parent is InvocationExpressionSyntax parent && parent.Expression == callee ? parent : null;
                    var line = text.Lines.GetLineFromPosition(name.SpanStart).LineNumber + 1;
                    var before = invocation is null ? callee.ToString() : invocation.ToString();

                    string? newCallee = null;
                    var editSpan = callee.Span;
                    var isNameEdit = false;
                    string? skipReason;
                    try
                    {
                        if (IsInNameOf(name, model, ct))
                        {
                            skipReason = "reference is inside nameof, not a call";
                        }
                        else if (invocation is null)
                        {
                            skipReason = "method group use (for example a delegate conversion), not a call";
                        }
                        else if (info.Symbol is not IMethodSymbol bound)
                        {
                            skipReason = "call does not bind to a single method (dynamic argument or compile error)";
                        }
                        else if (bound.MethodKind == MethodKind.ReducedExtension)
                        {
                            if (source.IsExtensionMethod && target.IsExtensionMethod && callee is MemberAccessExpressionSyntax or MemberBindingExpressionSyntax)
                            {
                                // Both are extension methods with a matching signature: only the name changes, the receiver stays where it is.
                                skipReason = GetExtensionSkipReason(invocation, name, model, source, target, targetHere, targetTypeIds, project.Name, out newCallee);
                                editSpan = name.Span;
                                isNameEdit = true;
                            }
                            else
                            {
                                skipReason = "call uses extension-method syntax; the receiver would have to move into the argument list";
                            }
                        }
                        else
                        {
                            skipReason = GetSkipReason(invocation, model, source, target, targetHere, targetTypeIds, project.Name, out newCallee);
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // One site the analysis cannot handle must not fail a project-wide scan: report it as skipped, naming the cause.
                        newCallee = null;
                        skipReason = $"could not analyse this call ({ex.GetType().Name} at {document.FilePath}:{line}); rewrite it by hand";
                    }

                    if (skipReason is not null)
                    {
                        sites.Add(new SemanticReplaceSite(document.FilePath, line, SemanticReplaceRole.Unsupported, before, before, skipReason));
                        continue;
                    }

                    var after = isNameEdit
                        ? invocation!.ToString()[..(name.SpanStart - invocation.SpanStart)] + newCallee + invocation.ToString()[(name.Span.End - invocation.SpanStart)..]
                        : newCallee + invocation!.ArgumentList.ToString();
                    sites.Add(new SemanticReplaceSite(document.FilePath, line, SemanticReplaceRole.Invocation, before, after, null));
                    if (!editsByFile.TryGetValue(document.FilePath, out var fileEdits))
                    {
                        fileEdits = [];
                        editsByFile[document.FilePath] = fileEdits;
                        textByFile[document.FilePath] = text;
                    }

                    fileEdits.Add((editSpan, newCallee!));
                }
            }
        }

        var changes = new DocumentChangeSet();
        foreach (var (path, fileEdits) in editsByFile)
        {
            var result = textByFile[path].ToString();
            foreach (var edit in fileEdits.OrderByDescending(e => e.Span.Start))
            {
                result = result.Remove(edit.Span.Start, edit.Span.Length).Insert(edit.Span.Start, edit.NewText);
            }

            changes[path] = result;
        }

        sites = sites.OrderBy(s => s.FilePath, StringComparer.Ordinal).ThenBy(s => s.Line).ToList();
        return new SemanticReplaceOutcome(sites, changes, null);
    }

    private static string? GetSkipReason(
        InvocationExpressionSyntax invocation,
        SemanticModel model,
        IMethodSymbol source,
        IMethodSymbol target,
        IMethodSymbol? targetHere,
        HashSet<string> targetTypeIds,
        string projectName,
        out string? newCallee)
    {
        newCallee = null;
        var position = invocation.SpanStart;

        var guard = GetGuardSkipReason(invocation, invocation.Expression, model, source, target, targetHere, targetTypeIds, projectName);
        if (guard is not null)
        {
            return guard;
        }

        // The guards return a reason when targetHere is null; this tells the compiler so.
        ArgumentNullException.ThrowIfNull(targetHere);

        var callee = invocation.Expression;
        var calledName = callee switch
        {
            MemberAccessExpressionSyntax access => access.Name,
            SimpleNameSyntax simple => simple,
            _ => null,
        };
        var typeArguments = calledName is GenericNameSyntax generic ? generic.TypeArgumentList.ToString() : string.Empty;
        var methodName = SyntaxFacts.GetKeywordKind(targetHere.Name) == SyntaxKind.None ? targetHere.Name : "@" + targetHere.Name;

        // The shortest qualification first; the global:: form covers a site where the short name binds to something else.
        var qualifiers = new[]
        {
            targetHere.ContainingType.ToMinimalDisplayString(model, position),
            targetHere.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
        };
        foreach (var qualifier in qualifiers)
        {
            var candidate = $"{qualifier}.{methodName}{typeArguments}";
            var probe = SyntaxFactory.ParseExpression(candidate + invocation.ArgumentList.ToString());
            if (model.GetSpeculativeSymbolInfo(position, probe, SpeculativeBindingOption.BindAsExpression).Symbol is IMethodSymbol bound
                && SymbolEqualityComparer.Default.Equals(bound.OriginalDefinition, targetHere.OriginalDefinition))
            {
                newCallee = candidate;
                return null;
            }
        }

        return WouldNotBindReason(target);
    }

    // The guards both rewrite paths share. commentScope is the node whose interior trivia a rewrite would drop: the whole callee
    // on the ordinary path, only the invocation's name on the extension path (the receiver stays untouched there).
    private static string? GetGuardSkipReason(
        InvocationExpressionSyntax invocation,
        SyntaxNode commentScope,
        SemanticModel model,
        IMethodSymbol source,
        IMethodSymbol target,
        IMethodSymbol? targetHere,
        HashSet<string> targetTypeIds,
        string projectName)
    {
        var position = invocation.SpanStart;

        // The whole containing type is excluded, not only the target method: the target may reach a sibling helper that
        // calls the source, and rewriting that helper would recurse while still compiling.
        var enclosing = model.GetEnclosingSymbol(position);
        for (var container = enclosing as INamedTypeSymbol ?? enclosing?.ContainingType; container is not null; container = container.ContainingType)
        {
            var id = container.OriginalDefinition.GetDocumentationCommentId();
            if (id is not null && targetTypeIds.Contains(id))
            {
                return $"site is inside the target's containing type '{target.ContainingType.Name}'; rewriting it could make the target call itself";
            }
        }

        if (targetHere is null)
        {
            return $"project '{projectName}' does not reference the assembly that declares the target";
        }

        if (!model.IsAccessible(position, targetHere))
        {
            return "target is not accessible from this site";
        }

        foreach (var argument in invocation.ArgumentList.Arguments)
        {
            if (argument.NameColon is null)
            {
                continue;
            }

            var argumentName = argument.NameColon.Name.Identifier.ValueText;
            if (OrdinalOf(source, argumentName) != OrdinalOf(target, argumentName))
            {
                return $"named argument '{argumentName}' does not name the parameter at the same position on the target";
            }
        }

        if (commentScope.DescendantTrivia().Any(t => commentScope.Span.Contains(t.Span) && !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia)))
        {
            return "the called name has a comment or directive inside it, which a rewrite would drop";
        }

        return null;
    }

    private static string WouldNotBindReason(IMethodSymbol target) =>
        $"the rewritten call would not bind to {target.ContainingType.Name}.{target.Name} here (another overload or a conversion applies)";

    // Extension-syntax call (recv.Name(args), a?.Name(args)): only the invocation's name is replaced, so the receiver and the argument
    // list stay as written. The renamed call is bound speculatively in place (the receiver of a ?. chain cannot be parsed alone).
    private static string? GetExtensionSkipReason(
        InvocationExpressionSyntax invocation,
        SimpleNameSyntax name,
        SemanticModel model,
        IMethodSymbol source,
        IMethodSymbol target,
        IMethodSymbol? targetHere,
        HashSet<string> targetTypeIds,
        string projectName,
        out string? newName)
    {
        newName = null;
        var guard = GetGuardSkipReason(invocation, name, model, source, target, targetHere, targetTypeIds, projectName);
        if (guard is not null)
        {
            return guard;
        }

        // The guards return a reason when targetHere is null; this tells the compiler so.
        ArgumentNullException.ThrowIfNull(targetHere);

        var typeArguments = name is GenericNameSyntax generic ? generic.TypeArgumentList.ToString() : string.Empty;
        var methodName = SyntaxFacts.GetKeywordKind(targetHere.Name) == SyntaxKind.None ? targetHere.Name : "@" + targetHere.Name;
        var candidate = methodName + typeArguments;
        if (SyntaxFactory.ParseName(candidate) is not SimpleNameSyntax parsed)
        {
            return WouldNotBindReason(target);
        }

        var annotation = new SyntaxAnnotation("RoslynSentinel.InvocationReplacer.ExtensionName");
        ExpressionSyntax expression = invocation;
        // The call is either the WhenNotNull part of a ?. link (a?.First()) or, when a later link hangs off it, the receiver of one
        // (a?.B?.First()?.C: First() is the receiver of the last link). A receiver that starts with a member binding is only
        // bindable inside the ?. link that supplies it, so the climb continues until no binding is left without its link.
        while (expression.Parent is ConditionalAccessExpressionSyntax conditional
            && (conditional.WhenNotNull == expression || (conditional.Expression == expression && StartsWithConditionalBinding(expression))))
        {
            expression = conditional;
        }

        var renamed = expression.ReplaceNode(name, parsed.WithAdditionalAnnotations(annotation));

        // Which speculative root can be bound depends on where the call sits: a statement inside a body, an arrow body or an
        // initializer (precedent: AdvancedStructuralEngine.ThrowIfInlinedNamesDoNotRebind). None binds: skip rather than guess.
        var position = expression.SpanStart;
        SyntaxNode? boundRoot = null;
        SemanticModel? speculative;
        var statement = SyntaxFactory.ExpressionStatement(renamed);
        if (model.TryGetSpeculativeSemanticModel(position, statement, out speculative) && speculative is not null)
        {
            boundRoot = statement;
        }
        else
        {
            var arrowBody = SyntaxFactory.ArrowExpressionClause(renamed);
            if (model.TryGetSpeculativeSemanticModel(position, arrowBody, out speculative) && speculative is not null)
            {
                boundRoot = arrowBody;
            }
            else
            {
                var initializer = SyntaxFactory.EqualsValueClause(renamed);
                if (model.TryGetSpeculativeSemanticModel(position, initializer, out speculative) && speculative is not null)
                {
                    boundRoot = initializer;
                }
            }
        }

        if (boundRoot is null || speculative is null)
        {
            return WouldNotBindReason(target);
        }

        var renamedName = boundRoot.GetAnnotatedNodes(annotation).OfType<SimpleNameSyntax>().ExactlyOneOrDefault();
        if (renamedName?.Parent?.Parent is InvocationExpressionSyntax renamedInvocation
            && speculative.GetSymbolInfo(renamedInvocation).Symbol is IMethodSymbol bound
            && SymbolEqualityComparer.Default.Equals((bound.ReducedFrom ?? bound).OriginalDefinition, targetHere.OriginalDefinition))
        {
            newName = candidate;
            return null;
        }

        return WouldNotBindReason(target);
    }

    // True when the leftmost part of the receiver chain is a .Name or [i] binding that only a surrounding ?. link can supply.
    private static bool StartsWithConditionalBinding(ExpressionSyntax expression)
    {
        ExpressionSyntax current = expression;
        while (true)
        {
            switch (current)
            {
                case MemberBindingExpressionSyntax or ElementBindingExpressionSyntax:
                    return true;
                case MemberAccessExpressionSyntax access:
                    current = access.Expression;
                    break;
                case InvocationExpressionSyntax call:
                    current = call.Expression;
                    break;
                case ElementAccessExpressionSyntax element:
                    current = element.Expression;
                    break;
                case ConditionalAccessExpressionSyntax conditionalAccess:
                    current = conditionalAccess.Expression;
                    break;
                default:
                    return false;
            }
        }
    }

    // Parameter names are unique within one method (CS0100), so at most one parameter matches; -1 when none does.
    private static int OrdinalOf(IMethodSymbol method, string parameterName)
    {
        foreach (var parameter in method.Parameters)
        {
            if (parameter.Name == parameterName)
            {
                return parameter.Ordinal;
            }
        }

        return -1;
    }

    private static bool Matches(ISymbol symbol, string sourceId) =>
        symbol is IMethodSymbol method && (method.ReducedFrom ?? method).OriginalDefinition.GetDocumentationCommentId() == sourceId;

    private static bool IsInNameOf(SyntaxNode node, SemanticModel model, CancellationToken ct) =>
        node.Ancestors().OfType<InvocationExpressionSyntax>()
            .Any(i => i.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" } && model.GetOperation(i, ct) is INameOfOperation);

    private static string? DescribeSignatureDifference(IMethodSymbol source, IMethodSymbol target)
    {
        if (source.Arity != target.Arity)
        {
            return $"generic arity differs ({source.Arity} and {target.Arity})";
        }

        if (source.IsVararg != target.IsVararg || source.Parameters.Length != target.Parameters.Length)
        {
            return $"parameter count differs ({source.Parameters.Length} and {target.Parameters.Length})";
        }

        for (var i = 0; i < source.Parameters.Length; i++)
        {
            var from = source.Parameters[i];
            var to = target.Parameters[i];
            var number = i + 1;
            if (TypeKey(from.Type) != TypeKey(to.Type))
            {
                return $"parameter {number} type differs ('{from.Type.ToDisplayString()}' and '{to.Type.ToDisplayString()}')";
            }

            if (from.RefKind != to.RefKind)
            {
                return $"parameter {number} ref kind differs ({from.RefKind} and {to.RefKind})";
            }

            if (from.IsParams != to.IsParams)
            {
                return $"parameter {number} differs in 'params'";
            }

            if (from.IsOptional != to.IsOptional
                || from.HasExplicitDefaultValue != to.HasExplicitDefaultValue
                || (from.HasExplicitDefaultValue && !Equals(from.ExplicitDefaultValue, to.ExplicitDefaultValue)))
            {
                return $"parameter {number} optional default differs";
            }

            if (!CallerInfoAttributes(from).SequenceEqual(CallerInfoAttributes(to)))
            {
                return $"parameter {number} differs in caller-information attributes";
            }
        }

        for (var i = 0; i < source.Arity; i++)
        {
            var from = source.TypeParameters[i];
            var to = target.TypeParameters[i];
            // A looser target constraint is safe; a stricter one could reject a type argument a site uses today.
            if ((to.HasReferenceTypeConstraint && !from.HasReferenceTypeConstraint)
                || (to.HasValueTypeConstraint && !from.HasValueTypeConstraint)
                || (to.HasUnmanagedTypeConstraint && !from.HasUnmanagedTypeConstraint)
                || (to.HasConstructorConstraint && !from.HasConstructorConstraint && !from.HasValueTypeConstraint)
                || to.ConstraintTypes.Select(TypeKey).Except(from.ConstraintTypes.Select(TypeKey)).Any())
            {
                return $"type parameter {i + 1} has a stricter constraint on the target";
            }
        }

        return null;
    }

    private static IEnumerable<string> CallerInfoAttributes(IParameterSymbol parameter) =>
        parameter.GetAttributes()
            .Select(a => a.AttributeClass?.Name ?? string.Empty)
            .Where(n => n.StartsWith("Caller", StringComparison.Ordinal))
            .OrderBy(n => n, StringComparer.Ordinal);

    // Comparable across compilations; method type parameters compare by position, not by name.
    private static string TypeKey(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } parameter => "!!" + parameter.Ordinal,
        IArrayTypeSymbol array => $"{TypeKey(array.ElementType)}[{array.Rank}]",
        IPointerTypeSymbol pointer => TypeKey(pointer.PointedAtType) + "*",
        IDynamicTypeSymbol => "dynamic",
        INamedTypeSymbol named => (named.ContainingType is not null ? TypeKey(named.ContainingType) : named.ContainingNamespace?.ToDisplayString())
            + "." + named.MetadataName + "<" + string.Join(",", named.TypeArguments.Select(TypeKey)) + ">",
        _ => type.ToDisplayString(),
    };

    // The same return type, or an implicit reference conversion to the source's return type; anything else (void against
    // non-void, numeric or boxing conversions) could change what a call site means.
    private static async Task<string?> DescribeReturnDifferenceAsync(Solution solution, ResolvedDeclaration sourceDecl, ResolvedDeclaration targetDecl, string sourceId, string targetId, IMethodSymbol source, IMethodSymbol target, CancellationToken ct)
    {
        var difference = $"return type differs ('{source.ReturnType.ToDisplayString()}' and '{target.ReturnType.ToDisplayString()}') with no implicit reference conversion";
        if (source.RefKind != target.RefKind || source.ReturnsVoid != target.ReturnsVoid)
        {
            return difference;
        }

        if (TypeKey(source.ReturnType) == TypeKey(target.ReturnType))
        {
            return null;
        }

        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync(ct);
            if (compilation is null
                || !sourceDecl.SeenFromProjects.Contains(project.Name, StringComparer.Ordinal)
                || !targetDecl.SeenFromProjects.Contains(project.Name, StringComparer.Ordinal)
                || ConstructionReplacer.SymbolOf(sourceDecl, sourceId, compilation) is not IMethodSymbol from
                || ConstructionReplacer.SymbolOf(targetDecl, targetId, compilation) is not IMethodSymbol to)
            {
                continue;
            }

            var toReturn = to.Arity > 0 ? to.Construct(from.TypeParameters.ToArray<ITypeSymbol>()).ReturnType : to.ReturnType;
            var conversion = compilation.ClassifyCommonConversion(toReturn, from.ReturnType);
            var isReference = conversion.IsImplicit && !conversion.IsUserDefined && !conversion.IsNumeric
                && toReturn.IsReferenceType && from.ReturnType.IsReferenceType;
            return isReference && from.RefKind == RefKind.None ? null : difference;
        }

        return difference;
    }

    private static async Task<string> UnresolvedAsync(Solution solution, string parameter, string id, Func<string, string?> retryCall, CancellationToken ct)
        => $"{parameter}: docCommentId '{id}' resolves to no symbol in any project of the loaded solution. " + await SymbolWireResolver.DescribeUnresolvedIdAsync(solution, id, retryCall, ct);

    private static SemanticReplaceOutcome Fail(string code, string message) =>
        new(new List<SemanticReplaceSite>(), new DocumentChangeSet(), new ResultError(code, $"SemanticFindReplace replaceInvocation: {message}"));
}

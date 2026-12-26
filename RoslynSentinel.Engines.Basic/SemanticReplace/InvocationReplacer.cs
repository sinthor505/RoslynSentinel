using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Resolution;
using Microsoft.CodeAnalysis.FindSymbols;

namespace RoslynSentinel.Engines.Basic.SemanticReplace;

/// <summary>
/// Plans the <c>replaceInvocation</c> operation of SemanticFindReplace: rewrites every call of one method into a call of
/// another method with a matching parameter list, keeping the argument list text untouched. Both methods are static or both
/// are instance methods; for instance methods a receiver template says what the new call is made on.
/// </summary>
/// <remarks>
/// A signature that differs (parameter count, type, ref kind, params, optional default, caller-info attribute, generic
/// arity or constraints, incompatible return type) refuses the whole operation, because no site could be rewritten safely;
/// for a return type or stricter constraint difference the refusal lists the calls that would and would not still work.
/// Only the callee expression is replaced (for a call in extension syntax whose source and target are both extension methods,
/// only the called name, so the receiver stays untouched), so nested calls never produce overlapping edits. Each rewritten call is
/// speculatively bound at its site and must resolve to the target; every other use of the source method (method group,
/// nameof, XML doc cref, extension syntax with a target that is not an extension method, mismatched named arguments, calls inside the target
/// method) is reported as skipped. Other calls inside the target's type are rewritten, marked for recursion review and given a TODO.
/// Instance calls are also skipped for conditional access, <c>base.</c>, a source method that has overrides, a receiver with a
/// call or write that the template would drop, repeat or move, a receiver that holds another call of the source, and a changed
/// receiver when a value type is involved. Calls bound to another declaration (an override, an implementation) are not sites.
/// </remarks>
public static class InvocationReplacer
{
    private const string MethodHint = "Pass the id of an ordinary method in the form 'M:Ns.Type.Method(System.Int32)'.";
    private const string ReceiverPlaceholder = "{receiver}";
    private const string ReceiverToken = "__receiver__";

    /// <summary>Plans the rewrite. Rewritten sites have Role Invocation; skipped sites have Role Unsupported and an UnsupportedReason. A refused operation throws.</summary>
    /// <returns>Sites and a per-file full new text dictionary (empty when nothing can be rewritten).</returns>
    public static Task<SemanticReplaceOutcome> PlanAsync(Solution solution, string symbolId, string factoryId, string? projectFilter, CancellationToken ct) =>
        PlanAsync(solution, symbolId, factoryId, projectFilter, null, ct);

    /// <summary>As <see cref="PlanAsync(Solution, string, string, string?, CancellationToken)"/>, with the receiver template for instance methods; null keeps each call's receiver.</summary>
    public static async Task<SemanticReplaceOutcome> PlanAsync(Solution solution, string symbolId, string factoryId, string? projectFilter, string? receiver, CancellationToken ct)
    {
        var filter = CheckArguments(solution, symbolId, factoryId, projectFilter);
        var template = ParseReceiverTemplate(receiver);
        var context = await ResolveAsync(solution, symbolId, factoryId, filter, ct);
        if (receiver is not null && context.Source.IsStatic)
        {
            throw new InvalidArgumentException($"receiver is used only when symbol and factory are instance methods, and '{context.Source.ToDisplayString()}' is static. Omit receiver.");
        }

        context = context with { Receiver = template.Text, ParenthesizeReceiver = template.Parenthesize };
        var state = new InvocationScanState();

        var targetTypeIds = ConstructionReplacer.ContainingTypeIds(context.Target.ContainingType);
        var reachableFromTarget = await ReachableFromAsync(solution, context.Target, ct);

        await ScanSolutionAsync(solution, context, filter, targetTypeIds, reachableFromTarget, state, ct);

        if (context.TypeDifference.Length > 0)
        {
            throw RefuseWithCallGroups(solution, context.Source, context.Target, context.TypeDifference, state.Calls);
        }

        var changes = ApplyEdits(state);
        return new SemanticReplaceOutcome(ConstructionReplacer.OrderSites(state.Sites), changes);
    }

    /// <summary>Phase 1: empty-id guards and the project filter. Returns the parsed filter.</summary>
    private static List<string>? CheckArguments(Solution solution, string symbolId, string factoryId, string? projectFilter)
    {
        if (string.IsNullOrWhiteSpace(symbolId))
        {
            throw new InvalidArgumentException($"symbol cannot be empty. {MethodHint}");
        }

        if (string.IsNullOrWhiteSpace(factoryId))
        {
            throw new InvalidArgumentException($"factory cannot be empty for operation replaceInvocation. {MethodHint}");
        }

        var filter = ConstructionReplacer.ParseProjectFilter(projectFilter);
        var unknownFilter = ConstructionReplacer.UnknownProjectFilterMessage(solution, filter);
        if (unknownFilter is not null)
        {
            throw new InvalidArgumentException(unknownFilter);
        }

        return filter;
    }

    /// <summary>Checks the receiver template; returns it trimmed, and whether the built receiver needs parentheses before <c>.Name</c>.</summary>
    private static (string Text, bool Parenthesize) ParseReceiverTemplate(string? receiver)
    {
        if (receiver is null)
        {
            return (ReceiverPlaceholder, false);
        }

        var parsed = SyntaxFactory.ParseExpression(receiver.Replace(ReceiverPlaceholder, ReceiverToken, StringComparison.Ordinal), consumeFullText: true);
        var placeholders = receiver.Split(ReceiverPlaceholder).Length - 1;
        if (string.IsNullOrWhiteSpace(receiver)
            || parsed.ContainsDiagnostics
            || parsed.DescendantNodesAndSelf().Any(n => n is ConditionalAccessExpressionSyntax)
            || parsed.DescendantTokens().Count(t => t.ValueText == ReceiverToken) != placeholders)
        {
            throw new InvalidArgumentException(
                $"receiver: '{receiver}' is not a C# expression without ?. in which each {ReceiverPlaceholder} stands alone. Pass for example '{ReceiverPlaceholder}.Inner' or '_service', or omit receiver to keep each call's receiver.");
        }

        var primary = parsed is NameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax or ElementAccessExpressionSyntax
            or InstanceExpressionSyntax or ParenthesizedExpressionSyntax or BaseObjectCreationExpressionSyntax or LiteralExpressionSyntax;
        return (parsed.ToString().Replace(ReceiverToken, ReceiverPlaceholder, StringComparison.Ordinal), !primary);
    }

    /// <summary>Phase 2: resolves source and target and runs the kind, id, eligibility, signature and return/constraint checks.</summary>
    private static async Task<InvocationContext> ResolveAsync(Solution solution, string symbolId, string factoryId, List<string>? filter, CancellationToken ct)
    {
        // Several declarations of one id (two projects declaring the same name) throw AmbiguousTargetException unless projectFilter selects one.
        var sourceDecl = await ConstructionReplacer.ResolveDeclarationAsync(solution, symbolId, filter, ct);
        if (sourceDecl is null)
        {
            var unresolvedSource = await ConstructionReplacer.UnresolvedAsync(solution, "symbol", symbolId, ct);
            throw new NotFoundException(unresolvedSource.Message, MissingTargetKinds.Symbol) { Facts = unresolvedSource.Facts };
        }

        var targetDecl = await ConstructionReplacer.ResolveDeclarationAsync(solution, factoryId, filter, ct);
        if (targetDecl is null)
        {
            var unresolvedTarget = await ConstructionReplacer.UnresolvedAsync(solution, "factory", factoryId, ct);
            throw new NotFoundException(unresolvedTarget.Message, MissingTargetKinds.Symbol) { Facts = unresolvedTarget.Facts };
        }

        var sourceSymbol = sourceDecl.Symbol;
        var targetSymbol = targetDecl.Symbol;

        if (sourceSymbol is not IMethodSymbol { MethodKind: MethodKind.Ordinary } source)
        {
            throw new InvalidArgumentException($"symbol: '{symbolId}' resolves to a {ConstructionReplacer.DescribeKind(sourceSymbol)}, not a method. {MethodHint}");
        }

        if (targetSymbol is not IMethodSymbol { MethodKind: MethodKind.Ordinary } target)
        {
            throw new InvalidArgumentException($"factory: '{factoryId}' resolves to a {ConstructionReplacer.DescribeKind(targetSymbol)}, not a method. {MethodHint}");
        }

        var sourceId = source.OriginalDefinition.GetDocumentationCommentId();
        var targetId = target.OriginalDefinition.GetDocumentationCommentId();
        if (sourceId is null || targetId is null)
        {
            throw new InvalidArgumentException($"symbol and factory must both have a documentation comment id. {MethodHint}");
        }

        if (sourceId == targetId)
        {
            throw new InvalidArgumentException($"symbol and factory both name '{source.ToDisplayString()}', so there is nothing to replace.");
        }

        foreach (var (parameter, method) in new[] { ("symbol", source), ("factory", target) })
        {
            if (ConstructionReplacer.IsGenericContainer(method.ContainingType))
            {
                throw new TargetIneligibleException($"{parameter}: '{method.ToDisplayString()}' must be a method on a non-generic type. {MethodHint}");
            }
        }

        if (source.IsStatic != target.IsStatic)
        {
            var (staticName, instanceName) = source.IsStatic ? ("symbol", "factory") : ("factory", "symbol");
            throw new TargetIneligibleException(
                $"factory: '{target.ToDisplayString()}' and '{source.ToDisplayString()}' differ: {staticName} is static and {instanceName} is an instance method, so no call site was rewritten. Both must be static or both instance methods.");
        }

        // TODO: which difference refused the request (and why a site was skipped) is message text only; no typed reason field.
        var difference = DescribeSignatureDifference(source, target);
        if (difference is not null)
        {
            throw new TargetIneligibleException(
                $"factory: '{target.ToDisplayString()}' does not match '{source.ToDisplayString()}': {difference}, so no call site was rewritten. Pass {(source.IsStatic ? "a static" : "an instance")} method whose parameter list matches.");
        }

        // A return type or constraint difference also refuses, but only after every call has been sorted into the two groups.
        var returnDifference = await DescribeReturnDifferenceAsync(solution, sourceDecl, targetDecl, sourceId, targetId, source, target, ct);
        var typeDifference = string.Join(" and ", new[] { DescribeConstraintDifference(source, target), returnDifference }.Where(d => d is not null));
        // An interface method's implementations are not overrides, so retargeting an interface call stays possible.
        string? sourceOverride = null;
        if (!source.IsStatic && (source.IsVirtual || source.IsOverride || source.IsAbstract) && source.ContainingType.TypeKind != TypeKind.Interface)
        {
            var overrides = await SymbolFinder.FindOverridesAsync(source, solution, cancellationToken: ct);
            sourceOverride = overrides.Select(o => o.ToDisplayString()).OrderBy(o => o, StringComparer.Ordinal).FirstInOrderOrDefault();
        }

        return new InvocationContext(sourceDecl, targetDecl, source, target, sourceId, targetId, returnDifference, typeDifference, sourceOverride);
    }

    /// <summary>Phase 3: walks every project that sees the source declaration and scans its documents.</summary>
    private static async Task ScanSolutionAsync(Solution solution, InvocationContext context, List<string>? filter, HashSet<string> targetTypeIds, HashSet<string> reachableFromTarget, InvocationScanState state, CancellationToken ct)
    {
        foreach (var project in solution.Projects)
        {
            ct.ThrowIfCancellationRequested();
            if (filter is not null && !filter.Contains(project.Name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var compilation = await project.GetCompilationAsync(ct);
            if (compilation is null || !context.SourceDecl.SeenFromProjects.Contains(project.Name, StringComparer.Ordinal))
            {
                // The project does not see the chosen declaration of the source method, so it cannot call it.
                continue;
            }

            var targetHere = context.TargetDecl.SeenFromProjects.Contains(project.Name, StringComparer.Ordinal)
                ? ConstructionReplacer.SymbolOf(context.TargetDecl, context.TargetId, compilation) as IMethodSymbol
                : null;

            foreach (var document in project.Documents)
            {
                await ScanDocumentAsync(document, project.Name, context, targetHere, targetTypeIds, reachableFromTarget, state, ct);
            }
        }
    }

    private static async Task ScanDocumentAsync(Document document, string projectName, InvocationContext context, IMethodSymbol? targetHere, HashSet<string> targetTypeIds, HashSet<string> reachableFromTarget, InvocationScanState state, CancellationToken ct)
    {
        if (document.FilePath is null)
        {
            return;
        }

        var root = await document.GetSyntaxRootAsync(ct);
        if (root is null)
        {
            return;
        }

        // Trivia is entered so that XML doc crefs to the source are listed (they are never rewritten).
        var names = root.DescendantNodes(descendIntoTrivia: true).OfType<SimpleNameSyntax>()
            .Where(n => n.Identifier.ValueText == context.Source.Name)
            .ToList();
        if (names.Count == 0)
        {
            return;
        }

        var model = await document.GetSemanticModelAsync(ct);
        if (model is null)
        {
            return;
        }

        var text = await document.GetTextAsync(ct);
        foreach (var name in names)
        {
            var info = model.GetSymbolInfo(name, ct);
            var matched = info.Symbol is not null
                ? Matches(info.Symbol, context.SourceId)
                : info.CandidateSymbols.Any(c => Matches(c, context.SourceId));
            if (!matched || !state.Seen.Add((document.FilePath, name.SpanStart)))
            {
                continue;
            }

            ScanSite(CreateSite(document.FilePath, projectName, name, info, model, text, targetHere), context, targetTypeIds, reachableFromTarget, state, ct);
        }
    }

    private static InvocationSite CreateSite(string filePath, string projectName, SimpleNameSyntax name, SymbolInfo info, SemanticModel model, SourceText text, IMethodSymbol? targetHere)
    {
        ExpressionSyntax callee = name.Parent switch
        {
            MemberAccessExpressionSyntax access when access.Name == name => access,
            MemberBindingExpressionSyntax binding when binding.Name == name => binding,
            _ => name,
        };
        var invocation = callee.Parent is InvocationExpressionSyntax parent && parent.Expression == callee ? parent : null;
        var line = text.Lines.GetLineFromPosition(name.SpanStart).LineNumber + 1;
        var cref = name.FirstAncestorOrSelf<XmlCrefAttributeSyntax>()?.Cref;
        var before = cref?.ToString() ?? (invocation is null ? callee.ToString() : invocation.ToString());
        return new InvocationSite(filePath, projectName, name, info, model, text, callee, invocation, line, cref, before, targetHere);
    }

    /// <summary>Phase 4: classifies one matched site, then groups it (type difference) or records it as skipped or rewritten.</summary>
    private static void ScanSite(InvocationSite site, InvocationContext context, HashSet<string> targetTypeIds, HashSet<string> reachableFromTarget, InvocationScanState state, CancellationToken ct)
    {
        var classification = ClassifySite(site, context, ct);

        if (context.TypeDifference.Length > 0)
        {
            GroupCall(site, classification, state, ct);
            return;
        }

        if (classification.SkipReason is not null)
        {
            state.Sites.Add(new SemanticReplaceSite(site.FilePath, site.Line, SemanticReplaceRole.Unsupported, site.Before, site.Before, classification.SkipReason));
            return;
        }

        // Inside the target's own type the site is rewritten and marked for review instead.
        if (RecursionPathReason(site, context, targetTypeIds, reachableFromTarget, ct) is { } recursionReason)
        {
            state.Sites.Add(new SemanticReplaceSite(site.FilePath, site.Line, SemanticReplaceRole.Unsupported, site.Before, site.Before, recursionReason));
            return;
        }

        RecordSite(site, context, classification, targetTypeIds, state);
    }

    private static string? RecursionPathReason(InvocationSite site, InvocationContext context, HashSet<string> targetTypeIds, HashSet<string> reachableFromTarget, CancellationToken ct)
    {
        var position = site.Invocation!.SpanStart;
        var enclosing = site.Model.GetEnclosingSymbol(position, ct);
        while (enclosing is IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction })
        {
            enclosing = enclosing.ContainingSymbol;
        }

        return enclosing is IMethodSymbol method
            && method.OriginalDefinition.GetDocumentationCommentId() is { } id
            && reachableFromTarget.Contains(id)
            && !IsInsideType(site.Model, position, targetTypeIds)
                ? $"'{context.Target.ToDisplayString()}' calls '{method.ToDisplayString()}' (directly or through other methods), so calling it from there would recurse"
                : null;
    }

    // Doc comment ids of the source methods the target's body reaches through calls, the target excluded unless it is reached again.
    // NOTE: only invocations are followed (not property accessors, delegates or virtual dispatch), which keeps the walk cheap.
    private static async Task<HashSet<string>> ReachableFromAsync(Solution solution, IMethodSymbol target, CancellationToken ct)
    {
        var reached = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<IMethodSymbol>([target.OriginalDefinition]);
        while (queue.Count > 0)
        {
            foreach (var reference in queue.Dequeue().DeclaringSyntaxReferences)
            {
                var declaration = await reference.GetSyntaxAsync(ct);
                if (solution.GetDocument(declaration.SyntaxTree) is not { } document
                    || await document.GetSemanticModelAsync(ct) is not { } model)
                {
                    continue;
                }

                foreach (var invocation in declaration.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (model.GetSymbolInfo(invocation, ct).Symbol is not IMethodSymbol called)
                    {
                        continue;
                    }

                    var definition = (called.ReducedFrom ?? called).OriginalDefinition;
                    if (definition.DeclaringSyntaxReferences.Length > 0 && definition.GetDocumentationCommentId() is { } id && reached.Add(id))
                    {
                        queue.Enqueue(definition);
                    }
                }
            }
        }

        return reached;
    }

    /// <summary>Phase 4a: decides why a site is skipped (or how its callee is rewritten); an analysis failure becomes a skip, never a scan failure.</summary>
    private static SiteClassification ClassifySite(InvocationSite site, InvocationContext context, CancellationToken ct)
    {
        var name = site.Name;
        var info = site.Info;
        var model = site.Model;
        var callee = site.Callee;
        var invocation = site.Invocation;
        var source = context.Source;
        var target = context.Target;
        var targetHere = site.TargetHere;

        string? newCallee = null;
        var editSpan = callee.Span;
        var isNameEdit = false;
        string? skipReason;
        (string? Problem, string? Use) classified = default;
        try
        {
            if (site.Cref is not null)
            {
                skipReason = "XML doc cref, not a call; it still names the source method";
            }
            else if (IsInNameOf(name, model, ct))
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
            else if (!source.IsStatic)
            {
                skipReason = GetInstanceSkipReason(site, context, ct, out newCallee, out editSpan, out isNameEdit);
            }
            else if (bound.MethodKind == MethodKind.ReducedExtension)
            {
                if (source.IsExtensionMethod && target.IsExtensionMethod && callee is MemberAccessExpressionSyntax or MemberBindingExpressionSyntax)
                {
                    // Both are extension methods with a matching signature: only the name changes, the receiver stays where it is.
                    skipReason = GetExtensionSkipReason(invocation, name, model, source, target, targetHere, context.TargetId, site.ProjectName, out newCallee);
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
                skipReason = GetSkipReason(invocation, model, source, target, targetHere, context.TargetId, site.ProjectName, out newCallee);
            }

            if (context.TypeDifference.Length > 0 && invocation is not null && !IsInNameOf(name, model, ct))
            {
                classified = ClassifyCall(invocation, model, info.Symbol as IMethodSymbol, targetHere, context.ReturnDifference is not null, skipReason, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // One site the analysis cannot handle must not fail a project-wide scan: report it as skipped, naming the cause.
            newCallee = null;
            skipReason = $"could not analyse this call ({ex.GetType().Name} at {site.FilePath}:{site.Line}); rewrite it by hand";
            classified = (skipReason, "the call could not be analysed");
        }

        return new SiteClassification(skipReason, newCallee, editSpan, isNameEdit, classified.Problem, classified.Use);
    }

    /// <summary>Phase 4b: nothing is rewritten; only calls are grouped, and a compatible row shows the call it would have become.</summary>
    private static void GroupCall(InvocationSite site, SiteClassification classification, InvocationScanState state, CancellationToken ct)
    {
        var invocation = site.Invocation;
        var name = site.Name;
        var before = site.Before;
        if (invocation is not null && !IsInNameOf(name, site.Model, ct))
        {
            var compatible = classification.Problem is null && classification.NewCallee is not null;
            var proposed = !compatible ? before
                : classification.IsNameEdit ? before[..(name.SpanStart - invocation.SpanStart)] + classification.NewCallee + before[(name.Span.End - invocation.SpanStart)..]
                : classification.NewCallee + invocation.ArgumentList.ToString();
            var role = compatible ? SemanticReplaceRole.Invocation : SemanticReplaceRole.Unsupported;
            var use = string.IsNullOrEmpty(classification.Use) ? classification.Problem ?? string.Empty : classification.Use;
            state.Calls.Add((new SemanticReplaceSite(site.FilePath, site.Line, role, before, proposed, classification.Problem), use));
        }
    }

    /// <summary>Phase 4c: records a rewritten call, its edit and (inside the target's own type) the recursion-review TODO edit.</summary>
    private static void RecordSite(InvocationSite site, InvocationContext context, SiteClassification classification, HashSet<string> targetTypeIds, InvocationScanState state)
    {
        var invocation = site.Invocation;
        var name = site.Name;
        var newCallee = classification.NewCallee;
        var after = classification.IsNameEdit
            ? invocation!.ToString()[..(name.SpanStart - invocation.SpanStart)] + newCallee + invocation.ToString()[(name.Span.End - invocation.SpanStart)..]
            : newCallee + invocation!.ArgumentList.ToString();
        var recursionReview = IsInsideType(site.Model, invocation!.SpanStart, targetTypeIds);
        state.Sites.Add(new SemanticReplaceSite(site.FilePath, site.Line, SemanticReplaceRole.Invocation, site.Before, after, null, RecursionReview: recursionReview));
        if (!state.EditsByFile.TryGetValue(site.FilePath, out var fileEdits))
        {
            fileEdits = [];
            state.EditsByFile[site.FilePath] = fileEdits;
            state.TextByFile[site.FilePath] = site.Text;
        }

        fileEdits.Add((classification.EditSpan, newCallee!));
        if (recursionReview)
        {
            var (position, comment) = RecursionTodo(invocation!, site.Text, context.Target);
            if (state.Todos.Add((site.FilePath, position)))
            {
                fileEdits.Add((new TextSpan(position, 0), comment));
            }
        }
    }

    /// <summary>Phase 5: applies each file's collected edits to its text, last position first.</summary>
    private static DocumentChangeSet ApplyEdits(InvocationScanState state)
    {
        var changes = new DocumentChangeSet();
        foreach (var (path, fileEdits) in state.EditsByFile)
        {
            var result = state.TextByFile[path].ToString();
            // End descending breaks the tie with a TODO inserted where a replaced callee starts (ReferenceEdit.ApplicationOrder).
            foreach (var edit in fileEdits.OrderByDescending(e => e.Span.Start).ThenByDescending(e => e.Span.End))
            {
                result = result.Remove(edit.Span.Start, edit.Span.Length).Insert(edit.Span.Start, edit.NewText);
            }

            changes[path] = result;
        }

        return changes;
    }

    /// <summary>The resolved source and target and the difference text, read by the scan phases.</summary>
    private sealed record InvocationContext(ResolvedDeclaration SourceDecl, ResolvedDeclaration TargetDecl, IMethodSymbol Source, IMethodSymbol Target, string SourceId, string TargetId, string? ReturnDifference, string TypeDifference, string? SourceOverride, string Receiver = ReceiverPlaceholder, bool ParenthesizeReceiver = false);

    /// <summary>One matched name of the source method, with the syntax facts every site phase needs.</summary>
    private sealed record InvocationSite(string FilePath, string ProjectName, SimpleNameSyntax Name, SymbolInfo Info, SemanticModel Model, SourceText Text, ExpressionSyntax Callee, InvocationExpressionSyntax? Invocation, int Line, CrefSyntax? Cref, string Before, IMethodSymbol? TargetHere);

    /// <summary>Outcome of classifying one site: skip reason (null = rewrite), the new callee text, its edit span and the call-group problem and use.</summary>
    private sealed record SiteClassification(string? SkipReason, string? NewCallee, TextSpan EditSpan, bool IsNameEdit, string? Problem, string? Use);

    private static string? GetSkipReason(
        InvocationExpressionSyntax invocation,
        SemanticModel model,
        IMethodSymbol source,
        IMethodSymbol target,
        IMethodSymbol? targetHere,
        string targetId,
        string projectName,
        out string? newCallee)
    {
        newCallee = null;
        var position = invocation.SpanStart;

        var guard = GetGuardSkipReason(invocation, invocation.Expression, model, source, target, targetHere, targetId, projectName);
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

    // Instance call: the receiver is rebuilt from the template and the whole call is bound speculatively. A receiver the
    // template keeps unchanged is left in place and only the name is replaced.
    private static string? GetInstanceSkipReason(InvocationSite site, InvocationContext context, CancellationToken ct, out string? newCallee, out TextSpan editSpan, out bool isNameEdit)
    {
        newCallee = null;
        editSpan = site.Callee.Span;
        isNameEdit = false;
        var invocation = site.Invocation!;
        var name = site.Name;
        var model = site.Model;
        var source = context.Source;
        var target = context.Target;

        if (name.Parent is MemberBindingExpressionSyntax || StartsWithConditionalBinding(invocation.Expression))
        {
            return "conditional access (?.) call, which is not rewritten";
        }

        var access = site.Callee as MemberAccessExpressionSyntax;
        if (access is not null && !access.IsKind(SyntaxKind.SimpleMemberAccessExpression))
        {
            return "pointer member access (->), which is not rewritten";
        }

        var oldReceiver = access?.Expression;
        if (oldReceiver is BaseExpressionSyntax)
        {
            return "base. call: it runs the base implementation without virtual dispatch, which a rewrite would not keep";
        }

        if (context.SourceOverride is not null)
        {
            return $"the source method is overridden (for example '{context.SourceOverride}'), so this call may run an override that the target would not";
        }

        var oldText = oldReceiver?.ToString() ?? "this";
        var keeps = context.Receiver == ReceiverPlaceholder;
        if (!keeps && oldReceiver is not null && GetReceiverLossReason(oldReceiver, context, model, ct) is { } loss)
        {
            return loss;
        }

        var newReceiver = context.Receiver.Replace(ReceiverPlaceholder, oldText, StringComparison.Ordinal);
        if (context.ParenthesizeReceiver)
        {
            newReceiver = $"({newReceiver})";
        }

        if (newReceiver != oldText && (source.ContainingType.IsValueType || target.ContainingType.IsValueType))
        {
            return "a value type is involved and the receiver changes, so the call could act on a copy";
        }

        isNameEdit = keeps && access is not null;
        var guard = GetGuardSkipReason(invocation, isNameEdit ? name : invocation.Expression, model, source, target, site.TargetHere, context.TargetId, site.ProjectName);
        if (guard is not null)
        {
            return guard;
        }

        // The guards return a reason when TargetHere is null; this tells the compiler so.
        var targetHere = site.TargetHere!;
        var typeArguments = name is GenericNameSyntax generic ? generic.TypeArgumentList.ToString() : string.Empty;
        var calledName = (SyntaxFacts.GetKeywordKind(targetHere.Name) == SyntaxKind.None ? targetHere.Name : "@" + targetHere.Name) + typeArguments;

        // A bare call stays bare when the receiver is kept; this. covers a site where the bare name binds to something else.
        var attempted = keeps && access is null ? calledName : newReceiver + "." + calledName;
        string[] candidates = keeps && access is null ? [attempted, "this." + calledName] : [attempted];
        foreach (var candidate in candidates)
        {
            var probe = SyntaxFactory.ParseExpression(candidate + invocation.ArgumentList.ToString());
            if (model.GetSpeculativeSymbolInfo(invocation.SpanStart, probe, SpeculativeBindingOption.BindAsExpression).Symbol is IMethodSymbol bound
                && SymbolEqualityComparer.Default.Equals(bound.OriginalDefinition, targetHere.OriginalDefinition))
            {
                newCallee = isNameEdit ? calledName : candidate;
                editSpan = isNameEdit ? name.Span : site.Callee.Span;
                return null;
            }
        }

        return $"'{attempted}(...)' would not bind to {target.ContainingType.Name}.{target.Name} here (the receiver is not of that type, or another overload or a conversion applies)";
    }

    // What a receiver template other than the plain placeholder would lose or break in the old receiver; null when nothing.
    private static string? GetReceiverLossReason(ExpressionSyntax oldReceiver, InvocationContext context, SemanticModel model, CancellationToken ct)
    {
        // The inner call gets its own edit; replacing the receiver around it would overlap that edit.
        var holdsSourceCall = oldReceiver.DescendantNodesAndSelf().OfType<SimpleNameSyntax>()
            .Any(n => n.Identifier.ValueText == context.Source.Name && model.GetSymbolInfo(n, ct).Symbol is { } symbol && Matches(symbol, context.SourceId));
        if (holdsSourceCall)
        {
            return "the receiver holds another use of the source method, and the two rewrites would overlap";
        }

        if (!ForwarderSiteRetargeter.HasSideEffect(model, oldReceiver, ct))
        {
            return null;
        }

        var uses = context.Receiver.Split(ReceiverPlaceholder).Length - 1;
        if (uses == 0)
        {
            return $"the receiver '{oldReceiver}' holds a call or a write that the rewrite would drop";
        }

        if (uses > 1)
        {
            return $"the receiver '{oldReceiver}' holds a call or a write that the rewrite would run more than once";
        }

        return context.Receiver.TrimStart('(').StartsWith(ReceiverPlaceholder, StringComparison.Ordinal)
            ? null
            : $"the receiver '{oldReceiver}' holds a call or a write that the rewrite would run at another point in the evaluation order";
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
        string targetId,
        string projectName)
    {
        var position = invocation.SpanStart;

        // Only the target method itself (its lambdas and local functions included) is certain to recurse; other calls in its
        // type are rewritten and flagged for review by the caller.
        for (var symbol = model.GetEnclosingSymbol(position); symbol is not null; symbol = symbol.ContainingSymbol)
        {
            if (symbol is IMethodSymbol method && method.OriginalDefinition.GetDocumentationCommentId() == targetId)
            {
                return $"site is inside the target method '{target.Name}'; rewriting it would make the target call itself";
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
        string targetId,
        string projectName,
        out string? newName)
    {
        newName = null;
        var guard = GetGuardSkipReason(invocation, name, model, source, target, targetHere, targetId, projectName);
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

    private static bool IsInsideType(SemanticModel model, int position, HashSet<string> typeIds)
    {
        var enclosing = model.GetEnclosingSymbol(position);
        for (var container = enclosing as INamedTypeSymbol ?? enclosing?.ContainingType; container is not null; container = container.ContainingType)
        {
            var id = container.OriginalDefinition.GetDocumentationCommentId();
            if (id is not null && typeIds.Contains(id))
            {
                return true;
            }
        }

        return false;
    }

    // The TODO goes in front of the first token of the enclosing statement or member, a token boundary, so it can never land
    // inside a string or another token. A newline inside an interpolation hole needs C# 11, so the climb starts outside any
    // interpolated string.
    private static (int Position, string Text) RecursionTodo(InvocationExpressionSyntax invocation, SourceText text, IMethodSymbol target)
    {
        SyntaxNode start = invocation.Ancestors().OfType<InterpolatedStringExpressionSyntax>().LastInOrderOrDefault() ?? (SyntaxNode)invocation;
        var anchor = start.Ancestors().FirstInOrder(n => n is StatementSyntax or MemberDeclarationSyntax);
        var position = anchor.SpanStart;
        var line = text.Lines.GetLineFromPosition(position);
        var lineText = text.ToString(line.Span);
        var indent = lineText[..(lineText.Length - lineText.TrimStart().Length)];
        var first = text.Lines[0];
        var newLine = text.ToString(TextSpan.FromBounds(first.End, first.EndIncludingLineBreak));
        if (newLine.Length == 0)
        {
            newLine = "\r\n";
        }

        return (position, $"// TODO: this call now goes to {target.ContainingType.Name}.{target.Name} from inside its own type; check it for recursion.{newLine}{indent}");
    }

    // Problem is null when the rewritten call would compile at this site and keep its meaning; Use then says why.
    private static (string? Problem, string Use) ClassifyCall(
        InvocationExpressionSyntax invocation,
        SemanticModel model,
        IMethodSymbol? bound,
        IMethodSymbol? targetHere,
        bool returnDiffers,
        string? skipReason,
        CancellationToken ct)
    {
        if (bound is null || targetHere is null)
        {
            return (skipReason ?? "the call could not be analysed", string.Empty);
        }

        // The constraint check comes first: a violation also makes the speculative bind fail, with a less useful reason.
        var unmet = DescribeUnmetConstraint(bound, targetHere, (CSharpCompilation)model.Compilation);
        if (unmet is not null || skipReason is not null)
        {
            return (unmet ?? skipReason, string.Empty);
        }

        if (!returnDiffers)
        {
            return (null, "type arguments satisfy the target's constraints");
        }

        var constructed = targetHere.Arity > 0 ? targetHere.Construct(bound.TypeArguments.ToArray()) : targetHere;
        var (compatible, use) = DescribeResultUse(invocation, model, bound, constructed, ct);
        return (compatible ? null : use, use);
    }

    private static string? DescribeUnmetConstraint(IMethodSymbol bound, IMethodSymbol target, CSharpCompilation compilation)
    {
        for (var i = 0; i < target.Arity && i < bound.TypeArguments.Length; i++)
        {
            var argument = bound.TypeArguments[i];
            var parameter = target.TypeParameters[i];
            var satisfied = (!parameter.HasReferenceTypeConstraint || argument.IsReferenceType)
                && (!parameter.HasValueTypeConstraint || (argument.IsValueType && argument.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T))
                && (!parameter.HasUnmanagedTypeConstraint || argument.IsUnmanagedType)
                && (!parameter.HasConstructorConstraint || HasPublicParameterlessConstructor(argument))
                && parameter.ConstraintTypes.All(constraint => SatisfiesConstraintType(argument, constraint, compilation));
            if (!satisfied)
            {
                return $"type argument '{argument.ToDisplayString()}' is not known to satisfy the target's constraint on '{parameter.Name}'";
            }
        }

        return null;
    }

    private static bool HasPublicParameterlessConstructor(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol parameter => parameter.HasConstructorConstraint || parameter.HasValueTypeConstraint,
        INamedTypeSymbol named => named.IsValueType
            || (!named.IsAbstract && named.InstanceConstructors.Any(c => c.Parameters.IsEmpty && c.DeclaredAccessibility == Accessibility.Public)),
        _ => false,
    };

    private static bool SatisfiesConstraintType(ITypeSymbol argument, ITypeSymbol constraint, CSharpCompilation compilation)
    {
        // NOTE: a constraint that names a type parameter (IComparable<T>) is not substituted, so those calls count as incompatible.
        if (MentionsTypeParameter(constraint))
        {
            return false;
        }

        var conversion = compilation.ClassifyConversion(argument, constraint);
        return conversion.IsIdentity || (conversion.IsImplicit && (conversion.IsReference || conversion.IsBoxing));
    }

    private static bool MentionsTypeParameter(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        IArrayTypeSymbol array => MentionsTypeParameter(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(MentionsTypeParameter),
        _ => false,
    };

    // How the call's result is used, and whether the target's return type still works there. Unsure means incompatible.
    private static (bool Compatible, string Use) DescribeResultUse(InvocationExpressionSyntax invocation, SemanticModel model, IMethodSymbol source, IMethodSymbol target, CancellationToken ct)
    {
        ExpressionSyntax value = invocation;
        var conditional = false;
        while (true)
        {
            if (value.Parent is ParenthesizedExpressionSyntax parentheses)
            {
                value = parentheses;
            }
            else if (value.Parent is ConditionalAccessExpressionSyntax access && access.WhenNotNull == value)
            {
                value = access;
                conditional = true;
            }
            else
            {
                break;
            }
        }

        var enclosing = model.GetEnclosingSymbol(invocation.SpanStart, ct);
        if (value.Parent is ExpressionStatementSyntax
            || (value.Parent is ArrowExpressionClauseSyntax && enclosing is IMethodSymbol { ReturnsVoid: true, MethodKind: not MethodKind.AnonymousFunction }))
        {
            return source.ReturnsVoid && target.ReturnType.GetMembers("GetAwaiter").Length > 0
                ? (false, "the call is a statement and would drop the awaitable the target returns")
                : (true, "result discarded");
        }

        if (value.Parent is AssignmentExpressionSyntax assignment && assignment.Right == value
            && model.GetSymbolInfo(assignment.Left, ct).Symbol is IDiscardSymbol)
        {
            return target.ReturnsVoid ? (false, "result assigned to a discard") : (true, "result discarded");
        }

        var needed = conditional || target.ReturnsVoid || source.RefKind != target.RefKind ? null : NeededType(value, enclosing, model, ct);
        if (needed is not null)
        {
            var conversion = ((CSharpCompilation)model.Compilation).ClassifyConversion(target.ReturnType, needed);
            return (conversion.IsImplicit && !conversion.IsUserDefined, $"result used as '{needed.ToDisplayString()}'");
        }

        // NOTE: only declared-type uses are proven compatible; arguments, 'var', member access, lambdas, await and operators count as incompatible.
        var use = value.Parent switch
        {
            ArgumentSyntax => "result passed as an argument",
            MemberAccessExpressionSyntax or ConditionalAccessExpressionSyntax or ElementAccessExpressionSyntax => "result has a member or element accessed",
            EqualsValueClauseSyntax => "result sets the type of a 'var' declaration",
            AwaitExpressionSyntax => "result is awaited",
            ReturnStatementSyntax or ArrowExpressionClauseSyntax or LambdaExpressionSyntax => "result is returned from a lambda, async or ref member",
            _ => "result is used inside an expression",
        };
        return (false, use);
    }

    // The type the site demands independently of the call's own type; null when the call's type takes part in deciding it.
    private static ITypeSymbol? NeededType(ExpressionSyntax value, ISymbol? enclosing, SemanticModel model, CancellationToken ct) => value.Parent switch
    {
        EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Type.IsVar: false } declaration } } => model.GetTypeInfo(declaration.Type, ct).Type,
        EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax property } => model.GetTypeInfo(property.Type, ct).Type,
        AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) && assignment.Right == value => model.GetTypeInfo(assignment.Left, ct).Type,
        ReturnStatementSyntax or ArrowExpressionClauseSyntax => enclosing switch
        {
            IMethodSymbol { IsAsync: false, ReturnsVoid: false, MethodKind: not MethodKind.AnonymousFunction } method => method.ReturnType,
            IPropertySymbol property => property.Type,
            _ => null,
        },
        _ => null,
    };

    private static TargetIneligibleException RefuseWithCallGroups(Solution solution, IMethodSymbol source, IMethodSymbol target, string difference, List<(SemanticReplaceSite Site, string Use)> calls)
    {
        const int MaxExamples = 3;
        const int MaxRows = 10;
        var root = Path.GetDirectoryName(solution.FilePath);
        var ordered = calls.OrderBy(c => c.Site.FilePath, StringComparer.Ordinal).ThenBy(c => c.Site.Line).ToList();

        string Group(bool compatible)
        {
            var group = ordered.Where(c => (c.Site.UnsupportedReason is null) == compatible).ToList();
            var examples = group.Take(MaxExamples).Select(c =>
                $"{(string.IsNullOrEmpty(root) ? c.Site.FilePath : Path.GetRelativePath(root, c.Site.FilePath))}:{c.Site.Line} ({c.Use})");
            return group.Count == 0 ? "0" : $"{group.Count}, for example {string.Join("; ", examples)}";
        }

        var message = $"factory: '{target.ToDisplayString()}' does not match '{source.ToDisplayString()}': {difference}, so no call site was rewritten. "
            + $"Calls proven to compile and keep their meaning: {Group(true)}. Calls not proven: {Group(false)}. "
            + "Only discarded results and uses with a declared type are checked against a different return type, and a constraint that names a type parameter is not checked, so a call not proven may still compile. "
            + $"Pass {(source.IsStatic ? "a static" : "an instance")} method whose return type and constraints match, or rewrite the calls by hand.";
        var rows = ordered.Where(c => c.Site.UnsupportedReason is null).Take(MaxRows)
            .Concat(ordered.Where(c => c.Site.UnsupportedReason is not null).Take(MaxRows))
            .Select(c => (object)c.Site).ToList();
        return new TargetIneligibleException(message) { StructuredDetail = rows.Count == 0 ? null : rows };
    }

    private static string? DescribeConstraintDifference(IMethodSymbol source, IMethodSymbol target)
    {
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

}
/// <summary>The mutable collections one <see cref="InvocationReplacer"/> scan fills: sites, per-file edits and texts, visited names, recursion TODO positions and type-difference call groups.</summary>
internal sealed class InvocationScanState
{
    public List<SemanticReplaceSite> Sites { get; } = [];

    public Dictionary<string, List<(TextSpan Span, string NewText)>> EditsByFile { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, SourceText> TextByFile { get; } = new(StringComparer.Ordinal);

    public HashSet<(string Path, int Start)> Seen { get; } = [];

    public HashSet<(string Path, int Position)> Todos { get; } = [];

    public List<(SemanticReplaceSite Site, string Use)> Calls { get; } = [];
}

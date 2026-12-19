using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic.SemanticReplace;

/// <summary>
/// Plans the <c>replaceConstruction</c> operation of SemanticFindReplace: rewrites every object-creation expression
/// (<c>new X(...)</c> and target-typed <c>new(...)</c>) whose resolved constructor belongs to a type (or to one given
/// constructor) into a call to a static factory method, keeping the argument list text untouched.
/// </summary>
/// <remarks>
/// Initializer sites (<c>new T(a) { P = v }</c>) become <c>Factory(a, p: v)</c> when each initializer member matches an unbound
/// factory parameter by name; their edit covers the whole creation (nested matches inside it are dropped for a rerun).
/// Otherwise the edit replaces only the span from the start of the creation expression up to its argument list, so nested
/// matching sites (<c>new X(new X(1))</c>) never produce overlapping edits and every argument keeps its exact text.
/// Whether the factory accepts a site's arguments is decided by speculatively binding the rewritten call at the site
/// (full overload resolution: named arguments, conversions, optional and params parameters), not by comparing counts.
/// Sites that cannot be rewritten safely are reported as skipped with a reason; they never block the other sites.
/// A generic target (open definition such as 'T:Ns.Box`1') is supported: the factory must return a subtype of a constructed form, and each constructed site is checked for assignability to the factory's return type.
/// </remarks>
public static class ConstructionReplacer
{
    private static string SymbolHint => $"Pass a type id such as 'T:Ns.Type' or a constructor id such as 'M:Ns.Type.#ctor(System.Int32)' (from {ToolCallHint.Call("Search", ("mode", "symbol"))} or {ToolCallHint.Call("Search", ("mode", "constructor"))}).";

    private static string FactoryHint => $"Pass the id of a public or internal static, non-generic method such as 'M:Ns.Factories.CreateType(System.Int32)' (from {ToolCallHint.Call("Search", ("mode", "symbol"))}).";

    /// <summary>Plans the rewrite. Sites that were rewritten have Role Construction; skipped sites have Role Unsupported and an UnsupportedReason.</summary>
    /// <returns>Sites, a per-file full new text dictionary (empty when nothing can be rewritten) and an error for a refused operation.</returns>
    public static async Task<SemanticReplaceOutcome> PlanAsync(Solution solution, string symbolId, string factoryId, string? projectFilter, CancellationToken ct)
    {
        var argumentRefusal = CheckArguments(symbolId, factoryId);
        if (argumentRefusal is not null)
        {
            return argumentRefusal;
        }

        var filter = ParseProjectFilter(projectFilter);
        var unknownFilter = UnknownProjectFilterMessage(solution, filter);
        if (unknownFilter is not null)
        {
            return Fail(FailureCode.InvalidArgument, unknownFilter);
        }

        var targetPhase = await ResolveTargetAsync(solution, symbolId, factoryId, filter, ct);
        if (targetPhase.Refusal is not null)
        {
            return targetPhase.Refusal;
        }

        var factoryPhase = await ResolveFactoryAsync(solution, symbolId, factoryId, filter, targetPhase.Target!, ct);
        if (factoryPhase.Refusal is not null)
        {
            return factoryPhase.Refusal;
        }

        var context = new ScanContext(targetPhase.Target!, factoryPhase.Factory!, new ConstructionScanState());
        foreach (var project in solution.Projects)
        {
            ct.ThrowIfCancellationRequested();
            if (filter is not null && !filter.Contains(project.Name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            await ScanProjectAsync(context, project, ct);
        }

        var changes = ApplyEdits(context.State);
        return new SemanticReplaceOutcome(OrderSites(context.State.Sites), changes, null);
    }

    private static SemanticReplaceOutcome? CheckArguments(string symbolId, string factoryId)
    {
        if (string.IsNullOrWhiteSpace(symbolId))
        {
            return Fail(FailureCode.InvalidArgument, $"symbol cannot be empty. {SymbolHint}");
        }

        if (string.IsNullOrWhiteSpace(factoryId))
        {
            return Fail(FailureCode.InvalidArgument, $"factory cannot be empty for operation replaceConstruction. {FactoryHint}");
        }

        return null;
    }

    private static async Task<TargetResolution> ResolveTargetAsync(Solution solution, string symbolId, string factoryId, List<string>? filter, CancellationToken ct)
    {
        // Several declarations of one id (two projects declaring the same name) throw AmbiguousTargetException unless projectFilter selects one.
        var targetDecl = await ResolveDeclarationAsync(solution, symbolId, filter, name => RetryCall(symbolId, factoryId, name), ct);
        if (targetDecl is null)
        {
            var unresolved = await UnresolvedAsync(solution, "symbol", symbolId, ct);
            return new TargetResolution(null, Fail(FailureCode.NotFound, unresolved.Message, unresolved.Facts));
        }

        var targetSymbol = targetDecl.Symbol;

        INamedTypeSymbol targetType;
        string? targetCtorId = null;
        if (targetSymbol is INamedTypeSymbol namedType)
        {
            targetType = namedType;
        }
        else if (targetSymbol is IMethodSymbol { MethodKind: MethodKind.Constructor } ctorSymbol)
        {
            targetType = ctorSymbol.ContainingType;
            targetCtorId = ctorSymbol.OriginalDefinition.GetDocumentationCommentId();
        }
        else
        {
            return new TargetResolution(null, Fail(FailureCode.InvalidArgument, $"symbol: '{symbolId}' resolves to a {DescribeKind(targetSymbol)}, not a type or an instance constructor. {SymbolHint}"));
        }

        if (targetType.TypeKind is not (TypeKind.Class or TypeKind.Struct))
        {
            return new TargetResolution(null, Fail(FailureCode.InvalidArgument, $"symbol: '{targetType.Name}' is a {targetType.TypeKind.ToString().ToLowerInvariant()}, which cannot be constructed with new. {SymbolHint}"));
        }

        var targetTypeId = targetType.GetDocumentationCommentId();
        if (targetTypeId is null)
        {
            return new TargetResolution(null, Fail(FailureCode.InvalidArgument, $"symbol: '{symbolId}' has no documentation comment id. {SymbolHint}"));
        }

        return new TargetResolution(new ConstructionTarget(targetDecl, targetType, targetTypeId, targetCtorId), null);
    }

    private static async Task<FactoryResolution> ResolveFactoryAsync(Solution solution, string symbolId, string factoryId, List<string>? filter, ConstructionTarget target, CancellationToken ct)
    {
        var factoryDecl = await ResolveDeclarationAsync(solution, factoryId, filter, name => RetryCall(symbolId, factoryId, name), ct);
        if (factoryDecl is null)
        {
            var unresolved = await UnresolvedAsync(solution, "factory", factoryId, ct);
            return new FactoryResolution(null, Fail(FailureCode.NotFound, unresolved.Message, unresolved.Facts));
        }

        var factorySymbol = factoryDecl.Symbol;
        var factoryCompilation = factoryDecl.Compilation;

        if (factorySymbol is not IMethodSymbol { MethodKind: MethodKind.Ordinary } factory)
        {
            return new FactoryResolution(null, Fail(FailureCode.InvalidArgument, $"factory: '{factoryId}' resolves to a {DescribeKind(factorySymbol)}, not a method. {FactoryHint}"));
        }

        if (!factory.IsStatic || factory.IsGenericMethod || IsGenericContainer(factory.ContainingType))
        {
            return new FactoryResolution(null, Fail(FailureCode.TargetIneligible, $"factory: '{factory.ToDisplayString()}' must be a static, non-generic method on a non-generic type. {FactoryHint}"));
        }

        var targetType = target.Type;
        var typeInFactoryCompilation = SymbolOf(target.Decl, target.TypeId, factoryCompilation) as INamedTypeSymbol;
        if (typeInFactoryCompilation is null)
        {
            return new FactoryResolution(null, Fail(FailureCode.TargetIneligible, $"factory: the project that declares '{factory.ToDisplayString()}' cannot see type '{targetType.ToDisplayString()}'. Pass a factory declared in a project that references it."));
        }

        if (!targetType.IsGenericType)
        {
            if (!IsAssignable(factoryCompilation!, factory.ReturnType, typeInFactoryCompilation))
            {
                return new FactoryResolution(null, Fail(FailureCode.TargetIneligible, BuildNotAssignableMessage(factoryCompilation!, factory, typeInFactoryCompilation)));
            }
        }
        else if (!DerivesFromConstructedForm(factory.ReturnType, typeInFactoryCompilation))
        {
            return new FactoryResolution(null, Fail(FailureCode.TargetIneligible, BuildNotAssignableGenericMessage(factory, targetType)));
        }

        return new FactoryResolution(new FactoryTarget(factoryDecl, factoryId, factory, ContainingTypeIds(factory.ContainingType)), null);
    }

    private static async Task ScanProjectAsync(ScanContext context, Project project, CancellationToken ct)
    {
        var compilation = await project.GetCompilationAsync(ct);
        if (compilation is null || !context.Target.Decl.SeenFromProjects.Contains(project.Name, StringComparer.Ordinal))
        {
            // The project does not see the chosen declaration of the type, so it cannot construct it.
            return;
        }

        var factoryHere = context.Factory.Decl.SeenFromProjects.Contains(project.Name, StringComparer.Ordinal)
            ? SymbolOf(context.Factory.Decl, context.Factory.Id, compilation) as IMethodSymbol
            : null;

        foreach (var document in project.Documents)
        {
            await ScanDocumentAsync(context, project, document, factoryHere, ct);
        }
    }

    private static async Task ScanDocumentAsync(ScanContext context, Project project, Document document, IMethodSymbol? factoryHere, CancellationToken ct)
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

        var creations = root.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>().ToList();
        if (creations.Count == 0)
        {
            return;
        }

        var model = await document.GetSemanticModelAsync(ct);
        if (model is null)
        {
            return;
        }

        var text = await document.GetTextAsync(ct);
        foreach (var node in creations)
        {
            ScanCreation(context, node, model, text, document.FilePath, project.Name, factoryHere, ct);
        }
    }

    private static void ScanCreation(ScanContext context, BaseObjectCreationExpressionSyntax node, SemanticModel model, SourceText text, string filePath, string projectName, IMethodSymbol? factoryHere, CancellationToken ct)
    {
        var state = context.State;
        if (model.GetSymbolInfo(node, ct).Symbol is not IMethodSymbol { MethodKind: MethodKind.Constructor } ctor
            || !Matches(ctor, context.Target.TypeId, context.Target.CtorId))
        {
            return;
        }

        if (!state.Seen.Add((filePath, node.SpanStart)))
        {
            return;
        }

        var line = text.Lines.GetLineFromPosition(node.SpanStart).LineNumber + 1;
        var before = node.ToString();
        var decision = DecideSite(node, model, factoryHere, context.Factory, projectName, ctor.ContainingType, context.Target.Type.IsGenericType);
        if (decision.SkipReason is not null)
        {
            state.Sites.Add(new SemanticReplaceSite(filePath, line, SemanticReplaceRole.Unsupported, before, before, decision.SkipReason));
            return;
        }

        TextSpan span;
        string after;
        string editText;
        if (decision.WholeNodeReplacement is not null)
        {
            // Initializer site: the whole creation (including the initializer) becomes the factory call.
            span = node.Span;
            after = decision.WholeNodeReplacement;
            editText = decision.WholeNodeReplacement;
        }
        else
        {
            var argumentStart = node.ArgumentList!.SpanStart;
            span = TextSpan.FromBounds(node.SpanStart, argumentStart);
            after = decision.ReplacementPrefix + before[(argumentStart - node.SpanStart)..];
            editText = decision.ReplacementPrefix;
        }

        state.Sites.Add(new SemanticReplaceSite(filePath, line, SemanticReplaceRole.Construction, before, after, null));
        if (!state.EditsByFile.TryGetValue(filePath, out var fileEdits))
        {
            fileEdits = [];
            state.EditsByFile[filePath] = fileEdits;
            state.TextByFile[filePath] = text;
        }

        fileEdits.Add((span, editText, state.Sites.Count - 1));
    }

    private static DocumentChangeSet ApplyEdits(ConstructionScanState state)
    {
        var sites = state.Sites;
        var changes = new DocumentChangeSet();
        foreach (var (path, fileEdits) in state.EditsByFile)
        {
            var result = state.TextByFile[path].ToString();
            // A whole-node (initializer) edit can contain another matched creation. Keep the outer edit and drop any edit
            // that lies inside an already kept one; applying both would corrupt the text. Each dropped site is reported as skipped.
            var keptEdits = new List<(TextSpan Span, string NewText, int SiteIndex)>();
            var keptEnd = -1;
            foreach (var edit in fileEdits.OrderBy(e => e.Span.Start).ThenByDescending(e => e.Span.Length))
            {
                if (edit.Span.Start < keptEnd)
                {
                    var dropped = sites[edit.SiteIndex];
                    sites[edit.SiteIndex] = new SemanticReplaceSite(dropped.FilePath, dropped.Line, SemanticReplaceRole.Unsupported, dropped.Before, dropped.Before, "site is nested inside another rewritten site (an initializer creation); rerun the operation to rewrite it");
                    continue;
                }

                keptEdits.Add(edit);
                keptEnd = edit.Span.End;
            }

            foreach (var edit in keptEdits.OrderByDescending(e => e.Span.Start))
            {
                result = result.Remove(edit.Span.Start, edit.Span.Length).Insert(edit.Span.Start, edit.NewText);
            }

            changes[path] = result;
        }

        return changes;
    }

    private static SiteDecision DecideSite(
        BaseObjectCreationExpressionSyntax node,
        SemanticModel model,
        IMethodSymbol? factoryHere,
        FactoryTarget factory,
        string projectName,
        INamedTypeSymbol siteType,
        bool targetIsGeneric)
    {
        var insideFactory = CheckInsideFactory(node, model, factory);
        if (insideFactory is not null)
        {
            return Skipped(insideFactory);
        }

        var initializerEntries = new List<AssignmentExpressionSyntax>();
        var initializerRefusal = ReadInitializerEntries(node, initializerEntries);
        if (initializerRefusal is not null)
        {
            return Skipped(initializerRefusal);
        }

        var guardRefusal = CheckSiteGuards(node, model, factoryHere, projectName, siteType, targetIsGeneric);
        if (guardRefusal is not null)
        {
            return Skipped(guardRefusal);
        }

        var mapping = BuildArgumentList(node, initializerEntries, factoryHere!, factory);
        if (mapping.Refusal is not null)
        {
            return Skipped(mapping.Refusal);
        }

        return BindSpeculatively(node, model, factoryHere!, factory, mapping.ArgumentListText);
    }

    private static SiteDecision Skipped(string reason) => new(reason, string.Empty, null);

    private static string? CheckInsideFactory(BaseObjectCreationExpressionSyntax node, SemanticModel model, FactoryTarget factory)
    {
        var enclosing = model.GetEnclosingSymbol(node.SpanStart);
        for (var container = enclosing as INamedTypeSymbol ?? enclosing?.ContainingType; container is not null; container = container.ContainingType)
        {
            var id = container.OriginalDefinition.GetDocumentationCommentId();
            if (id is not null && factory.TypeIds.Contains(id))
            {
                return $"site is inside the factory's containing type '{factory.Method.ContainingType.Name}'; rewriting it would make the factory call itself";
            }
        }

        return null;
    }

    // Validates the object initializer (or the missing argument list) and collects its plain 'Member = value' entries.
    private static string? ReadInitializerEntries(BaseObjectCreationExpressionSyntax node, List<AssignmentExpressionSyntax> initializerEntries)
    {
        var initializer = node.Initializer;
        if (initializer is not null)
        {
            if (!initializer.IsKind(SyntaxKind.ObjectInitializerExpression))
            {
                return "site has a collection initializer; collection initializers are not supported, so the site was left unchanged";
            }

            foreach (var entry in initializer.Expressions)
            {
                if (entry is not AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression, Left: IdentifierNameSyntax } assignment)
                {
                    return $"initializer entry '{entry}' is not a plain 'Member = value' assignment, so the site was left unchanged";
                }

                if (assignment.Right is InitializerExpressionSyntax)
                {
                    return $"initializer entry '{entry.ToString().Split('\n')[0].Trim()}' assigns a nested initializer, so the site was left unchanged";
                }

                initializerEntries.Add(assignment);
            }
        }
        else if (node.ArgumentList is null)
        {
            return "creation expression has no argument list to forward to the factory";
        }

        return null;
    }

    private static string? CheckSiteGuards(BaseObjectCreationExpressionSyntax node, SemanticModel model, IMethodSymbol? factoryHere, string projectName, INamedTypeSymbol siteType, bool targetIsGeneric)
    {
        if (factoryHere is null)
        {
            return $"project '{projectName}' does not reference the assembly that declares the factory";
        }

        if (!model.IsAccessible(node.SpanStart, factoryHere))
        {
            return "factory is not accessible from this site";
        }

        if (targetIsGeneric && !IsAssignable(model.Compilation, factoryHere.ReturnType, siteType))
        {
            return $"factory returns '{factoryHere.ReturnType.ToMinimalDisplayString(model, node.SpanStart)}', which is not implicitly assignable to this site's type '{siteType.ToMinimalDisplayString(model, node.SpanStart)}'; the site was left unchanged";
        }

        return null;
    }

    private static ArgumentMapping BuildArgumentList(BaseObjectCreationExpressionSyntax node, List<AssignmentExpressionSyntax> initializerEntries, IMethodSymbol factoryHere, FactoryTarget factory)
    {
        if (node.Initializer is null)
        {
            return new ArgumentMapping(null, node.ArgumentList!.ToString());
        }

        // Map each initializer member onto a factory parameter of the same name (case-insensitive) that the
        // existing arguments do not already supply, and append it as a named argument.
        var existingArguments = node.ArgumentList is null ? new List<ArgumentSyntax>() : node.ArgumentList.Arguments.ToList();
        var positionalCount = existingArguments.Count(a => a.NameColon is null);
        var covered = new HashSet<string>(
            existingArguments.Where(a => a.NameColon is not null).Select(a => a.NameColon!.Name.Identifier.ValueText),
            StringComparer.Ordinal);
        var unmapped = new List<string>();
        var namedArguments = new List<string>();
        foreach (var entry in initializerEntries)
        {
            var memberName = ((IdentifierNameSyntax)entry.Left).Identifier.ValueText;
            IParameterSymbol? parameter = null;
            for (var p = positionalCount; p < factoryHere.Parameters.Length; p++)
            {
                var candidate = factoryHere.Parameters[p];
                if (string.Equals(candidate.Name, memberName, StringComparison.OrdinalIgnoreCase) && !covered.Contains(candidate.Name))
                {
                    parameter = candidate;
                    break;
                }
            }

            if (parameter is null)
            {
                unmapped.Add(memberName);
                continue;
            }

            covered.Add(parameter.Name);
            var parameterName = SyntaxFacts.GetKeywordKind(parameter.Name) == SyntaxKind.None && SyntaxFacts.GetContextualKeywordKind(parameter.Name) == SyntaxKind.None
                ? parameter.Name
                : "@" + parameter.Name;
            namedArguments.Add($"{parameterName}: {entry.Right}");
        }

        if (unmapped.Count > 0)
        {
            return new ArgumentMapping($"initializer member(s) {string.Join(", ", unmapped.Select(n => $"'{n}'"))} have no unbound parameter of the same name on factory {factory.Method.ContainingType.Name}.{factory.Method.Name}, so the site was left unchanged", string.Empty);
        }

        return new ArgumentMapping(null, "(" + string.Join(", ", existingArguments.Select(a => a.ToString()).Concat(namedArguments)) + ")");
    }

    private static SiteDecision BindSpeculatively(BaseObjectCreationExpressionSyntax node, SemanticModel model, IMethodSymbol factoryHere, FactoryTarget factory, string argumentListText)
    {
        var qualifier = factoryHere.ContainingType.ToMinimalDisplayString(model, node.SpanStart);
        var prefix = $"{qualifier}.{factoryHere.Name}";
        var probe = SyntaxFactory.ParseExpression(prefix + argumentListText);
        var info = model.GetSpeculativeSymbolInfo(node.SpanStart, probe, SpeculativeBindingOption.BindAsExpression);
        if (info.Symbol is not IMethodSymbol bound
            || !SymbolEqualityComparer.Default.Equals(bound.OriginalDefinition, factoryHere.OriginalDefinition))
        {
            return Skipped($"argument shape does not match factory {factory.Method.ContainingType.Name}.{factory.Method.Name}({string.Join(", ", factory.Method.Parameters.Select(p => p.Type.ToMinimalDisplayString(model, node.SpanStart) + " " + p.Name))})");
        }

        return new SiteDecision(null, prefix, node.Initializer is not null ? prefix + argumentListText : null);
    }

    private sealed record ConstructionTarget(ResolvedDeclaration Decl, INamedTypeSymbol Type, string TypeId, string? CtorId);

    private sealed record TargetResolution(ConstructionTarget? Target, SemanticReplaceOutcome? Refusal);

    private sealed record FactoryTarget(ResolvedDeclaration Decl, string Id, IMethodSymbol Method, HashSet<string> TypeIds);

    private sealed record FactoryResolution(FactoryTarget? Factory, SemanticReplaceOutcome? Refusal);

    private sealed record ScanContext(ConstructionTarget Target, FactoryTarget Factory, ConstructionScanState State);

    // The outcome of deciding one creation site: a skip reason, or the factory call text that replaces it.
    private sealed record SiteDecision(string? SkipReason, string ReplacementPrefix, string? WholeNodeReplacement);

    // The named-argument text of a rewritten site, or the reason the initializer members cannot be mapped.
    private sealed record ArgumentMapping(string? Refusal, string ArgumentListText);

    private static bool Matches(IMethodSymbol ctor, string targetTypeId, string? targetCtorId)
    {
        if (ctor.ContainingType.OriginalDefinition.GetDocumentationCommentId() != targetTypeId)
        {
            return false;
        }

        return targetCtorId is null || ctor.OriginalDefinition.GetDocumentationCommentId() == targetCtorId;
    }

    internal static bool IsGenericContainer(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (current.IsGenericType)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAssignable(Compilation compilation, ITypeSymbol from, ITypeSymbol to)
    {
        if (from.SpecialType == SpecialType.System_Void)
        {
            return false;
        }

        var conversion = compilation.ClassifyConversion(from, to);
        return conversion.Exists && conversion.IsImplicit && !conversion.IsUserDefined;
    }

    private static string BuildNotAssignableMessage(Compilation compilation, IMethodSymbol factory, INamedTypeSymbol type)
    {
        var candidates = factory.ContainingType.GetMembers()
            .OfType<IMethodSymbol>()
            .Where(m => m is { MethodKind: MethodKind.Ordinary, IsStatic: true, IsGenericMethod: false }
                && !SymbolEqualityComparer.Default.Equals(m, factory)
                && IsAssignable(compilation, m.ReturnType, type))
            .Select(m => m.GetDocumentationCommentId())
            .Where(id => id is not null)
            .Take(5)
            .ToList();
        var suggestion = candidates.Count > 0
            ? $"Methods on '{factory.ContainingType.Name}' that qualify: {string.Join(", ", candidates)}."
            : $"Add a static method on '{factory.ContainingType.Name}' that returns '{type.Name}' (or a subtype), then pass its id.";
        return $"factory: '{factory.ToDisplayString()}' returns '{factory.ReturnType.ToDisplayString()}', which is not implicitly assignable to the constructed type '{type.ToDisplayString()}', so rewritten sites could stop compiling. {suggestion}";
    }

    private static bool DerivesFromConstructedForm(ITypeSymbol returnType, INamedTypeSymbol openType)
    {
        for (ITypeSymbol? current = returnType; current is not null; current = current.BaseType)
        {
            if (current is INamedTypeSymbol named && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, openType))
            {
                return true;
            }
        }

        return false;
    }

    private static string BuildNotAssignableGenericMessage(IMethodSymbol factory, INamedTypeSymbol openType)
    {
        return $"factory: '{factory.ToDisplayString()}' returns '{factory.ReturnType.ToDisplayString()}', which is neither '{openType.ToDisplayString()}' nor a subtype of any constructed form of it, so rewritten sites could stop compiling. Pass a factory whose return type derives from '{openType.ToDisplayString()}'.";
    }

    internal static List<string>? ParseProjectFilter(string? projectFilter)
    {
        if (string.IsNullOrWhiteSpace(projectFilter))
        {
            return null;
        }

        var names = projectFilter.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        return names.Count == 0 ? null : names;
    }

    internal static string DescribeKind(ISymbol symbol) => symbol switch
    {
        IMethodSymbol { MethodKind: MethodKind.Constructor } => "constructor",
        IMethodSymbol => "method",
        INamedTypeSymbol => "type",
        INamespaceSymbol => "namespace",
        _ => symbol.Kind.ToString().ToLowerInvariant(),
    };

    // The one declaration the id resolves to, or null when no project resolves it. Several declarations (two projects declaring the same
    // name) throw AmbiguousTargetException listing their projects unless the filter selects one; a filter that selects none falls back to
    // the whole solution so a symbol or factory outside the filtered projects still resolves (the filter then only limits the rewritten projects).
    internal static async Task<ResolvedDeclaration?> ResolveDeclarationAsync(Solution solution, string docCommentId, IReadOnlyCollection<string>? filter, Func<string, string?> retryCall, CancellationToken ct)
    {
        var result = await DocCommentIdResolver.ResolveAsync(solution, docCommentId, filter, ct);
        if (result.Declarations.Count == 0 && filter is not null)
        {
            result = await DocCommentIdResolver.ResolveAsync(solution, docCommentId, null, ct);
        }

        return result.Declarations.Count == 0 ? null : result.RequireSingle("projectFilter", retryCall);
    }

    // The symbol the id resolves to in this compilation that is the given declaration (same declaring files, or same assembly for a symbol with no source).
    internal static ISymbol? SymbolOf(ResolvedDeclaration declaration, string docCommentId, Compilation compilation)
    {
        foreach (var symbol in DocumentationCommentId.GetSymbolsForDeclarationId(docCommentId, compilation))
        {
            var paths = symbol.DeclaringSyntaxReferences
                .Select(reference => reference.SyntaxTree.FilePath)
                .Where(path => !string.IsNullOrEmpty(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var same = declaration.DeclaringFilePaths.Count > 0
                ? paths.SequenceEqual(declaration.DeclaringFilePaths, StringComparer.OrdinalIgnoreCase)
                : paths.Count == 0 && Equals(symbol.ContainingAssembly?.Identity, declaration.Symbol.ContainingAssembly?.Identity);
            if (same)
            {
                return symbol;
            }
        }

        return null;
    }

    // An error text when the filter names a project the solution does not have, else null.
    internal static string? UnknownProjectFilterMessage(Solution solution, List<string>? filter)
    {
        if (filter is null)
        {
            return null;
        }

        var projectNames = solution.Projects.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var unknown = filter.Where(n => !projectNames.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
        return unknown.Count == 0
            ? null
            : $"projectFilter: no project named {string.Join(", ", unknown.Select(n => $"'{n}'"))}. Pass project names separated by commas, for example '{projectNames.FirstInOrderOrDefault() ?? "MyProject"}'. Available: {string.Join(", ", projectNames.Take(40))}.";
    }

    // The doc-comment ids of the type and its containing types, for the recursion check.
    internal static HashSet<string> ContainingTypeIds(INamedTypeSymbol? type)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var container = type; container is not null; container = container.ContainingType)
        {
            var id = container.OriginalDefinition.GetDocumentationCommentId();
            if (id is not null)
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    internal static List<SemanticReplaceSite> OrderSites(IEnumerable<SemanticReplaceSite> sites)
        => sites.OrderBy(s => s.FilePath, StringComparer.Ordinal).ThenBy(s => s.Line).ToList();

    // The docCommentId a parameter carried resolved in no project: the shared text (ranked candidates with their exact ids, or the
    // no-similar-name fact) prefixed with the parameter it concerns; the facts carry the retry (the caller's own call with the id replaced).
    internal static async Task<NotFoundText> UnresolvedAsync(Solution solution, string parameter, string id, CancellationToken ct)
    {
        var text = await SymbolWireResolver.DescribeUnresolvedAsync(solution, id, ct);
        return new NotFoundText($"{parameter}: docCommentId '{id}' resolves to no symbol in any project of the loaded solution. " + text.Message, text.Facts, text.Candidates);
    }

    // The calling tool's own call with only the one id corrected; preview so the retry writes nothing.
    private static string RetryCall(string symbolId, string factoryId, string? projectFilter)
    {
        var pairs = new List<(string Name, string Value)> { ("operation", "replaceConstruction"), ("symbol", symbolId), ("factory", factoryId), ("mode", "preview") };
        if (!string.IsNullOrWhiteSpace(projectFilter))
        {
            pairs.Add(("projectFilter", projectFilter));
        }

        return ToolCallHint.Call("SemanticFindReplace", pairs.ToArray());
    }

    private static SemanticReplaceOutcome Fail(string code, string message, IReadOnlyList<IEngineHint>? facts = null) =>
        new(new List<SemanticReplaceSite>(), new DocumentChangeSet(), new ResultError(code, $"SemanticFindReplace replaceConstruction: {message}") { Facts = facts ?? [] });
}
/// <summary>The mutable collections one <see cref="ConstructionReplacer.PlanAsync"/> scan fills: sites, per-file edits and original texts, and the creations already visited.</summary>
internal sealed class ConstructionScanState
{
    public List<SemanticReplaceSite> Sites { get; } = [];

    public Dictionary<string, List<(TextSpan Span, string NewText, int SiteIndex)>> EditsByFile { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, SourceText> TextByFile { get; } = new(StringComparer.Ordinal);

    public HashSet<(string Path, int Start)> Seen { get; } = [];
}

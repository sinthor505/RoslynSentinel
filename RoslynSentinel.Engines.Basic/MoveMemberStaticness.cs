using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace RoslynSentinel.Engines.Basic;

/// <summary>Which of MoveMember's routes handled a moved member.</summary>
public enum MoveMemberRoute
{
    /// <summary>Static member: its declaration moves and every reference is rewritten to the target type (no receiver involved).</summary>
    StaticDirectRewrite,

    /// <summary>Instance member: every call site's receiver expression is rewritten (autoResolveCallSites / callSiteFixups).</summary>
    InstanceCallSiteRewrite,

    /// <summary>The target is a base type of the source class: the member is pulled up and call sites keep working unchanged.</summary>
    BaseTypePullUp,

    /// <summary>Instance member moved into a static class: it is made static and its callers are rewritten to the target type.</summary>
    StaticTargetConversion,
}

/// <summary>
/// One moved member as MoveMember classified it: its name, whether it was detected as static, and the route taken.
/// WidenedFrom/WidenedTo are set when the move changed the member's declared accessibility (private to internal, or to public when a
/// referencing project cannot see internal members of the target's assembly) because code outside the moved members still uses it; both are null otherwise.
/// </summary>
public record MovedMemberClassification(string MemberName, bool IsStatic, MoveMemberRoute Route, string? WidenedFrom = null, string? WidenedTo = null);

/// <summary>
/// The one place MoveMember decides whether a member to move is static or instance. The decision is by symbol
/// (<c>IsStatic</c> is true for a <c>const</c> field, which has no <c>static</c> keyword), so a batch of private static helpers
/// plus <c>const</c> fields is not misrouted to the instance path. A type (nested class, enum, delegate) and an operator
/// have no receiver and count as static. Without a usable semantic model the modifiers decide, treating <c>const</c> as static.
/// </summary>
internal static class MoveMemberStaticness
{
    public static bool IsStatic(MemberDeclarationSyntax member, SemanticModel? semanticModel, CancellationToken cancellationToken = default)
    {
        if (member is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax)
        {
            return true;
        }

        if (semanticModel != null && semanticModel.SyntaxTree == member.SyntaxTree)
        {
            var symbol = member is BaseFieldDeclarationSyntax field
                ? (field.Declaration.Variables.Count > 0 ? semanticModel.GetDeclaredSymbol(field.Declaration.Variables[0], cancellationToken) : null)
                : semanticModel.GetDeclaredSymbol(member, cancellationToken);
            if (symbol != null)
            {
                return symbol.IsStatic;
            }
        }

        return member.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.ConstKeyword));
    }

    /// <summary>The declared names of a moved member: one per field or event-field variable, else the member's own name.</summary>
    public static IReadOnlyList<string> Names(MemberDeclarationSyntax member) => member switch
    {
        BaseFieldDeclarationSyntax field => field.Declaration.Variables.Select(v => v.Identifier.Text).ToList(),
        MethodDeclarationSyntax method => [method.Identifier.Text],
        PropertyDeclarationSyntax property => [property.Identifier.Text],
        EventDeclarationSyntax eventDeclaration => [eventDeclaration.Identifier.Text],
        IndexerDeclarationSyntax => ["this[]"],
        BaseTypeDeclarationSyntax type => [type.Identifier.Text],
        DelegateDeclarationSyntax delegateDeclaration => [delegateDeclaration.Identifier.Text],
        OperatorDeclarationSyntax op => [$"operator {op.OperatorToken.Text}"],
        _ => [member.Kind().ToString()],
    };

    /// <summary>
    /// The memberNames entries that select a member again: its declared name(s), and for a method whose name is declared more than once in its type the
    /// signature form (<c>Save(int)</c>), because a bare overloaded name is refused.
    /// </summary>
    public static IEnumerable<string> RetryNames(MemberDeclarationSyntax member)
    {
        if (member is MethodDeclarationSyntax method && member.Parent is TypeDeclarationSyntax type && type.Members.OfType<MethodDeclarationSyntax>().Count(m => m.Identifier.Text == method.Identifier.Text) > 1)
        {
            return [$"{method.Identifier.Text}({string.Join(", ", method.ParameterList.Parameters.Select(p => p.Type?.ToString() ?? string.Empty))})"];
        }

        return Names(member);
    }

    /// <summary>The symbols of the moved members: one per variable of a field declaration, else the member's own symbol. A member that does not resolve is skipped.</summary>
    public static List<ISymbol> DeclaredSymbols(IEnumerable<MemberDeclarationSyntax> membersToMove, SemanticModel? semanticModel, CancellationToken cancellationToken = default)
    {
        var symbols = new List<ISymbol>();
        if (semanticModel == null)
        {
            return symbols;
        }

        foreach (var member in membersToMove)
        {
            if (member is BaseFieldDeclarationSyntax field)
            {
                symbols.AddRange(field.Declaration.Variables.Select(v => semanticModel.GetDeclaredSymbol(v, cancellationToken)).OfType<ISymbol>());
            }
            else if (semanticModel.GetDeclaredSymbol(member, cancellationToken) is { } symbol)
            {
                symbols.Add(symbol);
            }
        }

        return symbols;
    }

    /// <summary>One classification row per moved member name (a multi-variable field gives one row per variable).</summary>
    public static List<MovedMemberClassification> Classify(IEnumerable<MemberDeclarationSyntax> membersToMove, SemanticModel? semanticModel, Func<MemberDeclarationSyntax, bool, MoveMemberRoute> routeOf, CancellationToken cancellationToken = default)
    {
        var rows = new List<MovedMemberClassification>();
        foreach (var member in membersToMove)
        {
            var isStatic = IsStatic(member, semanticModel, cancellationToken);
            var route = routeOf(member, isStatic);
            rows.AddRange(Names(member).Select(name => new MovedMemberClassification(name, isStatic, route)));
        }

        return rows;
    }

    /// <summary>The one-line text form of <see cref="Classify"/> for the result Notes.</summary>
    public static string Describe(IReadOnlyList<MovedMemberClassification> rows)
    {
        // One clause per (static or instance, route) group and per widening, each listing its member names, so a batch move
        // does not repeat the same phrase for every member.
        var routes = rows
            .GroupBy(r => (r.IsStatic, r.Route))
            .Select(g => $"{(g.Key.IsStatic ? "static" : "instance")} ({g.Key.Route}): {string.Join(", ", g.Select(r => r.MemberName))}");
        var widenings = rows
            .Where(r => r.WidenedTo != null)
            .GroupBy(r => (r.WidenedFrom, r.WidenedTo))
            .Select(g => $"accessibility widened {g.Key.WidenedFrom} -> {g.Key.WidenedTo} because code outside the moved members still uses it: {string.Join(", ", g.Select(r => r.MemberName))}");
        return "Moved member classification: " + string.Join("; ", routes.Concat(widenings));
    }
}
/// <summary>
/// Remove-mode widening for the static routes. A moved member that was private (or protected / private protected, which the target class
/// does not inherit) and is still referenced from outside the moved members (staying code, another file) would give CS0122 at the target,
/// so its declaration is widened to <c>internal</c>, or to <c>public</c> only when a referencing project cannot see the target assembly's internals.
/// A member nothing outside uses keeps its declared accessibility.
/// </summary>
internal static class MoveMemberAccessibility
{
    /// <summary>One planned widening: the moved member, the names it covers, the accessibility before and after, and the text edit (in the source document's ORIGINAL text).</summary>
    internal readonly record struct Widening(MemberDeclarationSyntax Member, IReadOnlyList<string> Names, string From, string To, TextChange Edit);

    public static async Task<List<Widening>> PlanAsync(Solution solution, Project targetProject, IReadOnlyList<MemberDeclarationSyntax> membersToMove, IReadOnlyDictionary<ISymbol, HashSet<ProjectId>> outsideReferences, CancellationToken cancellationToken)
    {
        var plan = new List<Widening>();
        var seen = new HashSet<MemberDeclarationSyntax>();
        foreach (var (symbol, projects) in outsideReferences)
        {
            if (symbol.DeclaredAccessibility is not (Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal))
            {
                continue;
            }

            var member = membersToMove.Where(m => symbol.DeclaringSyntaxReferences.Any(r => r.SyntaxTree == m.SyntaxTree && m.FullSpan.Contains(r.Span))).FirstInOrderOrDefault();
            if (member == null || !seen.Add(member))
            {
                continue;
            }

            var to = await NeedsPublicAsync(solution, targetProject, projects, cancellationToken) ? "public" : "internal";
            var from = symbol.DeclaredAccessibility == Accessibility.Private ? "private" : symbol.DeclaredAccessibility == Accessibility.Protected ? "protected" : "private protected";
            plan.Add(new Widening(member, MoveMemberStaticness.Names(member), from, to, BuildEdit(member, to)));
        }

        return plan;
    }

    /// <summary>
    /// Records, in <paramref name="outsideReferences"/>, the symbol(s) the identifier at <paramref name="span"/> binds to and the referencing project.
    /// The caller has already decided the reference is outside the moved members. A cref is not an access and is skipped.
    /// </summary>
    public static async Task NoteReferenceAsync(Document document, SyntaxNode documentRoot, TextSpan span, Dictionary<ISymbol, HashSet<ProjectId>> outsideReferences, CancellationToken cancellationToken)
    {
        var token = documentRoot.FindToken(span.Start, findInsideTrivia: true);
        if (token.Parent == null || token.Parent.AncestorsAndSelf().Any(n => n is DocumentationCommentTriviaSyntax))
        {
            return;
        }

        var info = (await document.GetSemanticModelAsync(cancellationToken))?.GetSymbolInfo(token.Parent, cancellationToken);
        if (info == null)
        {
            return;
        }

        var bound = info.Value.Symbol != null ? [info.Value.Symbol] : info.Value.CandidateSymbols;
        foreach (var symbol in bound)
        {
            if (!outsideReferences.TryGetValue(symbol.OriginalDefinition, out var projects))
            {
                outsideReferences[symbol.OriginalDefinition] = projects = new HashSet<ProjectId>();
            }

            projects.Add(document.Project.Id);
        }
    }

    /// <summary>
    /// Plans the widenings for <paramref name="outsideReferences"/>, adds each edit to <paramref name="sourceEdits"/> (the source document's edit list, spans in its original text)
    /// and records the member names with their from and to accessibility in <paramref name="widenings"/>. A zero-length insertion that lands on the same position as an edit
    /// already in the list (the <c>static</c> modifier a converted member gets) is merged into one insertion, so neither is dropped.
    /// </summary>
    public static async Task ApplyAsync(Solution solution, Project targetProject, IReadOnlyList<MemberDeclarationSyntax> membersToMove, Dictionary<ISymbol, HashSet<ProjectId>> outsideReferences, List<TextChange> sourceEdits, Dictionary<string, (string From, string To)> widenings, CancellationToken cancellationToken)
    {
        foreach (var widening in await PlanAsync(solution, targetProject, membersToMove, outsideReferences, cancellationToken))
        {
            var clash = widening.Edit.Span.Length == 0 ? sourceEdits.FindIndex(e => e.Span == widening.Edit.Span) : -1;
            if (clash >= 0)
            {
                sourceEdits[clash] = new TextChange(widening.Edit.Span, widening.Edit.NewText + sourceEdits[clash].NewText);
            }
            else
            {
                sourceEdits.Add(widening.Edit);
            }

            foreach (var name in widening.Names)
            {
                widenings[name] = (widening.From, widening.To);
            }
        }
    }

    /// <summary>True when a referencing project other than the target's cannot see the target assembly's internal members (no InternalsVisibleTo).</summary>
    private static async Task<bool> NeedsPublicAsync(Solution solution, Project targetProject, HashSet<ProjectId> referencingProjects, CancellationToken cancellationToken)
    {
        var targetCompilation = await targetProject.GetCompilationAsync(cancellationToken);
        foreach (var projectId in referencingProjects)
        {
            if (projectId == targetProject.Id || solution.GetProject(projectId) is not { } project || targetCompilation == null)
            {
                continue;
            }

            var compilation = await project.GetCompilationAsync(cancellationToken);
            if (compilation != null && !targetCompilation.Assembly.GivesAccessTo(compilation.Assembly))
            {
                return true;
            }
        }

        return false;
    }

    private static TextChange BuildEdit(MemberDeclarationSyntax member, string newAccessibility)
    {
        var accessibilityTokens = member.Modifiers.Where(m => m.IsKind(SyntaxKind.PrivateKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword)).ToList();
        if (accessibilityTokens.Count > 0)
        {
            // `private`, `protected` or `private protected`: the tokens are adjacent, one replacement covers them.
            return new TextChange(TextSpan.FromBounds(accessibilityTokens[0].SpanStart, accessibilityTokens[^1].Span.End), newAccessibility);
        }

        // No explicit accessibility (private by default): insert before the first modifier, else before the first token after the attributes.
        var first = member.Modifiers.Count > 0 ? member.Modifiers[0] : member.AttributeLists.Count > 0 ? member.AttributeLists[^1].GetLastToken().GetNextToken() : member.GetFirstToken();
        return new TextChange(new TextSpan(first.SpanStart, 0), newAccessibility + " ");
    }
}
/// <summary>The full memberNames list a MoveMember refusal suggests retrying with: the requested members plus every companion that has to move with them.</summary>
public record MoveMemberCompanionRetry(IReadOnlyList<string> MemberNames);

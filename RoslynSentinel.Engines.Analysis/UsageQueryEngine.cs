using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Engines.Core.Navigation;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Analysis;

/// <summary>Usage queries: where something is used, declared or thrown across the solution.</summary>
public class UsageQueryEngine
{
    private readonly SymbolNavigationEngine _symbolNavigationEngine;
    private readonly IWorkspaceManager _workspaceManager;

    public UsageQueryEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
        _symbolNavigationEngine = new SymbolNavigationEngine(workspaceManager, NullLogger<SymbolNavigationEngine>.Instance); // null predicate: every tool callable (no ActiveToolSurface on this convenience path)
    }

    public UsageQueryEngine(IWorkspaceManager workspaceManager, SymbolNavigationEngine symbolNavigationEngine)
    {
        _workspaceManager = workspaceManager;
        _symbolNavigationEngine = symbolNavigationEngine;
    }

    /// <summary>
    /// Finds all throw sites (throw statements and throw expressions) across the solution,
    /// optionally filtered by exception type, file, or project.
    /// </summary>
    public async Task<List<ThrowSiteInfo>> ScanThrowSitesAsync(string? exceptionType = null, string? filePath = null, string? projectName = null, bool sortByFrequency = false, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var results = new List<ThrowSiteInfo>();
        foreach (var doc in GetDocuments(solution, filePath, projectName))
        {
            if (doc?.FilePath == null)
            {
                continue;
            }

            var root = await doc.GetSyntaxRootAsync(cancellationToken);
            if (root == null)
            {
                continue;
            }

            var path = doc.FilePath;
            foreach (var throwStmt in root.DescendantNodes().OfType<ThrowStatementSyntax>())
            {
                // Skip bare re-throws (expression is null)
                if (throwStmt.Expression == null)
                {
                    continue;
                }

                var info = BuildThrowSiteInfo(throwStmt, throwStmt.Expression, path);
                if (info == null)
                {
                    continue;
                }

                if (exceptionType != null && !info.ExceptionType.Contains(exceptionType, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                results.Add(info);
            }

            foreach (var throwExpr in root.DescendantNodes().OfType<ThrowExpressionSyntax>())
            {
                var info = BuildThrowSiteInfo(throwExpr, throwExpr.Expression, path);
                if (info == null)
                {
                    continue;
                }

                if (exceptionType != null && !info.ExceptionType.Contains(exceptionType, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                results.Add(info);
            }
        }

        if (sortByFrequency)
        {
            // Rank by exception type frequency (most-thrown type first), then file + line
            var freqMap = results.GroupBy(r => r.ExceptionType, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            results = results.OrderByDescending(r => freqMap[r.ExceptionType]).ThenBy(r => r.ExceptionType).ThenBy(r => r.FilePath).ThenBy(r => r.Line).ToList();
        }

        return results;
    }

    private static ThrowSiteInfo? BuildThrowSiteInfo(SyntaxNode throwNode, ExpressionSyntax? expression, string path)
    {
        if (expression == null)
        {
            return null;
        }

        string exType = "Exception";
        string? messageLiteral = null;
        if (expression is ObjectCreationExpressionSyntax objCreation)
        {
            exType = objCreation.Type.ToString();
            var firstArg = objCreation.ArgumentList?.Arguments.FirstOrDefault();
            if (firstArg != null)
            {
                if (firstArg.Expression is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
                {
                    messageLiteral = lit.Token.ValueText;
                }
                else if (firstArg.Expression is InterpolatedStringExpressionSyntax interp)
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var content in interp.Contents)
                    {
                        if (content is InterpolatedStringTextSyntax text)
                        {
                            sb.Append(text.TextToken.ValueText);
                        }
                        else
                        {
                            break;
                        }
                    }

                    messageLiteral = sb.Length > 0 ? sb.ToString() : null;
                }
            }
        }
        else
        {
            exType = expression.ToString();
        }

        var isInCatch = throwNode.Ancestors().OfType<CatchClauseSyntax>().Any();
        var containingMethod = GetContainingMemberName(throwNode);
        var lineSpan = throwNode.GetLocation().GetLineSpan();
        return new ThrowSiteInfo(path, lineSpan.StartLinePosition.Line + 1, lineSpan.StartLinePosition.Character + 1, exType, containingMethod, isInCatch, messageLiteral);
    }

    /// <summary>
    /// Finds all object creation sites (new T(...) and new(...)) for a given type name,
    /// optionally filtered by file or project.
    /// </summary>
    public async Task<List<ObjectCreationSite>> FindObjectCreationSitesAsync(string typeName, string? filePath = null, string? projectName = null, bool sortByFrequency = false, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var results = new List<ObjectCreationSite>();
        foreach (var doc in GetDocuments(solution, filePath, projectName))
        {
            if (doc?.FilePath == null)
            {
                continue;
            }

            var root = await doc.GetSyntaxRootAsync(cancellationToken);
            if (root == null)
            {
                continue;
            }

            var path = doc.FilePath;
            foreach (var objCreation in root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
            {
                var createdTypeName = objCreation.Type.ToString();
                var simpleName = createdTypeName.Split('.').LastInOrder().Split('<')[0];
                if (!simpleName.Contains(typeName, StringComparison.OrdinalIgnoreCase) && !createdTypeName.Contains(typeName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var lineSpan = objCreation.GetLocation().GetLineSpan();
                results.Add(new ObjectCreationSite(path, lineSpan.StartLinePosition.Line + 1, lineSpan.StartLinePosition.Character + 1, createdTypeName, GetContainingMemberName(objCreation), objCreation.ArgumentList?.Arguments.Count ?? 0));
            }

            foreach (var implicitCreation in root.DescendantNodes().OfType<ImplicitObjectCreationExpressionSyntax>())
            {
                var inferredType = InferImplicitCreationType(implicitCreation);
                if (inferredType == null)
                {
                    continue;
                }

                var simpleName = inferredType.Split('.').LastInOrder().Split('<')[0];
                if (!simpleName.Contains(typeName, StringComparison.OrdinalIgnoreCase) && !inferredType.Contains(typeName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var lineSpan = implicitCreation.GetLocation().GetLineSpan();
                results.Add(new ObjectCreationSite(path, lineSpan.StartLinePosition.Line + 1, lineSpan.StartLinePosition.Character + 1, inferredType, GetContainingMemberName(implicitCreation), implicitCreation.ArgumentList?.Arguments.Count ?? 0));
            }
        }

        if (sortByFrequency)
        {
            // When searching across the whole solution, rank by how many times each
            // distinct resolved type name appears -> most-instantiated type first
            var freqMap = results.GroupBy(r => r.TypeName, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            results = results.OrderByDescending(r => freqMap[r.TypeName]).ThenBy(r => r.TypeName).ThenBy(r => r.FilePath).ThenBy(r => r.Line).ToList();
        }

        return results;
    }

    private static IEnumerable<Document> GetDocuments(Solution solution, string? filePath, string? projectName)
    {
        if (!string.IsNullOrEmpty(filePath))
        {
            return new[] { DocumentLookup.RequireDocument(solution, filePath) };
        }

        if (!string.IsNullOrEmpty(projectName) && !solution.Projects.Any(p => string.Equals(p.Name, projectName, StringComparison.OrdinalIgnoreCase)))
        {
            throw ProjectLookup.NotFound(projectName, solution);
        }

        return solution.Projects.Where(p => string.IsNullOrEmpty(projectName) || string.Equals(p.Name, projectName, StringComparison.OrdinalIgnoreCase)).SelectMany(p => p.Documents);
    }

    private static string GetContainingMemberName(SyntaxNode node)
    {
        foreach (var ancestor in node.Ancestors())
        {
            if (ancestor is MethodDeclarationSyntax method)
            {
                return method.Identifier.Text;
            }

            if (ancestor is ConstructorDeclarationSyntax ctor)
            {
                return ctor.Identifier.Text;
            }

            if (ancestor is PropertyDeclarationSyntax prop)
            {
                return prop.Identifier.Text;
            }
        }

        return "<unknown>";
    }

    private static string? InferImplicitCreationType(ImplicitObjectCreationExpressionSyntax node)
    {
        // var x = new(...) -> check EqualsValueClause -> VariableDeclaration type
        if (node.Parent is EqualsValueClauseSyntax equals && equals.Parent is VariableDeclaratorSyntax && equals.Parent?.Parent is VariableDeclarationSyntax varDecl)
        {
            var typeSyntax = varDecl.Type;
            if (typeSyntax is not IdentifierNameSyntax { Identifier.Text: "var" })
            {
                return typeSyntax.ToString();
            }
        }

        // x = new(...) -> check AssignmentExpression left side
        if (node.Parent is AssignmentExpressionSyntax assignment)
        {
            return assignment.Left.ToString();
        }

        return null;
    }

    private static readonly string[] TodoKeywords = ["BUG", "FIXME", "HACK", "TODO", "REVIEW", "NOTE"];
    private static readonly Dictionary<string, int> TodoSeverity = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BUG"] = 0,
        ["FIXME"] = 1,
        ["HACK"] = 2,
        ["TODO"] = 3,
        ["REVIEW"] = 4,
        ["NOTE"] = 5
    };

    private static bool ContainsKeywordWithWordBoundary(string text, string keyword)
    {
        // Use regex to match whole words only (word boundary check)
        // This prevents "BUG" from matching in "DEBUGGING"
        var pattern = $@"\b{System.Text.RegularExpressions.Regex.Escape(keyword)}\b";
        return System.Text.RegularExpressions.Regex.IsMatch(text, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    public async Task<List<TodoCommentFinding>> ScanTodoCommentsAsync(string? filePath = null, string? projectName = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var results = new List<TodoCommentFinding>();
        foreach (var doc in GetDocuments(solution, filePath, projectName))
        {
            if (doc?.FilePath == null)
            {
                continue;
            }

            var root = await doc.GetSyntaxRootAsync(cancellationToken);
            if (root == null)
            {
                continue;
            }

            foreach (var token in root.DescendantTokens(descendIntoTrivia: true))
            {
                foreach (var trivia in token.LeadingTrivia.Concat(token.TrailingTrivia))
                {
                    string? commentText = null;
                    if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                    {
                        commentText = trivia.ToFullString();
                    }

                    if (commentText == null)
                    {
                        continue;
                    }

                    var lineSpan = trivia.GetLocation().GetLineSpan();
                    var lineNum = lineSpan.StartLinePosition.Line + 1;
                    foreach (var keyword in TodoKeywords)
                    {
                        if (ContainsKeywordWithWordBoundary(commentText, keyword))
                        {
                            results.Add(new TodoCommentFinding(doc.FilePath, lineNum, keyword.ToUpperInvariant(), commentText.Trim()));
                            break; // Only report one keyword per comment
                        }
                    }
                }
            }
        }

        return results.OrderBy(r => TodoSeverity.TryGetValue(r.Kind, out var sev) ? sev : 99).ThenBy(r => r.FilePath).ThenBy(r => r.Line).ToList();
    }

    /// <summary>
    /// Finds all usages of a named attribute across the solution, optionally scoped to a
    /// project or file. Matches both "Foo" and "FooAttribute" spelling variants.
    /// </summary>
    public async Task<List<AttributeUsageSite>> FindAttributeUsagesAsync(string attributeName, string? projectName = null, string? filePath = null, bool includeTests = true, string? hasAttribute = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        // Optional co-attribute filter: the owning declaration must ALSO carry hasAttribute, matched
        // exactly like attributeName (last dotted segment, trailing "Attribute" optional).
        string? hasBare = null;
        if (!string.IsNullOrWhiteSpace(hasAttribute))
        {
            var hasName = hasAttribute.Trim('[', ']');
            var hasLast = hasName.Contains('.') ? hasName[(hasName.LastIndexOf('.') + 1)..] : hasName;
            hasBare = hasLast.EndsWith("Attribute", StringComparison.Ordinal) ? hasLast[..^9] : hasLast;
        }

        // Normalise: strip leading [ / trailing ] if user typed e.g. "[Authorize]"
        var name = attributeName.Trim('[', ']');
        // Build both canonical forms: "Authorize" and "AuthorizeAttribute"
        // A qualified query ("System.ObsoleteAttribute", "NUnit.Framework.TestFixture") is compared on
        // its last dotted segment, because the source side below compares attr.Name's last segment too.
        var lastSegment = name.Contains('.') ? name[(name.LastIndexOf('.') + 1)..] : name;
        var bare = lastSegment.EndsWith("Attribute", StringComparison.Ordinal) ? lastSegment[..^9] : lastSegment;
        var full = bare + "Attribute";
        IEnumerable<Document?> documents;
        if (!string.IsNullOrEmpty(filePath))
        {
            documents = ScopedDocumentLookup.RequireDocuments(solution, filePath, null, ProjectNameMatch.Exact);
        }
        else if (!string.IsNullOrEmpty(projectName))
        {
            var proj = ProjectLookup.FindProject(solution, projectName, ignoreCase: true) ?? throw ProjectLookup.NotFound(projectName, solution);
            documents = proj.Documents.Cast<Document?>();
        }
        else
        {
            documents = solution.Projects.Where(p => includeTests || !TestProjectCheck.IsTestProject(p)).SelectMany(p => p.Documents).Cast<Document?>();
        }

        var results = new List<AttributeUsageSite>();
        foreach (var doc in documents)
        {
            if (doc == null)
            {
                continue;
            }

            var root = await doc.GetSyntaxRootAsync(cancellationToken);
            if (root == null)
            {
                continue;
            }

            var docPath = doc.FilePath ?? doc.Name;
            foreach (var attrList in root.DescendantNodes().OfType<AttributeListSyntax>())
            {
                foreach (var attr in attrList.Attributes)
                {
                    var attrText = attr.Name.ToString().Split('.').LastInOrder();
                    if (!string.Equals(attrText, bare, StringComparison.OrdinalIgnoreCase) && !string.Equals(attrText, full, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // What is the attribute applied to?
                    var parent = attrList.Parent;
                    if (hasBare is not null && !(parent?.ChildNodes().OfType<AttributeListSyntax>().SelectMany(l => l.Attributes).Any(a =>
                    {
                        var t = a.Name.ToString().Split('.').LastInOrder();
                        return string.Equals(t, hasBare, StringComparison.OrdinalIgnoreCase) || string.Equals(t, hasBare + "Attribute", StringComparison.OrdinalIgnoreCase);
                    }) ?? false))
                    {
                        continue;
                    }

                    var(kind, targetName, containingType) = parent switch
                    {
                        MethodDeclarationSyntax m => ("Method", m.Identifier.Text, m.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text ?? ""),
                        PropertyDeclarationSyntax p => ("Property", p.Identifier.Text, p.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text ?? ""),
                        FieldDeclarationSyntax f => ("Field", f.Declaration.Variables.FirstOrDefault()?.Identifier.Text ?? "", f.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text ?? ""),
                        // containingType: null (not "") for top-level declarations -- LocateSymbolAsync's
                        // filter only activates on a non-null containingType, and a top-level type's
                        // symbol.ContainingType is itself null, so passing "" here filtered out every
                        // top-level attribute-usage site (null != "").
                        ClassDeclarationSyntax c => ("Class", c.Identifier.Text, c.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text),
                        InterfaceDeclarationSyntax i => ("Interface", i.Identifier.Text, i.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text),
                        RecordDeclarationSyntax r => ("Record", r.Identifier.Text, r.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text),
                        StructDeclarationSyntax s => ("Struct", s.Identifier.Text, s.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text),
                        EnumDeclarationSyntax e => ("Enum", e.Identifier.Text, e.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text),
                        ParameterSyntax param => ("Parameter", param.Identifier.Text, param.Ancestors().OfType<MethodDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text ?? ""),
                        ConstructorDeclarationSyntax ctor => ("Constructor", ctor.Identifier.Text, ctor.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text ?? ""),
                        _ => ("Unknown", parent?.GetType().Name ?? "", "")};
                    // The symbol facts are filled only when exactly one symbol is declared where this row's target is named
                    // (same-named overloads share the name and the file); otherwise they stay null.
                    // Targets the name lookup cannot find (constructor, parameter, multi-variable field) are read off the semantic model
                    // below; a multi-variable field reports the variable the row names (the first).
                    SyntaxNode? declaredNode = parent switch
                    {
                        ConstructorDeclarationSyntax ctor => ctor,
                        ParameterSyntax param => param,
                        FieldDeclarationSyntax { Declaration.Variables.Count: > 1 } f => f.Declaration.Variables[0],
                        _ => null,
                    };
                    SyntaxToken? nameToken = parent switch
                    {
                        MethodDeclarationSyntax m => m.Identifier,
                        PropertyDeclarationSyntax p => p.Identifier,
                        FieldDeclarationSyntax { Declaration.Variables.Count: 1 } f => f.Declaration.Variables[0].Identifier,
                        BaseTypeDeclarationSyntax t => t.Identifier,
                        _ => null,
                    };
                    SymbolLocation? located = null;
                    if (nameToken is { } token)
                    {
                        var nameLine = token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                        var symbolLocations = (await _symbolNavigationEngine.LocateSymbolAsync(targetName, kind, containingType, null, null, docPath, true, cancellationToken: cancellationToken).ConfigureAwait(false)).Matches;
                        var onNameLine = symbolLocations
                            .Where(l => l.Line == nameLine && PathComparison.Comparer.Equals(l.FilePath, docPath))
                            .Take(2)
                            .ToList();
                        located = onNameLine.Count == 1 ? onNameLine[0] : null;
                    }

                    var symbolId = located?.DocCommentId;
                    var containingNamespace = located?.ContainingNamespace;
                    var owningProject = located?.ProjectName;
                    if (declaredNode is not null
                        && await doc.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is { } model
                        && model.GetDeclaredSymbol(declaredNode, cancellationToken) is { } declared)
                    {
                        // A parameter has no documentation comment ID, so its row carries namespace and project only.
                        symbolId = declared.GetDocumentationCommentId();
                        containingNamespace = declared.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : null;
                        owningProject = doc.Project.Name;
                    }

                    var line = attr.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    results.Add(new AttributeUsageSite(bare, attr.ArgumentList?.Arguments.Select(a => a.ToString()).ToArray() ?? Array.Empty<string>(), symbolId, kind, targetName, containingType ?? "", containingNamespace, owningProject, docPath, line));
                }
            }
        }

        return results.OrderBy(r => r.FilePath).ThenBy(r => r.Line).ToList();
    }

    /// <summary>
    /// Finds all methods whose return type matches returnType using the semantic model.
    /// Uses compilation.GetSymbolsWithName for an initial name-based pre-filter when
    /// the return type is a named type, then falls back to a full solution walk for
    /// primitives and generic types. Each result includes FilePathWrapper, Line, and ContextSnippet
    /// for direct use with inspect_symbol / find_references / get_call_graph.
    /// </summary>
    public async Task<List<SearchResult>> FindMethodsByReturnTypeAsync(string returnType, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var results = new List<SearchResult>();
        var seen = new HashSet<string>();
        var normalised = returnType.Trim();
        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync(cancellationToken);
            if (compilation == null)
            {
                continue;
            }

            // Walk all method symbols in this compilation via the symbol table.
            // GetSymbolsWithName with SymbolFilter.Member returns methods matching the
            // return type's simple name; we then verify via the full type display string.
            // For primitives (int, string, bool, etc.) we fall through to the syntax walk below.
            var methodSymbols = compilation.GetSymbolsWithName(_ => true, SymbolFilter.Member, cancellationToken).OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary && m.Locations.Any(l => l.IsInSource) && (m.ReturnType.Name.Contains(normalised, StringComparison.OrdinalIgnoreCase) || m.ReturnType.ToDisplayString().Contains(normalised, StringComparison.OrdinalIgnoreCase)));
            foreach (var method in methodSymbols)
            {
                var loc = method.Locations.FirstOrDefault(l => l.IsInSource);
                if (loc == null)
                {
                    continue;
                }

                var filePath = loc.SourceTree?.FilePath ?? string.Empty;
                var line = loc.GetLineSpan().StartLinePosition.Line + 1;
                var dedupeKey = filePath + ":" + line;
                if (!seen.Add(dedupeKey))
                {
                    continue;
                }

                string? contextSnippet = null;
                try
                {
                    var src = loc.SourceTree?.GetText(cancellationToken);
                    if (src != null && line <= src.Lines.Count)
                    {
                        contextSnippet = src.Lines[line - 1].ToString().Trim();
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                // non-fatal -> contextSnippet stays null
                }

                results.Add(new SearchResult(FilePath: filePath, MemberName: method.Name, Detail: $"Returns {method.ReturnType.ToDisplayString()}", Line: line, ContextSnippet: contextSnippet));
            }
        }

        return results;
    }

    /// <summary>
    /// Finds all types decorated with a specific attribute using the semantic model.
    /// Resolves both "Foo" and "FooAttribute" spelling variants. Each result includes
    /// FilePathWrapper, Line, and ContextSnippet for direct use with filePath-gated tools.
    /// </summary>
    public async Task<List<SearchResult>> FindTypesByAttributeAsync(string attributeName, bool includeTests = true, string? projectName = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var results = new List<SearchResult>();
        var seen = new HashSet<string>();
        // Normalise: strip brackets if the caller passed "[Authorize]". A qualified query
        // ("NUnit.Framework.TestFixture") keeps its namespace as a resolution filter.
        var name = attributeName.Trim('[', ']');
        var lastDot = name.LastIndexOf('.');
        var namespacePrefix = lastDot > 0 ? name[..lastDot] : null;
        var bare = lastDot >= 0 ? name[(lastDot + 1)..] : name;
        if (bare.EndsWith("Attribute", StringComparison.OrdinalIgnoreCase))
        {
            bare = bare[..^9];
        }

        var full = bare + "Attribute";
        // Scope: projects whose compilations are used to resolve the attribute AND whose documents
        // may contribute reference locations (the attribute may live in a referenced assembly).
        if (!string.IsNullOrEmpty(projectName) && !solution.Projects.Any(p => string.Equals(p.Name, projectName, StringComparison.OrdinalIgnoreCase)))
        {
            throw ProjectLookup.NotFound(projectName, solution);
        }

        var scopeProjects = solution.Projects.Where(p => (includeTests || !TestProjectCheck.IsTestProject(p)) && (string.IsNullOrEmpty(projectName) || string.Equals(p.Name, projectName, StringComparison.OrdinalIgnoreCase))).ToList();
        var scopeIds = scopeProjects.Select(p => p.Id).ToHashSet();
        // Resolve every matching attribute type (source or metadata, any namespace unless the query was
        // qualified). The same attribute resolves again from every project that sees it -> keep one.
        var attributeSymbols = new Dictionary<string, INamedTypeSymbol>();
        foreach (var project in scopeProjects)
        {
            var compilation = await project.GetCompilationAsync(cancellationToken);
            if (compilation == null)
            {
                continue;
            }

            foreach (var candidate in ResolveAttributeTypes(compilation, namespacePrefix, bare, full, cancellationToken))
            {
                attributeSymbols.TryAdd((candidate.ContainingAssembly?.Name ?? string.Empty) + "|" + candidate.ToDisplayString(), candidate);
            }
        }

        foreach (var attrSymbol in attributeSymbols.Values)
        {
            // SymbolFinder.FindReferencesAsync finds all uses of the attribute type,
            // including on classes, methods, properties, etc.
            var references = await SymbolFinder.FindReferencesAsync(attrSymbol, solution, cancellationToken);
            foreach (var refGroup in references)
            {
                foreach (var location in refGroup.Locations)
                {
                    if (!location.Location.IsInSource || !scopeIds.Contains(location.Document.Project.Id))
                    {
                        continue;
                    }

                    var refTree = location.Location.SourceTree;
                    if (refTree == null)
                    {
                        continue;
                    }

                    // Only count real attribute applications: XML-doc crefs and typeof/nameof uses
                    // are references too, but their syntax is not inside an AttributeSyntax name.
                    var root = await refTree.GetRootAsync(cancellationToken);
                    var node = root.FindNode(location.Location.SourceSpan);
                    var attributeNode = node.AncestorsAndSelf().OfType<AttributeSyntax>().FirstInOrderOrDefault();
                    if (attributeNode == null || !attributeNode.Name.Span.Contains(location.Location.SourceSpan))
                    {
                        continue;
                    }

                    var filePath = refTree.FilePath ?? string.Empty;
                    var lineSpan = location.Location.GetLineSpan();
                    var line = lineSpan.StartLinePosition.Line + 1;
                    var dedupeKey = filePath + ":" + line;
                    if (!seen.Add(dedupeKey))
                    {
                        continue;
                    }

                    // Walk up from the attribute usage to find the attributed member name.
                    var memberName = FindAttributedMemberName(node);
                    string? contextSnippet = null;
                    try
                    {
                        var src = refTree.GetText(cancellationToken);
                        if (line <= src.Lines.Count)
                        {
                            contextSnippet = src.Lines[line - 1].ToString().Trim();
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // non-fatal
                    }

                    results.Add(new SearchResult(FilePath: filePath, MemberName: memberName, Detail: $"Has [{bare}] attribute", Line: line, ContextSnippet: contextSnippet));
                }
            }
        }

        return results.OrderBy(r => r.FilePath).ThenBy(r => r.Line).ToList();
    }

    /// <summary>
    /// Resolves every attribute type matching the query in one compilation (source and referenced
    /// assemblies). A qualified query tries the exact metadata name first; otherwise (or when that
    /// misses) the namespace tree is walked and types named <paramref name="full"/> or
    /// <paramref name="bare"/> are collected, optionally restricted to a namespace suffix match.
    /// Only types deriving from System.Attribute are returned.
    /// </summary>
    private static List<INamedTypeSymbol> ResolveAttributeTypes(Compilation compilation, string? namespacePrefix, string bare, string full, CancellationToken cancellationToken)
    {
        var found = new List<INamedTypeSymbol>();
        void Add(INamedTypeSymbol? candidate)
        {
            if (candidate != null && IsAttributeType(candidate) && !found.Contains(candidate, SymbolEqualityComparer.Default))
            {
                found.Add(candidate);
            }
        }

        if (namespacePrefix != null)
        {
            Add(compilation.GetTypeByMetadataName(namespacePrefix + "." + full));
            Add(compilation.GetTypeByMetadataName(namespacePrefix + "." + bare));
            if (found.Count > 0)
            {
                return found;
            }
        }

        var namespaces = new Stack<INamespaceSymbol>();
        namespaces.Push(compilation.GlobalNamespace);
        while (namespaces.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ns = namespaces.Pop();
            var display = namespacePrefix == null ? string.Empty : ns.ToDisplayString();
            if (namespacePrefix == null || display == namespacePrefix || display.EndsWith("." + namespacePrefix, StringComparison.Ordinal))
            {
                foreach (var type in ns.GetTypeMembers(full))
                {
                    Add(type);
                }

                foreach (var type in ns.GetTypeMembers(bare))
                {
                    Add(type);
                }
            }

            foreach (var child in ns.GetNamespaceMembers())
            {
                namespaces.Push(child);
            }
        }

        return found;
    }

    private static bool IsAttributeType(INamedTypeSymbol type)
    {
        for (var baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            if (baseType.Name == "Attribute" && baseType.ContainingNamespace?.ToDisplayString() == "System")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Walks up the syntax tree from an attribute node to find the name of the
    /// type or member the attribute is applied to.
    /// </summary>
    private static string FindAttributedMemberName(SyntaxNode node)
    {
        foreach (var ancestor in node.Ancestors())
        {
            switch (ancestor)
            {
                case MethodDeclarationSyntax m:
                    return m.Identifier.Text;
                case PropertyDeclarationSyntax p:
                    return p.Identifier.Text;
                case FieldDeclarationSyntax f:
                    var first = f.Declaration.Variables.FirstOrDefault();
                    return first?.Identifier.Text ?? "<field>";
                case ClassDeclarationSyntax c:
                    return c.Identifier.Text;
                case InterfaceDeclarationSyntax i:
                    return i.Identifier.Text;
                case RecordDeclarationSyntax r:
                    return r.Identifier.Text;
                case StructDeclarationSyntax s:
                    return s.Identifier.Text;
                case EnumDeclarationSyntax e:
                    return e.Identifier.Text;
                case ConstructorDeclarationSyntax ctor:
                    return ctor.Identifier.Text;
                case ParameterSyntax param:
                    return param.Identifier.Text;
            }
        }

        return "<unknown>";
    }
}

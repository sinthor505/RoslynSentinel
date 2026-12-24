using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Basic.Extraction;

internal static class ExtractionSolutionOps
{
    // General (MCP SDK) attributes always stripped from the Impl; repo-specific names come from the caller's stripAttributes list.
    internal static readonly IReadOnlySet<string> ToolsOnlyAttributeNames = new HashSet<string> { "McpServerToolType", "McpServerTool", "Description" };

    internal static string NewSentinelName(string typeName, IReadOnlySet<string> takenNames)
    {
        while (true)
        {
            var candidate = typeName + "_" + NewRandomSuffix();
            if (!takenNames.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    // Eight random characters from 0-9a-z; the sentinel class name and a renamed wrapper field both append it.
    internal static string NewRandomSuffix()
    {
        const string alphabet = "0123456789abcdefghijklmnopqrstuvwxyz";
        var chars = new char[8];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = alphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(alphabet.Length)];
        }

        return new string(chars);
    }

    internal static Task<Solution> RenameTypeAsync(Solution solution, INamedTypeSymbol type, string newName, CancellationToken cancellationToken)
    {
        // Comments and strings are left alone: Roslyn's renamer would otherwise rewrite unrelated
        // string/comment substrings that merely contain the old type name.
        var renameOptions = new Microsoft.CodeAnalysis.Rename.SymbolRenameOptions
        {
            RenameInComments = false,
            RenameInStrings = false,
        };
        return Microsoft.CodeAnalysis.Rename.Renamer.RenameSymbolAsync(solution, type, renameOptions, newName, cancellationToken);
    }

    internal static async Task<DocumentChangeSet> DiffAsync(Solution original, Solution changed, string? solutionRoot, CancellationToken cancellationToken)
    {
        var result = new DocumentChangeSet();
        foreach (var projectChange in changed.GetChanges(original).GetProjectChanges())
        {
            var removedIds = projectChange.GetRemovedDocuments().ToList();
            if (removedIds.Count > 0)
            {
                var removedName = original.GetDocument(removedIds[0])?.Name ?? removedIds[0].ToString();
                throw new InvalidOperationException($"Document '{removedName}' was removed; DiffAsync does not support removed documents.");
            }

            foreach (var id in projectChange.GetChangedDocuments())
            {
                var oldText = (await original.GetDocument(id)!.GetTextAsync(cancellationToken)).ToString();
                var doc = changed.GetDocument(id)!;
                var newText = (await doc.GetTextAsync(cancellationToken)).ToString();
                // Roslyn flags a document as changed after a text-identical round trip; skip those.
                if (string.Equals(oldText, newText, StringComparison.Ordinal))
                {
                    continue;
                }

                var key = new FilePathWrapper(doc.FilePath ?? doc.Name, solutionRoot);
                result[key] = newText;
            }

            foreach (var id in projectChange.GetAddedDocuments())
            {
                var doc = changed.GetDocument(id)!;
                var key = new FilePathWrapper(doc.FilePath ?? doc.Name, solutionRoot);
                result[key] = (await doc.GetTextAsync(cancellationToken)).ToString();
            }
        }

        return result;
    }

    internal static async Task<Solution> AddImplDocumentAsync(Solution solution, DocumentId sourceDocument, string sentinelName, string targetClassName, IReadOnlyList<string> rootMethodNames, CancellationToken cancellationToken, IReadOnlySet<string>? stripAttributeNames = null)
    {
        var document = solution.GetDocument(sourceDocument) ?? throw new InvalidOperationException("The source document is not part of the solution.");
        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax ?? throw new InvalidOperationException($"Document '{document.Name}' has no C# syntax tree.");
        var model = await document.GetSemanticModelAsync(cancellationToken) ?? throw new InvalidOperationException($"Document '{document.Name}' has no semantic model.");
        var sentinel = NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.ValueText == sentinelName).ToList(), "class", sentinelName)
            ?? throw new InvalidOperationException($"Sentinel class '{sentinelName}' was not found in '{document.Name}'.");
        var directory = Path.GetDirectoryName(document.FilePath) ?? throw new InvalidOperationException($"Document '{document.Name}' has no file path.");
        var path = Path.Combine(directory, targetClassName + ".cs");
        if (!solution.GetDocumentIdsWithFilePath(path).IsEmpty)
        {
            throw new InvalidOperationException($"A document already exists at '{path}'.");
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        var allText = sourceText.ToString();
        var eol = allText.Contains("\r\n") ? "\r\n" : allText.Contains('\n') ? "\n" : "\r\n";
        var implClass = StripToolsOnlyAttributes(TrimConstructorTails(TrimToReachable(sentinel, model, rootMethodNames)), stripAttributeNames ?? new HashSet<string>());
        var classText = RetargetSentinelName(implClass, sentinelName, targetClassName).TrimStart('\r', '\n').TrimEnd();
        // Usings of the compilation unit and the enclosing namespace, minus global usings.
        var ns = sentinel.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
        var usings = root.Usings.Concat(ns?.Usings ?? Enumerable.Empty<UsingDirectiveSyntax>()).Where(u => u.GlobalKeyword.IsKind(SyntaxKind.None)).ToList();
        Document AddImpl(IReadOnlyList<UsingDirectiveSyntax> kept, string body) =>
            document.Project.AddDocument(targetClassName + ".cs", SourceText.From(BuildImplFileText(kept, ns, body, eol), sourceText.Encoding ?? Encoding.UTF8), document.Folders, path);

        // Unused usings are found on a probe that names the target class everywhere: the ILogger<Source> the real file keeps
        // does not bind while the source class carries the sentinel name.
        var probe = AddImpl(usings, implClass.ToFullString().Replace(sentinelName, targetClassName).TrimStart('\r', '\n').TrimEnd());
        var unused = await FindUnusedUsingPositionsAsync(probe, cancellationToken);
        return AddImpl(usings.Where((_, i) => !unused.Contains(i)).ToList(), classText).Project.Solution;
    }

    // Positions (in the compilation unit's using list) of the plain namespace usings the document does not need. Static and alias usings are never reported.
    // Nothing is reported when the document has compile errors (a name that fails to bind makes its using look unused) or holds inactive #if code (which may need the using in another configuration).
    private static async Task<IReadOnlySet<int>> FindUnusedUsingPositionsAsync(Document document, CancellationToken cancellationToken)
    {
        var none = new HashSet<int>();
        if (await document.GetSyntaxRootAsync(cancellationToken) is not CompilationUnitSyntax root
            || await document.GetSemanticModelAsync(cancellationToken) is not { } model
            || root.DescendantTrivia().Any(t => t.IsKind(SyntaxKind.DisabledTextTrivia)))
        {
            return none;
        }

        var diagnostics = model.GetDiagnostics(cancellationToken: cancellationToken);
        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return none;
        }

        // CS8019 ignores documentation-comment crefs unless the project generates documentation, so those namespaces are collected here.
        var crefNamespaces = root.DescendantNodes(descendIntoTrivia: true).OfType<CrefSyntax>()
            .SelectMany(cref => cref.DescendantNodesAndSelf().OfType<SimpleNameSyntax>())
            .SelectMany(name =>
            {
                var info = model.GetSymbolInfo(name, cancellationToken);
                return info.Symbol is { } single ? [single] : info.CandidateSymbols;
            })
            .Select(symbol => symbol.ContainingNamespace?.ToDisplayString())
            .ToHashSet();

        var unusedStarts = diagnostics.Where(d => d.Id == "CS8019").Select(d => d.Location.SourceSpan.Start).ToHashSet();
        return Enumerable.Range(0, root.Usings.Count)
            .Where(i =>
            {
                var directive = root.Usings[i];
                return directive.Alias is null
                    && directive.StaticKeyword.IsKind(SyntaxKind.None)
                    && unusedStarts.Contains(directive.SpanStart)
                    && directive.Name is { } name
                    && !crefNamespaces.Contains(model.GetSymbolInfo(name, cancellationToken).Symbol?.ToDisplayString());
            })
            .ToHashSet();
    }

    /// <summary>
    /// Returns the class text with every sentinel occurrence renamed to the target class name, except a sentinel used as a
    /// type argument in a field type or a constructor parameter type (ILogger&lt;Sentinel&gt;): that keeps the original source
    /// class name, because the source's pass-through `new Target(..., logger)` still hands over an ILogger&lt;Source&gt;.
    /// </summary>
    private static string RetargetSentinelName(ClassDeclarationSyntax implClass, string sentinelName, string targetClassName)
    {
        // NewSentinelName builds "<typeName>_<8 chars>", so the source class name is the sentinel minus its last 9 characters.
        var sourceClassName = sentinelName[..^9];
        var text = implClass.ToFullString();
        var textStart = implClass.FullSpan.Start;
        var keepAsSource = implClass.DescendantTokens()
            .Where(t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == sentinelName && IsTypeArgumentOfFieldOrConstructorParameterType(t))
            .Select(t => t.Span.Start - textStart)
            .ToHashSet();

        var builder = new StringBuilder(text.Length);
        var position = 0;
        while (position < text.Length)
        {
            var index = text.IndexOf(sentinelName, position, StringComparison.Ordinal);
            if (index < 0)
            {
                break;
            }

            builder.Append(text, position, index - position);
            builder.Append(keepAsSource.Contains(index) ? sourceClassName : targetClassName);
            position = index + sentinelName.Length;
        }

        builder.Append(text, position, text.Length - position);
        return builder.ToString();
    }

    private static bool IsTypeArgumentOfFieldOrConstructorParameterType(SyntaxToken token)
    {
        var node = token.Parent;
        if (node is null || !node.Ancestors().OfType<TypeArgumentListSyntax>().Any())
        {
            return false;
        }

        foreach (var ancestor in node.Ancestors())
        {
            if (ancestor is FieldDeclarationSyntax field)
            {
                return field.Declaration.Type.Span.Contains(token.Span);
            }

            if (ancestor is ParameterSyntax parameter)
            {
                return parameter.Parent?.Parent is ConstructorDeclarationSyntax && parameter.Type is { } type && type.Span.Contains(token.Span);
            }
        }

        return false;
    }

    // The usings, then the sentinel's namespace in the same form, then the class.
    private static string BuildImplFileText(IReadOnlyList<UsingDirectiveSyntax> usings, BaseNamespaceDeclarationSyntax? ns, string classText, string eol)
    {
        var sb = new StringBuilder();
        foreach (var u in usings)
        {
            sb.Append(u.ToString()).Append(eol);
        }

        if (usings.Count > 0)
        {
            sb.Append(eol);
        }

        if (ns is null)
        {
            return sb.Append(classText).Append(eol).ToString();
        }

        if (ns is FileScopedNamespaceDeclarationSyntax)
        {
            return sb.Append("namespace ").Append(ns.Name).Append(';').Append(eol).Append(eol).Append(classText).Append(eol).ToString();
        }

        return sb.Append("namespace ").Append(ns.Name).Append(eol).Append('{').Append(eol).Append(classText).Append(eol).Append('}').Append(eol).ToString();
    }

    // True when the attribute's simple name is in the always-stripped set or in the caller's list; a name matches with or without the "Attribute" suffix.
    private static bool IsStrippedAttribute(AttributeSyntax attribute, IReadOnlySet<string> callerNames)
    {
        var simple = attribute.Name switch
        {
            QualifiedNameSyntax qualified => qualified.Right,
            AliasQualifiedNameSyntax aliased => aliased.Name,
            SimpleNameSyntax name => name,
            _ => null,
        };
        var id = simple?.Identifier.ValueText;
        if (id is null)
        {
            return false;
        }

        const string suffix = "Attribute";
        var bare = id.EndsWith(suffix, StringComparison.Ordinal) ? id[..^suffix.Length] : id;
        return Listed(ToolsOnlyAttributeNames) || Listed(callerNames);

        bool Listed(IReadOnlySet<string> names) => names.Contains(id) || names.Contains(bare) || names.Contains(bare + suffix);
    }

    // Removes the always-stripped and caller-listed attributes from the class, its methods and their parameters: a mixed list loses just the matching attributes, a fully matching list is removed.
    private static ClassDeclarationSyntax StripToolsOnlyAttributes(ClassDeclarationSyntax cls, IReadOnlySet<string> callerNames)
    {
        bool Stripped(AttributeSyntax attribute) => IsStrippedAttribute(attribute, callerNames);
        var mixed = cls.DescendantNodes().OfType<AttributeListSyntax>().Where(l => l.Attributes.Any(Stripped) && !l.Attributes.All(Stripped)).ToList();
        cls = cls.ReplaceNodes(mixed, (original, _) =>
        {
            var kept = original.Attributes;
            for (var i = kept.Count - 1; i >= 0; i--)
            {
                if (Stripped(kept[i]))
                {
                    kept = kept.RemoveAt(i);
                }
            }

            return original.WithAttributes(kept);
        });
        var annotation = new SyntaxAnnotation("StrippedAttributeList");
        var whole = cls.DescendantNodes().OfType<AttributeListSyntax>().Where(l => l.Attributes.All(Stripped)).ToList();
        cls = cls.ReplaceNodes(whole, (original, _) => original.WithAdditionalAnnotations(annotation));
        while (cls.GetAnnotatedNodes(annotation).FirstInOrderOrDefault() is AttributeListSyntax list)
        {
            // The next token has its own indentation, so the removed list's leading trivia (indent, comments) is handed to it instead of being kept beside it.
            var next = list.GetLastToken().GetNextToken();
            if (!next.IsKind(SyntaxKind.None))
            {
                var nextIsPlain = next.LeadingTrivia.All(t => t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia));
                cls = cls.ReplaceToken(next, next.WithLeadingTrivia(nextIsPlain ? list.GetLeadingTrivia() : list.GetLeadingTrivia().AddRange(next.LeadingTrivia)));
                list = (AttributeListSyntax)cls.GetAnnotatedNodes(annotation).FirstInOrder();
            }

            cls = cls.RemoveNode(list, SyntaxRemoveOptions.KeepNoTrivia) ?? cls;
        }

        return cls;
    }

    // Dropping a constructor's assignments can leave a blank line before its closing brace; keep only the brace's indentation.
    private static ClassDeclarationSyntax TrimConstructorTails(ClassDeclarationSyntax cls)
    {
        var bodies = cls.Members.OfType<ConstructorDeclarationSyntax>().Select(c => c.Body).OfType<BlockSyntax>().ToList();
        return cls.ReplaceNodes(bodies, (original, _) =>
        {
            var close = original.CloseBraceToken;
            var leading = close.LeadingTrivia;
            if (!close.GetPreviousToken().TrailingTrivia.Any(SyntaxKind.EndOfLineTrivia) || !leading.Any(SyntaxKind.EndOfLineTrivia)
                || !leading.All(t => t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia)))
            {
                return original;
            }

            var indent = leading[^1].IsKind(SyntaxKind.WhitespaceTrivia) ? SyntaxFactory.TriviaList(leading[^1]) : default;
            return original.WithCloseBraceToken(close.WithLeadingTrivia(indent));
        });
    }

    // Keeps the members reachable from the roots (overloads of the named methods plus every constructor); fields that constructors only assign are dropped with those assignments.
    private static ClassDeclarationSyntax TrimToReachable(ClassDeclarationSyntax cls, SemanticModel model, IReadOnlyList<string> rootMethodNames)
    {
        var memberOf = DeclaredMembers(cls, model);
        var roots = cls.Members.Where(m => m is ConstructorDeclarationSyntax || (m is MethodDeclarationSyntax method && rootMethodNames.Contains(method.Identifier.ValueText))).ToList();
        var assignments = FindConstructorAssignments(cls, model, memberOf);
        // Optimistic start: every constructor-assigned field is droppable; a field reached any other way is taken back and the closure recomputed.
        var dropped = new HashSet<ISymbol>(assignments.Select(a => a.Field), SymbolEqualityComparer.Default);
        HashSet<MemberDeclarationSyntax> kept;
        while (true)
        {
            var skipped = assignments.Where(a => dropped.Contains(a.Field)).Select(a => (SyntaxNode)a.Statement).ToHashSet();
            kept = ReachableMembers(model, memberOf, roots, skipped);
            if (dropped.RemoveWhere(f => kept.Contains(memberOf[f])) == 0)
            {
                break;
            }
        }

        var remove = cls.Members.Where(m => !kept.Contains(m)).Cast<SyntaxNode>().Concat(assignments.Where(a => dropped.Contains(a.Field)).Select(a => (SyntaxNode)a.Statement)).ToList();
        return cls.RemoveNodes(remove, SyntaxRemoveOptions.KeepNoTrivia) ?? cls;
    }

    // Every declared symbol of the class's direct members (a field or event-field declaration can hold several) mapped to its member.
    private static Dictionary<ISymbol, MemberDeclarationSyntax> DeclaredMembers(ClassDeclarationSyntax cls, SemanticModel model)
    {
        var result = new Dictionary<ISymbol, MemberDeclarationSyntax>(SymbolEqualityComparer.Default);
        foreach (var member in cls.Members)
        {
            var symbols = new List<ISymbol?>();
            if (member is BaseFieldDeclarationSyntax field)
            {
                symbols.AddRange(field.Declaration.Variables.Select(v => model.GetDeclaredSymbol(v)));
            }
            else
            {
                symbols.Add(model.GetDeclaredSymbol(member));
            }

            foreach (var symbol in symbols)
            {
                if (symbol is not null)
                {
                    result[symbol] = member;
                }
            }
        }

        return result;
    }

    // Statements of the form `field = expr;` / `this.field = expr;` sitting in a block of a constructor body (not inside a lambda or local function).
    private static List<(ExpressionStatementSyntax Statement, ISymbol Field)> FindConstructorAssignments(ClassDeclarationSyntax cls, SemanticModel model, IReadOnlyDictionary<ISymbol, MemberDeclarationSyntax> memberOf)
    {
        var result = new List<(ExpressionStatementSyntax Statement, ISymbol Field)>();
        foreach (var ctor in cls.Members.OfType<ConstructorDeclarationSyntax>())
        {
            foreach (var statement in ctor.DescendantNodes().OfType<ExpressionStatementSyntax>())
            {
                if (statement.Parent is not BlockSyntax || statement.Expression is not AssignmentExpressionSyntax assignment || !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression))
                {
                    continue;
                }

                if (statement.Ancestors().TakeWhile(a => a != ctor).Any(a => a is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                {
                    continue;
                }

                var target = assignment.Left is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } access ? access.Name : assignment.Left as IdentifierNameSyntax;
                if (target is not null && model.GetSymbolInfo(target).Symbol is IFieldSymbol field && memberOf.ContainsKey(field.OriginalDefinition))
                {
                    result.Add((statement, field.OriginalDefinition));
                }
            }
        }

        return result;
    }

    // Fixpoint over simple names in kept members (bodies, initializers, attributes), resolved on the sentinel's semantic model; skipped nodes are not scanned.
    private static HashSet<MemberDeclarationSyntax> ReachableMembers(SemanticModel model, IReadOnlyDictionary<ISymbol, MemberDeclarationSyntax> memberOf, IReadOnlyList<MemberDeclarationSyntax> roots, IReadOnlySet<SyntaxNode> skipped)
    {
        var kept = new HashSet<MemberDeclarationSyntax>(roots);
        var work = new Stack<MemberDeclarationSyntax>(roots);
        while (work.Count > 0)
        {
            var member = work.Pop();
            foreach (var name in member.DescendantNodes(n => !skipped.Contains(n)).OfType<SimpleNameSyntax>())
            {
                var info = model.GetSymbolInfo(name);
                var symbols = info.Symbol is { } single ? [single] : info.CandidateSymbols;
                foreach (var symbol in symbols)
                {
                    // Walk outwards so a member of a nested type or a nested type's constructor keeps the nested type.
                    for (ISymbol? current = symbol.OriginalDefinition; current is not null; current = current.ContainingSymbol)
                    {
                        if (memberOf.TryGetValue(current, out var target))
                        {
                            if (kept.Add(target))
                            {
                                work.Push(target);
                            }

                            break;
                        }
                    }
                }
            }
        }

        return kept;
    }

    internal static async Task<Solution> ForwardMethodsAsync(Solution solution, DocumentId sourceDocument, string sentinelName, IReadOnlyList<string> methodNames, string targetClassName, string implFieldName, string eol, CancellationToken cancellationToken)
    {
        var document = solution.GetDocument(sourceDocument) ?? throw new InvalidOperationException("The source document is not part of the solution.");
        var root = await document.GetSyntaxRootAsync(cancellationToken) ?? throw new InvalidOperationException($"Document '{document.Name}' has no C# syntax tree.");
        var sentinel = NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.ValueText == sentinelName).ToList(), "class", sentinelName)
            ?? throw new InvalidOperationException($"Sentinel class '{sentinelName}' was not found in '{document.Name}'.");
        var names = new HashSet<string>(methodNames);
        var members = new List<MemberDeclarationSyntax>();
        foreach (var member in sentinel.Members)
        {
            members.Add(member is MethodDeclarationSyntax method && names.Contains(method.Identifier.ValueText) ? ForwardMethod(method, implFieldName, targetClassName, eol) : member);
        }

        var constructorIndex = members.FindIndex(m => m is ConstructorDeclarationSyntax c && !c.Modifiers.Any(SyntaxKind.StaticKeyword));
        if (constructorIndex >= 0)
        {
            members[constructorIndex] = AppendImplAssignment((ConstructorDeclarationSyntax)members[constructorIndex], implFieldName, targetClassName, eol);
        }

        var indent = sentinel.Members.Count > 0 ? IndentOf(sentinel.Members[0]) : IndentOf(sentinel) + "    ";
        var initializer = constructorIndex >= 0 ? string.Empty : $" = new {targetClassName}()";
        var lastFieldIndex = members.FindLastIndex(m => m is FieldDeclarationSyntax);
        var trailing = lastFieldIndex >= 0 ? SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(eol)) : SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(eol), SyntaxFactory.EndOfLine(eol));
        var field = SyntaxFactory.ParseMemberDeclaration($"private readonly {targetClassName} {implFieldName}{initializer};")!
            .WithLeadingTrivia(SyntaxFactory.Whitespace(indent))
            .WithTrailingTrivia(trailing);
        members.Insert(lastFieldIndex + 1, field);
        var newRoot = root.ReplaceNode(sentinel, sentinel.WithMembers(SyntaxFactory.List(members)));
        return solution.WithDocumentSyntaxRoot(sourceDocument, newRoot);
    }

    // Whitespace that precedes the node on its first line.
    private static string IndentOf(SyntaxNode node)
    {
        var last = node.GetLeadingTrivia().LastInOrderOrDefault();
        return last.IsKind(SyntaxKind.WhitespaceTrivia) ? last.ToString() : string.Empty;
    }

    // Replaces the method body with the expression body of BuildForwarder's output (a plain call, so an async method returns the impl's task), dropping "async".
    // BuildForwarder already mirrors generics (explicit type arguments) and ref/out/in at the call; abstract/extern methods are left alone.
    private static MethodDeclarationSyntax ForwardMethod(MethodDeclarationSyntax method, string implFieldName, string targetClassName, string eol)
    {
        if (method.Body == null && method.ExpressionBody == null)
        {
            return method;
        }

        var receiver = method.Modifiers.Any(SyntaxKind.StaticKeyword) ? targetClassName : implFieldName;
        var parsed = SyntaxFactory.ParseMemberDeclaration(MoveMemberTextEdits.BuildForwarder(method, receiver, false, targetClassName, eol)) as MethodDeclarationSyntax;
        if (parsed?.ExpressionBody is not { } forwarder)
        {
            throw new InvalidOperationException($"Could not build a forwarding body for method '{method.Identifier.ValueText}'.");
        }

        var oldTail = (SyntaxNode?)method.Body ?? method.ExpressionBody!;
        var previous = oldTail.GetFirstToken().GetPreviousToken();
        var semicolonTrivia = method.Body != null ? method.Body.CloseBraceToken.TrailingTrivia : method.SemicolonToken.TrailingTrivia;
        var result = method;
        if (previous.TrailingTrivia.All(t => t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia)))
        {
            result = result.ReplaceToken(previous, previous.WithTrailingTrivia(SyntaxFactory.Space));
        }

        result = result.WithBody(null)
            .WithExpressionBody(forwarder.WithArrowToken(forwarder.ArrowToken.WithLeadingTrivia(default(SyntaxTriviaList))))
            .WithSemicolonToken(parsed.SemicolonToken.WithTrailingTrivia(semicolonTrivia));
        var asyncIndex = result.Modifiers.IndexOf(SyntaxKind.AsyncKeyword);
        if (asyncIndex < 0)
        {
            return result;
        }

        var asyncToken = result.Modifiers[asyncIndex];
        var modifiers = result.Modifiers.RemoveAt(asyncIndex);
        if (asyncToken.LeadingTrivia.Count == 0)
        {
            return result.WithModifiers(modifiers);
        }

        // "async" carried the member's indentation/doc comment when it was the first token: hand that trivia to the next token.
        if (asyncIndex < modifiers.Count)
        {
            return result.WithModifiers(modifiers.Replace(modifiers[asyncIndex], modifiers[asyncIndex].WithLeadingTrivia(asyncToken.LeadingTrivia.AddRange(modifiers[asyncIndex].LeadingTrivia))));
        }

        return result.WithModifiers(modifiers).WithReturnType(result.ReturnType.WithLeadingTrivia(asyncToken.LeadingTrivia.AddRange(result.ReturnType.GetLeadingTrivia())));
    }

    // Appends "<field> = new <Target>(<ctor parameter names>);" as the last statement; an expression-bodied constructor is turned into a block first.
    private static ConstructorDeclarationSyntax AppendImplAssignment(ConstructorDeclarationSyntax constructor, string implFieldName, string targetClassName, string eol)
    {
        var arguments = string.Join(", ", constructor.ParameterList.Parameters.Select(p => p.Identifier.Text));
        var assignment = SyntaxFactory.ParseStatement($"{implFieldName} = new {targetClassName}({arguments});");
        var constructorIndent = SyntaxFactory.Whitespace(IndentOf(constructor));
        var innerIndent = SyntaxFactory.Whitespace(IndentOf(constructor) + "    ");
        var newline = SyntaxFactory.EndOfLine(eol);
        assignment = assignment.WithLeadingTrivia(innerIndent).WithTrailingTrivia(newline);
        if (constructor.ExpressionBody is { } expressionBody)
        {
            var previous = expressionBody.GetFirstToken().GetPreviousToken();
            var original = SyntaxFactory.ExpressionStatement(expressionBody.Expression.WithoutTrivia()).WithLeadingTrivia(innerIndent).WithTrailingTrivia(newline);
            var block = SyntaxFactory.Block(
                SyntaxFactory.Token(SyntaxKind.OpenBraceToken).WithLeadingTrivia(constructorIndent).WithTrailingTrivia(newline),
                SyntaxFactory.List([original, assignment]),
                SyntaxFactory.Token(SyntaxKind.CloseBraceToken).WithLeadingTrivia(constructorIndent).WithTrailingTrivia(constructor.SemicolonToken.TrailingTrivia));
            return constructor.ReplaceToken(previous, previous.WithTrailingTrivia(newline))
                .WithExpressionBody(null).WithSemicolonToken(default).WithBody(block);
        }

        var body = constructor.Body ?? throw new InvalidOperationException($"Constructor of '{constructor.Identifier.ValueText}' has no body.");
        var lastBefore = body.Statements.Count > 0 ? body.Statements[^1].GetLastToken() : body.OpenBraceToken;
        if (!lastBefore.TrailingTrivia.Any(SyntaxKind.EndOfLineTrivia) && !body.CloseBraceToken.LeadingTrivia.Any(SyntaxKind.EndOfLineTrivia))
        {
            // Single-line body such as "{ }": break the line so the new statement and the closing brace each get their own.
            body = body.ReplaceToken(lastBefore, lastBefore.WithTrailingTrivia(newline));
            body = body.WithCloseBraceToken(body.CloseBraceToken.WithLeadingTrivia(constructorIndent));
        }

        return constructor.WithBody(body.AddStatements(assignment));
    }

    private static bool IsInside(Location location, SyntaxNode node) => location.SourceTree == node.SyntaxTree && node.Span.Contains(location.SourceSpan);

    // Explicit implementations (the only way a private member implements an interface) and, defensively, implicit ones.
    private static bool IsInterfaceImplementation(ISymbol symbol)
    {
        var explicitImplementations = symbol switch
        {
            IMethodSymbol method => method.ExplicitInterfaceImplementations.Cast<ISymbol>(),
            IPropertySymbol property => property.ExplicitInterfaceImplementations.Cast<ISymbol>(),
            _ => Enumerable.Empty<ISymbol>(),
        };
        if (explicitImplementations.Any())
        {
            return true;
        }

        var type = symbol.ContainingType;
        return symbol is not IFieldSymbol && type.AllInterfaces.SelectMany(i => i.GetMembers()).Any(m => SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(m), symbol));
    }

    // Private fields, constants, ordinary methods, properties and nested types without overrides, interface implementations or attributes.
    private static bool IsPruneCandidate(ISymbol symbol)
    {
        var kindMatches = symbol is IFieldSymbol or IPropertySymbol or INamedTypeSymbol { DeclaringSyntaxReferences.Length: 1 } || symbol is IMethodSymbol { MethodKind: MethodKind.Ordinary };
        return kindMatches && symbol.DeclaredAccessibility == Accessibility.Private && !symbol.IsOverride && !symbol.IsImplicitlyDeclared && symbol.GetAttributes().IsEmpty && !IsInterfaceImplementation(symbol);
    }

    // Declared symbol and declaration node of each field variable (the declarator), method, property, indexer and nested type directly in the class.
    private static List<(ISymbol Symbol, SyntaxNode Declaration)> CandidateDeclarations(ClassDeclarationSyntax cls, SemanticModel model)
    {
        var result = new List<(ISymbol Symbol, SyntaxNode Declaration)>();
        foreach (var member in cls.Members)
        {
            if (member is FieldDeclarationSyntax field)
            {
                foreach (var variable in field.Declaration.Variables)
                {
                    if (model.GetDeclaredSymbol(variable) is { } variableSymbol)
                    {
                        result.Add((variableSymbol, variable));
                    }
                }
            }
            else if (member is MethodDeclarationSyntax or PropertyDeclarationSyntax or IndexerDeclarationSyntax or BaseTypeDeclarationSyntax or DelegateDeclarationSyntax && model.GetDeclaredSymbol(member) is { } memberSymbol)
            {
                result.Add((memberSymbol, member));
            }
        }

        return result;
    }

    // True when a reference lies outside the member's own declaration, is not inside documentation-comment trivia (a <see cref> does not keep a member alive)
    // and is not the left-hand side of one of the ignored constructor assignments.
    private static async Task<bool> HasOutsideReferenceAsync(Solution solution, ISymbol symbol, SyntaxNode declaration, IReadOnlyList<ExpressionStatementSyntax> ignoredAssignments, CancellationToken cancellationToken)
    {
        var references = await Microsoft.CodeAnalysis.FindSymbols.SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
        return references.SelectMany(r => r.Locations).Any(l => !IsInside(l.Location, declaration) && !IsInDocumentationComment(l.Location, cancellationToken) && !ignoredAssignments.Any(a => IsInside(l.Location, ((AssignmentExpressionSyntax)a.Expression).Left)));
    }

    private static bool IsInDocumentationComment(Location location, CancellationToken cancellationToken)
    {
        if (location.SourceTree is not { } tree)
        {
            return false;
        }

        var token = tree.GetRoot(cancellationToken).FindToken(location.SourceSpan.Start, findInsideTrivia: true);
        return token.Parent?.AncestorsAndSelf().Any(n => n is DocumentationCommentTriviaSyntax) == true;
    }

    // Unreferenced prune candidates of every class in the documents, on the solution's current trees: document, documentation id,
    // declaration node (a field's declarator) and the constructor assignment statements of a field.
    private static async Task<List<(DocumentId Document, string Id, SyntaxNode Declaration, IReadOnlyList<ExpressionStatementSyntax> Assignments)>> ScanUnreferencedAsync(Solution solution, IReadOnlyList<DocumentId> documents, CancellationToken cancellationToken)
    {
        var result = new List<(DocumentId Document, string Id, SyntaxNode Declaration, IReadOnlyList<ExpressionStatementSyntax> Assignments)>();
        foreach (var documentId in documents)
        {
            var document = solution.GetDocument(documentId) ?? throw new InvalidOperationException("A document to scan is not part of the solution.");
            var root = await document.GetSyntaxRootAsync(cancellationToken) ?? throw new InvalidOperationException($"Document '{document.Name}' has no syntax tree.");
            var model = await document.GetSemanticModelAsync(cancellationToken) ?? throw new InvalidOperationException($"Document '{document.Name}' has no semantic model.");
            foreach (var cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                var assignments = FindConstructorAssignments(cls, model, DeclaredMembers(cls, model));
                foreach (var (symbol, declaration) in CandidateDeclarations(cls, model))
                {
                    var docId = symbol.GetDocumentationCommentId();
                    if (docId is null || !IsPruneCandidate(symbol))
                    {
                        continue;
                    }

                    var own = assignments.Where(a => SymbolEqualityComparer.Default.Equals(a.Field, symbol)).Select(a => a.Statement).ToList();
                    if (!await HasOutsideReferenceAsync(solution, symbol, declaration, own, cancellationToken))
                    {
                        result.Add((documentId, docId, declaration, own));
                    }
                }
            }
        }

        return result;
    }

    internal static async Task<IReadOnlySet<string>> FindUnreferencedMembersAsync(Solution solution, IReadOnlyList<DocumentId> documents, CancellationToken cancellationToken)
    {
        var unreferenced = await ScanUnreferencedAsync(solution, documents, cancellationToken);
        return unreferenced.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
    }

    internal static async Task<Solution> PruneAsync(Solution solution, IReadOnlyList<DocumentId> documents, IReadOnlySet<string> preexistingUnreferenced, CancellationToken cancellationToken)
    {
        while (true)
        {
            var scan = await ScanUnreferencedAsync(solution, documents, cancellationToken);
            var candidates = scan.Where(u => !preexistingUnreferenced.Contains(u.Id)).ToList();
            if (candidates.Count == 0)
            {
                return solution;
            }

            foreach (var group in candidates.GroupBy(c => c.Document))
            {
                var root = group.FirstInOrder().Declaration.SyntaxTree.GetRoot(cancellationToken);
                var removedDeclarations = group.Select(c => c.Declaration).ToHashSet();
                var remove = new HashSet<SyntaxNode>();
                foreach (var candidate in group)
                {
                    remove.UnionWith(candidate.Assignments);
                    // A field declaration loses just the removed variable, or goes entirely when every variable of it is removed.
                    if (candidate.Declaration is VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: FieldDeclarationSyntax field } declaration } && declaration.Variables.All(removedDeclarations.Contains))
                    {
                        remove.Add(field);
                    }
                    else
                    {
                        remove.Add(candidate.Declaration);
                    }
                }

                var newRoot = root.RemoveNodes(remove, SyntaxRemoveOptions.KeepNoTrivia) ?? root;
                solution = solution.WithDocumentSyntaxRoot(group.Key, newRoot);
            }
        }
    }
}

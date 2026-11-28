using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic;

internal static class ExtractionSolutionOps
{
    internal static readonly IReadOnlySet<string> ToolsOnlyAttributeNames = new HashSet<string> { "McpServerToolType", "McpServerTool", "Description" };

    internal static string NewSentinelName(string typeName, IReadOnlySet<string> takenNames)
    {
        const string alphabet = "0123456789abcdefghijklmnopqrstuvwxyz";
        while (true)
        {
            var chars = new char[8];
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = alphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(alphabet.Length)];
            }

            var candidate = typeName + "_" + new string(chars);
            if (!takenNames.Contains(candidate))
            {
                return candidate;
            }
        }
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

    internal static async Task<Solution> AddImplDocumentAsync(Solution solution, DocumentId sourceDocument, string sentinelName, string targetClassName, IReadOnlyList<string> rootMethodNames, CancellationToken cancellationToken)
    {
        var document = solution.GetDocument(sourceDocument) ?? throw new InvalidOperationException("The source document is not part of the solution.");
        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax ?? throw new InvalidOperationException($"Document '{document.Name}' has no C# syntax tree.");
        var model = await document.GetSemanticModelAsync(cancellationToken) ?? throw new InvalidOperationException($"Document '{document.Name}' has no semantic model.");
        var sentinel = root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(c => c.Identifier.ValueText == sentinelName)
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
        var implClass = StripToolsOnlyAttributes(TrimToReachable(sentinel, model, rootMethodNames));
        var classText = implClass.ToFullString().Replace(sentinelName, targetClassName).TrimStart('\r', '\n').TrimEnd();
        var fileText = BuildImplFileText(root, sentinel, classText, eol);
        var added = document.Project.AddDocument(targetClassName + ".cs", SourceText.From(fileText, sourceText.Encoding ?? Encoding.UTF8), document.Folders, path);
        return added.Project.Solution;
    }

    // Usings (compilation unit and enclosing namespace, minus global usings), then the sentinel's namespace in the same form, then the class.
    private static string BuildImplFileText(CompilationUnitSyntax root, ClassDeclarationSyntax sentinel, string classText, string eol)
    {
        var ns = sentinel.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault();
        var usings = root.Usings.Concat(ns?.Usings ?? Enumerable.Empty<UsingDirectiveSyntax>()).Where(u => u.GlobalKeyword.IsKind(SyntaxKind.None)).ToList();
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

    private static bool IsToolsOnlyAttribute(AttributeSyntax attribute)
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
        return ToolsOnlyAttributeNames.Contains(id) || (id.EndsWith(suffix, StringComparison.Ordinal) && ToolsOnlyAttributeNames.Contains(id[..^suffix.Length]));
    }

    // Removes tools-only attributes from the class, its methods and their parameters: a mixed list loses just the matching attributes, a fully matching list is removed.
    private static ClassDeclarationSyntax StripToolsOnlyAttributes(ClassDeclarationSyntax cls)
    {
        var mixed = cls.DescendantNodes().OfType<AttributeListSyntax>().Where(l => l.Attributes.Any(IsToolsOnlyAttribute) && !l.Attributes.All(IsToolsOnlyAttribute)).ToList();
        cls = cls.ReplaceNodes(mixed, (original, _) =>
        {
            var kept = original.Attributes;
            for (var i = kept.Count - 1; i >= 0; i--)
            {
                if (IsToolsOnlyAttribute(kept[i]))
                {
                    kept = kept.RemoveAt(i);
                }
            }

            return original.WithAttributes(kept);
        });
        var whole = cls.DescendantNodes().OfType<AttributeListSyntax>().Where(l => l.Attributes.All(IsToolsOnlyAttribute)).ToList();
        return cls.RemoveNodes(whole, SyntaxRemoveOptions.KeepLeadingTrivia) ?? cls;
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

    internal static Task<Solution> ForwardMethodsAsync(Solution solution, DocumentId sourceDocument, string sentinelName, IReadOnlyList<string> methodNames, string targetClassName, string implFieldName, string eol, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 7)
    }

    internal static Task<IReadOnlySet<string>> FindUnreferencedMembersAsync(Solution solution, IReadOnlyList<DocumentId> documents, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 9)
    }

    internal static Task<Solution> PruneAsync(Solution solution, IReadOnlyList<DocumentId> documents, IReadOnlySet<string> preexistingUnreferenced, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 9)
    }
}

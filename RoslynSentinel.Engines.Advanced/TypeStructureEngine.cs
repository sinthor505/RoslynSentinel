using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Advanced;

public record FormatHunk(int StartLine, int EndLine, List<string> ContextBefore, List<string> RemovedLines, List<string> AddedLines, List<string> ContextAfter);
public record FormatPreviewResult(bool Changed, int TotalHunks, List<FormatHunk> Hunks) : IOperationResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => false;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => Changed ? ResultStatus.Success : ResultStatus.AlreadyInState;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => null;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => null;
}

/// <summary>Type-level and whole-document refactorings used by the Advanced flavor.</summary>
public class TypeStructureEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public TypeStructureEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    private static readonly string[] separator = new[]
    {
        "\r\n",
        "\r",
        "\n"
    };

    public async Task<DocumentChangeSet> MoveTypeToFileAsync(FilePathWrapper filePath, string typeName, string? targetFolder = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var typeNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireDeclared<BaseTypeDeclarationSyntax>(root, typeName, t => t.Identifier.Text, "type", nameof(typeName), filePath, MissingTargetKinds.Type);

        // Guard: if the type's name already matches the source file name, it's already in its own file -> nothing to move
        if (string.Equals(typeName, Path.GetFileNameWithoutExtension(document.Name), StringComparison.OrdinalIgnoreCase))
        {
            if (IsDifferentFolder(targetFolder, document.FilePath ?? filePath))
            {
                throw new InvalidArgumentException($"'{typeName}' is already the only type declared in its own file '{Path.GetFileName(document.FilePath ?? filePath)}', so there is nothing to split out. Moving a type does not move files, so targetFolder '{targetFolder}' has no effect here. Options: omit targetFolder (the call then reports no changes), or create the file in the new folder and delete the old one by hand.");
            }

            return new DocumentChangeSet();
        }

        // A nested type becomes a top-level type: qualified Outer.Nested references solution-wide (and in this file) are rewritten first,
        // so the declaration is taken from the rewritten root.
        var referenceEdits = new DocumentChangeSet();
        if (typeNode.Parent is TypeDeclarationSyntax)
        {
            (root, typeNode) = await LiftNestedTypeReferencesAsync(solution, document, root!, typeNode, referenceEdits, cancellationToken);
        }

        var (newRoot, cleanTypeNode) = SplitFileRewriter.BuildSplitFileRoot(root!, typeNode);
        var ns = typeNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
        if (ns != null)
        {
            var newNs = ns is FileScopedNamespaceDeclarationSyntax ? (BaseNamespaceDeclarationSyntax)SyntaxFactory.FileScopedNamespaceDeclaration(ns.Name) : SyntaxFactory.NamespaceDeclaration(ns.Name);
            newRoot = newRoot.AddMembers(newNs.AddMembers(cleanTypeNode));
        }
        else
        {
            newRoot = newRoot.AddMembers(cleanTypeNode);
        }

        var sourceDirectory = Path.GetDirectoryName(document.FilePath ?? filePath);
        var targetDirectory = string.IsNullOrEmpty(targetFolder) ? sourceDirectory : targetFolder;
        var newPath = string.IsNullOrEmpty(targetDirectory) ? $"{typeName}.cs" : Path.Combine(targetDirectory, $"{typeName}.cs");

        var updatedOrig = SplitFileRewriter.RemoveOrphanedRegionDirectives(root!.RemoveNode(typeNode, SyntaxRemoveOptions.KeepNoTrivia)!);
        // Usings are bound with the type already removed from the original: two declarations of a name merge into one symbol and
        // the second one's primary-constructor parameter list is never bound, so its usings would look unused.
        var trimmedProject = document.WithSyntaxRoot(updatedOrig).Project;
        var newDoc = await SplitFileRewriter.RemoveUnusedUsingsAsync(trimmedProject.AddDocument($"{typeName}.cs", newRoot), cancellationToken);
        // The new file is scaffolded by this tool, so it is formatted whole in the resolved line ending (IWorkspaceMutator.ResolveEol).
        // The original is only trimmed and is never formatted: untouched code keeps its layout.
        var sourceText = await document.GetTextAsync(cancellationToken);
        var eol = await _workspaceManager.ResolveEolAsync(document, cancellationToken);
        var formattedNewDoc = await RoslynFormattingHelper.FormatWholeDocumentAsync(newDoc, eol, sourceText, cancellationToken);
        var newContent = (await formattedNewDoc.GetTextAsync(cancellationToken)).ToString();
        // The scaffolded file must end with exactly one EOL, in the resolved line ending (the formatter drops it).
        if (!newContent.EndsWith('\n'))
        {
            newContent += eol;
        }
        var updatedOrigContent = updatedOrig.ToFullString();
        var moveResult = new DocumentChangeSet
        {
            {
                filePath,
                updatedOrigContent
            },
            {
                newPath,
                newContent
            }
        };
        foreach (var referenceEdit in referenceEdits)
        {
            moveResult.TryAdd(referenceEdit.Key, referenceEdit.Value);
        }

        return moveResult;
    }

    // True when targetFolder names a folder other than the source file's directory. An unknown source directory counts as different.
    private static bool IsDifferentFolder(string? targetFolder, string sourceFilePath)
    {
        if (string.IsNullOrWhiteSpace(targetFolder))
        {
            return false;
        }

        var sourceDirectory = Path.GetDirectoryName(sourceFilePath);
        if (string.IsNullOrEmpty(sourceDirectory))
        {
            return true;
        }

        try
        {
            var target = Path.GetFullPath(targetFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var source = Path.GetFullPath(sourceDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return !string.Equals(target, source, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            // An unparseable path cannot be the source folder; report it as different so the refusal names targetFolder.
            return true;
        }
    }

    // Rewrites qualified Outer.Nested references to Nested (adding the using where the file cannot see the namespace) for a nested type that is being lifted to top level.
    // The declaring document's rewritten root and type node are returned (the caller removes the declaration from that root); other documents' new text goes into otherEdits.
    // Limitation: references through a derived type, to a generic containing type, or alias-qualified are left as is (the compile gate then reports them).
    private async Task<(CompilationUnitSyntax Root, BaseTypeDeclarationSyntax TypeNode)> LiftNestedTypeReferencesAsync(Solution solution, Document document, CompilationUnitSyntax root, BaseTypeDeclarationSyntax typeNode, Dictionary<FilePathWrapper, string> otherEdits, CancellationToken cancellationToken)
    {
        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (model?.GetDeclaredSymbol(typeNode, cancellationToken) is not INamedTypeSymbol nested)
        {
            return (root, typeNode);
        }

        var sites = await NestedTypeReferenceLifter.FindSitesAsync(solution, nested, cancellationToken);
        var namespaceName = NestedTypeReferenceLifter.NamespaceNameOrNull(nested);
        foreach (var documentSites in sites.GroupBy(s => s.DocumentId))
        {
            var siteDocument = solution.GetDocument(documentSites.Key);
            if (siteDocument == null)
            {
                continue;
            }

            var documentEol = await _workspaceManager.ResolveEolAsync(siteDocument, cancellationToken);
            var siteList = documentSites.Select(s => (s.Span, s.Kind, s.NeedsUsing, s.QualifyFully, s.KeepQualifier)).ToList();
            if (documentSites.Key == document.Id)
            {
                var (rewrittenRoot, rewrittenType) = NestedTypeReferenceLifter.ApplyRewrites(root, siteList, typeNode, namespaceName, documentEol);
                root = rewrittenRoot;
                typeNode = (BaseTypeDeclarationSyntax)rewrittenType!;
            }
            else if (await siteDocument.GetSyntaxRootAsync(cancellationToken) is CompilationUnitSyntax siteRoot)
            {
                var (rewrittenRoot, _) = NestedTypeReferenceLifter.ApplyRewrites(siteRoot, siteList, null, namespaceName, documentEol);
                otherEdits[siteDocument.FilePath ?? siteDocument.Name] = rewrittenRoot.ToFullString();
            }
        }

        return (root, typeNode);
    }

    public async Task<DocumentChangeSet> ExtractInterfaceAsync(FilePathWrapper filePath, string className, string interfaceName, CancellationToken cancellationToken = default, List<string>? warnings = null)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireClass(root, className, filePath);

        // Extract public instance methods (exclude static, constructors)
        var methods = classNode.Members.OfType<MethodDeclarationSyntax>().Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword)) && !m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword)));
        // Extract public non-static properties with at least a getter
        var properties = classNode.Members.OfType<PropertyDeclarationSyntax>().Where(p => p.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword)) && !p.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword)) && p.AccessorList != null);
        // The interface file root is built from scratch and formatted by FormatNewRootKeepingTriviaAsync: the source's using
        // directives are embedded as existing nodes (header comment, trailing comments and line endings kept byte-exact) and
        // everything else is new structure the formatter lays out. Signature parts reused from the source (types, names,
        // parameter and constraint lists) are stripped of ALL trivia first, so a comment inside a signature is not carried to
        // the interface (as SyncInterfaceToImplementation does).
        static T Strip<T>(T node) where T : SyntaxNode => RoslynFormattingHelper.StripAllTrivia(node);
        static T? StripOrNull<T>(T? node) where T : SyntaxNode => node is null ? null : Strip(node);
        // Only the source member's documentation comments survive onto the interface member; other trivia is dropped.
        static SyntaxTriviaList DocComments(SyntaxNode node) => SyntaxFactory.TriviaList(node.GetLeadingTrivia().Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)));
        // Strip drops every comment inside a signature part, so one warning is recorded per member that lost one.
        // Doc comments and the member's own leading trivia are not signature parts.
        static bool IsCommentTrivia(SyntaxTrivia t) => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia);
        // A return or property type's leading trivia can hold the member's own leading comments, so it is skipped.
        static bool HasSignatureComment(SyntaxNode? node, bool skipLeadingTrivia = false)
        {
            if (node is null) return false;
            var skipped = skipLeadingTrivia ? node.GetLeadingTrivia() : default;
            return node.DescendantTrivia(descendIntoTrivia: true).Any(t => IsCommentTrivia(t) && !skipped.Contains(t));
        }
        if (warnings is not null)
        {
            foreach (var method in methods)
            {
                if (HasSignatureComment(method.ReturnType, skipLeadingTrivia: true) || HasSignatureComment(method.TypeParameterList) || HasSignatureComment(method.ParameterList) || method.ConstraintClauses.Any(c => HasSignatureComment(c)))
                {
                    warnings.Add($"Comments inside the signature of '{method.Identifier.Text}' were not copied to the interface.");
                }
            }
            foreach (var prop in properties)
            {
                if (HasSignatureComment(prop.Type, skipLeadingTrivia: true))
                {
                    warnings.Add($"Comments inside the signature of '{prop.Identifier.Text}' were not copied to the interface.");
                }
            }
        }
        var ifaceMethods = methods.Select(m => (MemberDeclarationSyntax)SyntaxFactory.MethodDeclaration(Strip(m.ReturnType), m.Identifier.WithoutTrivia()).WithTypeParameterList(StripOrNull(m.TypeParameterList)).WithParameterList(Strip(m.ParameterList)).WithConstraintClauses(SyntaxFactory.List(m.ConstraintClauses.Select(c => Strip(c)))).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)).WithLeadingTrivia(DocComments(m)));
        var ifaceProperties = properties.Select(p =>
        {
            // Build interface accessor list: only keep get/set/init that existed in source
            var accessors = p.AccessorList!.Accessors.Select(acc => SyntaxFactory.AccessorDeclaration(acc.Kind()).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)));
            return (MemberDeclarationSyntax)SyntaxFactory.PropertyDeclaration(Strip(p.Type), p.Identifier.WithoutTrivia()).WithAccessorList(SyntaxFactory.AccessorList(SyntaxFactory.List(accessors))).WithLeadingTrivia(DocComments(p));
        });
        var ifaceMembers = ifaceProperties.Concat(ifaceMethods).ToArray();
        var ifaceNode = SyntaxFactory.InterfaceDeclaration(interfaceName).AddModifiers(SyntaxFactory.Token(SyntaxKind.PublicKeyword)).AddMembers(ifaceMembers);
        // Wrap in namespace + usings to produce a compilable file
        var ns = classNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
        var sourceUsings = root!.Usings;
        CompilationUnitSyntax ifaceCompUnit;
        if (ns != null)
        {
            BaseNamespaceDeclarationSyntax newNs = ns is FileScopedNamespaceDeclarationSyntax ? (BaseNamespaceDeclarationSyntax)SyntaxFactory.FileScopedNamespaceDeclaration(Strip(ns.Name)).AddMembers(ifaceNode) : SyntaxFactory.NamespaceDeclaration(Strip(ns.Name)).AddMembers(ifaceNode);
            ifaceCompUnit = SyntaxFactory.CompilationUnit().WithUsings(sourceUsings).AddMembers(newNs);
        }
        else
        {
            ifaceCompUnit = SyntaxFactory.CompilationUnit().WithUsings(sourceUsings).AddMembers(ifaceNode);
        }

        // Add interface to class's base list (only if not already present)
        var alreadyImplements = classNode.BaseList?.Types.Any(t => t.Type.ToString() == interfaceName) == true;
        var newClass = classNode;
        if (!alreadyImplements)
        {
            var baseType = SyntaxFactory.SimpleBaseType(SyntaxFactory.ParseTypeName(interfaceName));
            if (classNode.BaseList == null && classNode.Identifier.TrailingTrivia.Any(t => t.IsKind(SyntaxKind.EndOfLineTrivia)))
            {
                // The line break after the class name moves onto the new base list so the colon stays on the class line.
                newClass = classNode.WithIdentifier(classNode.Identifier.WithTrailingTrivia(SyntaxFactory.TriviaList())).AddBaseListTypes(baseType.WithTrailingTrivia(classNode.Identifier.TrailingTrivia));
            }
            else
            {
                newClass = classNode.AddBaseListTypes(baseType);
            }
        }
        var updatedOrig = root.ReplaceNode(classNode, newClass);
        var ifacePath = Path.Combine(Path.GetDirectoryName(filePath) ?? "", $"{interfaceName}.cs");
        var eol = await _workspaceManager.ResolveEolAsync(document, cancellationToken);
        // Only the synthesized interface structure is formatted; the embedded using directives stay byte-exact.
        var ifaceContent = await RoslynFormattingHelper.FormatNewRootKeepingTriviaAsync(document, ifaceCompUnit, static n => n is not UsingDirectiveSyntax, eol, cancellationToken);
        // Format the original file
        var origDoc = document.WithSyntaxRoot(updatedOrig);
        var formattedOrigDoc = await RoslynFormattingHelper.FormatWholeDocumentAsync(origDoc, eol, await document.GetTextAsync(cancellationToken), cancellationToken);
        var origContent = (await formattedOrigDoc.GetTextAsync(cancellationToken)).ToString();
        return new DocumentChangeSet
        {
            {
                filePath,
                origContent
            },
            {
                ifacePath,
                ifaceContent
            }
        };
    }

    public async Task<DocumentEditResult> WrapInTryCatchAsync(FilePathWrapper filePath, int startLine, int endLine, string exceptionType = "Exception", string catchVariableName = "ex", string? catchBody = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var tree = root.SyntaxTree;
        int StatementStartLine(StatementSyntax s) => tree.GetLineSpan(s.FullSpan, cancellationToken).StartLinePosition.Line + 1;
        int StatementEndLine(StatementSyntax s) => tree.GetLineSpan(s.FullSpan, cancellationToken).EndLinePosition.Line + 1;
        // Find the smallest block that fully contains the line range
        var block = root.DescendantNodes().OfType<BlockSyntax>().Where(b =>
        {
            var ls = tree.GetLineSpan(b.Span, cancellationToken);
            return ls.StartLinePosition.Line + 1 <= startLine && ls.EndLinePosition.Line + 1 >= endLine;
        }).OrderBy(b => b.Span.Length).FirstInOrderOrDefault();
        if (block == null)
        {
            throw new NotFoundException($"No block body of '{filePath}', which has {tree.GetText(cancellationToken).Lines.Count} line(s), contains lines {startLine}-{endLine}. A constructor header, a field or an attribute list is not inside a block body.", MissingTargetKinds.Block) { Facts = [new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoneDeclared, filePath.ToString())] };
        }

        var targeted = block.Statements.Where(s => StatementStartLine(s) <= endLine && StatementEndLine(s) >= startLine).ToList();
        if (targeted.Count == 0)
        {
            throw new NotFoundException($"No statement of the block body that contains lines {startLine}-{endLine} of '{filePath}' (which has {tree.GetText(cancellationToken).Lines.Count} line(s)) overlaps that range.", MissingTargetKinds.Statement) { Facts = [new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoneDeclared, filePath.ToString())] };
        }

        var tryBlock = SyntaxFactory.Block(SyntaxFactory.List(targeted));
        var catchDecl = SyntaxFactory.CatchDeclaration(SyntaxFactory.ParseTypeName(exceptionType), SyntaxFactory.Identifier(catchVariableName));
        StatementSyntax? catchStmt = null;
        if (catchBody != null)
        {
            catchStmt = SyntaxFactory.ParseStatement(catchBody);
        }

        var catchBlock = catchStmt != null ? SyntaxFactory.Block(catchStmt) : SyntaxFactory.Block();
        var catchClause = SyntaxFactory.CatchClause(catchDecl, null, catchBlock);
        var tryStatement = SyntaxFactory.TryStatement(tryBlock, SyntaxFactory.List([catchClause]), null);
        var newStatements = block.Statements.Select((s, i) =>
        {
            if (s == targeted[0])
            {
                return (StatementSyntax)tryStatement;
            }

            if (targeted.Contains(s))
            {
                return null;
            }

            return s;
        }).Where(s => s != null).Select(s => s!).ToList();
        var newBlock = block.WithStatements(SyntaxFactory.List(newStatements));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, block, newBlock, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    /// <summary>
    /// Wraps a code snippet (identified via contextSnippet, lineBefore/lineAfter) in a try/catch block.
    /// Uses SnippetLookup.ResolveOrThrow to locate the snippet, then wraps the enclosing statements.
    /// </summary>
    public async Task<DocumentEditResult> WrapInTryCatchAsync(FilePathWrapper filePath, string contextSnippet, string? lineBefore, string? lineAfter, string exceptionType = "Exception", string catchVariableName = "ex", string? catchBody = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        // Find the snippet position
        var snippetPos = SnippetLookup.ResolveOrThrow(sourceText, contextSnippet, lineBefore, lineAfter).Start;
        var tree = root.SyntaxTree;
        // Convert position to line numbers
        var linePos = sourceText.Lines.GetLinePosition(snippetPos);
        var startLine = linePos.Line + 1;
        var endLine = startLine; // Start with the snippet's line
        // Find the enclosing block and targeted statements
        var block = root.DescendantNodes().OfType<BlockSyntax>().Where(b =>
        {
            var ls = tree.GetLineSpan(b.Span, cancellationToken);
            return ls.StartLinePosition.Line + 1 <= startLine && ls.EndLinePosition.Line + 1 >= endLine;
        }).OrderBy(b => b.Span.Length).FirstInOrderOrDefault();
        if (block == null)
        {
            throw new NotFoundException($"The snippet matched at line {startLine} of '{filePath}', which has {sourceText.Lines.Count} line(s), and no block body contains that line. A constructor header, a field or an attribute list is not inside a block body.", MissingTargetKinds.Block) { Facts = [new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoneDeclared, filePath.ToString())] };
        }

        // StatementStartLine and StatementEndLine are unused
        // int StatementStartLine(StatementSyntax s) => tree.GetLineSpan(s.FullSpan, cancellationToken).StartLinePosition.Line + 1;
        // int StatementEndLine(StatementSyntax s) => tree.GetLineSpan(s.FullSpan, cancellationToken).EndLinePosition.Line + 1;

        // Find statements that contain or overlap the snippet
        var targeted = block.Statements.Where(s => s.Span.Contains(snippetPos)).ToList();
        if (targeted.Count == 0)
        {
            // Fallback: try to find statement that contains the snippet position
            targeted = block.Statements.Where(s => s.Span.Start <= snippetPos && s.Span.End >= snippetPos).ToList();
        }

        if (targeted.Count == 0)
        {
            throw new NotFoundException($"The snippet matched at line {startLine} of '{filePath}' (which has {sourceText.Lines.Count} line(s)) inside a block body, but no statement of that block contains it.", MissingTargetKinds.Statement) { Facts = [new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoneDeclared, filePath.ToString())] };
        }

        // Build the try/catch as in the original
        var tryBlock = SyntaxFactory.Block(SyntaxFactory.List(targeted));
        var catchDecl = SyntaxFactory.CatchDeclaration(SyntaxFactory.ParseTypeName(exceptionType), SyntaxFactory.Identifier(catchVariableName));
        StatementSyntax? catchStmt = null;
        if (catchBody != null)
        {
            catchStmt = SyntaxFactory.ParseStatement(catchBody);
        }

        var catchBlockStmt = catchStmt != null ? SyntaxFactory.Block(catchStmt) : SyntaxFactory.Block();
        var catchClause = SyntaxFactory.CatchClause(catchDecl, null, catchBlockStmt);
        var tryStatement = SyntaxFactory.TryStatement(tryBlock, SyntaxFactory.List([catchClause]), null);
        var newStatements = block.Statements.Select((s, i) =>
        {
            if (s == targeted[0])
            {
                return (StatementSyntax)tryStatement;
            }

            if (targeted.Contains(s))
            {
                return null;
            }

            return s;
        }).Where(s => s != null).Select(s => s!).ToList();
        var newBlock = block.WithStatements(SyntaxFactory.List(newStatements));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, block, newBlock, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> WrapInRegionAsync(FilePathWrapper filePath, int startLine, int endLine, string regionName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var text = await document.GetTextAsync(cancellationToken);
        var lines = text.Lines;
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            int lineNumber = i + 1; // 1-based
            if (lineNumber == startLine)
            {
                sb.AppendLine($"#region {regionName}");
            }

            sb.AppendLine(lines[i].ToString());
            if (lineNumber == endLine)
            {
                sb.AppendLine("#endregion");
            }
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = sb.ToString()
        };
    }

    /// <summary>
    /// Wraps a code snippet (identified via contextSnippet, lineBefore/lineAfter) in a #region block.
    /// Uses SnippetLookup.ResolveOrThrow to locate the snippet, then derives the line number.
    /// </summary>
    public async Task<DocumentEditResult> WrapInRegionAsync(FilePathWrapper filePath, string contextSnippet, string? lineBefore, string? lineAfter, string regionName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var text = await document.GetTextAsync(cancellationToken);
        // Find the snippet position
        var snippetPos = SnippetLookup.ResolveOrThrow(text, contextSnippet, lineBefore, lineAfter).Start;
        // Convert position to line number
        var linePos = text.Lines.GetLinePosition(snippetPos);
        var startLine = linePos.Line + 1;
        var endLine = startLine; // Start and end at the snippet's line
        var lines = text.Lines;
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            int lineNumber = i + 1; // 1-based
            if (lineNumber == startLine)
            {
                sb.AppendLine($"#region {regionName}");
            }

            sb.AppendLine(lines[i].ToString());
            if (lineNumber == endLine)
            {
                sb.AppendLine("#endregion");
            }
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = sb.ToString()
        };
    }

    public async Task<DocumentEditResult> UpdateXmlDocsFromSignatureAsync(FilePathWrapper filePath, string methodName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Could not parse document.");
        }

        var method = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireMethod(root, methodName, filePath, preferInterfacePair: true);

        var currentParams = method.ParameterList.Parameters.Select(p => p.Identifier.Text).ToList();
        var leading = method.GetLeadingTrivia();
        var indent = leading.Count > 0 && leading[leading.Count - 1].IsKind(SyntaxKind.WhitespaceTrivia) ? leading[leading.Count - 1].ToString() : "";
        var eol = root.ToFullString().Contains("\r\n") ? "\r\n" : "\n";
        string ParamTag(string name) => $"<param name=\"{name.TrimStart('@')}\">The {name.TrimStart('@')} parameter.</param>";

        // Find the XML doc comment trivia preceding the method
        var xmlTrivia = leading.FirstInOrderOrDefault(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia));
        // If no XML doc exists, generate one
        if (xmlTrivia == default)
        {
            var docLines = new List<string> { $"/// <summary>Description of {methodName.TrimStart('@')}</summary>" };
            docLines.AddRange(currentParams.Select(p => "/// " + ParamTag(p)));
            // The first line follows the method's existing indentation; the method itself needs it again after the comment.
            var docComment = SyntaxFactory.ParseLeadingTrivia(string.Join(eol + indent, docLines) + eol + indent);
            var newMethod = method.WithLeadingTrivia(leading.AddRange(docComment));
            return new DocumentEditResult
            {
                Outcome = EditOutcome.Modified,
                FilePath = filePath,
                UpdatedText = root.ReplaceNode(method, newMethod).ToFullString()
            };
        }

        // XML doc exists -> update it
        var xmlDoc = xmlTrivia.GetStructure() as Microsoft.CodeAnalysis.CSharp.Syntax.DocumentationCommentTriviaSyntax;
        if (xmlDoc == null)
        {
            throw new TargetIneligibleException("Could not parse XML documentation.");
        }

        // Find existing param tags
        var existingParamTags = xmlDoc.Content.OfType<XmlElementSyntax>().Where(e => e.StartTag.Name.LocalName.Text == "param").ToList();
        var existingParamNames = existingParamTags.Select(e => e.StartTag.Attributes.OfType<XmlNameAttributeSyntax>().ExactlyOneOrDefault()?.Identifier.Identifier.Text ?? "").Where(n => !string.IsNullOrEmpty(n)).ToHashSet();
        // Params to add (in current signature but not in XML)
        var toAdd = currentParams.Except(existingParamNames).ToList();
        // Param tags to remove (in XML but not in current signature)
        var toRemove = existingParamTags.Where(e =>
        {
            var name = e.StartTag.Attributes.OfType<XmlNameAttributeSyntax>().ExactlyOneOrDefault()?.Identifier.Identifier.Text;
            return name != null && !currentParams.Contains(name);
        }).ToList();
        if (toAdd.Count == 0 && toRemove.Count == 0)
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = "No changes needed.",
                UpdatedText = root.ToFullString()
            };
        }

        // NOTE: adding params to a /** */ doc comment is not implemented, so it is refused
        if (toAdd.Count > 0 && xmlTrivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
        {
            throw new TargetIneligibleException($"'{methodName}' has a /** */ doc comment; adding param tags is only supported for /// doc comments.");
        }

        // The comment is edited as text so that every line keeps its /// prefix.
        var docText = xmlTrivia.ToFullString();
        var docStart = xmlTrivia.FullSpan.Start;
        foreach (var staleTag in toRemove.OrderByDescending(t => t.SpanStart))
        {
            var start = staleTag.SpanStart - docStart;
            var end = staleTag.Span.End - docStart;
            var lineStart = docText.LastIndexOf('\n', start) + 1;
            var nextNewLine = docText.IndexOf('\n', end);
            var lineEnd = nextNewLine < 0 ? docText.Length : nextNewLine + 1;
            // Drop whole lines when the tag is all they hold; otherwise only the tag.
            if (docText[lineStart..start].Trim(' ', '\t', '/', '*').Length == 0 && docText[end..lineEnd].Trim().Length == 0)
            {
                (start, end) = (lineStart, lineEnd);
            }

            docText = docText.Remove(start, end - start);
        }

        // The indentation before the first line is separate trivia, so a line that became first must not bring its own.
        docText = docText.TrimStart(' ', '\t') + string.Concat(toAdd.Select(p => (docText.Length > 0 ? indent : "") + "/// " + ParamTag(p) + eol));

        var updatedLeadingTrivia = leading.ReplaceRange(xmlTrivia, SyntaxFactory.ParseLeadingTrivia(docText));
        var updatedMethod = method.WithLeadingTrivia(updatedLeadingTrivia);
        var updatedRoot = root.ReplaceNode(method, updatedMethod);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = updatedRoot.ToFullString()
        };
    }

    /// <summary>
    /// Returns a preview of what FormatDocument would change without applying changes.
    /// Shows changed line ranges with ±3 lines of context (like a unified diff).
    /// Returns Changed=false and an empty hunks list if the file is already formatted correctly.
    /// </summary>
    public async Task<FormatPreviewResult> FormatDocumentPreviewAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var originalText = (await document.GetTextAsync(cancellationToken)).ToString();
        var formattedDoc = await Formatter.FormatAsync(document, null, cancellationToken);
        var formattedText = (await formattedDoc.GetTextAsync(cancellationToken)).ToString();
        if (originalText == formattedText)
        {
            return new FormatPreviewResult(false, 0, new List<FormatHunk>());
        }

        // Split on the same 3-way line-ending set as DiffEngine/ComputeRenameHunks (not just '\n')
        // so a trailing '\r' on Windows-style line endings isn't folded into line content.
        var originalLines = originalText.Split(separator, StringSplitOptions.None);
        var formattedLines = formattedText.Split(separator, StringSplitOptions.None);
        var hunks = ComputeFormatHunks(originalLines, formattedLines, contextLines: 3);
        return new FormatPreviewResult(true, hunks.Count, hunks);
    }

    // Intentionally NOT delegated to DiffEngine.CreateDiff: FormatHunk groups adjacent changed
    // lines into merged ranges with leading/trailing context on each side, a shape CreateDiff's
    // flat per-line unified-diff string doesn't produce and existing tests assert on directly
    // (RegressionTests/NewToolTests/BugFixTests). See docs/current/codebase-consistency-audit-v1.md
    // #3 -> consolidating this would need a real reshape of FormatHunk/FormatPreviewResult and its
    // consumers, not just a call-site swap, so it's left as its own diff implementation for now.
    private static List<FormatHunk> ComputeFormatHunks(string[] original, string[] formatted, int contextLines)
    {
        var changedLines = new List<int>();
        var minLen = Math.Min(original.Length, formatted.Length);
        for (int i = 0; i < minLen; i++)
        {
            if (original[i] != formatted[i])
            {
                changedLines.Add(i);
            }
        }

        for (int i = minLen; i < Math.Max(original.Length, formatted.Length); i++)
        {
            changedLines.Add(i);
        }

        if (changedLines.Count == 0)
        {
            return new List<FormatHunk>();
        }

        // Group nearby changed lines into hunks
        var groups = new List<(int start, int end)>();
        int gStart = changedLines[0], gEnd = changedLines[0];
        for (int k = 1; k < changedLines.Count; k++)
        {
            if (changedLines[k] - gEnd <= (contextLines * 2) + 1)
            {
                gEnd = changedLines[k];
            }
            else
            {
                groups.Add((gStart, gEnd));
                gStart = gEnd = changedLines[k];
            }
        }

        groups.Add((gStart, gEnd));
        var hunks = new List<FormatHunk>();
        foreach (var (start, end) in groups)
        {
            var ctxBeforeStart = Math.Max(0, start - contextLines);
            var ctxBefore = Enumerable.Range(ctxBeforeStart, start - ctxBeforeStart).Select(l => original[l]).ToList();
            var removed = Enumerable.Range(start, Math.Min(end + 1, original.Length) - start).Select(l => original[l]).ToList();
            var added = Enumerable.Range(start, Math.Min(end + 1, formatted.Length) - start).Select(l => formatted[l]).ToList();
            var ctxAfter = Enumerable.Range(end + 1, contextLines).Where(l => l < original.Length).Select(l => original[l]).ToList();
            hunks.Add(new FormatHunk(StartLine: start + 1, EndLine: end + 1, ContextBefore: ctxBefore, RemovedLines: removed, AddedLines: added, ContextAfter: ctxAfter));
        }

        return hunks;
    }
}

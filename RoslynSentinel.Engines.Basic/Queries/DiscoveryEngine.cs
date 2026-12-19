using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.Data;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Basic.Queries;
public record RenameImpactPreview(string SymbolName, int TotalReferences, int FilesAffected, bool HasTestReferences, List<string> AffectedFiles,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
public record ApiSurfaceEntry(string TypeName, string MemberName, string Signature, string Kind, bool IsVirtual, bool IsAbstract, bool IsSealed, string? XmlDocSummary);
// TODO: grab-bag, FindBestInsertionPoint belongs in Core
public class DiscoveryEngine
{
    private readonly IWorkspaceManager _workspaceManager;
    public DiscoveryEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// Returns the complete public API surface of a project: all public/protected types,
    /// methods, and properties with metadata and XML doc summaries.
    /// </summary>
    public async Task<List<ApiSurfaceEntry>> GetPublicApiSurfaceAsync(string projectName, bool includeMethods = true, bool includeProperties = true, bool includeTypes = true, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var results = new List<ApiSurfaceEntry>();
        //return results;
        var project = ProjectLookup.FindProject(solution, projectName, ignoreCase: true) ?? throw ProjectLookup.NotFound(projectName, solution);
        foreach (var doc in project.Documents)
        {
            var root = await doc.GetSyntaxRootAsync(cancellationToken);
            if (root == null)
            {
                continue;
            }

            foreach (var typeDecl in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                if (!typeDecl.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)))
                {
                    continue;
                }

                var typeName = typeDecl.Identifier.Text;
                var isAbstract = typeDecl.Modifiers.Any(m => m.IsKind(SyntaxKind.AbstractKeyword));
                var isSealed = typeDecl.Modifiers.Any(m => m.IsKind(SyntaxKind.SealedKeyword));
                var typeKind = typeDecl switch
                {
                    InterfaceDeclarationSyntax => "Interface",
                    RecordDeclarationSyntax => "Record",
                    StructDeclarationSyntax => "Struct",
                    _ => "Class"
                };
                if (includeTypes)
                {
                    results.Add(new ApiSurfaceEntry(typeName, typeName, typeDecl.Identifier.Text + (typeDecl.TypeParameterList?.ToString() ?? ""), typeKind, false, isAbstract, isSealed, ExtractXmlDocSummary(typeDecl)));
                }

                foreach (var member in typeDecl.Members)
                {
                    var modifiers = member switch
                    {
                        BaseMethodDeclarationSyntax m => m.Modifiers,
                        BasePropertyDeclarationSyntax p => p.Modifiers,
                        _ => SyntaxFactory.TokenList()};
                    var isPublic = modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword));
                    var isProtected = modifiers.Any(m => m.IsKind(SyntaxKind.ProtectedKeyword));
                    if (!isPublic && !isProtected)
                    {
                        continue;
                    }

                    var isVirtual = modifiers.Any(m => m.IsKind(SyntaxKind.VirtualKeyword));
                    var isMemberAbstract = modifiers.Any(m => m.IsKind(SyntaxKind.AbstractKeyword));
                    var isMemberSealed = modifiers.Any(m => m.IsKind(SyntaxKind.SealedKeyword));
                    var xmlDoc = ExtractXmlDocSummary(member);
                    if (member is MethodDeclarationSyntax method && includeMethods)
                    {
                        var returnType = method.ReturnType.ToString();
                        var name = method.Identifier.Text;
                        var typeParams = method.TypeParameterList?.ToString() ?? "";
                        var paramList = method.ParameterList.ToString();
                        var signature = $"{returnType} {name}{typeParams}{paramList}";
                        results.Add(new ApiSurfaceEntry(typeName, name, signature, "Method", isVirtual, isMemberAbstract, isMemberSealed, xmlDoc));
                    }
                    else if (member is PropertyDeclarationSyntax prop && includeProperties)
                    {
                        var propType = prop.Type.ToString();
                        var name = prop.Identifier.Text;
                        var hasGet = prop.AccessorList?.Accessors.Any(a => a.IsKind(SyntaxKind.GetAccessorDeclaration)) ?? false;
                        var hasSet = prop.AccessorList?.Accessors.Any(a => a.IsKind(SyntaxKind.SetAccessorDeclaration)) ?? false;
                        var accessors = (hasGet && hasSet) ? "{ get; set; }" : hasGet ? "{ get; }" : hasSet ? "{ set; }" : "{}";
                        var signature = $"{propType} {name} {accessors}";
                        results.Add(new ApiSurfaceEntry(typeName, name, signature, "Property", isVirtual, isMemberAbstract, isMemberSealed, xmlDoc));
                    }
                    else if (member is ConstructorDeclarationSyntax ctor && includeMethods)
                    {
                        var name = ctor.Identifier.Text;
                        var paramList = ctor.ParameterList.ToString();
                        var signature = $"{name}{paramList}";
                        results.Add(new ApiSurfaceEntry(typeName, name, signature, "Constructor", false, false, false, xmlDoc));
                    }
                }
            }
        }

        return results;
    }

    private static string? ExtractXmlDocSummary(SyntaxNode node)
    {
        var trivia = node.GetLeadingTrivia().FirstInOrderOrDefault(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia));
        if (trivia == default)
        {
            return null;
        }

        var xmlDoc = trivia.ToString();
        var startIdx = xmlDoc.IndexOf("<summary>", StringComparison.Ordinal);
        var endIdx = xmlDoc.IndexOf("</summary>", StringComparison.Ordinal);
        if (startIdx < 0 || endIdx < 0)
        {
            return null;
        }

        startIdx += "<summary>".Length;
        var raw = xmlDoc.Substring(startIdx, endIdx - startIdx);
        var lines = raw.Split('\n').Select(l => l.TrimStart().TrimStart('/').Trim()).Where(l => l.Length > 0);
        return string.Join(" ", lines).Trim();
    }

    public async Task<BestInsertionResult> FindBestInsertionPointAsync(FilePathWrapper filePath, string containerName, string memberKind, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken) ?? throw new InvalidOperationException("Could not get syntax root.");
        var container = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<TypeDeclarationSyntax>().Where(t => t.Identifier.Text == containerName).ToList(), "Type", containerName) ?? throw MemberRefactoringNotFound.Declaration(MissingTargetKinds.Type, containerName, nameof(containerName), root.DescendantNodes().OfType<TypeDeclarationSyntax>().Select(t => t.Identifier.Text), filePath.ToString());
        // Standard C# ordering: fields(0) -> constructors(1) -> destructors(2) -> properties(3) -> events(4) -> methods(5) -> nested(6)
        static int MemberOrder(MemberDeclarationSyntax m) => m switch
        {
            FieldDeclarationSyntax => 0,
            ConstructorDeclarationSyntax => 1,
            DestructorDeclarationSyntax => 2,
            PropertyDeclarationSyntax => 3,
            EventDeclarationSyntax => 4,
            EventFieldDeclarationSyntax => 4,
            MethodDeclarationSyntax => 5,
            TypeDeclarationSyntax => 6,
            _ => 7
        };
        int requestedOrder = memberKind.ToLowerInvariant() switch
        {
            "field" => 0,
            "constructor" => 1,
            "destructor" => 2,
            "property" => 3,
            "event" => 4,
            "method" => 5,
            "nestedtype" => 6,
            _ => throw new InvalidArgumentException($"Unknown memberKind '{memberKind}'. Use: field, constructor, destructor, property, event, method, nestedtype")};
        var members = container.Members.ToList();
        if (members.Count == 0)
        {
            // Empty type: insert after the opening brace
            var openBrace = container.OpenBraceToken;
            var lineSpan = openBrace.GetLocation().GetLineSpan();
            return new BestInsertionResult(filePath, containerName, memberKind, lineSpan.StartLinePosition.Line + 2, "Empty type - inserting after opening brace");
        }

        // Find last member of same kind
        var sameKindMembers = members.Where(m => MemberOrder(m) == requestedOrder).ToList();
        if (sameKindMembers.Count != 0)
        {
            var last = sameKindMembers.LastInOrder();
            var lineSpan = last.GetLocation().GetLineSpan();
            return new BestInsertionResult(filePath, containerName, memberKind, lineSpan.EndLinePosition.Line + 2, $"After last {memberKind}");
        }

        // Find first member of a higher kind
        var higherKindMember = members.FirstInOrderOrDefault(m => MemberOrder(m) > requestedOrder);
        if (higherKindMember != null)
        {
            var lineSpan = higherKindMember.GetLocation().GetLineSpan();
            return new BestInsertionResult(filePath, containerName, memberKind, lineSpan.StartLinePosition.Line + 1, $"Before first {higherKindMember.GetType().Name}");
        }

        // All existing members are of a lower kind; insert at the end
        var lastMember = members.LastInOrder();
        var lastLineSpan = lastMember.GetLocation().GetLineSpan();
        return new BestInsertionResult(filePath, containerName, memberKind, lastLineSpan.EndLinePosition.Line + 2, "After last member");
    }

    public async Task<RenameImpactPreview> PreviewRenameImpactAsync(FilePathWrapper filePath = default, string? symbolName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? docCommentId = null, string? projectName = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        ISymbol symbol;
        string resolvedSymbolName;
        List<OtherDataItem>? otherData = null;
        if (!string.IsNullOrWhiteSpace(docCommentId))
        {
            // Preferred path: the caller already has an unambiguous handle from LocateSymbol
            // (docCommentId + projectName), so skip file/text resolution entirely.
            if (string.IsNullOrWhiteSpace(projectName))
            {
                throw new InvalidArgumentException("projectName is required when docCommentId is provided.");
            }

            var resolution = await _workspaceManager.Symbols.ResolveFromWireAsync(projectName, docCommentId, cancellationToken);
            symbol = resolution.Symbol!;
            resolvedSymbolName = symbol.Name;
            if (resolution.Note is not null)
            {
                otherData = [new OtherDataItem(OtherDataItem.Sources.ParameterListResolved, resolution.Note, FindingSeverity.Info)];
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(symbolName))
            {
                throw new InvalidArgumentException("symbolName is required when docCommentId is not provided.");
            }

            var document = DocumentLookup.RequireDocument(solution, filePath);
            ISymbol? foundSymbol;
            if (contextSnippet is not null)
            {
                foundSymbol = await SnippetSymbolLocator.FindNamedSymbolInSnippetAsync(document, contextSnippet, symbolName, lineBefore, lineAfter, cancellationToken);
            }
            else
            {
                // Without contextSnippet, symbolName is the search text; lineBefore/lineAfter must still be
                // forwarded or disambiguation silently never happens.
                var root = await document.GetSyntaxRootAsync(cancellationToken);
                var sourceText = await document.GetTextAsync(cancellationToken);
                var position = SnippetLookup.ResolveOrThrow(sourceText, symbolName, lineBefore, lineAfter).Start;
                var semanticModel = await document.GetSemanticModelAsync(cancellationToken) ?? throw new InvalidOperationException("Could not get semantic model.");
                var node = root!.FindNode(new Microsoft.CodeAnalysis.Text.TextSpan(position, 0));
                foundSymbol = semanticModel.GetSymbolInfo(node, cancellationToken).Symbol ?? semanticModel.GetDeclaredSymbol(node, cancellationToken);
            }

            symbol = foundSymbol ?? throw new NotFoundException($"Symbol '{symbolName}' not found at the provided location.", MissingTargetKinds.Symbol, symbolName);

            // The text at the location can resolve to a different symbol (a longer name, a qualifier). A constructor
            // answers to its type's name, an attribute usage to the name without the "Attribute" suffix, and an
            // explicit interface implementation (IFoo.Bar) to its last segment.
            var actualName = symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } constructor
                ? constructor.ContainingType.Name
                : symbol.Name;
            var requestedName = symbolName.TrimStart('@');
            if (actualName != requestedName && actualName != requestedName + "Attribute" && !actualName.EndsWith("." + requestedName, StringComparison.Ordinal))
            {
                throw new NotFoundException($"Symbol '{symbolName}' not found at the provided location; the location resolves to '{actualName}'.", MissingTargetKinds.Symbol, symbolName);
            }

            resolvedSymbolName = symbolName;
        }

        var references = await Microsoft.CodeAnalysis.FindSymbols.SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
        var locations = references.SelectMany(r => r.Locations).ToList();
        var affectedFiles = locations.Select(l => l.Location.SourceTree?.FilePath ?? "").Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool hasTestRefs = affectedFiles.Any(f => f.Contains(".Tests", StringComparison.OrdinalIgnoreCase) || f.Contains("Test.", StringComparison.OrdinalIgnoreCase) || f.Contains("Tests.", StringComparison.OrdinalIgnoreCase));
        return new RenameImpactPreview(resolvedSymbolName, locations.Count, affectedFiles.Count, hasTestRefs, affectedFiles, otherData);
    }
}
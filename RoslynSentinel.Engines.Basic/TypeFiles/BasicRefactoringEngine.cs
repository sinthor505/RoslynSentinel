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
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Basic.Rename;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic.TypeFiles;

public record UsingDirectiveInfo(string Name, bool IsStatic, string? Alias);
/// <summary>Where a residual mention of a renamed symbol sits; precedence is PathLike, then NonSource, then (for .cs) Comment/String/Code.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum ResidualBucket
{
    /// <summary>In a .cs file, outside comments and string-like literals.</summary>
    Code,
    /// <summary>In a .cs comment, including structured doc comments.</summary>
    Comment,
    /// <summary>In a .cs string, char, interpolated-string-text, raw-string or utf8 literal token.</summary>
    String,
    /// <summary>Immediately followed by '/' or '\' (a folder or file path); any file type.</summary>
    PathLike,
    /// <summary>In a non-.cs file (project, props, json, md, ps1, sln).</summary>
    NonSource
}
/// <summary>MatchColumn is the 0-based index of the match inside the trimmed <paramref name="LineText"/> (0 when unknown).</summary>
public record ResidualMention(FilePathWrapper FilePath, int LineNumber, string LineText, ResidualBucket Bucket = ResidualBucket.Code, int MatchColumn = 0);
/// <summary>
/// Outcome of ChangeSignatureAsync. In oldSignature keepAsDeprecatedWrapper mode, <paramref name="SkippedCallSites"/> are the call sites LEFT on the
/// wrapper (not an error), <paramref name="MigratedCallSites"/> are the ones rewritten to the new signature (Line is 1-based in the ORIGINAL text),
/// <paramref name="WrapperSignature"/> is the kept old signature and <paramref name="ReplacementSignature"/> the new one. All three are null when the old signature was removed.
/// <paramref name="OldSignatureOutcome"/> is what actually happened to the old signature (remove or keepAsDeprecatedWrapper, never auto): oldSignature auto resolves to one
/// of them from the planned call sites before anything is written, so a dry run and the real apply report the same outcome. Null on an error.
/// <paramref name="ReflectiveConstructionSites"/> (constructor changes only; null otherwise) lists calls such as ActivatorUtilities.CreateInstance that name the changed
/// constructor's type and pass its arguments for runtime resolution: they are neither rewritten nor skipped call sites (they compile and fail at runtime), so they are
/// reported for a manual check. LineNumber is 1-based in the ORIGINAL text; Reason names the API.
/// </summary>
public record ChangeSignatureResult(DocumentChangeSet Changes, List<SkippedCallSite> SkippedCallSites, string? Error = null, List<RewrittenCallSite>? MigratedCallSites = null, string? WrapperSignature = null, string? ReplacementSignature = null, ChangeSignatureOldSignature? OldSignatureOutcome = null, List<SkippedCallSite>? ReflectiveConstructionSites = null) : IOperationResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    // Every Error this engine sets is a refusal (interface member, unrewritable call sites), never an internal fault.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.TargetIneligible : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;

    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}
public record RenameSymbolResult(string OldName, string NewName, DocumentChangeSet PendingChanges, string? Error = null, SymbolHandle? UpdatedHandle = null, List<ResidualMention>? ResidualMentions = null) : IOperationResult
{
    /// <summary>The same-position parameters on related members that a parameter rename also covered; empty for every other rename.</summary>
    public IReadOnlyList<ParameterCounterpart> Counterparts { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    // The only Error the rename sets is a refusal (the symbol is not declared in editable source), never an internal fault.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.TargetIneligible : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;

    public string ToToolResponse()
    {
        return System.Text.Json.JsonSerializer.Serialize(new { success = Error is null, oldName = OldName, newName = NewName, filesChanged = PendingChanges.Count, updatedHandle = UpdatedHandle is SymbolHandle h ? new { h.ProjectName, h.DocCommentId } : null, note = UpdatedHandle is null ? $"updatedHandle is null - re-run {ToolCallHint.Call("Search", ("mode", "symbol"))} before further operations on this symbol." : null });
    }
}

public record ControlFlowSummary(string MethodName, bool AlwaysReturns, bool SometimesReturns, bool NeverReturns, List<string> ReturnPoints, List<string> ThrowPoints, int ExitPathCount);
public record DataFlowSummary(string MethodName, List<string> ReadBeforeAssignment, List<string> WrittenInside, List<string> ReadInside, List<string> WrittenOutside, List<string> CapturedVariables, List<string> DataFlowWarnings);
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
// TODO: grab-bag, rename and extraction members belong in Rename/Extraction (proposal_engines_basic_regrouping.md)
public class BasicRefactoringEngine
{
    private readonly ILogger<BasicRefactoringEngine> _logger;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly SentinelConfiguration _config;
    private static readonly string[] separator = new[]
    {
        "\r\n",
        "\r",
        "\n"
    };

    public BasicRefactoringEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
        _logger = new NullLogger<BasicRefactoringEngine>();
        _config = new SentinelConfiguration();
    }

    public BasicRefactoringEngine(IWorkspaceManager workspaceManager, ILogger<BasicRefactoringEngine> logger, SentinelConfiguration config)
    {
        _logger = logger;
        _workspaceManager = workspaceManager;
        _config = config;
    }

    // DEAD CODE (owner decision 2026-10-22): FormatDocumentAsync has no production caller; it is kept only for tests.
    // Do not re-investigate, re-raise in reviews, or delete it without the owner's go-ahead.
    public async Task<DocumentEditResult> FormatDocumentAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: _workspaceManager is ISolutionProvider-typed (40 construction sites
        // across the solution as of 2026-09-25; the only production construction site is
        // AdvancedRefactoringTools.cs:42. FormatDocumentAsync itself has no production caller (tests only).
        // widening the constructor to IWorkspaceManager would force touching every construction site). Every real
        // ISolutionProvider implementation (PersistentWorkspaceManager, FakeWorkspaceManager) also
        // implements IWorkspaceManager, so this cast is safe today. Cleanup target: widen the
        // constructor and drop this cast once BasicRefactoringEngine's caller list has been consolidated.
        // See docs/current/design/design_read_chokepoint.md.
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var formatted = await Formatter.FormatAsync(document, null, cancellationToken);
        var formattedText = (await formatted.GetTextAsync(cancellationToken)).ToString();
        var currentText = (await document.GetTextAsync(cancellationToken)).ToString();
        if (string.Equals(formattedText, currentText, StringComparison.Ordinal))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                UpdatedText = currentText,
                FilePath = filePath
            };
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = formattedText
        };
    }

    public async Task<DocumentChangeSet> MoveTypeToFileAsync(FilePathWrapper filePath, string typeName, string? targetFolder = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var typeNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root?.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Where(t => t.Identifier.Text == typeName).ToList() ?? new List<BaseTypeDeclarationSyntax>(), "Type", typeName);
        if (typeNode == null)
        {
            return new DocumentChangeSet();
        }

        // Guard: if the type's name already matches the source file name, it's already in its own file -> nothing to move
        if (string.Equals(typeName, Path.GetFileNameWithoutExtension(document.Name), StringComparison.OrdinalIgnoreCase))
        {
            if (IsDifferentFolder(targetFolder, document.FilePath ?? filePath))
            {
                throw new InvalidArgumentException($"'{typeName}' is already the only type declared in its own file '{Path.GetFileName(document.FilePath ?? filePath)}', so there is nothing to split out. MoveType does not move files, so targetFolder '{targetFolder}' has no effect here. Options: omit targetFolder (the call then reports no changes), or create the file in the new folder and delete the old one by hand.");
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

        var (newRoot, cleanTypeNode) = BuildSplitFileRoot(root!, typeNode);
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

        var updatedOrig = RemoveOrphanedRegionDirectives(root!.RemoveNode(typeNode, SyntaxRemoveOptions.KeepNoTrivia)!);
        // Usings are bound with the type already removed from the original: two declarations of a name merge into one symbol and
        // the second one's primary-constructor parameter list is never bound, so its usings would look unused.
        var trimmedProject = document.WithSyntaxRoot(updatedOrig).Project;
        var newDoc = await RemoveUnusedUsingsAsync(trimmedProject.AddDocument($"{typeName}.cs", newRoot), cancellationToken);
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

    private async Task<DocumentChangeSet> MoveAllTypesToFilesForDocumentAsync(Document document, CancellationToken cancellationToken = default)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        if (root == null)
        {
            return new DocumentChangeSet();
        }

        var allTypes = root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Where(t => t.Parent is CompilationUnitSyntax || t.Parent is BaseNamespaceDeclarationSyntax).ToList();
        if (allTypes.Count <= 1)
        {
            return new DocumentChangeSet();
        }

        var fileBaseName = Path.GetFileNameWithoutExtension(document.FilePath ?? document.Name);
        // allTypes[0] is safe: the allTypes.Count <= 1 return above leaves at least two.
        var primaryType = allTypes.FirstInOrderOrDefault(t => t.Identifier.Text == fileBaseName) ?? allTypes[0];
        var typesToMove = allTypes.Where(t => t != primaryType).ToList();
        if (typesToMove.Count == 0)
        {
            return new DocumentChangeSet();
        }

        var changes = new DocumentChangeSet();
        var sourceText = await document.GetTextAsync(cancellationToken);
        var eol = await _workspaceManager.ResolveEolAsync(document, cancellationToken);
        var sourceDirectory = Path.GetDirectoryName(document.FilePath) ?? "";
        // Refuse before any change is built: two moved types that map to one file would overwrite each other.
        var newPathOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // The trimmed source file keeps the primary type, so a moved type mapping onto it would be lost.
            [document.FilePath ?? document.Name] = primaryType.Identifier.Text,
        };
        foreach (var typeNode in typesToMove)
        {
            var candidatePath = string.IsNullOrEmpty(sourceDirectory) ? $"{typeNode.Identifier.Text}.cs" : Path.Combine(sourceDirectory, $"{typeNode.Identifier.Text}.cs");
            if (newPathOwners.TryGetValue(candidatePath, out var firstTypeName))
            {
                throw new TargetIneligibleException($"Cannot move types: '{firstTypeName}' and '{typeNode.Identifier.Text}' both map to '{candidatePath}'. Nothing was written.");
            }

            newPathOwners[candidatePath] = typeNode.Identifier.Text;
        }

        var updatedRoot = RemoveOrphanedRegionDirectives(root.RemoveNodes(typesToMove, SyntaxRemoveOptions.KeepNoTrivia)!);
        // All new files join the trimmed original before any usings are bound, so each moved type is declared exactly once.
        var splitProject = document.WithSyntaxRoot(updatedRoot).Project;
        var splitDocuments = new List<(string Path, DocumentId Id)>();
        foreach (var typeNode in typesToMove)
        {
            var ns = typeNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
            var (newRoot, cleanTypeNode) = BuildSplitFileRoot(root, typeNode);
            if (ns != null)
            {
                var cleanNsName = SyntaxFactory.ParseName(ns.Name.ToString());
                var newNs = ns is FileScopedNamespaceDeclarationSyntax ? (BaseNamespaceDeclarationSyntax)SyntaxFactory.FileScopedNamespaceDeclaration(cleanNsName) : SyntaxFactory.NamespaceDeclaration(cleanNsName);
                newRoot = newRoot.AddMembers(newNs.AddMembers(cleanTypeNode));
            }
            else
            {
                newRoot = newRoot.AddMembers(cleanTypeNode);
            }

            var typeName = typeNode.Identifier.Text;
            var newPath = string.IsNullOrEmpty(sourceDirectory) ? $"{typeName}.cs" : Path.Combine(sourceDirectory, $"{typeName}.cs");
            var addedDocument = splitProject.AddDocument($"{typeName}.cs", newRoot);
            splitProject = addedDocument.Project;
            splitDocuments.Add((newPath, addedDocument.Id));
        }

        foreach (var (newPath, documentId) in splitDocuments)
        {
            var newDoc = await RemoveUnusedUsingsAsync(splitProject.GetDocument(documentId)!, cancellationToken);
            var formattedNewDoc = await RoslynFormattingHelper.FormatWholeDocumentAsync(newDoc, eol, sourceText, cancellationToken);
            var newText = (await formattedNewDoc.GetTextAsync(cancellationToken)).ToString();
            // The scaffolded file must end with exactly one EOL, in the resolved line ending (the formatter drops it).
            changes[newPath] = newText.EndsWith('\n') ? newText : newText + eol;
        }

        changes[document.FilePath ?? document.Name] = updatedRoot.ToFullString();
        return changes;
    }

    // Builds the compilation unit for a type being split into its own file, handling:
    // - extern alias declarations (not in root.Usings -> must be copied separately)
    // - global using aliases filtered out (project-scoped; duplicating them causes CS1537)
    // - file-scoped types promoted to internal (file modifier = visible only in declaring file)
    private static (CompilationUnitSyntax newRoot, BaseTypeDeclarationSyntax cleanNode) BuildSplitFileRoot(CompilationUnitSyntax root, BaseTypeDeclarationSyntax typeNode)
    {
        // Keep the type's doc comment (/// and /** */) so the split file retains its documentation; #region and plain comments are still dropped.
        var docTrivia = typeNode.GetLeadingTrivia().Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia));
        var cleanNode = typeNode.WithoutLeadingTrivia().WithLeadingTrivia(SyntaxFactory.TriviaList(docTrivia.Prepend(SyntaxFactory.ElasticCarriageReturnLineFeed)));
        // Promote `file` modifier to `internal` -> the type is now in its own file and must be accessible
        if (cleanNode.Modifiers.Any(m => m.IsKind(SyntaxKind.FileKeyword)))
        {
            var fileToken = cleanNode.Modifiers.FirstInOrder(m => m.IsKind(SyntaxKind.FileKeyword));
            var internalToken = SyntaxFactory.Token(SyntaxKind.InternalKeyword).WithLeadingTrivia(fileToken.LeadingTrivia).WithTrailingTrivia(fileToken.TrailingTrivia);
            var newModifiers = cleanNode.Modifiers.Replace(fileToken, internalToken);
            cleanNode = (BaseTypeDeclarationSyntax)cleanNode.WithModifiers(newModifiers);
        }

        var cleanExterns = SyntaxFactory.List(root.Externs.Select(e => e.WithoutTrailingTrivia().WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed)));
        // Exclude global using aliases -> they are project-scoped; duplicating them across split files causes CS1537
        var cleanUsings = SyntaxFactory.List(root.Usings.Where(u => u.GlobalKeyword.IsKind(SyntaxKind.None)).Select(u => u.WithoutTrailingTrivia().WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed)));
        var newRoot = SyntaxFactory.CompilationUnit().WithExterns(cleanExterns).WithUsings(cleanUsings);
        return (newRoot, cleanNode);
    }

    // Removes #endregion directives that have no matching #region (orphaned when types are removed from a file).
    private static CompilationUnitSyntax RemoveOrphanedRegionDirectives(CompilationUnitSyntax root)
    {
        var toRemove = new HashSet<SyntaxTrivia>();
        int depth = 0;
        foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: true))
        {
            if (trivia.IsKind(SyntaxKind.RegionDirectiveTrivia))
            {
                depth++;
            }
            else if (trivia.IsKind(SyntaxKind.EndRegionDirectiveTrivia))
            {
                if (depth == 0)
                {
                    toRemove.Add(trivia);
                }
                else
                {
                    depth--;
                }
            }
        }

        return toRemove.Count == 0 ? root : (CompilationUnitSyntax)root.ReplaceTrivia(toRemove, (_, _) => SyntaxFactory.Whitespace(""));
    }

    public async Task<DocumentChangeSet> MoveAllTypesToFilesAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        return await MoveAllTypesToFilesForDocumentAsync(document, cancellationToken);
    }

    public async Task<DocumentChangeSet> MoveAllTypesToFilesInProjectAsync(string projectName, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var project = ProjectLookup.FindProject(solution, projectName, ignoreCase: true) ?? throw new NotFoundException(ProjectNotFoundDetail.Build(projectName, solution.Projects.Select(p => p.Name).ToList()), MissingTargetKinds.Project, missingTargetName: projectName);
        var allChanges = new DocumentChangeSet();
        foreach (var document in project.Documents.Where(d => d.FilePath?.EndsWith(".cs") == true))
        {
            foreach (var kvp in await MoveAllTypesToFilesForDocumentAsync(document, cancellationToken))
            {
                allChanges[kvp.Key] = kvp.Value;
            }
        }

        return allChanges;
    }

    public async Task<DocumentChangeSet> MoveAllTypesToFilesInSolutionAsync(CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var allChanges = new DocumentChangeSet();
        foreach (var document in solution.Projects.SelectMany(p => p.Documents).Where(d => d.FilePath?.EndsWith(".cs") == true))
        {
            foreach (var kvp in await MoveAllTypesToFilesForDocumentAsync(document, cancellationToken))
            {
                allChanges[kvp.Key] = kvp.Value;
            }
        }

        return allChanges;
    }

    public async Task<DocumentChangeSet> ExtractInterfaceAsync(FilePathWrapper filePath, string className, string interfaceName, CancellationToken cancellationToken = default, List<string>? warnings = null)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList() ?? new List<ClassDeclarationSyntax>(), "Class", className);
        if (classNode == null)
        {
            var fileClassNames = root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(classNode2 => classNode2.Identifier.Text) ?? Enumerable.Empty<string>();
            throw DeclarationNotFound.NotFound($"Class '{className}' not found in '{filePath}'.", "class", nameof(className), className, fileClassNames, filePath.ToString(), MissingTargetKinds.Class, className);
        }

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

    public async Task<RenameSymbolResult> RenameSymbolAsync(SymbolHandle handle, ISymbol symbol, string newName, CancellationToken cancellationToken = default, bool renameCounterparts = false)
    {
        static RenameSymbolResult Err(string msg, string n) => new("", n, new DocumentChangeSet(), msg);
        if (!symbol.Locations.Any(l => l.IsInSource))
        {
            return Err("Symbol is not defined in editable source. Rename is not available.", newName);
        }

        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var oldName = symbol.Name;
        // A namespace is scanned by its full old qualified name (computed before the rename); everything else by simple name.
        var isNamespaceRename = symbol is INamespaceSymbol;
        var residualScanName = isNamespaceRename ? symbol.ToDisplayString() : oldName;
        // RenameInComments/RenameInStrings are deliberately left false: Roslyn's renamer would
        // otherwise rewrite any comment/string-literal token containing the old identifier as a
        // substring, even when it is not a genuine symbol reference (see
        // docs/current/blockers/blocking_error_renamesymbol_corrupts_unrelated_string_literals.md).
        var renameOptions = new Microsoft.CodeAnalysis.Rename.SymbolRenameOptions
        {
            RenameInComments = false,
            RenameInStrings = false,
        };
        // Placement: the counterpart logic lives in ParameterRenameCascade; this class only dispatches to it.
        Solution updated;
        IReadOnlyList<ParameterCounterpart> counterparts = [];
        if (renameCounterparts && symbol is IParameterSymbol parameter)
        {
            var cascade = await ParameterRenameCascade.RenameWithCounterpartsAsync(solution, parameter, newName, renameOptions, cancellationToken);
            updated = cascade.Solution;
            counterparts = cascade.Counterparts;
        }
        else
        {
            updated = await Microsoft.CodeAnalysis.Rename.Renamer.RenameSymbolAsync(solution, symbol, renameOptions, newName, cancellationToken);
        }

        var pendingChanges = new DocumentChangeSet();
        foreach (var pc in updated.GetChanges(solution).GetProjectChanges())
        {
            foreach (var docId in pc.GetChangedDocuments())
            {
                var newDoc = updated.GetDocument(docId)!;
                var filePth = new FilePathWrapper(newDoc.FilePath ?? newDoc.Name, _workspaceManager.GetSolutionRoot());
                pendingChanges[filePth] = (await newDoc.GetTextAsync(cancellationToken)).ToString();
            }
        }

        // Per-file diffs are not computed here -> the caller (RefactoringStructuralTools.RenameSymbol)
        // gets them from ValidateAndApplyAsync's returnDiff option, which builds them via the
        // canonical DiffEngine.CreateDiff. This used to duplicate that with a second, weaker
        // lockstep diff (ComputeRenameHunks); removed as part of the diff-logic consistency fix
        // (docs/current/codebase-consistency-audit-v1.md #3).
        // A namespace has no declared-symbol node whose token equals newName (its name is a QualifiedName, which
        // GetDeclaredSymbol does not map), so TryResolveUpdatedHandleAsync would always return null; the new id is
        // simply the parent namespace plus the new last segment.
        var updatedHandle = symbol is INamespaceSymbol renamedNamespace
            ? new SymbolHandle(handle.ProjectName, "N:" + (renamedNamespace.ContainingNamespace is { IsGlobalNamespace: false } parentNamespace ? parentNamespace.ToDisplayString() + "." : "") + newName)
            // A symbol without a doc-comment id (parameter, local) has no handle; the token scan would return a same-named neighbour's.
            : symbol.GetDocumentationCommentId() is null
                ? null
                : await TryResolveUpdatedHandleAsync(handle, symbol, solution, updated, newName, cancellationToken);
        var residualMentions = await FindResidualMentionsAsync(solution, updated, symbol, residualScanName, isNamespaceRename, cancellationToken);
        return new RenameSymbolResult(oldName, newName, pendingChanges, null, updatedHandle, residualMentions) { Counterparts = counterparts };
    }

    /// <summary>
    /// Post-rename scan for leftover mentions Roslyn's rename did not rewrite, delegated to
    /// <see cref="ResidualMentionScanner"/>. Scanned: the project .cs documents of <paramref name="updated"/> minus
    /// generated ones (obj/bin/Worktree paths, .g.cs/.g.i.cs/.designer.cs/.AssemblyInfo.cs/.AssemblyAttributes.cs
    /// names, "auto-generated" headers), plus non-source files under the solution root with extension
    /// .csproj, .props, .targets, .json, .md, .ps1, .slnx or .sln (skipping bin, obj, .git, .roslynsentinel,
    /// Worktree and node_modules directories). <paramref name="name"/> is the simple name for a non-namespace
    /// (whole-word match) or the full old qualified name for a namespace (dotted-token match: not the tail of a longer
    /// qualified name, not followed by an identifier char, a following ".Sub" matches). Each mention carries a
    /// <see cref="ResidualBucket"/> (PathLike, NonSource, Comment, String, Code). RenameInComments/RenameInStrings stay
    /// off (see RenameSymbolAsync), so comment and string-literal text is never rewritten by the rename itself.
    /// A local, or a lambda or local-function parameter, cannot be mentioned outside its enclosing member, so only that
    /// member of the declaring document is scanned.
    /// </summary>
    private async Task<List<ResidualMention>> FindResidualMentionsAsync(Solution original, Solution updated, ISymbol symbol, string name, bool isNamespace, CancellationToken cancellationToken)
    {
        var isMemberScoped = symbol is ILocalSymbol
            or IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction } };
        if (isMemberScoped)
        {
            var location = symbol.Locations.First(l => l.IsInSource);
            var originalRoot = await location.SourceTree!.GetRootAsync(cancellationToken);
            var originalMember = originalRoot.FindToken(location.SourceSpan.Start).Parent!.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstInOrder();
            var document = updated.GetDocument(original.GetDocumentId(location.SourceTree)!)!;
            var updatedRoot = (await document.GetSyntaxRootAsync(cancellationToken))!;
            // The member's own start does not move: every rewritten token is inside it. A top-level statement's locals
            // are visible to the other top-level statements, so there the whole file is the scope.
            var scope = originalMember is GlobalStatementSyntax
                ? updatedRoot.FullSpan
                : updatedRoot.FindToken(originalMember.SpanStart).Parent!.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstInOrder().FullSpan;
            return await ResidualMentionScanner.ScanAsync(document, scope, _workspaceManager.GetSolutionRoot(), name, cancellationToken);
        }

        // A method parameter shares its name with unrelated symbols across the solution; code that binds is not a leftover.
        return await ResidualMentionScanner.ScanAsync(updated, _workspaceManager.GetSolutionRoot(), name, isNamespace, dropBoundCodeHits: symbol is IParameterSymbol, cancellationToken);
    }

    private static async Task<SymbolHandle?> TryResolveUpdatedHandleAsync(SymbolHandle handle, ISymbol originalSymbol, Solution originalSolution, Solution updatedSolution, string newName, CancellationToken cancellationToken = default)
    {
        try
        {
            var originalLocation = originalSymbol.Locations.FirstOrDefault(l => l.IsInSource);
            if (originalLocation is null)
            {
                return null;
            }

            // Looked up in the original solution: the renamed document has a new tree, which the old tree does not map to.
            var docId = originalSolution.GetDocumentId(originalLocation.SourceTree!);
            if (docId is null)
            {
                return null;
            }

            var updatedDoc = updatedSolution.GetDocument(docId);
            if (updatedDoc is null)
            {
                return null;
            }

            var updatedRoot = await updatedDoc.GetSyntaxRootAsync(cancellationToken);
            var updatedModel = await updatedDoc.GetSemanticModelAsync(cancellationToken);
            if (updatedRoot is null || updatedModel is null)
            {
                return null;
            }

            // A rename adds and removes no declarations, so the renamed one is the same-numbered node of its syntax kind.
            var originalRoot = await originalLocation.SourceTree!.GetRootAsync(cancellationToken);
            var originalNode = originalRoot.FindToken(originalLocation.SourceSpan.Start).Parent;
            if (originalNode is null)
            {
                return null;
            }

            var ordinal = originalRoot.DescendantNodes().Where(n => n.RawKind == originalNode.RawKind).TakeWhile(n => n != originalNode).Count();
            var renamedNode = updatedRoot.DescendantNodes().Where(n => n.RawKind == originalNode.RawKind).Skip(ordinal).FirstInOrderOrDefault();
            if (renamedNode is null || updatedModel.GetDeclaredSymbol(renamedNode, cancellationToken) is not { } declaredSymbol || declaredSymbol.Name != newName.TrimStart('@'))
            {
                return null;
            }

            var newDocCommentId = declaredSymbol.GetDocumentationCommentId();
            return newDocCommentId is null ? null : new SymbolHandle(handle.ProjectName, newDocCommentId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    [Obsolete("No production caller, and it picks its target by first match. Move it to the shared symbol resolver before use.", DiagnosticId = "RSDEAD001")]
    public async Task<DocumentEditResult> ConvertIndexerToMethodAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var indexer = root?.DescendantNodes().OfType<IndexerDeclarationSyntax>().FirstInOrderOrDefault();
        if (indexer == null)
        {
            throw DeclarationNotFound.NoneDeclared("Indexer not found.", "indexer", filePath.ToString(), MissingTargetKinds.Property);
        }

        var blockBody = indexer.AccessorList?.Accessors.ExactlyOneOrDefault(a => a.IsKind(SyntaxKind.GetAccessorDeclaration))?.Body;
        var arrowExpr = indexer.ExpressionBody?.Expression ?? indexer.AccessorList?.Accessors.ExactlyOneOrDefault(a => a.IsKind(SyntaxKind.GetAccessorDeclaration))?.ExpressionBody?.Expression;
        MethodDeclarationSyntax getter;
        if (blockBody != null)
        {
            getter = SyntaxFactory.MethodDeclaration(indexer.Type, "Get").WithModifiers(indexer.Modifiers).WithParameterList(SyntaxFactory.ParameterList(indexer.ParameterList.Parameters)).WithBody(blockBody);
        }
        else if (arrowExpr != null)
        {
            getter = SyntaxFactory.MethodDeclaration(indexer.Type, "Get").WithModifiers(indexer.Modifiers).WithParameterList(SyntaxFactory.ParameterList(indexer.ParameterList.Parameters)).WithExpressionBody(SyntaxFactory.ArrowExpressionClause(arrowExpr)).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));
        }
        else
        {
            throw new TargetIneligibleException("Indexer has no get accessor body or expression body to convert.");
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = "// Indexer converted to method.",
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, indexer, getter, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    [Obsolete("No production caller, and it picks its target by first match. Move it to the shared symbol resolver before use.", DiagnosticId = "RSDEAD001")]
    public async Task<DocumentEditResult> ExtractConstantAsync(FilePathWrapper filePath, string contextSnippet, string constantName, string visibility = "private", string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (await document.GetSyntaxRootAsync(cancellationToken))!;
        var text = await document.GetTextAsync(cancellationToken);
        if (!SnippetLookup.TryResolve(text, contextSnippet, lineBefore, lineAfter, out var snippetResult))
        {
            var formatted = SnippetErrorFormatter.Build(snippetResult, text, contextSnippet, "contextSnippet");
            throw new InvalidArgumentException(formatted.Message) { Facts = formatted.Facts };
        }

        var snippetMatch = snippetResult.Matches.ExactlyOne();
        var pos = snippetMatch.Start;

        var node = root.FindNode(new Microsoft.CodeAnalysis.Text.TextSpan(pos, snippetMatch!.Length));
        var literal = node.DescendantNodesAndSelf().OfType<LiteralExpressionSyntax>().FirstInOrderOrDefault() ?? node.AncestorsAndSelf().OfType<LiteralExpressionSyntax>().FirstInOrderOrDefault();
        if (literal == null)
        {
            throw new TargetIneligibleException("Cannot convert: literal not found.");
        }

        var containingType = literal.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault();
        if (containingType == null)
        {
            throw new TargetIneligibleException("Cannot convert: containing type not found.");
        }

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        TypeSyntax constType;
        if (semanticModel != null)
        {
            var typeInfo = semanticModel.GetTypeInfo(literal, cancellationToken);
            constType = typeInfo.Type != null ? SyntaxFactory.ParseTypeName(typeInfo.Type.ToDisplayString()) : SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.ObjectKeyword));
        }
        else
        {
            constType = SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.ObjectKeyword));
        }

        var accessMod = visibility switch
        {
            "public" => SyntaxKind.PublicKeyword,
            "protected" => SyntaxKind.ProtectedKeyword,
            "internal" => SyntaxKind.InternalKeyword,
            _ => SyntaxKind.PrivateKeyword
        };
        var constDecl = SyntaxFactory.FieldDeclaration(SyntaxFactory.VariableDeclaration(constType).WithVariables(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.VariableDeclarator(constantName).WithInitializer(SyntaxFactory.EqualsValueClause(literal.WithoutTrivia()))))).WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(accessMod), SyntaxFactory.Token(SyntaxKind.ConstKeyword)));
        var literalValue = literal.Token.Text;
        var allLiterals = containingType.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.Token.Text == literalValue).ToList();
        var trackedRoot = root.TrackNodes(new SyntaxNode[] { containingType }.Concat(allLiterals));
        foreach (var lit in allLiterals)
        {
            var current = trackedRoot.GetCurrentNode(lit)!;
            trackedRoot = trackedRoot.ReplaceNode(current, SyntaxFactory.IdentifierName(constantName).WithTriviaFrom(current));
        }

        var currentType = trackedRoot.GetCurrentNode(containingType)!;
        var newType = currentType.WithMembers(((TypeDeclarationSyntax)currentType).Members.Insert(0, constDecl));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, trackedRoot, currentType, newType, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> ExtractLocalVariableAsync(FilePathWrapper filePath, string contextSnippet, string? newVariableName = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (await document.GetSyntaxRootAsync(cancellationToken))!;
        var text = await document.GetTextAsync(cancellationToken);
        if (!SnippetLookup.TryResolve(text, contextSnippet, lineBefore, lineAfter, out var snippetResult))
        {
            var formatted = SnippetErrorFormatter.Build(snippetResult, text, contextSnippet, "contextSnippet");
            // ContextHelper's message ("contextSnippet not found"/"ambiguous (N matches)") is
            // necessarily generic -> ContextHelper only sees raw text offsets, it has no symbolName
            // or declaration list to enumerate the way SyntaxTargetResolver's candidate
            // hint does, and this tool has no name argument at all (it targets an expression by its
            // literal text, not a named declaration) -> so there is no candidate set to report here
            // the way there is for the member/type lookups in SyntaxTargetResolver. Name the calls that show real file
            // content as options (facts and options only, no orders), with the request's filePath prefilled.
            // TODO: this lead names GetFileOutline outside the shared builders; move it to Rendering with the other next steps (plan_shared_text_builders_typed_facts).
            var outline = ToolCallHint.Call("GetFileOutline", ("filePath", filePath.ToString()));
            throw new InvalidArgumentException(formatted.Message + $" {outline} shows what the file declares; lineBefore/lineAfter (the single line immediately before/after) narrow a match to one place.") { Facts = formatted.Facts };
        }

        var snippetMatch = snippetResult.Matches.ExactlyOne();
        var pos = snippetMatch.Start;

        // Find the expression that matches the context snippet - use same logic as IntroduceVariableAsync.
        // Comparison is whitespace-collapsed (not raw-trimmed) so a caller who reproduces the exact
        // expression but with different internal spacing (e.g. around operators) still hits this exact
        // path instead of silently falling through to the ambiguous nearest-enclosing-expression guess
        // below -> that fallback exists for a genuinely partial contextSnippet, not a whitespace variant
        // of a complete one.
        var normalizedSnippet = System.Text.RegularExpressions.Regex.Replace(contextSnippet.Trim(), @"\s+", " ");
        var exactMatch = root.DescendantNodes().OfType<ExpressionSyntax>().Where(e => e.SpanStart == pos && System.Text.RegularExpressions.Regex.Replace(e.ToString().Trim(), @"\s+", " ") == normalizedSnippet).FirstInOrderOrDefault();
        // No nearest-enclosing-expression fallback (D21): a snippet that is only part of an expression is
        // refused, listing the whole expressions that start at the match or enclose its first token, so the
        // caller picks one instead of silently extracting a larger expression than it named.
        var expression = exactMatch;
        if (expression == null)
        {
            var landedLine = text.Lines.GetLineFromPosition(pos).LineNumber + 1;
            var wholeExpressions = root.DescendantNodes().OfType<ExpressionSyntax>().Where(e => e.SpanStart == pos).Concat(root.FindToken(pos).Parent?.AncestorsAndSelf().OfType<ExpressionSyntax>() ?? Enumerable.Empty<ExpressionSyntax>()).Select(e => System.Text.RegularExpressions.Regex.Replace(e.ToString().Trim(), @"\s+", " ")).Where(s => s.Length > 0).Distinct().Take(8).Select(s => "'" + (s.Length > 120 ? s.Substring(0, 120) + "..." : s) + "'").ToList();
            var listing = wholeExpressions.Count == 0 ? "No expression starts at or encloses that position." : "Whole expressions at that position: " + string.Join(", ", wholeExpressions) + ".";
            throw new InvalidArgumentException($"contextSnippet was found at line {landedLine} but is not the full text of one expression (it may be part of an expression, span a statement, or cross an expression boundary). {listing} exactExpressionText takes the full text of exactly one expression.");
        }

        // Find the containing method
        var containingMethod = expression.Ancestors().OfType<MethodDeclarationSyntax>().FirstInOrderOrDefault();
        if (containingMethod == null || containingMethod.Body == null)
        {
            throw new TargetIneligibleException("Cannot convert: containing method not found.");
        }

        // Find the containing statement and block
        var containingStatement = expression.Ancestors().OfType<StatementSyntax>().FirstInOrderOrDefault();
        if (containingStatement == null)
        {
            throw new TargetIneligibleException("Cannot convert: containing statement not found.");
        }

        var containingBlock = containingStatement.Parent as BlockSyntax;
        if (containingBlock == null)
        {
            throw new TargetIneligibleException("Cannot convert: containing block not found.");
        }

        // Skip if expression is already a standalone variable declaration
        if (containingStatement is LocalDeclarationStatementSyntax existingDecl && existingDecl.Declaration.Variables.Count == 1 && existingDecl.Declaration.Variables[0].Initializer?.Value?.IsEquivalentTo(expression) == true)
        {
            var existingName = existingDecl.Declaration.Variables[0].Identifier.Text;
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = $"'{existingName}' is already a local variable - nothing to extract.",
                UpdatedText = text.ToString()
            };
        }

        // Skip if expression has potential side effects (method calls, assignments)
        if (HasSideEffects(expression))
        {
            throw new TargetIneligibleException("Cannot convert: expression has potential side effects.");
        }

        // Generate or validate variable name
        var varName = newVariableName;
        if (string.IsNullOrWhiteSpace(varName))
        {
            var baseName = InferVariableName(expression);
            varName = ContextHelper.GetUniqueVariableName(containingMethod.Body, baseName);
        }
        else
        {
            // Check if provided name conflicts
            varName = ContextHelper.GetUniqueVariableName(containingMethod.Body, varName);
        }

        // Infer type from semantic analysis if possible
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        TypeSyntax? inferredType = null;
        if (semanticModel != null)
        {
            var typeInfo = semanticModel.GetTypeInfo(expression, cancellationToken);
            if (typeInfo.Type != null)
            {
                inferredType = SyntaxFactory.ParseTypeName(typeInfo.Type.ToDisplayString());
            }
        }

        // Create variable declaration with 'var' type
        var varDecl = SyntaxFactory.LocalDeclarationStatement(SyntaxFactory.VariableDeclaration(SyntaxFactory.IdentifierName("var")).WithVariables(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.VariableDeclarator(varName).WithInitializer(SyntaxFactory.EqualsValueClause(expression.WithoutTrivia())))));
        // Handle parenthesized expressions - replace outer parens too if the expression is the sole content
        SyntaxNode nodeToReplace = expression;
        if (expression.Parent is ParenthesizedExpressionSyntax parenParent && parenParent.Expression == expression)
        {
            nodeToReplace = parenParent;
        }

        var varRef = SyntaxFactory.IdentifierName(varName).WithTriviaFrom(nodeToReplace);
        // Track all nodes that need to be replaced
        var trackedRoot = root.TrackNodes(new SyntaxNode[] { nodeToReplace, containingStatement, containingBlock });
        // Replace the expression with variable reference
        var newRoot = trackedRoot.ReplaceNode(trackedRoot.GetCurrentNode(nodeToReplace)!, varRef);
        // Get updated statement and block
        var currentStatement = newRoot.GetCurrentNode(containingStatement)!;
        var currentBlock = newRoot.GetCurrentNode(containingBlock)!;
        // Find the index where we insert the variable declaration
        var idx = currentBlock.Statements.IndexOf(currentStatement);
        if (idx < 0)
        {
            throw new TargetIneligibleException("Cannot convert: statement index not found.");
        }

        // Insert variable declaration before the statement
        var newBlock = currentBlock.WithStatements(currentBlock.Statements.Insert(idx, varDecl));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            ExtractedVariableName = varName,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, newRoot, currentBlock, newBlock, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    private static bool HasSideEffects(ExpressionSyntax expression)
    {
        // Check for method calls, assignments, and other side-effect operations
        var descendants = expression.DescendantNodesAndSelf();
        // Method invocations are risky unless they're property getters
        if (descendants.OfType<InvocationExpressionSyntax>().Any())
        {
            return true;
        }

        // Assignment expressions always have side effects
        if (descendants.OfType<AssignmentExpressionSyntax>().Any())
        {
            return true;
        }

        // Pre/post increment/decrement
        if (descendants.OfType<PostfixUnaryExpressionSyntax>().Any())
        {
            return true;
        }

        if (descendants.OfType<PrefixUnaryExpressionSyntax>().Any(p => p.IsKind(SyntaxKind.PreIncrementExpression) || p.IsKind(SyntaxKind.PreDecrementExpression)))
        {
            return true;
        }

        return false;
    }

    private static string InferVariableName(ExpressionSyntax expression)
    {
        // Try to infer a meaningful variable name from the expression
        return expression switch
        {
            // Binary operations: "x + y" -> "sum", "x * y" -> "product"
            BinaryExpressionSyntax binary => binary.OperatorToken.Kind() switch
            {
                SyntaxKind.PlusToken => "sum",
                SyntaxKind.MinusToken => "difference",
                SyntaxKind.AsteriskToken => "product",
                SyntaxKind.SlashToken => "quotient",
                SyntaxKind.PercentToken => "remainder",
                SyntaxKind.GreaterThanToken or SyntaxKind.LessThanToken or SyntaxKind.GreaterThanEqualsToken or SyntaxKind.LessThanEqualsToken or SyntaxKind.EqualsEqualsToken or SyntaxKind.ExclamationEqualsToken => "comparison",
                SyntaxKind.AmpersandAmpersandToken or SyntaxKind.BarBarToken => "condition",
                _ => "result"
            },
            // Member access: "obj.Property" -> "property"
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.Text.ToLowerInvariant(),
            // Identifier: "x" -> "x"
            IdentifierNameSyntax ident => ident.Identifier.Text,
            // String literals: "..." -> "text" or "str"
            LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.StringLiteralExpression) => "text",
            // Numeric literals
            LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.NumericLiteralExpression) => "value",
            // Default fallback
            _ => "extracted"
        };
    }

    public async Task<ControlFlowSummary> AnalyzeControlFlowAsync(FilePathWrapper filePath, string methodName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (await document.GetSyntaxRootAsync(cancellationToken))!;
        var text = await document.GetTextAsync(cancellationToken);
        MethodDeclarationSyntax? method = null;
        if (contextSnippet != null)
        {
            var pos = SnippetLookup.TryResolve(text, contextSnippet, lineBefore, lineAfter, out var lookup) ? lookup.Matches.ExactlyOne().Start : -1;
            if (pos >= 0)
            {
                method = root.FindNode(new Microsoft.CodeAnalysis.Text.TextSpan(pos, 0)).AncestorsAndSelf().OfType<MethodDeclarationSyntax>().FirstInOrderOrDefault();
            }
        }

        method ??= RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList(), "Method", methodName);
        if (method == null)
        {
            // TODO: lead names tool calls itself (advice outside the builders); remove with the rest of the tool-naming texts
            throw DeclarationNotFound.NotFound($"Method '{methodName}' not found in '{filePath}'. Searched: method declarations in the file by name. Next: {ToolCallHint.Call("GetFileOutline", ("filePath", filePath))} to list its methods, or {ToolCallHint.Call("Search", ("mode", "method"), ("query", methodName))}.", "method", nameof(methodName), methodName, root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text), filePath, MissingTargetKinds.Method, methodName, includeOutlineCall: false);
        }

        if (method.Body == null)
        {
            throw new TargetIneligibleException($"Method '{methodName}' in '{filePath}' has no body (abstract, extern or interface member), so control-flow analysis does not apply. Next: pick a method with a body from GetFileOutline.");
        }

        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (model == null)
        {
            throw new InvalidArgumentException($"Semantic model for '{filePath}' is unavailable. Next: confirm the project compiles with {ToolCallHint.Call("Build")}.");
        }

        var flow = model.AnalyzeControlFlow(method.Body)!;

        var returnPoints = flow.ReturnStatements.Select(r => r.ToString().Trim()).ToList();
        var throwPoints = method.Body.DescendantNodes().OfType<ThrowStatementSyntax>().Select(t => t.ToString().Trim()).ToList();
        return new ControlFlowSummary(methodName, flow.EndPointIsReachable == false, flow.ReturnStatements.Length > 0, flow.ReturnStatements.Length == 0, returnPoints, throwPoints, flow.ExitPoints.Length);
    }

    public async Task<DataFlowSummary> AnalyzeDataFlowAsync(FilePathWrapper filePath, string methodName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (await document.GetSyntaxRootAsync(cancellationToken))!;
        var text = await document.GetTextAsync(cancellationToken);
        MethodDeclarationSyntax? method = null;
        if (contextSnippet != null)
        {
            var pos = SnippetLookup.TryResolve(text, contextSnippet, lineBefore, lineAfter, out var lookup) ? lookup.Matches.ExactlyOne().Start : -1;
            if (pos >= 0)
            {
                method = root.FindNode(new Microsoft.CodeAnalysis.Text.TextSpan(pos, 0)).AncestorsAndSelf().OfType<MethodDeclarationSyntax>().FirstInOrderOrDefault();
            }
        }

        method ??= RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList(), "Method", methodName);
        if (method == null)
        {
            // TODO: lead names tool calls itself (advice outside the builders); remove with the rest of the tool-naming texts
            throw DeclarationNotFound.NotFound($"Method '{methodName}' not found in '{filePath}'. Searched: method declarations in the file by name. Next: {ToolCallHint.Call("GetFileOutline", ("filePath", filePath))} to list its methods, or {ToolCallHint.Call("Search", ("mode", "method"), ("query", methodName))}.", "method", nameof(methodName), methodName, root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text), filePath, MissingTargetKinds.Method, methodName, includeOutlineCall: false);
        }

        if (method.Body == null)
        {
            throw new TargetIneligibleException($"Method '{methodName}' in '{filePath}' has no body (abstract, extern or interface member), so data-flow analysis does not apply. Next: pick a method with a body from GetFileOutline.");
        }

        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (model == null)
        {
            throw new InvalidArgumentException($"Semantic model for '{filePath}' is unavailable. Next: confirm the project compiles with {ToolCallHint.Call("Build")}.");
        }

        DataFlowAnalysis flow;
        try
        {
            flow = model.AnalyzeDataFlow(method.Body)!;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new TargetIneligibleException($"Data-flow analysis of method '{methodName}' in '{filePath}' failed: the body may contain constructs the analysis does not support.");
        }

        var warnings = new List<string>();
        var writtenOnly = flow.WrittenInside.Except(flow.ReadInside).ToList();
        foreach (var v in writtenOnly)
        {
            warnings.Add($"'{v.Name}' is written but never read - possible dead assignment.");
        }

        return new DataFlowSummary(methodName, flow.ReadOutside.Select(s => s.Name).ToList(), flow.WrittenInside.Select(s => s.Name).ToList(), flow.ReadInside.Select(s => s.Name).ToList(), flow.WrittenOutside.Select(s => s.Name).ToList(), flow.Captured.Select(s => s.Name).ToList(), warnings);
    }

    /// <summary>
    /// Annotates the outermost qualified names and member accesses whose symbol lives in <paramref name="namespaceName"/>,
    /// so the Simplifier pass that follows has something to shorten. Names inside using directives are skipped.
    /// </summary>
    private static async Task<Document> AnnotateNamesInAddedNamespaceAsync(Document document, string namespaceName, CancellationToken cancellationToken)
    {
        if (namespaceName.StartsWith("static "))
        {
            return document;
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (root == null || model == null)
        {
            return document;
        }

        var names = root.DescendantNodes()
            .Where(n => n is QualifiedNameSyntax or MemberAccessExpressionSyntax)
            .Where(n => n.Parent is not (QualifiedNameSyntax or MemberAccessExpressionSyntax))
            .Where(n => !n.Ancestors().OfType<UsingDirectiveSyntax>().Any())
            .Where(n => model.GetSymbolInfo(n, cancellationToken).Symbol?.ContainingNamespace?.ToDisplayString() == namespaceName)
            .ToList();
        if (names.Count == 0)
        {
            return document;
        }

        var annotatedRoot = root.ReplaceNodes(names, (original, _) => original.WithAdditionalAnnotations(Simplifier.Annotation, Formatter.Annotation));
        return document.WithSyntaxRoot(annotatedRoot);
    }

    public async Task<DocumentEditResult> AddUsingDirectiveAsync(FilePathWrapper filePath, string namespaceName, bool simplifyExisting = false, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (CompilationUnitSyntax?)await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        // Idempotency check
        var targetName = namespaceName.StartsWith("static ") ? namespaceName[7..] : namespaceName;
        if (root.Usings.Any(u => u.Name?.ToString() == targetName))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = "Using directive already exists.",
                UpdatedText = root.ToFullString()
            };
        }

        // The resolved line ending (IWorkspaceMutator.ResolveEol), not a hard-coded CRLF.
        var originalText = await document.GetTextAsync(cancellationToken);
        var eol = await _workspaceManager.ResolveEolAsync(document, cancellationToken);
        UsingDirectiveSyntax newUsing;
        if (namespaceName.StartsWith("static "))
        {
            newUsing = SyntaxFactory.UsingDirective(SyntaxFactory.Token(SyntaxKind.StaticKeyword).WithTrailingTrivia(SyntaxFactory.Space), null, SyntaxFactory.ParseName(namespaceName[7..])).WithTrailingTrivia(SyntaxFactory.EndOfLine(eol));
        }
        else
        {
            newUsing = SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(namespaceName)).WithTrailingTrivia(SyntaxFactory.EndOfLine(eol));
        }

        var newRoot = root.AddUsings(newUsing.WithAdditionalAnnotations(Formatter.Annotation));
        var formattedDoc = await RoslynSentinel.Engines.Core.Support.RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, eol, cancellationToken);
        if (simplifyExisting)
        {
            // Semantic-safe shortening of now-redundant fully-qualified names. Names resolving into the added
            // namespace are annotated first, because Simplifier.ReduceAsync only touches annotated nodes. It then
            // consults the semantic model per-node, so it only reduces a qualified name when doing so introduces no
            // ambiguity in this file.
            formattedDoc = await AnnotateNamesInAddedNamespaceAsync(formattedDoc, namespaceName, cancellationToken);
            var reducedDoc = await Simplifier.ReduceAsync(formattedDoc, Simplifier.Annotation, cancellationToken: cancellationToken);
            var simplifiedRoot = await reducedDoc.GetSyntaxRootAsync(cancellationToken);
            // Format only the spans the shortening touched (annotated with Formatter.Annotation by the helper), never the whole file.
            formattedDoc = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(formattedDoc, simplifiedRoot!, eol, cancellationToken);
        }

        // Roslyn's Formatter emits the platform newline for any line break it creates or re-flows, so
        // a file that used one consistent style (e.g. LF on Windows) would come back mixed. When the
        // original was single-style, hold the result to that style; an already-mixed file is left as
        // the formatter produced it rather than rewriting its minority lines.
        var formattedText = (await formattedDoc.GetTextAsync(cancellationToken)).ToString();
        if (EolChangeGuard.Count(originalText.ToString()).IsSingleStyle)
        {
            formattedText = EolUtilities.NormalizeEol(formattedText, eol);
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = formattedText
        };
    }

    public async Task<DocumentEditResult> RemoveUsingDirectiveAsync(FilePathWrapper filePath, string namespaceName, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (CompilationUnitSyntax?)await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var targetName = namespaceName.StartsWith("static ") ? namespaceName[7..] : namespaceName;
        var isStaticTarget = namespaceName.StartsWith("static ");
        var existing = root.Usings.FirstInOrderOrDefault(u => u.Name?.ToString() == targetName && u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) == isStaticTarget);
        if (existing == null)
        {
            var usingNames = root.Usings.Select(u => (u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) ? "static " : "") + u.Name?.ToString()).OfType<string>().ToList();
            var detail = usingNames.Count == 0
                ? DeclarationNotFound.DescribeNoneDeclared("using directive", filePath)
                : DeclarationNotFound.Describe("using directive", nameof(namespaceName), namespaceName, usingNames, filePath);
            throw new NotFoundException($"Using directive '{namespaceName}' not found. {detail.Message}", MissingTargetKinds.UsingDirective, namespaceName) { Facts = detail.Facts };
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.RemoveNodePreservingTriviaAsync(document, root, existing, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken: cancellationToken)
        };
    }

    public async Task<List<UsingDirectiveInfo>> GetUsingDirectivesAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (CompilationUnitSyntax?)await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            return [];
        }

        return root.Usings.Select(u => new UsingDirectiveInfo(Name: u.Name?.ToString() ?? "", IsStatic: u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword), Alias: u.Alias?.Name.ToString())).ToList();
    }

    public async Task<DocumentEditResult> AddSummaryCommentAsync(FilePathWrapper filePath, string targetName, string summaryText, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containingTypeName = null, CancellationToken cancellationToken = default, PreferredTarget? preferredTarget = null)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        return await AddSummaryCommentCoreAsync(document, filePath, targetName, summaryText, contextSnippet, lineBefore, lineAfter, containingTypeName, cancellationToken, preferredTarget);
    }

    // A name alone does not say whether a class or its same-named constructor was picked, so a successful summary edit
    // reports the resolved declaration's kind and containing type in DocumentEditResult.Message.
    private static string DescribeSummaryTarget(SyntaxNode target, string targetName)
    {
        var kind = target.Kind() switch
        {
            SyntaxKind.ClassDeclaration => "class",
            SyntaxKind.StructDeclaration => "struct",
            SyntaxKind.InterfaceDeclaration => "interface",
            SyntaxKind.RecordDeclaration or SyntaxKind.RecordStructDeclaration => "record",
            SyntaxKind.EnumDeclaration => "enum",
            SyntaxKind.EnumMemberDeclaration => "enum member",
            SyntaxKind.ConstructorDeclaration => "constructor",
            SyntaxKind.MethodDeclaration => "method",
            SyntaxKind.PropertyDeclaration => "property",
            SyntaxKind.FieldDeclaration => "field",
            SyntaxKind.EventDeclaration or SyntaxKind.EventFieldDeclaration => "event",
            SyntaxKind.DelegateDeclaration => "delegate",
            _ => "declaration",
        };
        var containingType = target.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text;
        return containingType is null ? $"{kind} '{targetName}'" : $"{kind} '{targetName}' in '{containingType}'";
    }

    /// <summary>
    /// Core of <see cref="AddSummaryCommentAsync"/>, factored out to accept a <see cref="Document"/>
    /// directly instead of always resolving one from <c>_workspaceManager.GetSolutionAsync(ReadSource.Committed, ...)</c>.
    /// Lets a caller that's evolving its own local <see cref="Solution"/> fork across multiple edits
    /// (e.g. <c>CommentingEngine</c> commenting several members in the same file before a single
    /// disk write) reuse this logic without each call reading back the workspace's committed state.
    /// </summary>
    public async Task<DocumentEditResult> AddSummaryCommentCoreAsync(Document document, FilePathWrapper filePath, string targetName, string summaryText, string? contextSnippet, string? lineBefore, string? lineAfter, string? containingTypeName, CancellationToken cancellationToken, PreferredTarget? preferredTarget = null)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var target = await ResolveSummaryTargetAsync(document, root, sourceText, targetName, contextSnippet, lineBefore, lineAfter, containingTypeName, preferredTarget, "add", cancellationToken);

        if (target == null)
        {
            throw DeclarationNotFound.NotFound("Cannot edit: target not found.", "declaration", nameof(targetName), targetName, DeclarationNamesIn(root), filePath, MissingTargetKinds.Declaration, targetName);
        }

        // baseIndent is derived first because docText bakes it into every line of the synthetic doc
        // comment (ParseMemberDeclaration has no notion of "the target's real indent" -> whatever
        // whitespace is in the string is exactly what ends up in the parsed trivia).
        var baseIndent = target.GetLeadingTrivia().LastInOrderOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia));
        var indentText = baseIndent != default ? baseIndent.ToFullString() : "";
        var normalizedSummary = NormalizeSummaryText(summaryText);
        var docText = BuildDocCommentText(target, indentText, normalizedSummary, await _workspaceManager.ResolveEolAsync(document, cancellationToken));
        var parsedMember = SyntaxFactory.ParseMemberDeclaration(docText);
        var docTrivia = parsedMember!.GetLeadingTrivia().Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)).ToList();

        // Keep the target's own real leading trivia that isn't the doc comment itself -> blank-line
        // separators from the previous member and any pre-existing "// planted scenario" line
        // comments -> in their original relative order and indentation, then splice the freshly
        // indented doc comment in immediately before the target's own base indent. A pre-existing
        // XML doc comment is dropped here deliberately: this is an Add operation and replaces
        // whatever summary was already present.
        var keptLeading = target.GetLeadingTrivia()
            .Where(t => !t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
            .ToList();
        var rebuiltTrivia = new List<SyntaxTrivia>(keptLeading);
        rebuiltTrivia.AddRange(docTrivia);
        if (baseIndent != default)
        {
            rebuiltTrivia.Add(baseIndent);
        }

        // newTrivia's indentation is already correct by construction (derived from the target's own
        // base indent) -> do NOT run NormalizeWhitespace() on the result: it re-indents the whole tree
        // and, when a SingleLineDocumentationCommentTrivia is immediately followed by a plain
        // SingleLineCommentTrivia at the same level, inserts a spurious extra leading space before
        // the plain comment. Confirmed via a debug dump comparing pre/post-normalize output -> the
        // trivia list built above renders correctly before that call and only gets corrupted by it.
        var newTrivia = SyntaxFactory.TriviaList(rebuiltTrivia);
        var newRoot = root.ReplaceNode(target, target.WithLeadingTrivia(newTrivia));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = DescribeSummaryTarget(target, targetName),
            UpdatedText = newRoot.ToFullString()
        };
    }

    // Mirrors VS/Roslyn's native "///" auto-generate scaffold: <param>/<typeparam> per declared
    // parameter/type-parameter and <returns> when the member has a non-void return type, same as
    // typing "///" above the member would produce -> just with the tag bodies left empty rather than
    // filled in by hand, exactly like the native feature does (see docs history: GitHub Copilot,
    // not base VS, is what fills tag bodies with real prose -> base VS only emits the empty shape).
    // Only MethodDeclarationSyntax/ConstructorDeclarationSyntax carry a ParameterList; other taggable
    // member kinds (property, enum, enum member) fall through to a bare <summary>, same as before.
    private static string BuildDocCommentText(SyntaxNode target, string indentText, string normalizedSummary, string eol)
    {
        SeparatedSyntaxList<ParameterSyntax>? parameters = target switch
        {
            MethodDeclarationSyntax m => m.ParameterList.Parameters,
            ConstructorDeclarationSyntax c => c.ParameterList.Parameters,
            _ => null,
        };
        SeparatedSyntaxList<TypeParameterSyntax>? typeParameters = target is MethodDeclarationSyntax { TypeParameterList: { } tpl } ? tpl.Parameters : null;
        TypeSyntax? returnType = target is MethodDeclarationSyntax methodForReturn ? methodForReturn.ReturnType : null;

        var lines = new List<string> { $"{indentText}/// <summary>", $"{indentText}/// {normalizedSummary}", $"{indentText}/// </summary>" };

        if (typeParameters != null)
        {
            foreach (var tp in typeParameters.Value)
            {
                lines.Add($"{indentText}/// <typeparam name=\"{tp.Identifier.Text}\"></typeparam>");
            }
        }

        if (parameters != null)
        {
            foreach (var p in parameters.Value)
            {
                lines.Add($"{indentText}/// <param name=\"{p.Identifier.Text}\"></param>");
            }
        }

        // "void"/"Task" (no result) get no <returns> -> matches VS's own native behavior, which only
        // emits <returns> for a genuinely non-void, non-plain-Task return type.
        if (returnType != null && returnType is not PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword }
            && returnType is not IdentifierNameSyntax { Identifier.Text: "Task" })
        {
            lines.Add($"{indentText}/// <returns></returns>");
        }

        lines.Add($"{indentText}void __Dummy__() {{}}");
        // eol is the resolved line ending (IWorkspaceMutator.ResolveEol), not a hard-coded "\n".
        return string.Join(eol, lines);
    }

    // Callers sometimes pass summaryText already shaped as a doc comment (e.g. "/// <summary>...</summary>"
    // or "<summary>...</summary>") instead of plain prose, which would otherwise get wrapped a second time
    // into malformed nested <summary> tags. Strip any such wrapping so the caller's text is always
    // re-wrapped exactly once, regardless of the shape they supplied it in.
    private static string NormalizeSummaryText(string summaryText)
    {
        var lines = summaryText.Replace("\r\n", "\n").Split('\n').Select(line =>
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("///"))
            {
                trimmed = trimmed[3..].TrimStart();
            }

            return trimmed;
        }).Where(line => !line.Equals("<summary>", StringComparison.OrdinalIgnoreCase) && !line.Equals("</summary>", StringComparison.OrdinalIgnoreCase) && line.Length > 0);
        var joined = string.Join(" ", lines).Trim();
        if (joined.StartsWith("<summary>", StringComparison.OrdinalIgnoreCase))
        {
            joined = joined[9..];
        }

        if (joined.EndsWith("</summary>", StringComparison.OrdinalIgnoreCase))
        {
            joined = joined[..^10];
        }

        return joined.Trim();
    }

    public async Task<DocumentEditResult> RemoveSummaryCommentAsync(FilePathWrapper filePath, string targetName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containingTypeName = null, CancellationToken cancellationToken = default, PreferredTarget? preferredTarget = null)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var target = await ResolveSummaryTargetAsync(document, root, sourceText, targetName, contextSnippet, lineBefore, lineAfter, containingTypeName, preferredTarget, "remove", cancellationToken);

        if (target == null)
        {
            throw DeclarationNotFound.NotFound("Cannot edit: target not found.", "declaration", nameof(targetName), targetName, DeclarationNamesIn(root), filePath, MissingTargetKinds.Declaration, targetName);
        }

        if (!target.GetLeadingTrivia().Any(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.NoCandidatesFound,
                FilePath = filePath,
                Message = "No summary comment present.",
                UpdatedText = root.ToFullString()
            };
        }

        var stripped = target.GetLeadingTrivia().Where(t => !t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)).ToList();
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = DescribeSummaryTarget(target, targetName),
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, target, target.WithLeadingTrivia(SyntaxFactory.TriviaList(stripped)), await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken, RoslynFormattingHelper.TriviaEditIntent.ReplaceLeading)
        };
    }

    public async Task<(EditOutcome Outcome, string? Message, string? SummaryText)> GetSummaryCommentAsync(FilePathWrapper filePath, string targetName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containingTypeName = null, CancellationToken cancellationToken = default, PreferredTarget preferredTarget = PreferredTarget.constructor)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException($"Syntax root of '{filePath}' is unavailable. Next: confirm the file is a plain .cs source file with {ToolCallHint.Call("GetFileOutline")}.");
        }

        var target = await ResolveSummaryTargetAsync(document, root, sourceText, targetName, contextSnippet, lineBefore, lineAfter, containingTypeName, preferredTarget, "view", cancellationToken);

        if (target == null)
        {
            // TODO: lead names tool calls itself (advice outside the builders); remove with the rest of the tool-naming texts
            throw DeclarationNotFound.NotFound($"Target '{targetName}' not found in '{filePath}'. Searched: symbols named '{targetName}' in the file. Next: {ToolCallHint.Call("Search", ("mode", "symbol"), ("query", targetName))} or {ToolCallHint.Call("GetFileOutline", ("filePath", filePath))}.", "declaration", nameof(targetName), targetName, DeclarationNamesIn(root), filePath, MissingTargetKinds.Symbol, targetName, includeOutlineCall: false);
        }

        var docTrivia = target.GetLeadingTrivia().FirstInOrderOrDefault(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia));
        if (docTrivia == default)
        {
            return (EditOutcome.NoCandidatesFound, $"No summary comment present on '{targetName}' in '{filePath}'. Next: {ToolCallHint.Call("SummaryComment", ("operation", "add"), ("targetName", targetName), ("filePath", filePath))} to add one.", null);
        }

        var lines = docTrivia.ToFullString().Split('\n')
            .Select(l => l.Trim().TrimStart('/').Trim())
            .Select(l => l.StartsWith("<summary>", StringComparison.Ordinal) ? l.Substring("<summary>".Length) : l)
            .Select(l => l.EndsWith("</summary>", StringComparison.Ordinal) ? l.Substring(0, l.Length - "</summary>".Length) : l)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();
        return (EditOutcome.Modified, null, string.Join(" ", lines));
    }

    /// <summary>
    /// Resolves the declaration a summary-comment operation targets. A <paramref name="containingTypeName"/> that holds no declaration of the name
    /// throws NotFound with typed candidates (the container may also name the type itself). For add and remove, <c>preferredTarget: constructor</c>
    /// on a type with no matching constructor throws NotFound (D38). With a preference <see cref="SyntaxTargetResolver.PreferKind"/> narrows; without
    /// one, a type and its own constructor are both candidates (constructors first, so a snippet inside the constructor selects it) and the
    /// result is Ambiguous until a snippet selects one. No implementation-over-interface pick.
    /// </summary>
    private static async Task<SyntaxNode?> ResolveSummaryTargetAsync(Document document, SyntaxNode root, Microsoft.CodeAnalysis.Text.SourceText sourceText, string targetName, string? contextSnippet, string? lineBefore, string? lineAfter, string? containingTypeName, PreferredTarget? preferredTarget, string operation, CancellationToken cancellationToken)
    {
        var filePath = document.FilePath ?? string.Empty;
        var all = SyntaxTargetResolver.ResolveCandidates(root, sourceText, targetName, cancellationToken);
        var candidates = all;
        if (!string.IsNullOrWhiteSpace(containingTypeName) && all.Count > 0)
        {
            candidates = SyntaxTargetResolver.FilterByContainerKeepingNamedType(all, containingTypeName, preferType: preferredTarget == PreferredTarget.@class);
            if (candidates.Count == 0)
            {
                var (message, missCandidates) = await SyntaxTargetMessages.BuildContainerMissDetailAsync(document.Project.Solution, root, sourceText, targetName, containingTypeName, filePath,
                    ToolCallHint.Call("SummaryComment", ("filePath", "{file}"), ("operation", operation), ("targetName", "{member}"), ("containerName", "{container}")),
                    methodsOnly: false, includeTypeKinds: true, cancellationToken: cancellationToken);
                throw new NotFoundException(message, MissingTargetKinds.Declaration, targetName, candidates: missCandidates);
            }
        }

        if (operation != "view")
        {
            MemberEditEngine.RequireDeclaredConstructor(all, targetName, containingTypeName, preferredTarget, "SummaryComment", operation, "targetName");
        }

        if (preferredTarget == PreferredTarget.@class) { SyntaxTargetResolver.RequireTypeForExplicitClass(candidates, sourceText, filePath, targetName, "SummaryComment", operation, "targetName"); }
        candidates = preferredTarget is { } preferred
            ? SyntaxTargetResolver.PreferKind(candidates, preferred)
            : candidates.OrderBy(c => MemberEditEngine.IsTypeKind(c.Kind) ? 1 : 0).ToList();
        return SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (c, matches, failureMode) => BuildSummaryTargetHint(c, matches, failureMode, targetName), filePath: filePath)?.Node;
    }

    private static string BuildSummaryTargetHint(List<SyntaxNodeCandidate> candidates, List<int> matches, string failureMode, string targetName)
    {
        var hint = SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode);
        if (failureMode == "ambiguous" && candidates.Any(c => c.Kind == CandidateKind.Constructor) && candidates.Any(c => MemberEditEngine.IsTypeKind(c.Kind)))
        {
            hint += $" Type '{targetName}' and its constructor both match; preferredTarget: class or preferredTarget: constructor selects one.";
        }

        return hint;
    }

    /// <summary>
    /// Names of the members and enum members declared under <paramref name="root"/>, the candidate pool for a
    /// declaration not-found message (see <see cref="DeclarationNotFound"/>).
    /// </summary>
    private static IEnumerable<string> DeclarationNamesIn(SyntaxNode root)
    {
        return root.DescendantNodes().Select(n => n is EnumMemberDeclarationSyntax em ? em.Identifier.Text : n is MemberDeclarationSyntax md ? SyntaxTargetResolver.GetMemberName(md) : null).OfType<string>();
    }

    public async Task<DocumentEditResult> WrapInTryCatchAsync(FilePathWrapper filePath, int startLine, int endLine, string exceptionType = "Exception", string catchVariableName = "ex", string? catchBody = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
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
            throw new NotFoundException($"No block body of '{filePath}', which has {tree.GetText(cancellationToken).Lines.Count} line(s), contains lines {startLine}-{endLine}. A constructor header, a field or an attribute list is not inside a block body. To see the line range of each member, call {ToolCallHint.Call("GetFileOutline", ("filePath", filePath.ToString()))}.", MissingTargetKinds.Block);
        }

        var targeted = block.Statements.Where(s => StatementStartLine(s) <= endLine && StatementEndLine(s) >= startLine).ToList();
        if (targeted.Count == 0)
        {
            throw new NotFoundException($"No statement of the block body that contains lines {startLine}-{endLine} of '{filePath}' (which has {tree.GetText(cancellationToken).Lines.Count} line(s)) overlaps that range. To see the line range of each member, call {ToolCallHint.Call("GetFileOutline", ("filePath", filePath.ToString()))}.", MissingTargetKinds.Statement);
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
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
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
            throw new NotFoundException($"The snippet matched at line {startLine} of '{filePath}', which has {sourceText.Lines.Count} line(s), and no block body contains that line. A constructor header, a field or an attribute list is not inside a block body. To see the line range of each member, call {ToolCallHint.Call("GetFileOutline", ("filePath", filePath.ToString()))}.", MissingTargetKinds.Block);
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
            throw new NotFoundException($"The snippet matched at line {startLine} of '{filePath}' (which has {sourceText.Lines.Count} line(s)) inside a block body, but no statement of that block contains it. To see the line range of each member, call {ToolCallHint.Call("GetFileOutline", ("filePath", filePath.ToString()))}.", MissingTargetKinds.Statement);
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
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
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
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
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
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Could not parse document.");
        }

        var method = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList(), "Method", methodName);
        if (method == null)
        {
            throw DeclarationNotFound.NotFound($"Method '{methodName}' not found in '{filePath}'.", "method", nameof(methodName), methodName, root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text), filePath, MissingTargetKinds.Method, methodName);
        }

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

        // TODO: adding params to a /** */ doc comment is not implemented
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
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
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

    // Removes the compiler's unused-using diagnostics (CS8019) from a freshly scaffolded split file. The caller passes a
    // project whose original document no longer declares the type: a duplicate declaration would leave parts of the new
    // one unbound and report their usings as unused.
    private static async Task<Document> RemoveUnusedUsingsAsync(Document newDoc, CancellationToken cancellationToken)
    {
        var semanticModel = await newDoc.GetSemanticModelAsync(cancellationToken);
        var root = await newDoc.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        if (semanticModel == null || root == null)
        {
            return newDoc;
        }

        var unusedUsings = semanticModel.GetDiagnostics(cancellationToken: cancellationToken)
            .Where(d => d.Id == "CS8019")
            .Select(d => root.FindNode(d.Location.SourceSpan).AncestorsAndSelf().OfType<UsingDirectiveSyntax>().FirstInOrderOrDefault())
            .OfType<UsingDirectiveSyntax>()
            .Distinct()
            .ToList();
        if (unusedUsings.Count == 0)
        {
            return newDoc;
        }

        return newDoc.WithSyntaxRoot(root.RemoveNodes(unusedUsings, SyntaxRemoveOptions.KeepNoTrivia)!);
    }
}
/// <summary>
/// One entry in the desired end-state parameter list for <see cref="SignatureEditEngine.ChangeSignatureAsync"/>.
/// The list's position expresses the new order; an original parameter simply omitted from the list is a removal.
/// </summary>
public abstract record SignatureParameterSpec;

/// <summary>Keep the parameter that was originally at <paramref name="OriginalIndex"/> (0-based), at this new position.</summary>
public sealed record ExistingParameterSpec(int OriginalIndex) : SignatureParameterSpec;

/// <summary>
/// Insert a brand-new parameter at this position. <paramref name="DefaultValueExpression"/> is literal C# source
/// text (e.g. "TimeSpan.FromSeconds(30)"), parsed via SyntaxFactory.ParseExpression, used both as the
/// declaration's default value and as the literal fill-in argument inserted at every existing call site.
/// </summary>
public sealed record NewParameterSpec(string Name, string Type, string DefaultValueExpression) : SignatureParameterSpec;// Added by AddTopLevelType (expected - used for diagnostics)

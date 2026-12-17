using System.Xml.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.Data;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic.ProjectStructure;
// TODO: grab-bag, analysis members belong in Analysis, ConvertToBackgroundService in Modernization
public class SolutionStructureEngine
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly SentinelConfiguration _config;
    public SolutionStructureEngine(IWorkspaceManager workspaceManager, SentinelConfiguration config)
    {
        _workspaceManager = workspaceManager;
        _config = config;
    }

    public async Task<DocumentEditResult> FixMismatchedNamespacesAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var project = document.Project;
        var defaultNamespace = project.DefaultNamespace ?? project.Name;
        var projectDir = Path.GetDirectoryName(project.FilePath);
        var fileDir = Path.GetDirectoryName(filePath);
        if (projectDir == null || fileDir == null || !fileDir.StartsWith(projectDir))
        {
            throw new TargetIneligibleException($"File '{filePath}' is outside the project directory, so its namespace cannot be checked. Next: {ToolCallHint.Call("ListAll")} to confirm the owning project of this file.");
        }

        var relativePath = fileDir.Substring(projectDir.Length).Trim(Path.DirectorySeparatorChar);
        var expectedNamespace = string.IsNullOrEmpty(relativePath) ? defaultNamespace : $"{defaultNamespace}.{relativePath.Replace(Path.DirectorySeparatorChar, '.')}";
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var nsNode = root?.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
        if (nsNode != null && nsNode.Name.ToString() != expectedNamespace)
        {
            var newNsName = SyntaxFactory.ParseName(expectedNamespace).WithTriviaFrom(nsNode.Name);
            var newNsNode = nsNode.WithName(newNsName);
            return new DocumentEditResult
            {
                Outcome = EditOutcome.Modified,
                FilePath = filePath,
                Message = "// Namespace updated.",
                UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, nsNode, newNsNode, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
            };
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.NoCandidatesFound,
            FilePath = filePath,
            Message = "Namespace is already correct; nothing to fix.",
            UpdatedText = root?.ToFullString() ?? ""
        };
    }

    public async Task<ProjectEditResult> PreviewMoveFileToNamespaceFolderAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var nsNode = root?.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
        if (nsNode == null)
        {
            throw new TargetIneligibleException($"No namespace declaration found in '{filePath}', so its target folder cannot be derived. Next: {ToolCallHint.Call("ReadFile")} the file to confirm it declares a namespace.");
        }

        var ns = nsNode.Name.ToString();
        var project = document.Project;
        var projectDir = Path.GetDirectoryName(project.FilePath);
        var defaultNamespace = project.DefaultNamespace ?? project.Name;
        if (projectDir == null)
        {
            // TODO: names ListAll unconditionally: its only caller is the PreviewMoveFileToNamespaceFolder tool, which is not on the lean ModelEval surface (plan_modeleval_lean_tool_surface Step 2c); make it surface-aware if that changes
            throw new TargetIneligibleException($"Project directory not found for '{filePath}'. Next: {ToolCallHint.Call("ListAll")} to confirm the owning project.");
        }

        // Strip the default namespace from the beginning of the file's namespace
        // to get the relative folder path (project-relative, not solution-relative)
        var relativeFolderNamespace = ns;
        if (ns.StartsWith(defaultNamespace))
        {
            relativeFolderNamespace = ns.Substring(defaultNamespace.Length).TrimStart('.');
        }

        var relativePath = relativeFolderNamespace.Replace('.', Path.DirectorySeparatorChar);
        var expectedDir = relativePath.Length > 0 ? Path.Combine(projectDir, relativePath) : projectDir;
        var expectedPath = Path.Combine(expectedDir, Path.GetFileName(filePath));
        if (!string.Equals(filePath, expectedPath, PathComparison.Comparison))
        {
            return new ProjectEditResult
            {
                Outcome = EditOutcome.Modified,
                FilePath = filePath,
                Message = $"MOVE_REQUIRED: {filePath} -> {expectedPath}"};
        }

        return new ProjectEditResult
        {
            Outcome = EditOutcome.NoCandidatesFound,
            FilePath = filePath,
            Message = "File is already in the correct folder; nothing to move."
        };
    }

    public enum StructuralSmellType
    {
        All,
        MultiType,
        NameMismatch,
        NameofCandidate,
        LegacyGuardClause,
        Verbosity,
        ThreadSafety,
        TimeAbstraction,
        GenericException
    }

    public async Task<List<string>> FindStructuralSmellsAsync(StructuralSmellType typeFilter = StructuralSmellType.All, string? projectName = null, string? filePath = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var results = new List<string>();
        var projects = solution.Projects.AsEnumerable();
        if (!string.IsNullOrEmpty(projectName))
        {
            projects = projects.Where(p => p.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase) || p.Name.Contains(projectName, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            // Solution-wide scan: skip test and benchmark projects -> TimeProvider can't be injected
            // into test fixtures, and the findings are noise rather than actionable guidance.
            projects = projects.Where(p => !p.Name.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase) && !p.Name.EndsWith(".Benchmarks", StringComparison.OrdinalIgnoreCase));
        }

        // Strict lookup: the file is resolved once per call, before the project loop. A multi-targeted
        // file belongs to several projects, hence the id set rather than a single DocumentId.
        HashSet<DocumentId>? fileIds = null;
        if (!string.IsNullOrEmpty(filePath))
        {
            var target = DocumentLookup.RequireDocument(solution, filePath);
            fileIds = solution.GetDocumentIdsWithFilePath(target.FilePath!).ToHashSet();
        }

        foreach (var project in projects)
        {
            var documents = project.Documents.AsEnumerable();
            if (fileIds is not null)
            {
                documents = documents.Where(d => fileIds.Contains(d.Id));
            }

            foreach (var document in documents)
            {
                var root = await document.GetSyntaxRootAsync(cancellationToken);
                if (root == null)
                {
                    continue;
                }

                // Skip Roslyn source-generator output -> file names are always mismatched and contain generated types
                bool isGeneratedFile = (document.FilePath ?? document.Name).EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase);
                var types = root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Where(t => t is ClassDeclarationSyntax || t is InterfaceDeclarationSyntax || t is RecordDeclarationSyntax || t is StructDeclarationSyntax || t is EnumDeclarationSyntax).ToList();
                if (!isGeneratedFile && (typeFilter == StructuralSmellType.All || typeFilter == StructuralSmellType.MultiType) && _config.IsRuleEnabled("MultiTypeFile") && types.Count > 1)
                {
                    results.Add($"[MULTI_TYPE] File '{document.Name}' in project '{project.Name}' contains {types.Count} type declarations.");
                }

                if (!isGeneratedFile && (typeFilter == StructuralSmellType.All || typeFilter == StructuralSmellType.NameMismatch) && _config.IsRuleEnabled("NameMismatch") && types.Count > 0)
                {
                    // AppHost projects intentionally use Aspire resource-name constants whose file
                    // names don't correspond to class names -> skip to avoid hundreds of false positives.
                    bool isAppHostProject = project.Name.EndsWith(".AppHost", StringComparison.OrdinalIgnoreCase) || project.Name.Contains(".AppHost.", StringComparison.OrdinalIgnoreCase);
                    if (!isAppHostProject)
                    {
                        var primaryType = types[0].Identifier.Text;
                        var fileName = Path.GetFileNameWithoutExtension(document.FilePath ?? document.Name);
                        if (fileName != primaryType)
                        {
                            results.Add($"[NAME_MISMATCH] File '{document.Name}' in project '{project.Name}' does not match primary type '{primaryType}'.");
                        }
                    }
                }

                if ((typeFilter == StructuralSmellType.All || typeFilter == StructuralSmellType.NameofCandidate) && _config.IsRuleEnabled("UnboundNameof"))
                {
                    var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
                    if (semanticModel != null)
                    {
                        var stringLiterals = root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression));
                        foreach (var literal in stringLiterals)
                        {
                            var value = literal.Token.ValueText;
                            if (string.IsNullOrWhiteSpace(value) || value.Contains(' '))
                            {
                                continue;
                            }

                            var symbols = semanticModel.LookupSymbols(literal.SpanStart, name: value);
                            if (symbols.Any(s => s.Kind is SymbolKind.NamedType or SymbolKind.Method or SymbolKind.Property or SymbolKind.Field))
                            {
                                var line = literal.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                                results.Add($"[NAMEOF_CANDIDATE] String literal \"{value}\" in '{document.Name}' (Line {line}) could be replaced with 'nameof({value})' for better type safety.");
                            }
                        }
                    }
                }

                if ((typeFilter == StructuralSmellType.All || typeFilter == StructuralSmellType.LegacyGuardClause) && _config.IsRuleEnabled("ModernGuardClauses"))
                {
                    var ifs = root.DescendantNodes().OfType<IfStatementSyntax>();
                    foreach (var ifStmt in ifs)
                    {
                        var throwStmt = ifStmt.Statement is ThrowStatementSyntax t ? t : ifStmt.Statement is BlockSyntax b && b.Statements.Count == 1 && b.Statements[0] is ThrowStatementSyntax t2 ? t2 : null;
                        if (throwStmt != null && throwStmt.Expression is ObjectCreationExpressionSyntax oce)
                        {
                            var type = oce.Type.ToString();
                            bool isLegacy = false;
                            if (type == "ArgumentNullException")
                            {
                                isLegacy = true;
                            }

                            if (type == "ArgumentOutOfRangeException")
                            {
                                isLegacy = true;
                            }

                            if (type == "ObjectDisposedException")
                            {
                                isLegacy = true;
                            }

                            if (type == "ArgumentException" && ifStmt.Condition is InvocationExpressionSyntax ies)
                            {
                                var method = ies.Expression.ToString();
                                if (method is "string.IsNullOrEmpty" or "string.IsNullOrWhiteSpace" or "String.IsNullOrEmpty" or "String.IsNullOrWhiteSpace")
                                {
                                    isLegacy = true;
                                }
                            }

                            if (isLegacy)
                            {
                                var line = ifStmt.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                                results.Add($"[LEGACY_GUARD] Legacy if-throw guard clause in '{document.Name}' (Line {line}) could be modernized to '{type}.ThrowIf...' helpers.");
                            }
                        }
                    }
                }

                if (typeFilter == StructuralSmellType.All || typeFilter == StructuralSmellType.Verbosity)
                {
                    // Target-typed new
                    if (_config.IsRuleEnabled("RedundantTypeSpecification"))
                    {
                        var objCreations = root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>();
                        foreach (var oce in objCreations)
                        {
                            // `Foo x = new Foo();` parses as ObjectCreation -> EqualsValueClause -> VariableDeclarator -> VariableDeclaration (the declared type lives on the declaration).
                            if (oce.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax vds } } && vds.Type.ToString() == oce.Type.ToString())
                            {
                                var line = oce.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                                results.Add($"[VERBOSITY] Redundant type specification in '{document.Name}' (Line {line}). Use 'new()' for target-typed object creation.");
                            }
                        }
                    }

                    if (_config.IsRuleEnabled("VerbositySmells"))
                    {
                        var arrayCreations = root.DescendantNodes().OfType<ArrayCreationExpressionSyntax>().Where(a => a.Initializer?.Expressions.Count == 0);
                        foreach (var ace in arrayCreations)
                        {
                            var line = ace.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                            results.Add($"[VERBOSITY] Empty array creation in '{document.Name}' (Line {line}). Use '[]' (collection expression) instead.");
                        }

                        var ifs = root.DescendantNodes().OfType<IfStatementSyntax>();
                        foreach (var ifStmt in ifs)
                        {
                            if (ifStmt.Condition is BinaryExpressionSyntax be && be.IsKind(SyntaxKind.EqualsExpression) && be.Right.IsKind(SyntaxKind.NullLiteralExpression))
                            {
                                var assignment = ifStmt.Statement is ExpressionStatementSyntax es && es.Expression is AssignmentExpressionSyntax asgn ? asgn : null;
                                if (assignment != null && assignment.Left.ToString() == be.Left.ToString())
                                {
                                    var line = ifStmt.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                                    results.Add($"[VERBOSITY] Null-check assignment in '{document.Name}' (Line {line}). Use '??=' (null-coalescing assignment) instead.");
                                }
                            }
                        }
                    }
                }

                if ((typeFilter == StructuralSmellType.All || typeFilter == StructuralSmellType.ThreadSafety) && _config.IsRuleEnabled("ThreadSafety"))
                {
                    var locks = root.DescendantNodes().OfType<LockStatementSyntax>();
                    foreach (var lockStmt in locks)
                    {
                        var expr = lockStmt.Expression.ToString();
                        if (expr is "this" or "typeof")
                        {
                            var line = lockStmt.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                            results.Add($"[THREAD_SAFETY] Dangerous lock object '{expr}' in '{document.Name}' (Line {line}). Use a private readonly object or C# 13 'lock' keyword.");
                        }
                    }

                    var semaphores = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i => i.Expression.ToString().EndsWith(".Wait") || i.Expression.ToString().EndsWith(".WaitAsync"));
                    foreach (var sem in semaphores)
                    {
                        var parentBlock = sem.Ancestors().OfType<BlockSyntax>().FirstInOrderOrDefault();
                        if (parentBlock != null && !parentBlock.DescendantNodes().OfType<FinallyClauseSyntax>().Any(f => f.ToString().Contains(".Release()")))
                        {
                            var line = sem.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                            results.Add($"[THREAD_SAFETY] Potential unsafe SemaphoreSlim usage in '{document.Name}' (Line {line}). 'Release()' is not called in a 'finally' block.");
                        }
                    }
                }

                if ((typeFilter == StructuralSmellType.All || typeFilter == StructuralSmellType.TimeAbstraction) && _config.IsRuleEnabled("TimeAbstraction"))
                {
                    // Report DateTime.Now/UtcNow/Today in all non-static, non-generated classes.
                    // Static classes genuinely cannot inject TimeProvider, so they're skipped.
                    // Infrastructure-layer classes (repositories, workers, exporters, etc.) are
                    // flagged at LOW severity -> injection is possible but these classes rarely have
                    // date-driven business logic where controlling the clock in a test matters.
                    // Business-logic classes (services, controllers, handlers) are flagged at HIGH
                    // severity because mocking "now" is a real and common test requirement there.
                    static bool IsInfrastructureClass(string name)
                    {
                        string[] infraSuffixes = ["Repository", "Worker", "Job", "Exporter", "Importer", "Processor", "Builder", "Factory", "Mapper", "Converter", "Hub", "Middleware", "Helper", "Extensions", "Serializer", "Deserializer", "Formatter", "Parser", "Writer", "Reader", "Client", "Interceptor", "Decorator"];
                        return infraSuffixes.Any(s => name.EndsWith(s, StringComparison.OrdinalIgnoreCase));
                    }

                    var containingClasses = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => !c.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)) && !isGeneratedFile);
                    foreach (var cls in containingClasses)
                    {
                        bool isInfra = IsInfrastructureClass(cls.Identifier.Text);
                        var timeCalls = cls.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Where(m => m.Expression.ToString() == "DateTime" && m.Name.Identifier.Text is "Now" or "UtcNow" or "Today");
                        foreach (var call in timeCalls)
                        {
                            var line = call.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                            if (isInfra)
                            {
                                results.Add($"[TIME_ABSTRACTION:LOW] Direct DateTime.{call.Name.Identifier.Text} in '{document.Name}' (Line {line}). TimeProvider injection is possible but typically low-value - infrastructure classes rarely have date-driven logic that needs to be controlled in tests.");
                            }
                            else
                            {
                                results.Add($"[TIME_ABSTRACTION] Direct DateTime.{call.Name.Identifier.Text} in '{document.Name}' (Line {line}). Consider injecting TimeProvider for better testability.");
                            }
                        }
                    }
                }

                if (typeFilter == StructuralSmellType.All || typeFilter == StructuralSmellType.GenericException)
                {
                    var throws = root.DescendantNodes().OfType<ThrowStatementSyntax>();
                    foreach (var t in throws)
                    {
                        if (t.Expression is ObjectCreationExpressionSyntax oce && oce.Type.ToString() == "Exception")
                        {
                            var line = t.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                            var message = oce.ArgumentList?.Arguments.FirstOrDefault()?.Expression.ToString() ?? "No message";
                            results.Add($"[GENERIC_EXCEPTION] Generic 'throw new Exception({message})' in '{document.Name}' (Line {line}). Use a strongly-typed custom exception instead.");
                        }
                    }
                }
            }
        }

        return results;
    }

    /// <summary>
    /// The not-found error for a project name that did not resolve: the facts and ranked retry options of
    /// <see cref="ProjectNotFoundDetail"/> over the loaded projects, with kind "project" and the wanted name.
    /// <paramref name="paramName"/> is the tool parameter a retry sets.
    /// </summary>
    internal static NotFoundException ProjectNotFound(string projectName, Solution solution, string paramName = "projectName")
        => new(ProjectNotFoundDetail.Build(projectName, solution.Projects.Select(p => p.Name).ToList(), paramName), MissingTargetKinds.Project, projectName);

    /// <summary>
    /// Extracts all public API members (methods, properties, constructors) from a project or file.
    /// Save the returned list as a JSON baseline to compare against later.
    /// </summary>
    public async Task<List<PublicApiMember>> GetPublicApiSurfaceAsync(string? projectName = null, string? filePath = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var results = new List<PublicApiMember>();
        IEnumerable<Document?> documents;
        if (!string.IsNullOrEmpty(filePath))
        {
            documents = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument);
        }
        else if (!string.IsNullOrEmpty(projectName))
        {
            var project = ProjectLookup.FindProject(solution, projectName, ignoreCase: true) ?? throw ProjectNotFound(projectName, solution);
            documents = project?.Documents.Cast<Document?>() ?? Enumerable.Empty<Document?>();
        }
        else
        {
            documents = solution.Projects.SelectMany(p => p.Documents).Cast<Document?>();
        }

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
            foreach (var typeDecl in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                if (!IsPublicOrProtected(typeDecl.Modifiers))
                {
                    continue;
                }

                var typeName = typeDecl.Identifier.Text;
                var typeLine = typeDecl.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                results.Add(new PublicApiMember("Type", typeName, BuildTypeSignature(typeDecl), docPath, typeLine));
                // TypeDeclarationSyntax covers class/struct/interface/record -> all have Members.
                // EnumDeclarationSyntax is a BaseTypeDeclarationSyntax but has no named callable members.
                if (typeDecl is not TypeDeclarationSyntax typeWithMembers)
                {
                    continue;
                }

                foreach (var member in typeWithMembers.Members)
                {
                    if (!IsPublicOrProtected(GetMemberModifiers(member)))
                    {
                        continue;
                    }

                    var(kind, sig) = GetMemberSignature(member, typeName);
                    if (sig == null)
                    {
                        continue;
                    }

                    var memberLine = member.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    results.Add(new PublicApiMember(kind, typeName, sig, docPath, memberLine));
                }
            }
        }

        return results.OrderBy(m => m.ContainingType).ThenBy(m => m.Signature).ToList();
    }

    /// <summary>
    /// Compares the current API surface against a previously captured baseline.
    /// Provide the baseline as a list of PublicApiMember records.
    /// Returns a list of detected breaking changes.
    /// </summary>
    public async Task<List<BreakingChange>> DetectBreakingChangesAsync(List<PublicApiMember> baseline, string? projectName = null, string? filePath = null, CancellationToken cancellationToken = default)
    {
        var current = await GetPublicApiSurfaceAsync(projectName, filePath, cancellationToken);
        var changes = new List<BreakingChange>();
        // Index current by signature for fast lookup
        var currentBySignature = current.ToDictionary(m => $"{m.ContainingType}|{m.Signature}", m => m);
        var currentTypes = current.Where(m => m.Kind == "Type").Select(m => m.ContainingType).ToHashSet(StringComparer.Ordinal);
        foreach (var baselineMember in baseline)
        {
            var key = $"{baselineMember.ContainingType}|{baselineMember.Signature}";
            if (currentBySignature.ContainsKey(key))
            {
                continue; // Unchanged - good
            }

            // Member was removed or renamed. Check if the type itself still exists.
            if (baselineMember.Kind == "Type")
            {
                if (!currentTypes.Contains(baselineMember.ContainingType))
                {
                    changes.Add(new BreakingChange("TypeRemoved", $"Public type '{baselineMember.ContainingType}' was removed. All consumers will fail to compile.", baselineMember.Signature, baselineMember.FilePath, baselineMember.Line));
                }
                else
                {
                    changes.Add(new BreakingChange("TypeSignatureChanged", $"Type '{baselineMember.ContainingType}' signature changed from '{baselineMember.Signature}'.", baselineMember.Signature, baselineMember.FilePath, baselineMember.Line));
                }
            }
            else
            {
                if (!currentTypes.Contains(baselineMember.ContainingType))
                {
                    // Type was removed -> type-level change already reported
                    continue;
                }

                changes.Add(new BreakingChange("MemberRemovedOrRenamed", $"{baselineMember.Kind} '{baselineMember.Signature}' in '{baselineMember.ContainingType}' was removed or its signature changed. Callers will fail to compile.", $"{baselineMember.ContainingType}.{baselineMember.Signature}", baselineMember.FilePath, baselineMember.Line));
            }
        }

        // Also flag newly internal/private members (accessibility reduction is breaking)
        var baselineSignatures = baseline.Select(m => $"{m.ContainingType}|{m.Signature}").ToHashSet();
        // (Access reduction can't be detected from signature alone without semantic model -> covered by summary message)
        return changes.OrderBy(c => c.ChangeKind).ThenBy(c => c.AffectedMember).ToList();
    }

    // ── Helpers ──────────────────────────────────────────────────────────────
    private static bool IsPublicOrProtected(SyntaxTokenList modifiers) => modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword));
    private static SyntaxTokenList GetMemberModifiers(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax m => m.Modifiers,
        PropertyDeclarationSyntax p => p.Modifiers,
        ConstructorDeclarationSyntax c => c.Modifiers,
        FieldDeclarationSyntax f => f.Modifiers,
        EventDeclarationSyntax e => e.Modifiers,
        EventFieldDeclarationSyntax ef => ef.Modifiers,
        _ => default
    };
    private static string BuildTypeSignature(BaseTypeDeclarationSyntax typeDecl)
    {
        var keyword = typeDecl switch
        {
            ClassDeclarationSyntax => "class",
            InterfaceDeclarationSyntax => "interface",
            StructDeclarationSyntax => "struct",
            RecordDeclarationSyntax r => r.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) ? "record struct" : "record",
            EnumDeclarationSyntax => "enum",
            _ => "type"
        };
        var bases = typeDecl.BaseList?.Types.Count > 0 ? " : " + string.Join(", ", typeDecl.BaseList.Types.Select(t => t.ToString())) : "";
        return $"{keyword} {typeDecl.Identifier.Text}{bases}";
    }

    private static (string Kind, string? Signature) GetMemberSignature(MemberDeclarationSyntax member, string typeName) => member switch
    {
        MethodDeclarationSyntax m => ("Method", $"{m.ReturnType} {m.Identifier.Text}{m.TypeParameterList}{m.ParameterList}"),
        ConstructorDeclarationSyntax c => ("Constructor", $"{typeName}{c.ParameterList}"),
        PropertyDeclarationSyntax p => ("Property", $"{p.Type} {p.Identifier.Text} {{ {(p.AccessorList?.Accessors.Any(a => a.Keyword.IsKind(SyntaxKind.GetKeyword)) == true ? "get; " : "")}{(p.AccessorList?.Accessors.Any(a => a.Keyword.IsKind(SyntaxKind.SetKeyword) || a.Keyword.IsKind(SyntaxKind.InitKeyword)) == true ? "set; " : "")}}}"),
        FieldDeclarationSyntax f => ("Field", $"{f.Declaration.Type} {string.Join(", ", f.Declaration.Variables.Select(v => v.Identifier.Text))}"),
        EventDeclarationSyntax e => ("Event", $"event {e.Type} {e.Identifier.Text}"),
        EventFieldDeclarationSyntax ef => ("Event", $"event {ef.Declaration.Type} {string.Join(", ", ef.Declaration.Variables.Select(v => v.Identifier.Text))}"),
        _ => ("Member", null)};
    /// <summary>
    /// Converts a class into a .NET BackgroundService.
    /// </summary>
    /// <remarks>
    /// Limitation: existing interfaces are kept after BackgroundService, but a class that derives from a non-interface
    /// base class (or from a base type the semantic model cannot resolve) is refused with a
    /// <see cref="TargetIneligibleException"/>, because it cannot derive from both that base and BackgroundService.
    /// </remarks>
    public async Task<DocumentEditResult> ConvertToBackgroundServiceAsync(FilePathWrapper filePath, string className, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax ?? throw new InvalidOperationException("Could not parse syntax root.");
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList(), "Class", className) ?? throw MemberRefactoringNotFound.Class(className, root, filePath.ToString());
        // Existing interfaces must survive the conversion. A base class cannot be told apart from an interface
        // by syntax alone, so classify through the semantic model of the original (unmodified) tree.
        var keptInterfaces = new List<BaseTypeSyntax>();
        if (classNode.BaseList != null)
        {
            var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
            foreach (var existing in classNode.BaseList.Types)
            {
                var existingType = semanticModel?.GetTypeInfo(existing.Type, cancellationToken).Type;
                if (existingType?.TypeKind == TypeKind.Interface)
                {
                    keptInterfaces.Add(existing.WithoutTrivia());
                    continue;
                }

                // Refuse before any text is produced so the file is left unchanged.
                var baseName = existing.Type.ToString();
                var isResolvedClass = existingType != null && existingType.TypeKind != TypeKind.Error;
                throw new TargetIneligibleException(isResolvedClass
                    ? $"Class '{className}' already derives from '{baseName}'; a class cannot derive from both {baseName} and BackgroundService. Convert it manually or remove the base class first."
                    : $"Class '{className}' has base type '{baseName}' that could not be resolved as an interface, so it may be a base class; a class cannot derive from both a base class and BackgroundService. Make sure '{baseName}' resolves (or is an interface), or convert the class manually.");
            }
        }

        // 1. Add using
        if (!root.Usings.Any(u => u.Name?.ToString() == "Microsoft.Extensions.Hosting"))
        {
            root = root.AddUsings(SyntaxFactory.UsingDirective(SyntaxFactory.ParseName("Microsoft.Extensions.Hosting")).WithTrailingTrivia(SyntaxFactory.CarriageReturnLineFeed).WithAdditionalAnnotations(Formatter.Annotation));
            // Re-find class node after root modification (stale reference otherwise)
            classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList(), "Class", className) ?? throw new InvalidOperationException("Class not found after root modification.");
        }

        // 2. Change base class
        var baseType = SyntaxFactory.SimpleBaseType(SyntaxFactory.ParseTypeName("BackgroundService"));
        // The base list takes over the line break that ended the class header, so the brace stays on its own line.
        // BackgroundService first, then the kept interfaces.
        var baseTypes = new List<BaseTypeSyntax> { baseType };
        baseTypes.AddRange(keptInterfaces);
        var baseList = SyntaxFactory.BaseList(SyntaxFactory.SeparatedList(baseTypes));
        ClassDeclarationSyntax newClass;
        if (classNode.BaseList != null)
        {
            newClass = classNode.WithBaseList(baseList.WithTriviaFrom(classNode.BaseList).WithAdditionalAnnotations(Formatter.Annotation));
        }
        else
        {
            var headerEnd = classNode.TypeParameterList?.GreaterThanToken ?? classNode.Identifier;
            newClass = classNode.ReplaceToken(headerEnd, headerEnd.WithTrailingTrivia()).WithBaseList(baseList.WithTrailingTrivia(headerEnd.TrailingTrivia).WithAdditionalAnnotations(Formatter.Annotation));
        }

        // 3. Add ExecuteAsync override
        var executeAsync = SyntaxFactory.MethodDeclaration(SyntaxFactory.ParseTypeName("Task"), "ExecuteAsync").AddModifiers(SyntaxFactory.Token(SyntaxKind.ProtectedKeyword), SyntaxFactory.Token(SyntaxKind.OverrideKeyword), SyntaxFactory.Token(SyntaxKind.AsyncKeyword)).AddParameterListParameters(SyntaxFactory.Parameter(SyntaxFactory.Identifier("stoppingToken")).WithType(SyntaxFactory.ParseTypeName("CancellationToken"))).WithBody(SyntaxFactory.Block(SyntaxFactory.WhileStatement(SyntaxFactory.PrefixUnaryExpression(SyntaxKind.LogicalNotExpression, SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, SyntaxFactory.IdentifierName("stoppingToken"), SyntaxFactory.IdentifierName("IsCancellationRequested"))), SyntaxFactory.Block(SyntaxFactory.ExpressionStatement(SyntaxFactory.ParseExpression("await Task.Delay(1000, stoppingToken)"))))));
        newClass = newClass.AddMembers(executeAsync.WithLeadingTrivia(SyntaxFactory.CarriageReturnLineFeed).WithTrailingTrivia(SyntaxFactory.CarriageReturnLineFeed).WithAdditionalAnnotations(Formatter.Annotation));
        var newRoot = root.ReplaceNode(classNode, newClass);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            UpdatedText = await RoslynFormattingHelper.FormatAnnotatedTextAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken),
            FilePath = filePath
        };
    }

    public async Task<List<CircularDependencyChain>> FindCircularDependenciesAsync(string? projectName = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var projects = solution.Projects.AsEnumerable();
        if (!string.IsNullOrEmpty(projectName))
        {
            projects = projects.Where(p => p.Name == projectName);
        }

        // Pass 1: Collect all named types defined in the solution
        var allSymbols = new Dictionary<string, (INamedTypeSymbol Symbol, string? FilePath)>();
        foreach (var project in projects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var compilation = await project.GetCompilationAsync(cancellationToken);
            if (compilation == null)
            {
                continue;
            }

            foreach (var syntaxTree in compilation.SyntaxTrees)
            {
                var semanticModel = compilation.GetSemanticModel(syntaxTree);
                var root = await syntaxTree.GetRootAsync(cancellationToken);
                foreach (var typeDecl in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
                {
                    if (semanticModel.GetDeclaredSymbol(typeDecl, cancellationToken)is not INamedTypeSymbol symbol)
                    {
                        continue;
                    }

                    if (symbol.IsImplicitlyDeclared)
                    {
                        continue;
                    }

                    if (symbol.IsGenericType && !symbol.IsDefinition)
                    {
                        continue;
                    }

                    var typeKey = symbol.ToDisplayString();
                    if (!allSymbols.ContainsKey(typeKey))
                    {
                        var filePath = symbol.Locations.FirstOrDefault(l => l.IsInSource)?.SourceTree?.FilePath;
                        allSymbols[typeKey] = (symbol, filePath);
                    }
                }
            }
        }

        // Pass 2: Build dependency graph restricted to solution types
        var graph = new Dictionary<string, HashSet<string>>();
        foreach (var key in allSymbols.Keys)
        {
            graph[key] = new HashSet<string>();
        }

        foreach (var(key, (symbol, _))in allSymbols)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var dep in GetReferencedNamedTypes(symbol))
            {
                var depKey = dep.ToDisplayString();
                if (allSymbols.ContainsKey(depKey) && depKey != key)
                {
                    graph[key].Add(depKey);
                }
            }
        }

        // Pass 3: Find SCCs via Tarjan's algorithm
        var sccs = ComputeTarjanSCCs(graph);
        // Pass 4: Extract representative cycle from each SCC with size > 1
        var results = new List<CircularDependencyChain>();
        var seen = new HashSet<string>();
        foreach (var scc in sccs.Where(s => s.Count > 1))
        {
            var cycle = FindRepresentativeCycle(scc, graph);
            if (cycle == null || cycle.Count < 3)
            {
                continue;
            }

            // Canonicalize: rotate so the lexicographically smallest name is first
            var nodes = cycle.Take(cycle.Count - 1).ToList();
            var minIdx = 0;
            for (var i = 1; i < nodes.Count; i++)
            {
                if (string.Compare(nodes[i], nodes[minIdx], StringComparison.Ordinal) < 0)
                {
                    minIdx = i;
                }
            }

            var rotated = new List<string>();
            for (var i = 0; i < nodes.Count; i++)
            {
                rotated.Add(nodes[(i + minIdx) % nodes.Count]);
            }

            rotated.Add(rotated[0]);
            var canonicalKey = string.Join("->", rotated);
            if (!seen.Add(canonicalKey))
            {
                continue;
            }

            var filePaths = rotated.Select(t => allSymbols.TryGetValue(t, out var info) ? info.FilePath : null).ToList();
            var cycleType = rotated.Count == 3 ? "Direct" : "Transitive";
            results.Add(new CircularDependencyChain(rotated, cycleType, filePaths));
        }

        return results;
    }

    private static IEnumerable<INamedTypeSymbol> GetReferencedNamedTypes(INamedTypeSymbol type)
    {
        if (type.BaseType != null && type.BaseType.SpecialType == SpecialType.None)
        {
            foreach (var t in UnwrapNamedTypes(type.BaseType))
            {
                yield return t;
            }
        }

        foreach (var iface in type.Interfaces)
        {
            foreach (var t in UnwrapNamedTypes(iface))
            {
                yield return t;
            }
        }

        foreach (var member in type.GetMembers())
        {
            switch (member)
            {
                case IFieldSymbol field when field.AssociatedSymbol == null:
                    foreach (var t in UnwrapNamedTypes(field.Type))
                    {
                        yield return t;
                    }

                    break;
                case IPropertySymbol prop:
                    foreach (var t in UnwrapNamedTypes(prop.Type))
                    {
                        yield return t;
                    }

                    break;
                case IMethodSymbol method when method.MethodKind == MethodKind.Ordinary || method.MethodKind == MethodKind.Constructor:
                    foreach (var t in UnwrapNamedTypes(method.ReturnType))
                    {
                        yield return t;
                    }

                    foreach (var param in method.Parameters)
                    {
                        foreach (var t in UnwrapNamedTypes(param.Type))
                        {
                            yield return t;
                        }
                    }

                    break;
            }
        }
    }

    private static IEnumerable<INamedTypeSymbol> UnwrapNamedTypes(ITypeSymbol typeSymbol)
    {
        switch (typeSymbol)
        {
            case INamedTypeSymbol named:
                yield return named.OriginalDefinition;
                foreach (var arg in named.TypeArguments)
                {
                    foreach (var t in UnwrapNamedTypes(arg))
                    {
                        yield return t;
                    }
                }

                break;
            case IArrayTypeSymbol array:
                foreach (var t in UnwrapNamedTypes(array.ElementType))
                {
                    yield return t;
                }

                break;
        }
    }

    private static List<List<string>> ComputeTarjanSCCs(Dictionary<string, HashSet<string>> graph)
    {
        var index = 0;
        var stack = new Stack<string>();
        var onStack = new HashSet<string>();
        var indices = new Dictionary<string, int>();
        var lowLinks = new Dictionary<string, int>();
        var sccs = new List<List<string>>();
        void StrongConnect(string v)
        {
            indices[v] = lowLinks[v] = index++;
            stack.Push(v);
            onStack.Add(v);
            foreach (var w in graph[v])
            {
                if (!indices.TryGetValue(w, out int value))
                {
                    StrongConnect(w);
                    lowLinks[v] = Math.Min(lowLinks[v], lowLinks[w]);
                }
                else if (onStack.Contains(w))
                {
                    lowLinks[v] = Math.Min(lowLinks[v], value);
                }
            }

            if (lowLinks[v] == indices[v])
            {
                var scc = new List<string>();
                string w;
                do
                {
                    w = stack.Pop();
                    onStack.Remove(w);
                    scc.Add(w);
                }
                while (w != v);
                sccs.Add(scc);
            }
        }

        foreach (var v in graph.Keys)
        {
            if (!indices.ContainsKey(v))
            {
                StrongConnect(v);
            }
        }

        return sccs;
    }

    private static List<string>? FindRepresentativeCycle(List<string> scc, Dictionary<string, HashSet<string>> graph)
    {
        var sccSet = new HashSet<string>(scc);
        List<string>? shortest = null;
        foreach (var start in scc)
        {
            var cycle = FindCycleFromStart(start, sccSet, graph);
            if (cycle != null && (shortest == null || cycle.Count < shortest.Count))
            {
                shortest = cycle;
                if (shortest.Count == 3)
                {
                    break;
                }
            }
        }

        return shortest;
    }

    private static List<string>? FindCycleFromStart(string start, HashSet<string> sccSet, Dictionary<string, HashSet<string>> graph)
    {
        var path = new List<string>
        {
            start
        };
        var pathSet = new HashSet<string>
        {
            start
        };
        bool Dfs(string current)
        {
            if (!graph.TryGetValue(current, out var neighbors))
            {
                return false;
            }

            foreach (var next in neighbors)
            {
                if (!sccSet.Contains(next))
                {
                    continue;
                }

                if (next == start)
                {
                    path.Add(start);
                    return true;
                }

                if (pathSet.Contains(next))
                {
                    continue;
                }

                path.Add(next);
                pathSet.Add(next);
                if (Dfs(next))
                {
                    return true;
                }

                path.RemoveAt(path.Count - 1);
                pathSet.Remove(next);
            }

            return false;
        }

        return Dfs(start) ? path : null;
    }

    // ── Layer Architecture Enforcement ───────────────────────────────────────
    public record LayerViolation(string ViolationType, string Description, string SourceLayer, string ForbiddenDependency, FilePathWrapper FilePath, int Line);
    // Standard layered architecture rule set (namespace segment -> layer rank, lower = higher-level)
    private static readonly Dictionary<string, int> LayerRank = new(StringComparer.OrdinalIgnoreCase)
    {
        {
            "Controllers",
            0
        },
        {
            "Endpoints",
            0
        },
        {
            "Hubs",
            0
        },
        {
            "Workers",
            1
        },
        {
            "Services",
            2
        },
        {
            "Managers",
            2
        },
        {
            "Handlers",
            2
        },
        {
            "Queries",
            3
        },
        {
            "Commands",
            3
        },
        {
            "Domain",
            4
        },
        {
            "Models",
            4
        },
        {
            "Entities",
            4
        },
        {
            "Data",
            5
        },
        {
            "Repositories",
            5
        },
        {
            "Migrations",
            6
        },
    };
    // Rules: a layer at rank R should NOT directly reference a layer at rank > R+1 (skip-a-layer)
    // and Controllers should never reference Data/Repositories directly.
    private static readonly Dictionary<string, HashSet<string>> ForbiddenDependencies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Controllers"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "Data",
            "Repositories",
            "Migrations"
        },
        ["Endpoints"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "Data",
            "Repositories",
            "Migrations"
        },
        ["Hubs"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "Data",
            "Repositories",
            "Migrations"
        },
        ["Workers"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "Repositories",
            "Migrations"
        },
        ["Services"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "Migrations"
        },
        ["Managers"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "Migrations"
        },
        ["Domain"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "Data",
            "Repositories",
            "Migrations"
        },
        ["Models"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "Data",
            "Repositories",
            "Migrations"
        },
        ["Entities"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "Data",
            "Repositories",
            "Migrations"
        },
    };
    /// <summary>
    /// Detects namespace-level layer violations (e.g. Controllers referencing Repositories directly,
    /// domain models importing data-layer types). Operates on using directives -> no compilation needed.
    /// </summary>
    public async Task<List<LayerViolation>> DetectLayerViolationsAsync(string? projectName = null, string? filePath = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var violations = new List<LayerViolation>();
        IEnumerable<Document?> documents;
        if (!string.IsNullOrEmpty(filePath))
        {
            documents = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument);
        }
        else if (!string.IsNullOrEmpty(projectName))
        {
            var project = ProjectLookup.FindProject(solution, projectName, ignoreCase: true) ?? throw ProjectNotFound(projectName, solution);
            documents = project.Documents.Cast<Document?>();
        }
        else
        {
            documents = solution.Projects.SelectMany(p => p.Documents).Cast<Document?>();
        }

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
            // Determine which layer this file belongs to from its own namespace
            var ownNamespace = root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault()?.Name.ToString() ?? "";
            var ownLayer = GetLayerSegment(ownNamespace);
            if (ownLayer == null)
            {
                continue;
            }

            if (!ForbiddenDependencies.TryGetValue(ownLayer, out var forbidden))
            {
                continue;
            }

            // Scan all using directives in this file
            var usings = root.DescendantNodes().OfType<UsingDirectiveSyntax>();
            foreach (var usingDirective in usings)
            {
                var importedNs = usingDirective.Name?.ToString() ?? "";
                var importedLayer = GetLayerSegment(importedNs);
                if (importedLayer == null)
                {
                    continue;
                }

                if (!forbidden.Contains(importedLayer))
                {
                    continue;
                }

                var line = usingDirective.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                violations.Add(new LayerViolation("LayerBypass", $"'{ownLayer}' layer directly references '{importedLayer}' layer ({importedNs}). " + $"Route through an intermediate service/repository interface instead.", ownLayer, importedNs, docPath, line));
            }
        }

        return violations.OrderBy(v => v.FilePath).ThenBy(v => v.Line).ToList();
    }

    private static string? GetLayerSegment(string namespaceName)
    {
        if (string.IsNullOrEmpty(namespaceName))
        {
            return null;
        }

        var segments = namespaceName.Split('.');
        return segments.FirstInOrderOrDefault(s => LayerRank.ContainsKey(s));
    }

    private async Task<IEnumerable<(Document Document, SyntaxNode Root, SemanticModel? SemanticModel)>> GetTargetDocumentsAsync(Solution solution, string? projectName, string? filePath, bool includeSemantic = false, CancellationToken cancellationToken = default)
    {
        var projects = solution.Projects.AsEnumerable();
        if (!string.IsNullOrEmpty(projectName))
        {
            projects = projects.Where(p => p.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase) || p.Name.Contains(projectName, StringComparison.OrdinalIgnoreCase));
        }

        var documentList = new List<(Document, SyntaxNode, SemanticModel? )>();
        foreach (var project in projects)
        {
            var docs = project.Documents.AsEnumerable();
            if (!string.IsNullOrEmpty(filePath))
            {
                docs = docs.Where(d => d.Name == filePath || string.Equals(d.FilePath, filePath, PathComparison.Comparison) || (d.FilePath != null && d.FilePath.EndsWith(filePath, StringComparison.OrdinalIgnoreCase)));
            }

            foreach (var doc in docs)
            {
                var root = await doc.GetSyntaxRootAsync(cancellationToken);
                if (root == null)
                {
                    continue;
                }

                var model = includeSemantic ? await doc.GetSemanticModelAsync(cancellationToken) : null;
                documentList.Add((doc, root, model));
            }
        }

        return documentList;
    }

    /// <summary>
    /// Detects circular type dependencies at the class level by analysing constructor parameters.
    /// Unlike FindCircularDependenciesAsync (which checks project references), this method finds
    /// cycles in composition: ClassA's ctor takes ClassB, ClassB's ctor takes ClassA.
    /// Such cycles cause runtime DI failures without a compile error.
    /// </summary>
    public async Task<List<string>> FindCircularTypeReferencesAsync(string? projectName = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var targets = await GetTargetDocumentsAsync(solution, projectName, null, true, cancellationToken);
        // Build map: simpleName -> set of constructor-parameter simple names
        var deps = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var target in targets)
        {
            if (target.SemanticModel == null)
            {
                continue;
            }

            foreach (var classDecl in target.Root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                var className = classDecl.Identifier.Text;
                if (!deps.TryGetValue(className, out HashSet<string>? value))
                {
                    value = new HashSet<string>(StringComparer.Ordinal);
                    deps[className] = value;
                }

                var ctors = classDecl.Members.OfType<ConstructorDeclarationSyntax>();
                foreach (var ctor in ctors)
                {
                    foreach (var param in ctor.ParameterList.Parameters)
                    {
                        if (param.Type == null)
                        {
                            continue;
                        }

                        var typeSymbol = target.SemanticModel.GetTypeInfo(param.Type, cancellationToken).Type;
                        if (typeSymbol == null || typeSymbol.TypeKind == TypeKind.Error)
                        {
                            continue;
                        }

                        // Only track types that are declared in this solution (user types)
                        if (typeSymbol.DeclaringSyntaxReferences.Length == 0)
                        {
                            continue;
                        }

                        value.Add(typeSymbol.Name);
                    }
                }
            }
        }

        var results = new List<string>();
        var reportedCycles = new HashSet<string>(StringComparer.Ordinal);
        foreach (var start in deps.Keys)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var path = new List<string>();
            DetectTypeCycle(start, deps, visited, path, results, reportedCycles);
        }

        return results;
    }

    private static void DetectTypeCycle(string current, Dictionary<string, HashSet<string>> deps, HashSet<string> visited, List<string> path, List<string> results, HashSet<string> reportedCycles)
    {
        if (!deps.TryGetValue(current, out HashSet<string>? value))
        {
            return;
        }

        if (path.Contains(current))
        {
            // Found a cycle -> normalise the cycle key so A->B->A and B->A->B produce one report
            var cycleStart = path.IndexOf(current);
            var cycle = path.Skip(cycleStart).Concat(new[] { current }).ToList();
            var key = string.Join("->", cycle.OrderBy(x => x));
            if (reportedCycles.Add(key))
            {
                results.Add($"Circular type dependency: {string.Join(" -> ", cycle)}");
            }

            return;
        }

        if (visited.Contains(current))
        {
            return;
        }

        visited.Add(current);
        path.Add(current);
        foreach (var dep in value)
        {
            DetectTypeCycle(dep, deps, visited, path, results, reportedCycles);
        }

        path.RemoveAt(path.Count - 1);
    }

    // ── Namespace / path mismatch detection ───────────────────────────────────
    public async Task<NamespacePathMismatchReport> FindNamespacePathMismatchesAsync(Solution solution, string? projectName, CancellationToken cancellationToken = default)
    {
        var errors = new List<NamespacePathMismatch>();
        var warnings = new List<NamespacePathMismatch>();
        int totalFiles = 0;
        var projects = solution.Projects.AsEnumerable();
        if (!string.IsNullOrEmpty(projectName))
        {
            projects = projects.Where(p => p.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase) || p.Name.Contains(projectName, StringComparison.OrdinalIgnoreCase));
        }

        // Build a cross-project lookup: fully-qualified-type-name -> list of file paths
        // Used to detect duplicate type names across mismatched paths (ErrorData severity).
        var typeToFiles = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        // First pass: collect (document, declaredNamespace, expectedNamespace) for all relevant docs.
        var findings = new List<(Document Doc, string? DeclaredNs, string ExpectedNs, List<string> TypeNames, string ProjectName)>();
        foreach (var project in projects)
        {
            var rootNamespace = FolderNamespace.RootOf(project);
            var projectRoot = project.FilePath is not null ? Path.GetDirectoryName(project.FilePath) : null;
            foreach (var doc in project.Documents)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var filePath = doc.FilePath;
                if (filePath is null)
                {
                    continue;
                }

                // Skip generated files.
                var fileName = Path.GetFileName(filePath);
                if (fileName.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                totalFiles++;
                var syntaxRoot = await doc.GetSyntaxRootAsync(cancellationToken);
                if (syntaxRoot is null)
                {
                    continue;
                }

                // Extract all namespace declarations (both block and file-scoped).
                var nsDecls = syntaxRoot.DescendantNodes().Where(n => n is NamespaceDeclarationSyntax or FileScopedNamespaceDeclarationSyntax).ToList();
                // Extract top-level type names declared in this file (for duplicate detection).
                var typeNames = syntaxRoot.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Where(t => t.Parent is NamespaceDeclarationSyntax or FileScopedNamespaceDeclarationSyntax or CompilationUnitSyntax).Select(t => t.Identifier.Text).ToList();
                string? declaredNs;
                if (nsDecls.Count == 0)
                {
                    declaredNs = null; // global namespace
                }
                else if (nsDecls is [var onlyNs])
                {
                    declaredNs = onlyNs switch
                    {
                        NamespaceDeclarationSyntax ns => ns.Name.ToString().Trim(),
                        FileScopedNamespaceDeclarationSyntax fns => fns.Name.ToString().Trim(),
                        _ => null
                    };
                }
                else
                {
                    // Multiple namespace declarations -> report as a warning, use first for path check.
                    // nsDecls[0] is deliberate: this branch has several declarations and checks the first.
                    declaredNs = nsDecls[0] switch
                    {
                        NamespaceDeclarationSyntax ns => ns.Name.ToString().Trim(),
                        FileScopedNamespaceDeclarationSyntax fns => fns.Name.ToString().Trim(),
                        _ => null
                    };
                    var expectedNsMulti = projectRoot is not null ? DeriveExpectedNamespace(filePath, projectRoot, rootNamespace) : rootNamespace;
                    warnings.Add(new NamespacePathMismatch { FilePath = filePath, ProjectName = project.Name, DeclaredNamespace = declaredNs ?? "", ExpectedNamespace = expectedNsMulti, Severity = "Warning", Reason = "MultipleNamespacesInFile", ConflictingFiles = [] });
                    continue;
                }

                var expectedNs = projectRoot is not null ? DeriveExpectedNamespace(filePath, projectRoot, rootNamespace) : rootNamespace;
                // Track type -> file for duplicate detection.
                foreach (var typeName in typeNames)
                {
                    var fqn = $"{declaredNs ?? ""}.{typeName}";
                    if (!typeToFiles.TryGetValue(fqn, out var list))
                    {
                        typeToFiles[fqn] = list = [];
                    }

                    list.Add(filePath);
                }

                findings.Add((doc, declaredNs, expectedNs, typeNames, project.Name));
            }
        }

        // Second pass: classify each finding.
        foreach (var(doc, declaredNs, expectedNs, typeNames, projName)in findings)
        {
            var filePath = doc.FilePath!;
            if (declaredNs is null)
            {
                // No namespace declaration -> global namespace is unexpected when a root namespace exists.
                if (!string.IsNullOrEmpty(expectedNs))
                {
                    warnings.Add(new NamespacePathMismatch { FilePath = filePath, ProjectName = projName, DeclaredNamespace = "", ExpectedNamespace = expectedNs, Severity = "Warning", Reason = "GlobalNamespace", ConflictingFiles = [] });
                }

                continue;
            }

            if (string.Equals(declaredNs, expectedNs, StringComparison.OrdinalIgnoreCase))
            {
                continue; // Clean - matches.
            }

            // Mismatch detected. Check for duplicate type names at the conflicting path.
            var conflicting = new List<string>();
            foreach (var typeName in typeNames)
            {
                var fqn = $"{expectedNs}.{typeName}";
                if (typeToFiles.TryGetValue(fqn, out var otherFiles))
                {
                    conflicting.AddRange(otherFiles.Where(f => !f.Equals(filePath, StringComparison.OrdinalIgnoreCase)));
                }
            }

            if (conflicting.Count > 0)
            {
                errors.Add(new NamespacePathMismatch { FilePath = filePath, ProjectName = projName, DeclaredNamespace = declaredNs, ExpectedNamespace = expectedNs, Severity = "Error", Reason = "DuplicateTypeAtMismatchedPath", ConflictingFiles = conflicting.Distinct().ToList() });
            }
            else
            {
                warnings.Add(new NamespacePathMismatch { FilePath = filePath, ProjectName = projName, DeclaredNamespace = declaredNs, ExpectedNamespace = expectedNs, Severity = "Warning", Reason = "NamespaceFolderMismatch", ConflictingFiles = [] });
            }
        }

        // Partial-class-across-namespaces detection.
        // Find partial type names declared in more than one namespace.
        var partialTypeToNamespaces = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var(doc, declaredNs, _, typeNames, _)in findings)
        {
            if (declaredNs is null)
            {
                continue;
            }

            var syntaxRoot = await doc.GetSyntaxRootAsync(cancellationToken);
            if (syntaxRoot is null)
            {
                continue;
            }

            var partials = syntaxRoot.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Where(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword))).Select(t => t.Identifier.Text);
            foreach (var name in partials)
            {
                if (!partialTypeToNamespaces.TryGetValue(name, out var nss))
                {
                    partialTypeToNamespaces[name] = nss = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                }

                nss.Add(declaredNs);
            }
        }

        foreach (var(typeName, namespaces)in partialTypeToNamespaces)
        {
            if (namespaces.Count > 1)
            {
                // Find the files that contain this partial type.
                var involvedFiles = findings.Where(f => f.TypeNames.Contains(typeName, StringComparer.OrdinalIgnoreCase)).Select(f => f.Doc.FilePath!).ToList();
                // Only report once per type (use first file).
                if (involvedFiles is [var firstInvolved, ..])
                {
                    var first = firstInvolved;
                    // Avoid double-reporting a file already in errors/warnings.
                    if (!errors.Any(e => e.FilePath == first) && !warnings.Any(w => w.FilePath == first))
                    {
                        warnings.Add(new NamespacePathMismatch { FilePath = first, ProjectName = findings.ExactlyOne(f => f.Doc.FilePath == first).ProjectName, DeclaredNamespace = string.Join(", ", namespaces), ExpectedNamespace = "", Severity = "Warning", Reason = "PartialClassAcrossNamespaces", ConflictingFiles = involvedFiles.Skip(1).ToList() });
                    }
                }
            }
        }

        int mismatchCount = errors.Count + warnings.Count;
        string summary = mismatchCount == 0 ? $"Clean: all {totalFiles} file(s) have matching namespaces and folder paths." : $"{mismatchCount} mismatch(es) found in {totalFiles} file(s): " + $"{errors.Count} error(s), {warnings.Count} warning(s).";
        return new NamespacePathMismatchReport
        {
            Errors = errors,
            Warnings = warnings,
            TotalFiles = totalFiles,
            MismatchCount = mismatchCount,
            IsClean = mismatchCount == 0,
            Summary = summary
        };
    }

    /// <summary>
    /// Derives the expected namespace for a file based on its path relative to the project root.
    /// </summary>
    // The root comes from FolderNamespace.RootOf (Project.DefaultNamespace); the folder-to-namespace part is shared through FolderNamespace.FromFolder.
    private static string DeriveExpectedNamespace(FilePathWrapper filePath, string projectRoot, string rootNamespace) => FolderNamespace.FromFolder(rootNamespace, projectRoot, filePath);

    /// <summary>
    /// Returns all project and NuGet dependencies for a specific project.
    /// </summary>
    public async Task<ProjectDependencyReport> GetProjectDependenciesAsync(string projectName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var project = ProjectLookup.FindProject(solution, projectName, ignoreCase: true) ?? throw ProjectNotFound(projectName, solution);
        var projectRefs = project.ProjectReferences
            .Select(r => solution.Projects.FirstInOrder(p => p.Id == r.ProjectId).Name)
            .ToList();

        var packageRefs = new List<string>();
        if (project.FilePath != null && File.Exists(project.FilePath))
        {
            var content = await File.ReadAllTextAsync(project.FilePath, cancellationToken: cancellationToken);
            var matches = System.Text.RegularExpressions.Regex.Matches(content, "<PackageReference\\s+Include=\"([^\"]+)\"");
            foreach (System.Text.RegularExpressions.Match match in matches)
            {
                packageRefs.Add(match.Groups[1].Value);
            }
        }

        return new ProjectDependencyReport(projectRefs, packageRefs);
    }

    /// <summary>
    /// Scans project files to find unused NuGet package references.
    /// </summary>
    public async Task<List<string>> FindUnusedReferencesAsync(string projectName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var project = ProjectLookup.FindProject(solution, projectName) ?? throw ProjectNotFound(projectName, solution);

        var compilation = await project.GetCompilationAsync(cancellationToken) ?? throw new InvalidOperationException($"Failed to get compilation for project '{projectName}'.");
        var usedAssemblies = new HashSet<string>();
        foreach (var document in project.Documents)
        {
            var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
            if (semanticModel == null)
            {
                continue;
            }

            var nodes = (await document.GetSyntaxRootAsync(cancellationToken))?.DescendantNodes();
            if (nodes == null)
            {
                continue;
            }

            foreach (var node in nodes)
            {
                var symbol = semanticModel.GetSymbolInfo(node, cancellationToken).Symbol;
                if (symbol != null && symbol.ContainingAssembly != null)
                {
                    usedAssemblies.Add(symbol.ContainingAssembly.Name);
                }
            }
        }

        var unused = new List<string>();
        foreach (var reference in compilation.References)
        {
            if (reference is CompilationReference compRef && compRef.Compilation.AssemblyName != null && !usedAssemblies.Contains(compRef.Compilation.AssemblyName))
            {
                unused.Add(compRef.Compilation.AssemblyName);
            }
        }

        return unused;
    }

    /// <summary>
    /// Checks for version mismatches of the same package across multiple projects.
    /// </summary>
    public async Task<List<string>> CheckPackageInconsistencyAsync(CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var packageVersions = new Dictionary<string, List<(string Project, string Version)>>();

        foreach (var project in solution.Projects)
        {
            if (project.FilePath == null)
            {
                continue;
            }

            // DEFERRED (accepted 2026-10-22, finding #22): reads the project file from disk, so an in-memory project raises FileNotFoundException.
            // Left as-is on purpose until scheduled (throw-migration); do not re-raise in reviews.
            var xml = await File.ReadAllTextAsync(project.FilePath, cancellationToken);
            var matches = System.Text.RegularExpressions.Regex.Matches(xml, @"<PackageReference\s+Include=""([^""]+)""\s+Version=""([^""]+)""");

            foreach (System.Text.RegularExpressions.Match match in matches)
            {
                var id = match.Groups[1].Value;
                var version = match.Groups[2].Value;
                if (!packageVersions.TryGetValue(id, out List<(string Project, string Version)>? value))
                {
                    value = new List<(string, string)>();
                    packageVersions[id] = value;
                }

                value.Add((project.Name, version));
            }
        }

        return packageVersions
            .Where(kvp => kvp.Value.Select(v => v.Version).Distinct().Count() > 1)
            .Select(kvp => $"Package '{kvp.Key}' has multiple versions: {string.Join(", ", kvp.Value.Select(v => $"{v.Project} ({v.Version})"))}")
            .ToList();
    }

    public async Task<List<ProjectConsistencyIssue>> CheckConsistencyAsync(CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var issues = new List<ProjectConsistencyIssue>();

        var projects = solution.Projects.ToList();
        if (projects.Count == 0)
        {
            return issues;
        }

        issues.AddRange(await CheckTargetFrameworkConsistencyAsync(projects, cancellationToken));
        issues.AddRange(CheckNamingConventions(projects));

        return issues;
    }

    private static async Task<List<ProjectConsistencyIssue>> CheckTargetFrameworkConsistencyAsync(
        List<Project> projects, CancellationToken cancellationToken = default)
    {
        var issues = new List<ProjectConsistencyIssue>();

        // Read TargetFramework from .csproj XML for each project that has a file path
        var frameworkByProject = new Dictionary<string, (string Framework, FilePathWrapper filePath)>();

        foreach (var project in projects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(project.FilePath) || !File.Exists(project.FilePath))
            {
                continue;
            }

            try
            {
                var xml = await File.ReadAllTextAsync(project.FilePath, cancellationToken);
                var doc = XDocument.Parse(xml);
                var ns = doc.Root?.Name.Namespace ?? XNamespace.None;

                // Handle both <TargetFramework> and <TargetFrameworks>
                var tfElement = doc.Descendants(ns + "TargetFramework").FirstInOrderOrDefault()
                             ?? doc.Descendants("TargetFramework").FirstInOrderOrDefault();
                var tfsElement = doc.Descendants(ns + "TargetFrameworks").FirstInOrderOrDefault()
                              ?? doc.Descendants("TargetFrameworks").FirstInOrderOrDefault();

                var framework = tfElement?.Value?.Trim()
                    ?? tfsElement?.Value?.Split(';').FirstInOrderOrDefault()?.Trim();

                if (!string.IsNullOrEmpty(framework))
                {
                    frameworkByProject[project.Name] = (framework, project.FilePath);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Malformed .csproj -> skip
            }
        }

        if (frameworkByProject.Count < 2)
        {
            return issues;
        }

        // Find the most common framework as the "standard"
        var frameworks = frameworkByProject.Values
            .GroupBy(v => v.Framework)
            .OrderByDescending(g => g.Count())
            .ToList();

        if (frameworks.Count <= 1)
        {
            return issues;
        }

        var dominant = frameworks[0].Key;
        var dominantCount = frameworks[0].Count();

        foreach (var (projectName, (framework, filePath)) in frameworkByProject)
        {
            if (framework == dominant)
            {
                continue;
            }

            issues.Add(new ProjectConsistencyIssue(
                "TargetFrameworkMismatch",
                $"Project targets '{framework}' but {dominantCount} other project(s) target '{dominant}'. " +
                "Mismatched frameworks can cause dependency resolution failures and runtime errors.",
                projectName,
                filePath));
        }

        return issues;
    }

    private static List<ProjectConsistencyIssue> CheckNamingConventions(List<Project> projects)
    {
        var issues = new List<ProjectConsistencyIssue>();

        // Detect the root prefix (most common first segment of project names)
        var prefixes = projects
            .Select(p => p.Name.Split('.').FirstInOrderOrDefault() ?? "")
            .Where(p => !string.IsNullOrEmpty(p))
            .GroupBy(p => p)
            .OrderByDescending(g => g.Count())
            .ToList();

        if (prefixes.Count == 0 || prefixes[0].Count() < 2)
        {
            return issues;
        }

        var dominantPrefix = prefixes[0].Key;
        var minPrefixCount = Math.Max(2, projects.Count / 4);

        // Only enforce if there's a clear dominant prefix (used by at least 25% of projects)
        if (prefixes[0].Count() < minPrefixCount)
        {
            return issues;
        }

        foreach (var project in projects)
        {
            if (!project.Name.StartsWith(dominantPrefix, StringComparison.Ordinal))
            {
                issues.Add(new ProjectConsistencyIssue(
                    "NamingConventionViolation",
                    $"Project '{project.Name}' does not follow the solution naming convention. " +
                    $"Most projects are prefixed with '{dominantPrefix}'. " +
                    "Consistent naming helps IDE project selection and CI script targeting.",
                    project.Name,
                    project.FilePath));
            }
        }

        return issues;
    }

    /// <summary>
    /// Returns a structured summary of all project names and their TargetFramework values.
    /// Useful for a quick overview before diving into specific inconsistencies.
    /// </summary>
    public async Task<List<ProjectFrameworkSummary>> GetProjectFrameworkSummaryAsync(CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var results = new List<ProjectFrameworkSummary>();

        foreach (var project in solution.Projects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? framework = null;

            if (!string.IsNullOrEmpty(project.FilePath) && File.Exists(project.FilePath))
            {
                try
                {
                    var xml = await File.ReadAllTextAsync(project.FilePath, cancellationToken);
                    var doc = XDocument.Parse(xml);
                    framework = doc.Descendants("TargetFramework").FirstInOrderOrDefault()?.Value?.Trim()
                             ?? doc.Descendants("TargetFrameworks").FirstInOrderOrDefault()?.Value?.Trim();
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { /* malformed - leave null */ }
            }

            results.Add(new ProjectFrameworkSummary(project.Name, framework ?? "unknown", project.FilePath));
        }

        return results.OrderBy(r => r.ProjectName).ToList();
    }

    /// <summary>
    /// Creates a new project within the solution.
    /// </summary>
    public async Task<ProjectEditResult> CreateProjectAsync(string projectName, string projectType = "console", CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var slnPath = _workspaceManager.SolutionPath ?? solution.FilePath
            ?? throw new PreconditionNotMetException($"Solution path not found: no solution file path is known for the loaded workspace (SolutionPath and the solution's FilePath are both null), so a project cannot be placed next to the solution file. Call {ToolCallHint.Call("LoadSolution", ("solutionPath", "<path to a .sln or .slnx>"))} to load a solution from disk, then call again.");
        var slnDir = Path.GetDirectoryName(slnPath)
            ?? throw new PreconditionNotMetException($"Solution path not found: '{slnPath}' has no parent directory, so a project cannot be placed next to the solution file. Call {ToolCallHint.Call("LoadSolution", ("solutionPath", "<path to a .sln or .slnx>"))} to load a solution from disk, then call again.");
        var projectDir = Path.Combine(slnDir, projectName);
        Directory.CreateDirectory(projectDir);

        // We use dotnet CLI for project creation as Roslyn MSBuildWorkspace is better at reading than structural solution modification
        // Two dotnet commands, each started with an argument list so no shell parses the names or paths. Each is checked
        // (timeout and exit code) before the next runs, so a failed `dotnet new` never reaches `dotnet sln add`.
        var csprojPath = Path.Combine(projectDir, projectName + ".csproj");
        var createTimeout = TimeSpan.FromMinutes(5);
        var createRequest = new RoslynSentinel.Common.ChildProcess.ChildProcessRequest(
            "dotnet",
            ["new", projectType, "-n", projectName, "-o", projectDir],
            Timeout: createTimeout);

        // The runner pumps both redirected streams while waiting, closes stdin and kills the process tree on timeout or
        // cancellation; the text itself is not returned (it can contain absolute paths).
        var createResult = await RoslynSentinel.Common.ChildProcess.ChildProcessCapture.RunAsync(createRequest, cancellationToken);

        if (createResult.TimedOut)
        {
            throw new InvalidArgumentException($"Project {projectName} was not created or not added to the solution (the dotnet CLI timed out after {createTimeout.TotalMinutes:0} minutes and was stopped). Check that projectName is a valid project name and projectType is a valid dotnet template short name (for example console, classlib), then {ToolCallHint.Call("Build")} to see the solution state before retrying {ToolCallHint.Call("CreateProject")}.");
        }

        if (createResult.ExitCode != 0)
        {
            throw new InvalidArgumentException($"Project {projectName} was not created or not added to the solution (dotnet exited with code {createResult.ExitCode}). Check that projectName is a valid project name and projectType is a valid dotnet template short name (for example console, classlib), then {ToolCallHint.Call("Build")} to see the solution state before retrying {ToolCallHint.Call("CreateProject")}.");
        }

        var addTimeout = TimeSpan.FromMinutes(5);
        var addRequest = new RoslynSentinel.Common.ChildProcess.ChildProcessRequest(
            "dotnet",
            ["sln", solution.FilePath ?? slnPath, "add", csprojPath],
            Timeout: addTimeout);
        var addResult = await RoslynSentinel.Common.ChildProcess.ChildProcessCapture.RunAsync(addRequest, cancellationToken);

        if (addResult.TimedOut)
        {
            throw new InvalidArgumentException($"Project {projectName} was not created or not added to the solution (the dotnet CLI timed out after {addTimeout.TotalMinutes:0} minutes and was stopped). Check that projectName is a valid project name and projectType is a valid dotnet template short name (for example console, classlib), then {ToolCallHint.Call("Build")} to see the solution state before retrying {ToolCallHint.Call("CreateProject")}.");
        }

        if (addResult.ExitCode != 0)
        {
            throw new InvalidArgumentException($"Project {projectName} was not created or not added to the solution (dotnet sln add exited with code {addResult.ExitCode}). Check that projectName is a valid project name and projectType is a valid dotnet template short name (for example console, classlib), then {ToolCallHint.Call("Build")} to see the solution state before retrying {ToolCallHint.Call("CreateProject")}.");
        }

        // The template .cs files dotnet new writes bypass the chokepoint, so they get the resolved EOL here.
        string? eolRefusal = null;
        foreach (var templateFile in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories))
        {
            var relativeSegments = Path.GetRelativePath(projectDir, templateFile).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (relativeSegments.Any(segment => segment is "bin" or "obj"))
            {
                continue;
            }

            eolRefusal ??= await EolFileWriter.NormalizeNewFileAsync(templateFile, cancellationToken);
        }

        // Register every file this call caused (written by the child process or the EOL pass above, i.e. outside the
        // write chokepoint) so the drift guard does not treat them as external edits. bin/obj are excluded: the watcher
        // ignores them already.
        var ownWrites = new List<string> { csprojPath, slnPath };
        if (!string.IsNullOrEmpty(solution.FilePath))
        {
            ownWrites.Add(solution.FilePath);
        }

        foreach (var projectFile in Directory.EnumerateFiles(projectDir, "*", SearchOption.AllDirectories))
        {
            var segments = Path.GetRelativePath(projectDir, projectFile).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!segments.Any(segment => segment is "bin" or "obj"))
            {
                ownWrites.Add(projectFile);
            }
        }

        _workspaceManager.RegisterOwnWrites(ownWrites);

        var message = $"Project {projectName} created and added to solution; its files were registered so follow-up edits will not trip the external-drift halt.";
        if (eolRefusal != null)
        {
            message += "; EOL normalisation refused: " + eolRefusal;
        }

        return new ProjectEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = default,
            Message = message
        };
    }

    /// <summary>
    /// Splits a project by moving a folder's contents into a new project and updating references.
    /// </summary>
    public async Task<ProjectEditResult> SplitProjectByFolderAsync(string sourceProjectName, string folderName, string targetProjectName, CancellationToken cancellationToken = default)
    {
        // 1. Resolve the source project first: a name that does not resolve must not leave a created target project behind.
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var sourceProject = ProjectLookup.FindProject(solution, sourceProjectName) ?? throw ProjectNotFound(sourceProjectName, solution, nameof(sourceProjectName));

        // 2. The move itself is not implemented. The former body created the target project and reported "Moved N files"
        // without moving any file, a false success; it now fails before creating anything.
        // Option for later (owner decision D10): keep this stub, and consider turning it into a thin wrapper that composes CreateProject + MoveFile (folder pair in 'moves') + ChangeNamespace.
        // TODO: implement SplitProjectByFolderAsync: create the target project, move the folder's documents with references, IVT and package references
        var fileCount = sourceProject.Documents.Count(d => d.Folders.Contains(folderName));
        throw new OperationNotImplementedException(
            $"SplitProjectByFolder is not implemented: it cannot move files between projects yet. Nothing was created or moved " +
            $"({fileCount} file(s) under {sourceProjectName}/{folderName}). " +
            ToolCallHint.Next("CreateProject", $"to create '{targetProjectName}' (or write its .csproj by hand),") + " " +
            ToolCallHint.Next("MoveFile", "to move the folder's files into it in one call (a folder pair in 'moves')."));
    }
}
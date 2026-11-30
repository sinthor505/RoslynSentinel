using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic;

public class SignatureEditEngine
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly SentinelConfiguration? _config;

    public SignatureEditEngine(IWorkspaceManager workspaceManager, SentinelConfiguration? config = null)
    {
        _workspaceManager = workspaceManager;
        _config = config ?? new SentinelConfiguration();
    }

    /// <summary>
    /// Resolves the class an AddConstructorParameter edit targets. Shared by the single-file path and the
    /// callSiteFixups path so both locate the class identically. Returns the class; throws ToolNotFoundException when it cannot be resolved.
    /// </summary>
    private ClassDeclarationSyntax ResolveAddConstructorTargetClass(SyntaxNode root, SourceText sourceText, FilePathWrapper filePath, string className, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken)
    {
        BaseTypeDeclarationSyntax? classNode;
        var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, className, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        classNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;

        if (classNode is not ClassDeclarationSyntax classDecl)
        {
            throw MemberRefactoringNotFound.Class(className, root, filePath.ToString());
        }

        return classDecl;
    }

    public async Task<DocumentEditResult> AddConstructorParameterAsync(FilePathWrapper filePath, string className, string paramName, string paramType, string? fieldName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default, string? defaultValue = null, bool nullDefault = false)
    {
        if (nullDefault && defaultValue != null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: nullDefault and defaultValue are mutually exclusive - pass only one.");
        }

        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        return await AddConstructorParameterToDocumentAsync(document, filePath, className, paramName, paramType, fieldName, contextSnippet, lineBefore, lineAfter, defaultValue, nullDefault, cancellationToken);
    }

    /// <summary>
    /// Per-document body of <see cref="AddConstructorParameterAsync"/>: adds the parameter, backing field and
    /// assignment to the target class inside <paramref name="document"/>. Split out so the callSiteFixups path
    /// can run it on a document whose call sites were already rewritten, producing one merged text per file.
    /// </summary>
    private async Task<DocumentEditResult> AddConstructorParameterToDocumentAsync(Document document, FilePathWrapper filePath, string className, string paramName, string paramType, string? fieldName, string? contextSnippet, string? lineBefore, string? lineAfter, string? defaultValue, bool nullDefault, CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var classDecl = ResolveAddConstructorTargetClass(root, sourceText, filePath, className, contextSnippet, lineBefore, lineAfter, cancellationToken);

        // Derive the backing field name, disambiguating from paramName so the generated
        // assignment can never degenerate into a no-op self-assignment (e.g. `stopwatch = stopwatch;`
        // instead of assigning the parameter into a distinct field -> confirmed regression:
        // ContosoOrders OrderService, caller passed fieldName == paramName == "stopwatch"). A
        // caller-supplied fieldName that collides with paramName, with or without a leading
        // underscore, is treated the same as omitting fieldName: it falls back to the default
        // "_camelCase(paramName)" derivation, which always differs from paramName.
        var defaultFieldName = $"_{char.ToLower(paramName[0])}{paramName[1..]}";
        string derivedFieldName = fieldName == null || fieldName == paramName || fieldName == $"_{paramName}" ? defaultFieldName : fieldName;
        var fieldDecl = (FieldDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration($"private readonly {paramType} {derivedFieldName};")!;
        //.WithAddedByComment("AddConstructorParameter");
        var assignmentStatement = SyntaxFactory.ParseStatement($"{derivedFieldName} = {paramName};");
        var newParam = SyntaxFactory.Parameter(SyntaxFactory.Identifier(paramName)).WithType(SyntaxFactory.ParseTypeName(paramType).WithTrailingTrivia(SyntaxFactory.Space));
        if (nullDefault)
        {
            newParam = newParam.WithDefault(SyntaxFactory.EqualsValueClause(SyntaxFactory.LiteralExpression(SyntaxKind.NullLiteralExpression)));
        }
        else if (defaultValue != null)
        {
            newParam = newParam.WithDefault(SyntaxFactory.EqualsValueClause(SyntaxFactory.ParseExpression(defaultValue)));
        }

        var ctor = classDecl.Members.OfType<ConstructorDeclarationSyntax>().FirstOrDefault();
        ConstructorDeclarationSyntax newCtor;
        if (ctor != null)
        {
            var newParams = ctor.ParameterList.Parameters.Count == 0 ? SyntaxFactory.ParameterList(SyntaxFactory.SeparatedList([newParam])) : ctor.ParameterList.AddParameters(newParam);
            BlockSyntax body;
            if (ctor.Body != null)
            {
                body = ctor.Body.AddStatements(assignmentStatement);
            }
            else
            {
                // expression body -> convert to block
                var exprStatement = SyntaxFactory.ExpressionStatement(ctor.ExpressionBody!.Expression);
                body = SyntaxFactory.Block(exprStatement, assignmentStatement);
            }

            newCtor = ctor.WithParameterList(newParams).WithBody(body).WithExpressionBody(null).WithSemicolonToken(default);
        }
        else
        {
            var paramList = SyntaxFactory.ParameterList(SyntaxFactory.SeparatedList([newParam]));
            var body = SyntaxFactory.Block(assignmentStatement);
            newCtor = SyntaxFactory.ConstructorDeclaration(className).WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword).WithTrailingTrivia(SyntaxFactory.Space))).WithParameterList(paramList).WithBody(body);
            //.WithAddedByComment("AddConstructorParameter");
        }

        var newMembers = new List<MemberDeclarationSyntax>
        {
            fieldDecl
        };
        foreach (var m in classDecl.Members)
        {
            if (ctor != null && m == ctor)
            {
                newMembers.Add(newCtor);
            }
            else
            {
                newMembers.Add(m);
            }
        }

        if (ctor == null)
        {
            newMembers.Add(newCtor);
        }

        var newClassNode = classDecl.WithMembers(SyntaxFactory.List(newMembers));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, classDecl, newClassNode, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken),
            Message = $"// paramName='{paramName}', fieldName='{derivedFieldName}'"
        };
    }

    /// <summary>
    /// <see cref="AddConstructorParameterAsync"/> plus the new argument at every call site of the target constructor
    /// (object creation, target-typed new, <c>: this(...)</c>, <c>: base(...)</c>, and - for a parameterless target - the
    /// implicit <c>base()</c> of derived constructors), as ONE multi-file change set. Per site the argument comes from
    /// <paramref name="callSiteFixups"/> (exact "FilePath:Line" beats "FilePath:*" beats "*"); a site with no entry is left
    /// alone when <paramref name="defaultValue"/>/<paramref name="nullDefault"/> covers it, else it is thrown as
    /// <see cref="UnresolvedCallSitesException"/> and nothing is edited. An exact key that names no
    /// real call site is rejected up front. The class is targeted exactly as <see cref="AddConstructorParameterAsync"/>
    /// targets it (its first declared constructor, or a synthesized one).
    /// </summary>
    public async Task<AddConstructorParameterCascadeResult> AddConstructorParameterWithCallSitesAsync(FilePathWrapper filePath, string className, string paramName, string paramType, Dictionary<string, string> callSiteFixups, string? fieldName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? defaultValue = null, bool nullDefault = false, CancellationToken cancellationToken = default)
    {
        if (nullDefault && defaultValue != null)
        {
            throw new ToolInvalidArgumentException("nullDefault and defaultValue are mutually exclusive - pass only one.");
        }

        var fixupMap = CallSiteFixupMap.Parse(callSiteFixups, _workspaceManager.GetSolutionRoot());

        var badValues = callSiteFixups
            .Select(kv => (Key: kv.Key, Value: (kv.Value ?? string.Empty).Trim()))
            .Where(kv => kv.Value == CallSiteFixupMap.NewKeyword || SyntaxFactory.ParseExpression(kv.Value).ContainsDiagnostics)
            .Select(kv => $"\"{kv.Key}\" -> \"{kv.Value}\"")
            .ToList();
        if (badValues.Count > 0)
        {
            throw new ToolInvalidArgumentException($"{badValues.Count} callSiteFixups value(s) are not a valid C# argument expression: {string.Join(", ", badValues.Take(5))}. Each value is the expression passed for '{paramName}' at that call site, e.g. \"config\" or \"new SentinelConfiguration()\". No changes were made.");
        }

        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (root == null || sourceText == null || semanticModel == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var classDecl = ResolveAddConstructorTargetClass(root, sourceText, filePath, className, contextSnippet, lineBefore, lineAfter, cancellationToken);

        var targetCtorDecl = classDecl.Members.OfType<ConstructorDeclarationSyntax>().FirstOrDefault();
        if (targetCtorDecl != null && targetCtorDecl.Modifiers.Any(SyntaxKind.StaticKeyword))
        {
            throw new ToolTargetIneligibleException($"the first constructor of '{className}' is static, so call sites cannot be located.");
        }

        var classSymbol = semanticModel.GetDeclaredSymbol(classDecl, cancellationToken) as INamedTypeSymbol;
        var targetCtor = targetCtorDecl != null
            ? semanticModel.GetDeclaredSymbol(targetCtorDecl, cancellationToken) as IMethodSymbol
            : classSymbol?.InstanceConstructors.FirstOrDefault(c => c.IsImplicitlyDeclared && c.Parameters.Length == 0);
        if (targetCtor == null)
        {
            throw new ToolTargetIneligibleException($"could not resolve the constructor symbol of '{className}' to locate its call sites.");
        }

        var sites = await ConstructorCallSiteFinder.FindAsync(solution, targetCtor, cancellationToken);

        var unmatchedKeys = fixupMap.ExactKeysMatchingNoSite(sites.Select(s => CallSiteFixupMap.SiteKey(s.FilePath, s.Line)).ToHashSet(StringComparer.OrdinalIgnoreCase));
        if (unmatchedKeys.Count > 0)
        {
            const int maxShown = 20;
            var realKeys = sites.Select(s => $"{s.FilePath}:{s.Line}").Distinct().ToList();
            throw new ToolInvalidArgumentException($"{unmatchedKeys.Count} callSiteFixups key(s) match no call site of '{className}' constructor: {string.Join(", ", unmatchedKeys.Take(maxShown))}. "
                + (realKeys.Count == 0
                    ? "No call sites were found. "
                    : $"The call sites found are: {string.Join(", ", realKeys.Take(maxShown))}{(realKeys.Count > maxShown ? $" (+{realKeys.Count - maxShown} more)" : string.Empty)}. ")
                + "No changes were made.");
        }

        var hasDefault = nullDefault || defaultValue != null;
        var edits = new List<(ConstructorCallSite Site, string Expression)>();
        var unresolved = new List<UnresolvedConstructorCallSite>();
        var leftToDefault = 0;
        foreach (var site in sites)
        {
            var match = site.IsEditable ? fixupMap.Match(site.FilePath, site.Line) : null;
            if (match is { } fixup)
            {
                edits.Add((site, fixup.Value));
            }
            else if (hasDefault)
            {
                leftToDefault++;
            }
            else
            {
                unresolved.Add(new UnresolvedConstructorCallSite(site.FilePath, site.Line, site.CallText, site.UnfixableReason));
            }
        }

        if (unresolved.Count > 0)
        {
            throw new UnresolvedCallSitesException($"{unresolved.Count} call site(s) of the '{className}' constructor have no callSiteFixups entry and no defaultValue/nullDefault, so nothing was changed. Retry with callSiteFixups keyed \"FilePath:Line\" (the full path shown below) holding the argument expression for '{paramName}' at each site, or \"FilePath:*\" / \"*\" to apply one expression to every unresolved site in a file / everywhere, or pass defaultValue/nullDefault to leave these sites on the default.", unresolved);
        }

        var eol = await _workspaceManager.ResolveEolAsync(document, cancellationToken);
        var editedDocuments = await ConstructorCallSiteFinder.ApplyAsync(edits, paramName, eol, cancellationToken);

        // The class's own file may itself hold call sites (a this(...) initializer, or a new X() in another type
        // declared there): run the class edit on the already-rewritten document so both land in one text.
        var classDocument = editedDocuments.TryGetValue(document.Id, out var rewrittenClassDocument) ? rewrittenClassDocument : document;
        var classEdit = await AddConstructorParameterToDocumentAsync(classDocument, filePath, className, paramName, paramType, fieldName, contextSnippet, lineBefore, lineAfter, defaultValue, nullDefault, cancellationToken);
        var changes = new DocumentChangeSet { [filePath] = classEdit.UpdatedText };
        foreach (var (documentId, editedDocument) in editedDocuments)
        {
            if (documentId == document.Id || editedDocument.FilePath == null)
            {
                continue;
            }

            // ConstructorCallSiteFinder.ApplyAsync already put the changed lines in the document's line ending and left the
            // terminators of unchanged lines alone, so the text is used as it is (no whole-file NormalizeEol).
            changes[(FilePathWrapper)editedDocument.FilePath] = (await editedDocument.GetTextAsync(cancellationToken)).ToString();
        }

        return new AddConstructorParameterCascadeResult(classEdit, changes, edits.Count, leftToDefault);
    }

    /// <summary>
    /// Removes a DI constructor parameter and its assignment statement. The backing field is only
    /// deleted when a solution-wide reference check (SymbolFinder.FindReferencesAsync) confirms
    /// nothing outside the removed assignment reads or writes it -> otherwise the field is left in
    /// place so removal never silently breaks code that still depends on it.
    /// </summary>
    public async Task<DocumentEditResult> RemoveConstructorParameterAsync(FilePathWrapper filePath, string className, string paramName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: syntax root not found.");
        }

        BaseTypeDeclarationSyntax? classNode;
        var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, className, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        classNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;

        if (classNode == null || classNode is not ClassDeclarationSyntax classDecl)
        {
            throw MemberRefactoringNotFound.Class(className, root, filePath.ToString());
        }

        // Overloads may each declare the parameter: never take the first one silently.
        var ctorMatches = classDecl.Members.OfType<ConstructorDeclarationSyntax>()
            .Where(c => c.Body != null && c.ParameterList.Parameters.Any(p => p.Identifier.Text == paramName))
            .ToList();
        ConstructorDeclarationSyntax? ctor = ctorMatches.Count == 1 ? ctorMatches[0] : null;
        if (ctorMatches.Count > 1)
        {
            if (string.IsNullOrWhiteSpace(contextSnippet) && string.IsNullOrWhiteSpace(lineBefore) && string.IsNullOrWhiteSpace(lineAfter))
            {
                ctor = NameTargetLookup.RequireSingle(ctorMatches, "Constructor with parameter", paramName,
                    retryCall: firstLine => ToolCallHint.Call("ParameterEdit", ("operation", "constructor"), ("filePath", filePath.ToString()), ("action", "remove"), ("className", className), ("paramName", paramName), ("contextSnippet", firstLine)));
            }
            else
            {
                var snippetMatch = RoslynSentinel.Engines.Core.SnippetMatching.SnippetLookup.ResolveOrThrow(sourceText, contextSnippet ?? string.Empty, lineBefore, lineAfter);
                var containing = ctorMatches.Where(c => c.FullSpan.Contains(snippetMatch.Start)).ToList();
                if (containing.Count == 0)
                {
                    throw MemberRefactoringNotFound.SnippetOutsideConstructors(paramName, className, MemberRefactoringNotFound.StartLines(sourceText, ctorMatches), filePath.ToString());
                }

                ctor = NameTargetLookup.RequireSingle(containing, "Constructor with parameter", paramName);
            }
        }

        if (ctor == null || ctor.Body == null)
        {
            throw MemberRefactoringNotFound.ConstructorParameter(paramName, className, classDecl, filePath.ToString());
        }

        var targetParam = ctor.ParameterList.Parameters.First(p => p.Identifier.Text == paramName);

        // Locate the `<field> = <paramName>;` assignment this parameter feeds, so we know which
        // field is the removal candidate and which statement to drop alongside the parameter.
        var assignment = ctor.Body.Statements.OfType<ExpressionStatementSyntax>().FirstOrDefault(s => s.Expression is AssignmentExpressionSyntax { Right: IdentifierNameSyntax rhs } assign && rhs.Identifier.Text == paramName && (assign.Left is IdentifierNameSyntax || (assign.Left is MemberAccessExpressionSyntax ma && ma.Expression is ThisExpressionSyntax)));
        string? candidateFieldName = assignment != null && assignment.Expression is AssignmentExpressionSyntax a ? a.Left switch
        {
            IdentifierNameSyntax id => id.Identifier.Text,
            MemberAccessExpressionSyntax { Name: IdentifierNameSyntax memberId } => memberId.Identifier.Text,
            _ => null
        } : null;
        var newParams = ctor.ParameterList.WithParameters(SyntaxFactory.SeparatedList(ctor.ParameterList.Parameters.Where(p => p != targetParam)));
        var newStatements = assignment != null ? ctor.Body.Statements.Where(s => s != assignment).ToList() : ctor.Body.Statements.ToList();
        var newCtor = ctor.WithParameterList(newParams).WithBody(ctor.Body.WithStatements(SyntaxFactory.List(newStatements)));
        var fieldDecl = candidateFieldName != null ? classDecl.Members.OfType<FieldDeclarationSyntax>().FirstOrDefault(f => f.Declaration.Variables.Any(v => v.Identifier.Text == candidateFieldName)) : null;
        var newMembers = classDecl.Members.Select(m => m == ctor ? (MemberDeclarationSyntax)newCtor : m).ToList();
        if (fieldDecl != null)
        {
            var semanticModel = await document.Project.GetCompilationAsync(cancellationToken) is { } compilation ? compilation.GetSemanticModel(root.SyntaxTree) : null;
            var fieldSymbol = semanticModel?.GetDeclaredSymbol(fieldDecl.Declaration.Variables.First(), cancellationToken);
            var fieldStillUsedElsewhere = false;
            if (fieldSymbol != null)
            {
                var references = await SymbolFinder.FindReferencesAsync(fieldSymbol, solution, cancellationToken);
                foreach (var reference in references)
                {
                    foreach (var location in reference.Locations)
                    {
                        if (location.IsImplicit)
                        {
                            continue;
                        }

                        // The assignment statement we're removing is itself a reference to the field ->
                        // don't let it count against "still used elsewhere".
                        if (assignment != null && string.Equals(location.Document.FilePath, filePath, PathComparison.Comparison) && assignment.Span.Contains(location.Location.SourceSpan))
                        {
                            continue;
                        }

                        fieldStillUsedElsewhere = true;
                        break;
                    }

                    if (fieldStillUsedElsewhere)
                    {
                        break;
                    }
                }
            }
            else
            {
                // No semantic model / symbol available -> can't prove the field is unused, so err
                // conservative and leave it in place rather than risk deleting something still live.
                fieldStillUsedElsewhere = true;
            }

            if (!fieldStillUsedElsewhere)
            {
                newMembers = newMembers.Where(m => m != fieldDecl).ToList();
            }
        }

        var newClassNode = classDecl.WithMembers(SyntaxFactory.List(newMembers));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, classDecl, newClassNode, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken),
            Message = fieldDecl != null ? $"// paramName='{paramName}', fieldName='{candidateFieldName}', fieldRemoved='{newMembers.All(m => m != fieldDecl)}'" : $"// paramName='{paramName}'"
        };
    }

    // TODO replace the tuple with a named record (signature carried over from MemberRefactoringEngine)
    /// <summary>
    /// Lists a class's primary constructor parameters alongside their best-guess backing field,
    /// inferred from a `<field> = <paramName>;` (or `this.<field> = <paramName>;`) assignment
    /// statement in the constructor body -> the same convention AddConstructorParameterAsync writes.
    /// </summary>
    public async Task<(EditOutcome Outcome, string? Message, List<ConstructorParameterInfo> Parameters)> GetConstructorParametersAsync(FilePathWrapper filePath, string className, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException($"Syntax root or source text is unavailable for '{filePath}'; the file did not parse.");
        }

        BaseTypeDeclarationSyntax? classNode;
        var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, className, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        classNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;

        if (classNode == null || classNode is not ClassDeclarationSyntax classDecl)
        {
            // The factory carries the candidates or the outline option; the search scope (declaration kinds and the snippet filter) is appended as a fact.
            var classMiss = MemberRefactoringNotFound.Class(className, root, filePath.ToString());
            throw new ToolNotFoundException(classMiss.Message + " Searched class, interface, struct, record and enum declarations matching this name and the contextSnippet/lineBefore/lineAfter filter.", MissingTargetKinds.Class, className);
        }

        // TODO tuple outcome slot is always Modified; return only the list
        var ctor = classDecl.Members.OfType<ConstructorDeclarationSyntax>().FirstOrDefault();
        if (ctor == null)
        {
            return (EditOutcome.Modified, null, []);
        }

        var assignments = ctor.Body?.Statements.OfType<ExpressionStatementSyntax>().Select(s => s.Expression as AssignmentExpressionSyntax).Where(a => a != null && a!.Right is IdentifierNameSyntax).ToList() ?? [];
        var result = new List<ConstructorParameterInfo>();
        foreach (var param in ctor.ParameterList.Parameters)
        {
            var paramName = param.Identifier.Text;
            var match = assignments.FirstOrDefault(a => ((IdentifierNameSyntax)a!.Right).Identifier.Text == paramName);
            string? fieldName = match?.Left switch
            {
                IdentifierNameSyntax id => id.Identifier.Text,
                MemberAccessExpressionSyntax { Name: IdentifierNameSyntax memberId } => memberId.Identifier.Text,
                _ => null
            };
            result.Add(new ConstructorParameterInfo(paramName, param.Type?.ToString() ?? "", fieldName));
        }

        return (EditOutcome.Modified, null, result);
    }

    // TODO replace the tuple with a named record (signature carried over from MemberRefactoringEngine)
    /// <summary>
    /// Lists a method's parameters. methodName is resolved via SyntaxTargetResolver.ResolveCandidates, so
    /// contextSnippet/lineBefore/lineAfter disambiguate overloads the same way every other
    /// member-targeting tool does.
    /// </summary>
    public async Task<(EditOutcome Outcome, string? Message, List<MethodParameterInfo> Parameters)> GetMethodParametersAsync(FilePathWrapper filePath, string methodName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException($"Syntax root or source text is unavailable for '{filePath}'; the file did not parse.");
        }

        MemberDeclarationSyntax? memberNode;
        var memberCandidates = SyntaxTargetResolver.PreferNonInterfaceMember(SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken)
            .Where(c => c.Kind == CandidateKind.Method).ToList());
        memberNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as MemberDeclarationSyntax;

        if (memberNode is not MethodDeclarationSyntax methodDecl)
        {
            var methodMiss = MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
            throw new ToolNotFoundException($"{methodMiss.Message} Searched: method declarations matching this name and the contextSnippet/lineBefore/lineAfter filter. {ToolCallHint.Call("Search", ("mode", "text"), ("query", methodName))} finds the name as text.", MissingTargetKinds.Method, methodName);
        }
        // TODO tuple outcome slot is always Modified; return only the list

        var result = methodDecl.ParameterList.Parameters.Select(p => new MethodParameterInfo(p.Identifier.Text, p.Type?.ToString() ?? "", p.Default?.Value.ToString())).ToList();
        return (EditOutcome.Modified, null, result);
    }

    /// <summary>
    /// Appends a parameter to a method's parameter list. The new parameter always goes last ->
    /// this keeps every existing positional call site valid without rewriting it, so unlike
    /// RemoveMethodParameterAsync there is no call-site safety analysis to do: an added parameter
    /// with no default is required at every call site (an intentional break the caller opted
    /// into, same as ConstructorParameter's add), while an added parameter with a default is
    /// backward-compatible with zero call-site changes.
    ///
    /// nullDefault bypasses defaultValue entirely and forces the default straight to a null
    /// literal -> see anthropics/claude-code#81911: some MCP clients serialize the literal string
    /// "null" as an actual JSON null before it ever reaches this method, so defaultValue:"null"
    /// can silently arrive here as a C# null (the same as "no default"), producing a required
    /// parameter instead of one defaulted to null. nullDefault:true sidesteps that entirely since
    /// it never depends on a string surviving the trip.
    /// </summary>
    public async Task<DocumentEditResult> AddMethodParameterAsync(FilePathWrapper filePath, string methodName, string paramName, string paramType, string? defaultValue = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default, bool nullDefault = false)
    {
        if (nullDefault && defaultValue != null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: nullDefault and defaultValue are mutually exclusive - pass only one.");
        }

        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: syntax root not found.");
        }

        MemberDeclarationSyntax? memberNode;
        var memberCandidates = SyntaxTargetResolver.PreferNonInterfaceMember(SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken)
            .Where(c => c.Kind == CandidateKind.Method).ToList());
        memberNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as MemberDeclarationSyntax;

        if (memberNode is not MethodDeclarationSyntax methodDecl)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
        }

        if (methodDecl.ParameterList.Parameters.Any(p => p.Identifier.Text == paramName))
        {
            throw new ToolTargetIneligibleException($"Cannot edit: '{methodName}' already has a parameter named '{paramName}'. Choose a different paramName, or call {ToolCallHint.Call("GetMethodSource", ("filePath", filePath.ToString()), ("methodName", methodName))} to see its current parameters.");
        }

        var newParam = SyntaxFactory.Parameter(SyntaxFactory.Identifier(paramName)).WithType(SyntaxFactory.ParseTypeName(paramType).WithTrailingTrivia(SyntaxFactory.Space));
        if (nullDefault)
        {
            newParam = newParam.WithDefault(SyntaxFactory.EqualsValueClause(SyntaxFactory.LiteralExpression(SyntaxKind.NullLiteralExpression)));
        }
        else if (defaultValue != null)
        {
            newParam = newParam.WithDefault(SyntaxFactory.EqualsValueClause(SyntaxFactory.ParseExpression(defaultValue)));
        }

        var newParams = methodDecl.ParameterList.Parameters.Count == 0 ? SyntaxFactory.ParameterList(SyntaxFactory.SeparatedList([newParam])) : methodDecl.ParameterList.AddParameters(newParam);
        var newMethodDecl = methodDecl.WithParameterList(newParams);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, methodDecl, newMethodDecl, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken),
            Message = $"// paramName='{paramName}'"
        };
    }

    /// <summary>
    /// Removes a method's last parameter and drops the matching trailing argument from every
    /// simple-positional call site so ValidateAndApplyAsync compiles the real post-removal state
    /// (a declaration-only edit would let a still-passing caller slip past validation, since
    /// validation only recompiles files present in the changeset). Restricted to the last
    /// parameter deliberately: removing any other position would require reordering every
    /// remaining positional argument at every call site, which reintroduces the same
    /// named-argument/params-expansion ambiguity ChangeSignatureAsync already has to skip around ->
    /// here a skip can't be tolerated (see above), so those cases are refused outright instead of
    /// silently left broken.
    /// </summary>
    public async Task<DocumentEditResult> RemoveMethodParameterAsync(FilePathWrapper filePath, string methodName, string paramName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var sourceText = await document.GetTextAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (root == null || sourceText == null || semanticModel == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: syntax root or semantic model not found.");
        }

        MemberDeclarationSyntax? memberNode;
        var memberCandidates = SyntaxTargetResolver.PreferNonInterfaceMember(SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken)
            .Where(c => c.Kind == CandidateKind.Method).ToList());
        memberNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as MemberDeclarationSyntax;

        if (memberNode is not MethodDeclarationSyntax methodDecl)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
        }

        var parameters = methodDecl.ParameterList.Parameters;
        if (parameters.Count == 0)
        {
            throw new ToolNotFoundException($"Cannot edit: '{methodName}' has no parameters.", MissingTargetKinds.Parameter, paramName);
        }

        var lastParam = parameters[^1];
        if (lastParam.Identifier.Text != paramName)
        {
            throw new ToolTargetIneligibleException($"Cannot remove '{paramName}': MethodSignature(remove) only supports the last parameter (currently '{lastParam.Identifier.Text}') - removing an earlier parameter would require reordering every call site's remaining positional arguments, which cannot always be done safely."); // hint-ok: prose naming the MethodSignature(remove) capability, not a call to make
        }

        var targetParamCount = parameters.Count;

        // Single pass: every edit in a file (the declaration and all call sites) is collected from ONE root per file
        // path and applied with one ReplaceNodes, so no edit can shift the span of another (the old code re-parsed the
        // half-edited text and looked call sites up by their ORIGINAL span, which missed after the first edit).
        // The declaration's file is keyed by the document's own FilePath (not the caller-supplied filePath, which may be
        // a bare file name) so call sites in the same file land on the same entry.
        FilePathWrapper declPath = document.FilePath ?? filePath;
        var rootByPath = new Dictionary<FilePathWrapper, SyntaxNode> { [declPath] = root };
        var documentByPath = new Dictionary<FilePathWrapper, Document> { [declPath] = document };
        var editNodesByPath = new Dictionary<FilePathWrapper, List<SyntaxNode>> { [declPath] = [methodDecl] };

        var symbol = semanticModel.GetDeclaredSymbol(methodDecl, cancellationToken) as IMethodSymbol;
        if (symbol != null)
        {
            var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
            foreach (var reference in references)
            {
                foreach (var location in reference.Locations)
                {
                    if (location.IsImplicit || location.Document?.FilePath == null)
                    {
                        continue;
                    }

                    var refDoc = location.Document;
                    FilePathWrapper refPath = refDoc.FilePath!;
                    if (!rootByPath.TryGetValue(refPath, out var refRoot))
                    {
                        var loaded = await refDoc.GetSyntaxRootAsync(cancellationToken);
                        if (loaded == null)
                        {
                            continue;
                        }

                        refRoot = loaded;
                        rootByPath[refPath] = refRoot;
                        documentByPath[refPath] = refDoc;
                        editNodesByPath[refPath] = [];
                    }

                    var span = location.Location.SourceSpan;
                    var refLineNumber = refRoot.SyntaxTree.GetLineSpan(span, cancellationToken: cancellationToken).StartLinePosition.Line + 1;
                    var token = refRoot.FindToken(span.Start);
                    // The reference must lie inside the invocation's callee expression; otherwise `Wrap(Compute)` (a method
                    // group argument) would match the enclosing Wrap(...) call and silently drop ITS last argument.
                    var invocation = token.Parent?.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault(i => i.Expression.Span.Contains(span));
                    if (invocation == null)
                    {
                        throw new ToolTargetIneligibleException($"Cannot remove '{paramName}': call site at {refDoc.FilePath}:{refLineNumber} is not a simple invocation expression (e.g. method group or delegate conversion) - cannot safely update it.");
                    }

                    var args = invocation.ArgumentList.Arguments;
                    if (args.Any(a => a.NameColon != null))
                    {
                        throw new ToolTargetIneligibleException($"Cannot remove '{paramName}': call site at {refDoc.FilePath}:{refLineNumber} uses named arguments - cannot safely update it.");
                    }

                    if (args.Count != targetParamCount)
                    {
                        // Caller already omits this parameter (relying on its default) or the
                        // invocation doesn't reach it (e.g. params expansion) -> either way there's
                        // no trailing argument here that corresponds to the removed parameter, so
                        // this call site needs no edit and stays valid as-is.
                        continue;
                    }

                    if (!editNodesByPath[refPath].Contains(invocation))
                    {
                        editNodesByPath[refPath].Add(invocation);
                    }
                }
            }
        }

        var result = new DocumentChangeSet();
        foreach (var (path, nodes) in editNodesByPath)
        {
            var fileDocument = documentByPath[path];
            var newRoot = rootByPath[path].ReplaceNodes(nodes, (original, rewritten) => (rewritten switch
            {
                MethodDeclarationSyntax m => (SyntaxNode)m.WithParameterList(m.ParameterList.WithParameters(SyntaxFactory.SeparatedList(m.ParameterList.Parameters.Take(targetParamCount - 1))).WithAdditionalAnnotations(Formatter.Annotation)),
                InvocationExpressionSyntax i => i.WithArgumentList(i.ArgumentList.WithArguments(SyntaxFactory.SeparatedList(i.ArgumentList.Arguments.Take(targetParamCount - 1))).WithAdditionalAnnotations(Formatter.Annotation)),
                _ => rewritten
            }));
            // Span-scoped format + line-level EOL restore: untouched lines keep their own terminator, changed lines take the dominant EOL.
            var formatted = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(fileDocument, newRoot, await _workspaceManager.ResolveEolAsync(fileDocument, cancellationToken), cancellationToken);
            var updatedText = (await formatted.GetTextAsync(cancellationToken)).ToString();
            result[path.Equals(declPath) ? filePath : path] = updatedText;
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = result[filePath],
            Changes = result,
            Message = $"// paramName='{paramName}', callSitesUpdated='{result.Count - 1}'"
        };
    }

    public async Task<DocumentEditResult> ChangeAccessibilityAsync(FilePathWrapper filePath, string targetName, AccessibilityLevel accessibility, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new ToolInvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        MemberDeclarationSyntax? target = null;
        var memberCandidates = SyntaxTargetResolver.PreferNonInterfaceMember(SyntaxTargetResolver.ResolveCandidates(root, sourceText, targetName, cancellationToken)
            .Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum or CandidateKind.EnumMember)).ToList());
        target = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as MemberDeclarationSyntax;

        if (target == null)
        {
            throw MemberRefactoringNotFound.Target(targetName, root, filePath.ToString());
        }

        SyntaxKind[] newKinds = accessibility switch
        {
            AccessibilityLevel.@public => [SyntaxKind.PublicKeyword],
            AccessibilityLevel.@private => [SyntaxKind.PrivateKeyword],
            AccessibilityLevel.@internal => [SyntaxKind.InternalKeyword],
            AccessibilityLevel.@protected => [SyntaxKind.ProtectedKeyword],
            AccessibilityLevel.protectedInternal => [SyntaxKind.ProtectedKeyword, SyntaxKind.InternalKeyword],
            AccessibilityLevel.privateProtected => [SyntaxKind.PrivateKeyword, SyntaxKind.ProtectedKeyword],
            _ => throw new ArgumentOutOfRangeException(nameof(accessibility), accessibility, null)
        };
        var accessModifierKinds = new HashSet<SyntaxKind>
        {
            SyntaxKind.PublicKeyword,
            SyntaxKind.PrivateKeyword,
            SyntaxKind.InternalKeyword,
            SyntaxKind.ProtectedKeyword
        };
        var remaining = target.Modifiers.Where(m => !accessModifierKinds.Contains(m.Kind())).ToList();
        var newTokens = newKinds.Select(k => SyntaxFactory.Token(k).WithTrailingTrivia(SyntaxFactory.Space));
        var newModifiers = SyntaxFactory.TokenList(newTokens.Concat(remaining));
        var updatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, target, target.WithModifiers(newModifiers), await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = updatedText
        };
    }

    // TODO a MethodSignature option could replace this (params toggle, no call-site rewrite); no production caller
    public async Task<DocumentEditResult> AddRemoveParamsAsync(FilePathWrapper filePath, string methodName, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var method = RoslynSentinel.Common.NameTargetLookup.RequireSingle(root?.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList() ?? [], "Method", methodName);
        if (method == null)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
        }

        if (!method.ParameterList.Parameters.Any())
        {
            throw new ToolTargetIneligibleException("Method '" + methodName + "' has no parameters, so there is nothing to make a params array.");
        }

        var lastParam = method.ParameterList.Parameters.Last();
        var hasParams = lastParam.Modifiers.Any(m => m.IsKind(SyntaxKind.ParamsKeyword));
        var newModifiers = hasParams ? lastParam.Modifiers.Remove(lastParam.Modifiers.First(m => m.IsKind(SyntaxKind.ParamsKeyword))) : lastParam.Modifiers.Insert(0, SyntaxFactory.Token(SyntaxKind.ParamsKeyword));
        var newParam = lastParam.WithModifiers(newModifiers);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = "// Params keyword toggled.",
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, lastParam, newParam, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    /// <summary>
    /// The method or constructor ChangeSignatureAsync would edit for these arguments (null when none matches), resolved exactly as ChangeSignatureAsync does:
    /// an ambiguous name or an unmatched snippet throws the usual typed error.
    /// </summary>
    internal static async Task<BaseMethodDeclarationSyntax?> FindChangeSignatureTargetAsync(Document document, CompilationUnitSyntax root, FilePathWrapper filePath, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken)
    {
        // BaseMethodDeclarationSyntax covers both ordinary methods and constructors, so a
        // constructor target (matched by its class name, same as GetMethodSource/LocateSymbol
        // already do for ctors) is found here too instead of silently falling through to
        // emptyResult - see blocking_error_changesignature_silent_noop_on_valid_constructor.md.
        var methodMatches = root.DescendantNodes().OfType<BaseMethodDeclarationSyntax>()
            .Where(m => m switch
            {
                MethodDeclarationSyntax method => method.Identifier.Text == methodName,
                ConstructorDeclarationSyntax ctor => ctor.Identifier.Text == methodName,
                _ => false
            })
            .ToList();
        if (string.IsNullOrWhiteSpace(contextSnippet) && string.IsNullOrWhiteSpace(lineBefore) && string.IsNullOrWhiteSpace(lineAfter))
        {
            // No snippet: an ambiguous name stays Ambiguous, and the retry hint names the real narrowing parameter.
            return RoslynSentinel.Common.NameTargetLookup.RequireSingle(methodMatches, "Method", methodName,
                retryCall: firstLine => ToolCallHint.Call("ChangeSignature", ("filePath", filePath.ToString()), ("methodName", methodName), ("contextSnippet", firstLine)));
        }

        // A snippet selects the overload/constructor whose declaration contains it; none or several is the usual snippet error, never a first pick.
        var sourceText = await document.GetTextAsync(cancellationToken);
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Method or CandidateKind.Constructor).ToList();
        return SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (c, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(c, matches, failureMode))?.Node as BaseMethodDeclarationSyntax;
    }

    /// <summary>
    /// How many parameters the method or constructor ChangeSignatureAsync would edit declares today, whether it is a constructor, and each parameter's declared type text and
    /// name in order (null when the target is not found), read from the committed solution. Call it before the change is applied; the tool uses it to say whether a change
    /// removed a parameter and to refuse an entry that asks to retype or rename a kept parameter.
    /// </summary>
    // TODO Q8: tuple result with nested tuple list; replace with a named record
    public async Task<(int ParameterCount, bool IsConstructor, IReadOnlyList<(string Type, string Name)> Parameters)?> GetChangeSignatureTargetShapeAsync(FilePathWrapper filePath, string methodName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        if (await document.GetSyntaxRootAsync(cancellationToken) is not CompilationUnitSyntax root)
        {
            return null;
        }

        var target = await FindChangeSignatureTargetAsync(document, root, filePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken);
        return target is null ? null : (target.ParameterList.Parameters.Count, target is ConstructorDeclarationSyntax, target.ParameterList.Parameters.Select(p => (p.Type?.ToString() ?? string.Empty, p.Identifier.Text)).ToList());
    }

    // TODO fold ChangeSignatureAsync and RemoveMethodParameterAsync overlap (see RemoveMethodParameterAsync doc comment)
    public async Task<ChangeSignatureResult> ChangeSignatureAsync(FilePathWrapper filePath, string methodName, IReadOnlyList<SignatureParameterSpec> parameters, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default, ChangeSignatureOldSignature oldSignature = ChangeSignatureOldSignature.auto)
    {
        // oldSignature auto is resolved to remove or keepAsDeprecatedWrapper (wrapperMode, below) once the call sites are planned and BEFORE anything is
        // written, so a dry run and the real apply (same planning pass) report the same outcome.
        var keepRequested = oldSignature == ChangeSignatureOldSignature.keepAsDeprecatedWrapper;
        var autoRequested = oldSignature == ChangeSignatureOldSignature.auto;
        // Every early exit names its reason: an empty result with no Error reads to the caller as a successful no-op.
        static ChangeSignatureResult Refuse(string error) => new(new DocumentChangeSet(), new List<SkippedCallSite>(), error);

        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (root == null || semanticModel == null)
        {
            return Refuse($"Could not load the syntax tree or semantic model for '{filePath}'. Nothing was changed.");
        }

        var methodDecl = await FindChangeSignatureTargetAsync(document, root, filePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken);

        // No method or constructor declaration of that name: the target may be a type with a primary constructor, whose parameter list sits on the type. It is edited
        // through the same planner as an ordinary constructor (call sites, defaults, the call-binding gate); only the declaration, the removed-parameter scope and the
        // wrapper (a primary constructor cannot carry one) differ, and a record is decided by RecordPolicyRefusal.
        TypeDeclarationSyntax? primaryType = null;
        if (methodDecl == null)
        {
            primaryType = ChangeSignaturePrimaryConstructor.FindTypeWithPrimaryConstructor(root, methodName);
            if (primaryType != null)
            {
                if (ChangeSignaturePrimaryConstructor.RecordPolicyRefusal(primaryType, parameters) is { } recordRefusal)
                {
                    return Refuse(recordRefusal);
                }
            }
            else
            {
                var fileMethodNames = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(methodNode => methodNode.Identifier.Text);
                var fileCtorNames = root.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Select(ctorNode => ctorNode.Identifier.Text);
                return Refuse($"Method or constructor '{methodName}' was not found in '{filePath}' (a constructor is matched by its class name). Nothing was changed. " + DeclarationNotFoundDetail.Build("method or constructor", "methodName", methodName, fileMethodNames.Concat(fileCtorNames), filePath.ToString()));
            }
        }

        // The parameter list being edited: the method's or constructor's own, or the primary constructor's on the type.
        var declaredParameterList = (methodDecl?.ParameterList ?? primaryType!.ParameterList)!;

        // ChangeSignature only edits the single symbol it's invoked on - it never walks to/from
        // the other side of an interface boundary. Refuse early with a clear error naming the
        // interface/implementers instead of a half-applied change surfacing CS0535 later. See
        // blocking_error_changesignature_interface_implementation_no_cascade.md.
        var declaredSymbol = primaryType is null
            ? semanticModel.GetDeclaredSymbol(methodDecl!, cancellationToken) as IMethodSymbol
            : ChangeSignaturePrimaryConstructor.ResolvePrimaryConstructor(semanticModel, primaryType, cancellationToken);
        if (primaryType is not null && declaredSymbol is null)
        {
            // Without the symbol no call site can be found, and editing only the declaration would break them.
            return Refuse($"Could not resolve the primary constructor of '{methodName}' to a symbol, so its construction sites cannot be found. Nothing was changed.");
        }

        if (declaredSymbol != null)
        {
            if (declaredSymbol.ContainingType.TypeKind == TypeKind.Interface)
            {
                var implementations = await SymbolFinder.FindImplementationsAsync(declaredSymbol, solution, null, cancellationToken);
                var implementers = implementations.OfType<IMethodSymbol>()
                    .Select(m => m.ContainingType.ToDisplayString())
                    .Distinct()
                    .ToList();
                if (implementers.Count > 0)
                {
                    return new ChangeSignatureResult(new DocumentChangeSet(), new List<SkippedCallSite>(),
                        $"'{methodName}' is declared on interface '{declaredSymbol.ContainingType.ToDisplayString()}', implemented by: " +
                        $"{string.Join(", ", implementers)}. ChangeSignature refuses this outright - it cannot cascade across the " +
                        "interface/implementer boundary, and calling it again on the interface or on any implementer hits this same " +
                        "refusal. Edit the interface's and every implementer's parameter list together in one ApplyDiff call that lists the " +
                        "interface file and every implementer file, then run one terminal Build to converge.");
                }
            }
            else
            {
                var implementedInterfaceMembers = declaredSymbol.ContainingType.AllInterfaces
                    .SelectMany(i => i.GetMembers().OfType<IMethodSymbol>())
                    .Where(im => SymbolEqualityComparer.Default.Equals(declaredSymbol.ContainingType.FindImplementationForInterfaceMember(im), declaredSymbol)
                              || declaredSymbol.ExplicitInterfaceImplementations.Contains(im, SymbolEqualityComparer.Default))
                    .Select(im => $"{im.ContainingType.ToDisplayString()}.{im.Name}")
                    .Distinct()
                    .ToList();
                if (implementedInterfaceMembers.Count > 0)
                {
                    return new ChangeSignatureResult(new DocumentChangeSet(), new List<SkippedCallSite>(),
                        $"'{methodName}' implements {string.Join(", ", implementedInterfaceMembers)}. ChangeSignature refuses this " +
                        "outright - it cannot cascade across the interface/implementer boundary, and calling it again on the interface " +
                        "or on any implementer hits this same refusal. Edit the interface's and every implementer's parameter list " +
                        "together in one ApplyDiff call that lists the interface file and every implementer file, then run one terminal Build " +
                        "to converge.");
                }
            }
        }

        var originalParams = declaredParameterList.Parameters.ToList();
        if (methodDecl is ConstructorDeclarationSyntax staticConstructor && staticConstructor.Modifiers.Any(SyntaxKind.StaticKeyword))
        {
            return Refuse($"'{methodName}' is a static constructor: it takes no parameters, so there is no signature to change. Nothing was changed. Narrow the target to an instance constructor with contextSnippet.");
        }

        if (originalParams.Count == 0)
        {
            // Thrown, not returned: a deliberate refusal of this target maps to TargetIneligible (nothing has been planned or written yet).
            throw new ToolTargetIneligibleException($"'{methodName}' declares no parameters, and ChangeSignature cannot add a parameter to a parameterless method. Nothing was changed. Edit the declaration and its call sites directly."); // hint-ok: names the tool in prose, not a call to make
        }

        if (parameters.Count == 0)
        {
            throw new ToolTargetIneligibleException("The parameters list is empty, and ChangeSignature does not remove every parameter in one call. Nothing was changed. Edit the declaration and its call sites directly."); // hint-ok: names the tool in prose, not a call to make
        }

        // Validate: every ExistingParameterSpec.OriginalIndex must be in range and referenced at most once.
        var existingIndexes = parameters.OfType<ExistingParameterSpec>().Select(e => e.OriginalIndex).ToList();
        if (existingIndexes.Any(i => i < 0 || i >= originalParams.Count) || existingIndexes.Distinct().Count() != existingIndexes.Count)
        {
            return Refuse($"parameters contains an originalIndex that is out of range or used more than once. '{methodName}' has {originalParams.Count} parameter(s), so valid originalIndex values are 0..{originalParams.Count - 1}, each used at most once. Nothing was changed.");
        }

        // A removed parameter (an existing one absent from the new list) the body still uses would leave CS0103 behind: refuse before anything is planned, in every oldSignature mode.
        // A primary constructor's parameters are in scope in the whole type declaration (members, initializers, base arguments), not just a body.
        var removedParameterUse = primaryType is null
            ? RefuseWhenRemovedParameterIsStillUsed(semanticModel, methodDecl!, originalParams, existingIndexes, methodName, cancellationToken)
            : RefuseWhenRemovedParameterIsStillUsed(semanticModel, new SyntaxNode[] { primaryType }, originalParams, existingIndexes, methodName, cancellationToken);
        if (removedParameterUse is { } removedParameterStillUsed)
        {
            throw new ToolTargetIneligibleException(removedParameterStillUsed);
        }

        // remove and auto hand every call site the new parameter's defaultValue as its fill-in argument, so a new parameter without one is refused up front
        // (keepAsDeprecatedWrapper refuses it in Prepare with the wrapper-specific text).
        if (!keepRequested && parameters.OfType<NewParameterSpec>().FirstOrDefault(s => string.IsNullOrWhiteSpace(s.DefaultValueExpression)) is { } noDefault)
        {
            return Refuse($"New parameter '{noDefault.Name}' has no defaultValue, and every migrated call site receives it as its fill-in argument. Nothing was changed. Pass defaultValue for '{noDefault.Name}'.");
        }

        // keepAsDeprecatedWrapper and auto: every wrapper refusal (partial/extern constructor, virtual/override/abstract/interface member, a new parameter without a default
        // value, old and new signature colliding) is decided here, before any call site is planned or anything is written. An explicit keep refuses on it;
        // auto only remembers it (wrapperRefusal): it matters only if some call site cannot be migrated, and then the change is refused like remove.
        var oldSignatureText = string.Empty;
        var newSignatureText = string.Empty;
        string? wrapperRefusal = null;
        if (oldSignature != ChangeSignatureOldSignature.remove && primaryType is not null)
        {
            wrapperRefusal = ChangeSignaturePrimaryConstructor.WrapperRefusal(methodName);
            if (keepRequested)
            {
                return Refuse($"{wrapperRefusal}. Nothing was changed. Retry with {ToolCallHint.Call("ChangeSignature", ("oldSignature", "remove"))}.");
            }
        }
        else if (oldSignature != ChangeSignatureOldSignature.remove)
        {
            var prepared = ChangeSignatureWrapper.Prepare(semanticModel, methodDecl!, declaredSymbol, parameters, originalParams, methodName, autoMode: autoRequested);
            if (prepared.Error is not null)
            {
                if (keepRequested)
                {
                    return Refuse(prepared.Error);
                }

                wrapperRefusal = prepared.Error;
            }
            else
            {
                (oldSignatureText, newSignatureText) = (prepared.OldSignature, prepared.NewSignature);
            }
        }

        // A new parameter's defaultValue that names something (_logger, Instance, DateTime.UtcNow) is copied into every call site as its fill-in argument, so it must bind in that
        // site's scope; a site where it does not is unmigratable for this change (skipped below). One that is not a compile-time constant cannot be a declaration default either.
        var newDefaults = ChangeSignatureWrapper.AnalyzeNewDefaults(semanticModel, declaredParameterList, methodDecl is null ? ChangeSignaturePrimaryConstructor.ScopePosition(primaryType!) : ChangeSignatureWrapper.ScopePosition(methodDecl), parameters);
        var scopeCheckedDefaults = newDefaults.Where(d => d.NeedsScopeCheck).ToList();
        var nonConstantDefaultSlots = newDefaults.Where(d => !d.IsConstant).Select(d => d.Slot).ToHashSet();

        // Single pass: every edit in a file (the declaration's parameter list and all call sites) is planned against
        // ONE original root per file path and applied with one ReplaceNodes, so no edit can shift the span of another
        // (re-locating a call site by span after an earlier edit missed the second site in the same document).
        // The declaration's file is keyed by the document's own FilePath (not the caller-supplied filePath, which may be
        // a bare file name) so call sites in the same file land on the same entry.
        FilePathWrapper declPath = document.FilePath ?? filePath;
        var rootByPath = new Dictionary<FilePathWrapper, SyntaxNode> { [declPath] = root };
        var documentByPath = new Dictionary<FilePathWrapper, Document> { [declPath] = document };
        var callSitePlansByPath = new Dictionary<FilePathWrapper, Dictionary<SyntaxNode, List<(int SrcIndex, ExpressionSyntax? Literal)>>> { [declPath] = new() };
        var skippedCallSites = new List<SkippedCallSite>();
        // Doc-comment crefs with a parameter list that bind to the changed member: the original list and its replacement (the new signature's types), per file.
        var crefListsByPath = new Dictionary<FilePathWrapper, Dictionary<CrefParameterListSyntax, CrefParameterListSyntax>>();
        var migratedCallSites = new List<RewrittenCallSite>();
        // File and line of every call site this change plans to rewrite; with skippedCallSites (the ones it leaves alone) it is the plan the call-binding check holds the result to.
        var plannedCallSiteLines = new List<(string FilePath, int Line)>();

        if (declaredSymbol != null)
        {
            var references = await SymbolFinder.FindReferencesAsync(declaredSymbol, solution, cancellationToken);
            var referenceGroups = new List<List<(Document Document, Microsoft.CodeAnalysis.Text.TextSpan Span)>>();
            foreach (var reference in references)
            {
                referenceGroups.Add(reference.Locations
                    .Where(location => !location.IsImplicit && location.Document?.FilePath != null)
                    .Select(location => (location.Document, location.Location.SourceSpan))
                    .ToList());
            }

            if (declaredSymbol.MethodKind == MethodKind.Constructor)
            {
                // SymbolFinder reports no location for a target-typed `new(...)` call of the constructor, so those calls are found by binding them.
                referenceGroups.Add(await FindTargetTypedConstructorCallsAsync(solution, declaredSymbol, referenceGroups.SelectMany(group => group), cancellationToken));
            }

            foreach (var referenceGroup in referenceGroups)
            {
                foreach (var (refDoc, span) in referenceGroup)
                {
                    var refDocPath = (FilePathWrapper)refDoc.FilePath!;
                    if (!rootByPath.TryGetValue(refDocPath, out var refRoot))
                    {
                        var loadedRoot = await refDoc.GetSyntaxRootAsync(cancellationToken);
                        if (loadedRoot == null)
                        {
                            continue;
                        }

                        refRoot = loadedRoot;
                        rootByPath[refDocPath] = refRoot;
                        documentByPath[refDocPath] = refDoc;
                        callSitePlansByPath[refDocPath] = new();
                    }

                    var refSemanticModel = await refDoc.GetSemanticModelAsync(cancellationToken);
                    if (refSemanticModel == null)
                    {
                        continue;
                    }

                    var refLineNumber = refRoot.SyntaxTree.GetLineSpan(span, cancellationToken: cancellationToken).StartLinePosition.Line + 1;
                    // A reference inside a doc comment is a cref, not a call: FindToken without findInsideTrivia would land on the token the comment is attached to. A cref
                    // with a parameter list is rewritten from the new signature (it would stop binding, CS1574/CS1580); a name-only cref binds by name and stays as written.
                    var crefToken = refRoot.FindToken(span.Start, findInsideTrivia: true);
                    if (crefToken.Parent?.AncestorsAndSelf().OfType<NameMemberCrefSyntax>().FirstOrDefault() is { } crefMember && crefMember.Name.Span.Contains(crefToken.Span))
                    {
                        if (crefMember.Parameters is not { } crefParameters)
                        {
                            continue;
                        }

                        var crefSymbol = refSemanticModel.GetSymbolInfo(crefMember, cancellationToken).Symbol as IMethodSymbol;
                        if (crefSymbol == null || !SymbolEqualityComparer.Default.Equals(crefSymbol.OriginalDefinition, declaredSymbol.OriginalDefinition))
                        {
                            continue;
                        }

                        var newCrefParameters = BuildCrefParameterList(crefParameters, parameters, originalParams, semanticModel, declaredParameterList.SpanStart);
                        if (newCrefParameters == null)
                        {
                            skippedCallSites.Add(new SkippedCallSite(refDocPath, refLineNumber, "A doc-comment cref to the method has a parameter list that cannot be rewritten for the new signature (a parameter type cannot be written as a cref)."));
                            continue;
                        }

                        if (!crefListsByPath.TryGetValue(refDocPath, out var crefLists))
                        {
                            crefLists = new();
                            crefListsByPath[refDocPath] = crefLists;
                        }

                        crefLists[crefParameters] = newCrefParameters;
                        continue;
                    }

                    var token = refRoot.FindToken(span.Start);
                    // A constructor reference has no InvocationExpressionSyntax - its call sites are
                    // `new Foo(...)` (ObjectCreationExpressionSyntax) or `Foo x = new(...)`
                    // (ImplicitObjectCreationExpressionSyntax). BaseObjectCreationExpressionSyntax
                    // covers both; ArgumentList is nullable there (e.g. `new Foo { X = 1 }`), unlike
                    // InvocationExpressionSyntax's non-nullable one.
                    // The nearest call-like ancestor decides: a constructor initializer (`: base(...)` / `: this(...)`) and a primary-constructor base call
                    // (`class D(int x) : B(x)`) are call sites too. The reference must be that call's callee (or its `new` / type), otherwise it is an
                    // argument such as a method group (`Run(Save)`) and the nearest call is some other member's.
                    var nearestCall = FindNearestCall(token);
                    if (nearestCall is InvocationExpressionSyntax possibleNameof && IsNameofInvocation(possibleNameof, refSemanticModel))
                    {
                        // nameof(Save) is a compile-time string, not a call: there is no argument list to migrate and nothing to skip, so the reference is left as written.
                        continue;
                    }

                    SyntaxNode? invocation = nearestCall != null && IsCalleeToken(nearestCall, token) ? nearestCall : null;
                    if (invocation == null)
                    {
                        skippedCallSites.Add(new SkippedCallSite(refDocPath, refLineNumber, "Reference is not a simple invocation or object-creation expression with an argument list (e.g. method group, delegate conversion, or object-initializer-only construction)."));
                        continue;
                    }

                    var boundMethod = refSemanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol as IMethodSymbol;
                    if (boundMethod == null)
                    {
                        skippedCallSites.Add(new SkippedCallSite(refDocPath, refLineNumber, "Could not resolve the bound overload for this call site via the semantic model."));
                        continue;
                    }

                    // Map original parameter ordinal -> the argument syntax actually supplied at this call
                    // site (null if the argument was omitted, relying on the parameter's own default).
                    // The null-forgiving ArgumentList access is safe: the object-creation branch above
                    // only matches nodes whose ArgumentList is non-null.
                    // A reduced extension call (receiver.M(a)) has no argument for the `this` receiver and numbers boundMethod.Parameters without it,
                    // so every bound ordinal is shifted by one to land on the declaration's own parameter index (the receiver is parameter 0).
                    // The receiver stays first and unchanged in a reduced call; any other treatment of it cannot be written in that form, so the site is skipped.
                    var receiverOffset = boundMethod.ReducedFrom != null ? 1 : 0;
                    if (receiverOffset == 1 && !(parameters.Count > 0 && parameters[0] is ExistingParameterSpec { OriginalIndex: 0 }))
                    {
                        skippedCallSites.Add(new SkippedCallSite(refDocPath, refLineNumber, "Call is an extension method called on its receiver, and the change moves or removes the receiver (the 'this' parameter), so the call cannot keep that form."));
                        continue;
                    }

                    var argsByOriginalIndex = new ArgumentSyntax?[originalParams.Count];
                    // Expanded params call: the positional arguments past the last declared parameter all belong to the params parameter
                    // (the first one binds to it by ordinal below). They are carried right after that parameter's slot, in source order.
                    var paramsExtraIndexes = new List<int>();
                    var unbindableArgument = false;
                    var arguments = invocation switch
                    {
                        InvocationExpressionSyntax inv => inv.ArgumentList.Arguments,
                        BaseObjectCreationExpressionSyntax obj => obj.ArgumentList!.Arguments,
                        ConstructorInitializerSyntax init => init.ArgumentList.Arguments,
                        PrimaryConstructorBaseTypeSyntax primaryBase => primaryBase.ArgumentList.Arguments,
                        _ => throw new NotSupportedException($"ChangeSignatureAsync: unhandled call-site expression type {invocation.GetType().Name}.")
                    };
                    for (int i = 0; i < arguments.Count; i++)
                    {
                        var arg = arguments[i];
                        int originalIndex;
                        if (arg.NameColon != null)
                        {
                            var namedParam = boundMethod.Parameters.FirstOrDefault(p => p.Name == arg.NameColon.Name.Identifier.Text);
                            if (namedParam == null || namedParam.Ordinal + receiverOffset >= originalParams.Count)
                            {
                                continue;
                            }
                            originalIndex = namedParam.Ordinal + receiverOffset;
                        }
                        else
                        {
                            // Positional argument: bound parameter ordinal handles params-array expansion too
                            // (each expanded element binds to the same trailing params parameter).
                            if (i >= boundMethod.Parameters.Length)
                            {
                                // More positional arguments than declared parameters: the trailing arguments of an expanded params call.
                                if (boundMethod.Parameters.Length > 0 && boundMethod.Parameters[boundMethod.Parameters.Length - 1].IsParams
                                    && boundMethod.Parameters[boundMethod.Parameters.Length - 1].Ordinal + receiverOffset < originalParams.Count)
                                {
                                    paramsExtraIndexes.Add(i);
                                    continue;
                                }

                                skippedCallSites.Add(new SkippedCallSite(refDocPath, refLineNumber, "Call passes more positional arguments than the bound method declares parameters and is not a plain expanded params call, so its arguments cannot be re-ordered safely."));
                                unbindableArgument = true;
                                break;
                            }
                            var boundParam = boundMethod.Parameters[i];
                            if (boundParam.Ordinal + receiverOffset >= originalParams.Count)
                            {
                                continue;
                            }
                            originalIndex = boundParam.Ordinal + receiverOffset;
                        }
                        argsByOriginalIndex[originalIndex] = arg;
                    }

                    if (unbindableArgument)
                    {
                        continue;
                    }

                    // Extra params arguments need the params parameter's own first argument to follow; without it (a named argument claimed the slot
                    // or the call is malformed) their place in the new list is not known, so the call is left alone instead of guessed at.
                    var paramsOrdinal = originalParams.Count - 1;
                    if (paramsExtraIndexes.Count > 0 && argsByOriginalIndex[paramsOrdinal] == null)
                    {
                        skippedCallSites.Add(new SkippedCallSite(refDocPath, refLineNumber, "Call passes extra positional arguments to a params parameter whose own argument could not be identified, so its arguments cannot be re-ordered safely."));
                        continue;
                    }

                    var unboundDefault = scopeCheckedDefaults
                        .Select(d => (Default: d, Problem: ChangeSignatureWrapper.DefaultBindingProblem(refSemanticModel, invocation.SpanStart, d.Expression, d.ParameterType, ChangeSignatureWrapper.IsInstanceContext(invocation))))
                        .FirstOrDefault(check => check.Problem is not null);
                    if (unboundDefault.Problem is not null)
                    {
                        skippedCallSites.Add(new SkippedCallSite(refDocPath, refLineNumber, $"defaultValue '{unboundDefault.Default.Text}' of new parameter '{unboundDefault.Default.Name}' does not bind in this scope: {unboundDefault.Problem}."));
                        continue;
                    }

                    // Build the new argument list in new-parameter order. A kept parameter whose argument
                    // was omitted at this call site only stays omitted if every slot after it is also
                    // omitted-or-newly-added-with-default (i.e. it's still a valid trailing-optional gap);
                    // otherwise its original default value expression is materialized explicitly so the
                    // call keeps compiling positionally.
                    var slotHasExplicitArg = new bool[parameters.Count];
                    var slotArgExpr = new ArgumentSyntax?[parameters.Count];
                    // A reduced extension call has no argument slot for the receiver (checked above to stay parameter 0).
                    for (int slot = receiverOffset; slot < parameters.Count; slot++)
                    {
                        if (parameters[slot] is ExistingParameterSpec existing)
                        {
                            var boundArg = argsByOriginalIndex[existing.OriginalIndex];
                            if (boundArg != null)
                            {
                                slotHasExplicitArg[slot] = true;
                                slotArgExpr[slot] = SyntaxFactory.Argument(boundArg.Expression);
                            }
                        }
                        else if (parameters[slot] is NewParameterSpec added)
                        {
                            // Always fill in the literal default value at existing call sites when a
                            // parameter is added (decided: no per-call flag).
                            // (A defaultValue that names something was checked to bind at this site above.)
                            slotHasExplicitArg[slot] = true;
                            slotArgExpr[slot] = SyntaxFactory.Argument(SyntaxFactory.ParseExpression(added.DefaultValueExpression));
                        }
                    }

                    // Walk from the end: once we've seen an explicit arg, every earlier omitted slot must
                    // also be materialized (can't leave a positional gap before a later real argument).
                    bool sawExplicitFromEnd = false;
                    bool unresolvableGap = false;
                    for (int slot = parameters.Count - 1; slot >= receiverOffset; slot--)
                    {
                        if (slotHasExplicitArg[slot])
                        {
                            sawExplicitFromEnd = true;
                            continue;
                        }
                        if (!sawExplicitFromEnd)
                        {
                            continue; // trailing omitted slot: still fine to omit
                        }
                        if (parameters[slot] is ExistingParameterSpec existing)
                        {
                            var originalDefault = originalParams[existing.OriginalIndex].Default?.Value;
                            if (originalDefault == null)
                            {
                                skippedCallSites.Add(new SkippedCallSite(refDocPath, refLineNumber, "Call site omits a required argument for a parameter that must be materialized in its new position, and the original parameter has no default value to fall back on."));
                                unresolvableGap = true;
                                break;
                            }
                            slotArgExpr[slot] = SyntaxFactory.Argument(originalDefault);
                        }
                    }
                    if (unresolvableGap)
                    {
                        continue;
                    }

                    // Record the new argument list as a plan over the ORIGINAL node: each slot either carries over the
                    // argument at a given index of the (possibly already-rewritten) current argument list, or inserts a
                    // literal expression. Resolving carried arguments from the rewritten node at apply time keeps edits to
                    // call sites nested inside an argument (e.g. Process(Process(...), ...)).
                    var slotPlan = new List<(int SrcIndex, ExpressionSyntax? Literal)>();
                    for (int slot = receiverOffset; slot < parameters.Count; slot++)
                    {
                        var slotArg = slotArgExpr[slot];
                        if (slotArg == null)
                        {
                            continue;
                        }

                        if (parameters[slot] is ExistingParameterSpec boundSpec && argsByOriginalIndex[boundSpec.OriginalIndex] is { } boundSrc)
                        {
                            slotPlan.Add((arguments.IndexOf(boundSrc), null));
                            if (boundSpec.OriginalIndex == paramsOrdinal)
                            {
                                // The rest of an expanded params call follows its slot; when the params parameter is removed this branch is never
                                // reached, so all of its arguments go with it.
                                slotPlan.AddRange(paramsExtraIndexes.Select(index => (index, (ExpressionSyntax?)null)));
                            }
                        }
                        else
                        {
                            slotPlan.Add((-1, slotArg.Expression));
                        }
                    }

                    if (callSitePlansByPath[refDocPath].TryAdd(invocation, slotPlan))
                    {
                        plannedCallSiteLines.Add((refDocPath.ToString(), refLineNumber));
                        if (oldSignature != ChangeSignatureOldSignature.remove)
                        {
                            migratedCallSites.Add(ChangeSignatureWrapper.DescribeMigratedCall(refDocPath, refLineNumber, invocation, arguments, slotPlan));
                        }
                    }
                }
            }
        }

        // Refuse if any call sites could not be rewritten: report them and do not apply a partial
        // change that would leave the code not compiling. The caller must fix or remove the skipped
        // call sites first, or split the change into smaller steps. Wrapper mode keeps them on the deprecated wrapper instead.
        // The old-signature decision, made here from the planned call sites and before any write (so a dry run decides identically): keepAsDeprecatedWrapper always
        // keeps the wrapper; auto keeps it only when some call site cannot be migrated AND a wrapper is possible; otherwise the old signature is removed.
        var wrapperMode = keepRequested || (autoRequested && skippedCallSites.Count > 0 && wrapperRefusal is null);
        if (skippedCallSites.Count > 0 && !wrapperMode)
        {
            var lines = new List<string> { $"Nothing was changed. Could not rewrite {skippedCallSites.Count} call site(s)" };
            var count = 0;
            foreach (var site in skippedCallSites)
            {
                if (count >= 5)
                {
                    break;
                }
                var fileName = Path.GetFileName(site.FilePath);
                lines.Add($"{fileName}:{site.LineNumber} ({site.Reason})");
                count++;
            }
            if (skippedCallSites.Count > 5)
            {
                lines.Add($"... and {skippedCallSites.Count - 5} more.");
            }
            if (wrapperRefusal is not null)
            {
                lines.Add("oldSignature auto cannot keep the old signature for them because " + wrapperRefusal);
            }

            lines.Add("Fix or remove those call sites first, or split the change.");
            var errorMessage = string.Join("; ", lines);
            return new ChangeSignatureResult(new DocumentChangeSet(), skippedCallSites, errorMessage);
        }

        // The declaration side. A kept wrapper declares every new parameter REQUIRED (defaultValue only fills call sites and the wrapper body): an optional one
        // would make the new signature compete with the wrapper for old-shaped calls. Without a wrapper a new parameter stays optional unless a later parameter has
        // no default (an optional parameter before a required one is CS1737, and every call site receives the value anyway). Existing defaults in front of a
        // required parameter are dropped on the new member in wrapper mode (migrated call sites pass them explicitly; the wrapper keeps the old list and its defaults).
        var newParameterSyntaxes = new ParameterSyntax[parameters.Count];
        var laterParameterRequired = false;
        for (var slot = parameters.Count - 1; slot >= 0; slot--)
        {
            if (parameters[slot] is ExistingParameterSpec keptSpec)
            {
                var kept = originalParams[keptSpec.OriginalIndex].WithoutTrivia();
                if (kept.Default == null)
                {
                    laterParameterRequired |= !kept.Modifiers.Any(SyntaxKind.ParamsKeyword);
                }
                else if ((wrapperMode || nonConstantDefaultSlots.Count > 0) && laterParameterRequired)
                {
                    kept = kept.WithDefault(null);
                }

                newParameterSyntaxes[slot] = kept;
            }
            else if (parameters[slot] is NewParameterSpec addedSpec)
            {
                var addedRequired = wrapperMode || laterParameterRequired || nonConstantDefaultSlots.Contains(slot);
                // Built with its own whitespace (type, space, name, " = ", default), so a list that keeps its layout needs no formatter pass over it.
                var addedParameter = SyntaxFactory.Parameter(SyntaxFactory.Identifier(addedSpec.Name))
                    .WithType(SyntaxFactory.ParseTypeName(addedSpec.Type.Trim()).WithTrailingTrivia(SyntaxFactory.Space));
                newParameterSyntaxes[slot] = addedRequired
                    ? addedParameter
                    : addedParameter.WithDefault(SyntaxFactory.EqualsValueClause(
                        SyntaxFactory.Token(SyntaxKind.EqualsToken).WithLeadingTrivia(SyntaxFactory.Space).WithTrailingTrivia(SyntaxFactory.Space),
                        SyntaxFactory.ParseExpression(addedSpec.DefaultValueExpression.Trim())));
                laterParameterRequired |= addedRequired;
            }
        }

        // A multi-line parameter list keeps its layout (RebuildListKeepingLayout); a single-line one is rebuilt as before.
        var newParameterList = declaredParameterList.WithParameters(RebuildListKeepingLayout(
            declaredParameterList.Parameters,
            newParameterSyntaxes.Select((syntax, slot) => (syntax, parameters[slot] is ExistingParameterSpec existingSpec ? existingSpec.OriginalIndex : -1)).ToList()));

        static SeparatedSyntaxList<ArgumentSyntax> RebuildArguments(SeparatedSyntaxList<ArgumentSyntax> current, List<(int SrcIndex, ExpressionSyntax? Literal)> plan)
        {
            // A carried argument keeps its ref/out/in keyword; dropping it would not compile. A multi-line call keeps its layout (RebuildListKeepingLayout).
            return RebuildListKeepingLayout(current, plan.Select(p => p.Literal != null
                ? (SyntaxFactory.Argument(p.Literal), -1)
                : (SyntaxFactory.Argument(null, current[p.SrcIndex].RefKindKeyword, current[p.SrcIndex].Expression), p.SrcIndex)).ToList());
        }

        // A multi-line list (the declaration's parameter list, a `: this(...)` / `: base(...)` argument list) keeps its layout from RebuildListKeepingLayout and every token it
        // adds carries its own whitespace, so it is not annotated for formatting: formatting a list that spans lines would also move a body brace on its closing line onto its
        // own line. A single-line list still takes the formatter (its separators need it).
        var parameterListKeepsLayout = ListKeepsLayout(declaredParameterList.Parameters);
        static ConstructorInitializerSyntax RebuildInitializer(ConstructorInitializerSyntax initializer, List<(int SrcIndex, ExpressionSyntax? Literal)> plan)
        {
            var keepsLayout = ListKeepsLayout(initializer.ArgumentList.Arguments);
            var rebuilt = initializer.WithArgumentList(initializer.ArgumentList.WithArguments(RebuildArguments(initializer.ArgumentList.Arguments, plan)));
            return keepsLayout ? rebuilt : rebuilt.WithAdditionalAnnotations(Formatter.Annotation);
        }

        // Apply every planned edit per document in one ReplaceNodes pass, then format.
        var result = new DocumentChangeSet();
        // The same texts keyed by the documents' own paths (result is keyed by the caller-supplied path for the declaration file), for the trial solution.
        var trialChanges = new DocumentChangeSet();
        var wrapperAnnotation = new SyntaxAnnotation();
        var memberAnnotation = new SyntaxAnnotation();
        foreach (var (path, plans) in callSitePlansByPath)
        {
            var nodes = new List<SyntaxNode>(plans.Keys);
            if (path.Equals(declPath))
            {
                nodes.Add(declaredParameterList);
            }

            crefListsByPath.TryGetValue(path, out var crefListsInFile);
            if (crefListsInFile != null)
            {
                nodes.AddRange(crefListsInFile.Keys);
            }

            var newRoot = rootByPath[path].ReplaceNodes(nodes, (original, rewritten) => rewritten switch
            {
                ParameterListSyntax => parameterListKeepsLayout ? newParameterList.WithAdditionalAnnotations(memberAnnotation) : newParameterList.WithAdditionalAnnotations(Formatter.Annotation, memberAnnotation),
                InvocationExpressionSyntax inv => inv.WithArgumentList(inv.ArgumentList.WithArguments(RebuildArguments(inv.ArgumentList.Arguments, plans[original]))).WithAdditionalAnnotations(Formatter.Annotation),
                BaseObjectCreationExpressionSyntax obj => obj.WithArgumentList(obj.ArgumentList!.WithArguments(RebuildArguments(obj.ArgumentList.Arguments, plans[original]))).WithAdditionalAnnotations(Formatter.Annotation),
                CrefParameterListSyntax => crefListsInFile![(CrefParameterListSyntax)original],
                ConstructorInitializerSyntax init => RebuildInitializer(init, plans[original]),
                PrimaryConstructorBaseTypeSyntax primaryBase => primaryBase.WithArgumentList(primaryBase.ArgumentList.WithArguments(RebuildArguments(primaryBase.ArgumentList.Arguments, plans[original]))).WithAdditionalAnnotations(Formatter.Annotation),
                _ => rewritten
            });
            var eol = await _workspaceManager.ResolveEolAsync(documentByPath[path], cancellationToken);
            if (wrapperMode && path.Equals(declPath))
            {
                // The wrapper (old signature, [Obsolete], forwards to the new member) lands right after the member in the SAME edit set, so it is
                // applied, validated and rolled back together with the call-site edits. A blank line before it and a line end after it come from the text.
                var newMember = newRoot.GetAnnotatedNodes(memberAnnotation).Select(n => n.Parent).OfType<BaseMethodDeclarationSyntax>().SingleOrDefault();
                var wrapperText = ChangeSignatureWrapper.BuildWrapperText(methodDecl!, declaredSymbol!, parameters, originalParams, newSignatureText, eol);
                if (newMember == null || SyntaxFactory.ParseMemberDeclaration(eol + wrapperText + eol) is not BaseMethodDeclarationSyntax wrapperNode)
                {
                    return Refuse($"Could not generate the deprecated wrapper for '{methodName}'. Nothing was changed. Retry with {ToolCallHint.Call("ChangeSignature", ("oldSignature", "remove"))}.");
                }

                newRoot = newRoot.InsertNodesAfter(newMember, new[] { wrapperNode.WithAdditionalAnnotations(Formatter.Annotation, wrapperAnnotation) });
                // Prove the wrapper's call binds to the new member (never to itself) before anything leaves the engine.
                var verifyDocument = documentByPath[path].WithSyntaxRoot(newRoot);
                var bindingError = ChangeSignatureWrapper.VerifyBinding((await verifyDocument.GetSemanticModelAsync(cancellationToken))!, (await verifyDocument.GetSyntaxRootAsync(cancellationToken))!, wrapperAnnotation, memberAnnotation, newSignatureText);
                if (bindingError is not null)
                {
                    return Refuse(bindingError);
                }
            }

            // Only the rewritten parameter list and call sites are formatted (C5c-3); the rest of the file keeps its text and
            // line endings, and every line the rewrite changed takes the resolved line ending (IWorkspaceMutator.ResolveEol).
            var formatted = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(documentByPath[path], newRoot, eol, cancellationToken);
            var formattedText = (await formatted.GetTextAsync(cancellationToken)).ToString();
            // A file whose every call site was left alone (skipped, or kept on the wrapper) has nothing to write: it is not a change.
            if (formattedText != (await documentByPath[path].GetTextAsync(cancellationToken)).ToString())
            {
                result[path.Equals(declPath) ? filePath : path] = formattedText;
            }

            trialChanges[path] = formattedText;
        }

        // The final gate, before anything leaves the engine (so a dry run and the real apply refuse identically): no call may silently bind to a different method than the plan accounts for.
        await RequireSignatureChangeKeepsCallBindingsAsync(solution, declaredSymbol, methodName, newParameterList, declPath.ToString(), trialChanges, wrapperMode, plannedCallSiteLines, skippedCallSites, cancellationToken);

        // ActivatorUtilities.CreateInstance(sp, args) and similar bind to no constructor, so they are not call sites above: they compile after the change and fail at runtime. Reported, never rewritten.
        var reflectiveSites = declaredSymbol is { MethodKind: MethodKind.Constructor }
            ? await ConstructionSiteFinder.FindReflectiveConstructionSitesAsync(solution, declaredSymbol.ContainingType, cancellationToken)
            : null;

        return wrapperMode
            ? new ChangeSignatureResult(result, skippedCallSites, null, migratedCallSites, oldSignatureText, newSignatureText, ChangeSignatureOldSignature.keepAsDeprecatedWrapper, reflectiveSites)
            : new ChangeSignatureResult(result, skippedCallSites, OldSignatureOutcome: ChangeSignatureOldSignature.remove, ReflectiveConstructionSites: reflectiveSites);
    }

    internal static bool IsCommentTrivia(SyntaxTrivia trivia) =>
    trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
    || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    // True when a line end sits in an item's own trivia or in a separator's trivia, i.e. the list is laid out over several lines.
    internal static bool HasLineBreakBetweenItems<TNode>(SeparatedSyntaxList<TNode> list) where TNode : SyntaxNode
    {
        for (var index = 0; index < list.Count; index++)
        {
            if (list[index].GetLeadingTrivia().Any(SyntaxKind.EndOfLineTrivia) || list[index].GetTrailingTrivia().Any(SyntaxKind.EndOfLineTrivia))
            {
                return true;
            }

            if (index < list.Count - 1)
            {
                var separator = list.GetSeparator(index);
                if (separator.LeadingTrivia.Any(SyntaxKind.EndOfLineTrivia) || separator.TrailingTrivia.Any(SyntaxKind.EndOfLineTrivia))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // True when RebuildListKeepingLayout must carry the list's own trivia over: two or more items with a line break between them or after the open parenthesis, or one
    // item after such a break (`f(\n    a)`). Anything else is a single-line list, rebuilt with the default separators and formatted.
    internal static bool ListKeepsLayout<TNode>(SeparatedSyntaxList<TNode> list) where TNode : SyntaxNode
    {
        var breaksAfterOpen = list.Count > 0 && list[0].GetFirstToken().GetPreviousToken().TrailingTrivia.Any(SyntaxKind.EndOfLineTrivia);
        return list.Count >= 2 ? breaksAfterOpen || HasLineBreakBetweenItems(list) : breaksAfterOpen;
    }

    // The layout part of a trivia list: comments and the whitespace in front of them are removed; with dropFollowingLineEnd the line end that closed a
    // single-line comment goes too (leading trivia, where that line end belongs to the comment's line); trailing trivia keeps its line end.
    internal static List<SyntaxTrivia> WithoutComments(SyntaxTriviaList trivia, bool dropFollowingLineEnd)
    {
        var kept = new List<SyntaxTrivia>();
        for (var index = 0; index < trivia.Count; index++)
        {
            if (!IsCommentTrivia(trivia[index]))
            {
                kept.Add(trivia[index]);
                continue;
            }

            while (kept.Count > 0 && kept[^1].IsKind(SyntaxKind.WhitespaceTrivia))
            {
                kept.RemoveAt(kept.Count - 1);
            }

            if (dropFollowingLineEnd && trivia[index].IsKind(SyntaxKind.SingleLineCommentTrivia) && index + 1 < trivia.Count && trivia[index + 1].IsKind(SyntaxKind.EndOfLineTrivia))
            {
                index++;
            }
        }

        return kept;
    }

    // Collects each comment of a trailing trivia list together with the whitespace in front of it, so a comment can be re-attached after a comma.
    internal static void AddCommentsWithIndent(SyntaxTriviaList trivia, List<SyntaxTrivia> into)
    {
        for (var index = 0; index < trivia.Count; index++)
        {
            if (!IsCommentTrivia(trivia[index]))
            {
                continue;
            }

            if (index > 0 && trivia[index - 1].IsKind(SyntaxKind.WhitespaceTrivia))
            {
                into.Add(trivia[index - 1]);
            }

            into.Add(trivia[index]);
        }
    }

    /// <summary>
    /// Rebuilds an argument or parameter list for ChangeSignatureAsync. A list that fits on one line (or has fewer than two items) is rebuilt with the default
    /// ", " separators exactly as before. A multi-line list keeps its layout by position: the leading/trailing trivia and the separator layout of slot i
    /// (indentation, line ends) go to the item now at position i, an unchanged slot keeps its trivia verbatim, a new item copies its neighbours' layout, and an
    /// item's own comments travel with it. The line ends come from the existing trivia, never from a literal. <paramref name="items"/> pairs each new node with
    /// the index it had in <paramref name="current"/>, or -1 for an added one.
    /// </summary>
    internal static SeparatedSyntaxList<TNode> RebuildListKeepingLayout<TNode>(SeparatedSyntaxList<TNode> current, IReadOnlyList<(TNode Node, int SourceIndex)> items) where TNode : SyntaxNode
    {
        var oldCount = current.Count;
        var newCount = items.Count;
        if (!ListKeepsLayout(current))
        {
            return SyntaxFactory.SeparatedList(items.Select(item => item.Node));
        }

        var rebuilt = new List<SyntaxNodeOrToken>();
        for (var position = 0; position < newCount; position++)
        {
            var (node, sourceIndex) = items[position];
            var isLast = position == newCount - 1;
            var bare = node.WithoutTrivia();
            if (sourceIndex == position && isLast == (sourceIndex == oldCount - 1))
            {
                // The slot is unchanged: keep the original trivia and separator byte for byte.
                rebuilt.Add(bare.WithLeadingTrivia(current[sourceIndex].GetLeadingTrivia()).WithTrailingTrivia(current[sourceIndex].GetTrailingTrivia()));
                if (!isLast)
                {
                    rebuilt.Add(current.GetSeparator(sourceIndex));
                }

                continue;
            }

            // A list with one original item has no separator to copy: an added item follows on the same line (", " and no indentation).
            var singleOld = oldCount == 1;
            var ownLeading = sourceIndex >= 0 ? current[sourceIndex].GetLeadingTrivia() : default;
            var leading = ownLeading.Any(IsCommentTrivia) ? ownLeading.ToList()
                : singleOld && position > 0 ? new List<SyntaxTrivia>()
                : WithoutComments(current[Math.Min(position, oldCount - 1)].GetLeadingTrivia(), dropFollowingLineEnd: true);
            var tailComments = new List<SyntaxTrivia>();
            if (sourceIndex >= 0)
            {
                AddCommentsWithIndent(current[sourceIndex].GetTrailingTrivia(), tailComments);
                if (sourceIndex < oldCount - 1)
                {
                    AddCommentsWithIndent(current.GetSeparator(sourceIndex).TrailingTrivia, tailComments);
                }
            }

            if (isLast)
            {
                // The last item carries the line end of the old last slot (the list's closing line), after any comment that used to follow its comma.
                var trailing = tailComments.Concat(WithoutComments(current[oldCount - 1].GetTrailingTrivia(), dropFollowingLineEnd: false));
                rebuilt.Add(bare.WithLeadingTrivia(leading).WithTrailingTrivia(trailing));
            }
            else
            {
                var separator = singleOld ? SyntaxFactory.Token(SyntaxKind.CommaToken).WithTrailingTrivia(SyntaxFactory.Space) : current.GetSeparator(Math.Min(position, oldCount - 2));
                rebuilt.Add(bare.WithLeadingTrivia(leading));
                rebuilt.Add(SyntaxFactory.Token(SyntaxKind.CommaToken)
                    .WithLeadingTrivia(WithoutComments(separator.LeadingTrivia, dropFollowingLineEnd: false))
                    .WithTrailingTrivia(tailComments.Concat(WithoutComments(separator.TrailingTrivia, dropFollowingLineEnd: false))));
            }
        }

        return SyntaxFactory.SeparatedList<TNode>(rebuilt);
    }

    /// <summary>
    /// Preflight for ChangeSignatureAsync: an existing parameter that is absent from the new list is removed, and a removed parameter the body still uses would
    /// leave CS0103 behind after the apply. Finds the uses by symbol identity (a same-named local or member does not count; nameof, lambdas and local functions
    /// capturing it do) in the body, expression body and constructor initializer, and returns a refusal naming the parameter and the 1-based lines, or null when
    /// no removed parameter is used. A declaration without a body (abstract, interface, extern, partial) has no uses. Never rewrites anything.
    /// </summary>
    internal static string? RefuseWhenRemovedParameterIsStillUsed(SemanticModel semanticModel, BaseMethodDeclarationSyntax methodDecl, IReadOnlyList<ParameterSyntax> originalParams, IReadOnlyCollection<int> keptIndexes, string methodName, CancellationToken cancellationToken)
    {
        var scopes = new List<SyntaxNode>();
        if (methodDecl.Body is not null)
        {
            scopes.Add(methodDecl.Body);
        }

        if (methodDecl.ExpressionBody is not null)
        {
            scopes.Add(methodDecl.ExpressionBody);
        }

        if (methodDecl is ConstructorDeclarationSyntax { Initializer: { } initializer })
        {
            scopes.Add(initializer);
        }

        return RefuseWhenRemovedParameterIsStillUsed(semanticModel, scopes, originalParams, keptIndexes, methodName, cancellationToken);
    }

    /// <summary>The same check over explicit scopes (a primary constructor's parameters are in scope in the whole type declaration). No scopes means no uses.</summary>
    internal static string? RefuseWhenRemovedParameterIsStillUsed(SemanticModel semanticModel, IReadOnlyList<SyntaxNode> scopes, IReadOnlyList<ParameterSyntax> originalParams, IReadOnlyCollection<int> keptIndexes, string methodName, CancellationToken cancellationToken)
    {
        if (scopes.Count == 0)
        {
            return null;
        }

        var messages = new List<string>();
        for (var index = 0; index < originalParams.Count; index++)
        {
            if (keptIndexes.Contains(index))
            {
                continue;
            }

            var parameterSymbol = semanticModel.GetDeclaredSymbol(originalParams[index], cancellationToken);
            if (parameterSymbol is null)
            {
                continue;
            }

            var name = originalParams[index].Identifier.ValueText;
            var lines = new SortedSet<int>();
            var fileName = System.IO.Path.GetFileName(scopes[0].SyntaxTree.FilePath);
            foreach (var scope in scopes)
            {
                foreach (var identifier in scope.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                {
                    if (identifier.Identifier.ValueText != name)
                    {
                        continue;
                    }

                    if (SymbolEqualityComparer.Default.Equals(semanticModel.GetSymbolInfo(identifier, cancellationToken).Symbol, parameterSymbol))
                    {
                        lines.Add(identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
                    }
                }
            }

            if (lines.Count == 0)
            {
                continue;
            }

            var shown = string.Join(", ", lines.Take(10).Select(line => $"{fileName}:{line}"));
            var more = lines.Count > 10 ? $" and {lines.Count - 10} more" : string.Empty;
            messages.Add($"Cannot remove parameter '{name}' (originalIndex {index}): the body still uses it at {shown}{more}. Options: keep it by listing {{originalIndex: {index}}} in parameters (an entry with the same name but no originalIndex is a new parameter), or remove its uses from the body first.");
        }

        return messages.Count == 0 ? null : string.Join(" ", messages);
    }

    /// <summary>
    /// The final gate of ChangeSignatureAsync: applies the planned file texts to a trial solution, captures every call of the changed
    /// member's name there and in the original, and refuses the whole change (before anything is written) when a call would bind to a
    /// different method than the plan accounts for, or when the check itself cannot run. Skipped only when the trial has compile errors of
    /// its own: the write's compile gate reports those with their real cause, and unbound calls would only add noise.
    /// </summary>
    internal static async Task RequireSignatureChangeKeepsCallBindingsAsync(Solution solution, IMethodSymbol? changedMethod, string methodName, ParameterListSyntax newParameterList, string declarationPath, Dictionary<FilePathWrapper, string> trialChanges, bool wrapperMode, IReadOnlyCollection<(string FilePath, int Line)> plannedSites, IReadOnlyCollection<SkippedCallSite> skippedSites, CancellationToken cancellationToken)
    {
        CallBindingCheckResult check;
        if (changedMethod is null)
        {
            check = CallBindingCheckResult.Failed("the changed member could not be resolved to a symbol");
        }
        else
        {
            try
            {
                var trial = await ValidationEngine.ValidateChangesWithCandidateAsync(solution, trialChanges, null, cancellationToken);
                if (trial.Report.IsError)
                {
                    return;
                }

                check = await ChangeSignatureCallBindingCheck.CheckAsync(solution, trial.Candidate, changedMethod, methodName, newParameterList, declarationPath, wrapperMode, plannedSites, skippedSites.Select(s => (s.FilePath.ToString(), s.LineNumber)).ToList(), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Fails closed. Only the exception type is echoed: its text can carry file paths.
                check = CallBindingCheckResult.Failed($"the trial solution could not be built ({ex.GetType().Name})");
            }
        }

        if (check.IsRefusal)
        {
            var fix = check.Status == CallBindingCheckStatus.Discrepancies
                ? " Fix for this change: pick a parameter list that does not make those calls applicable to another overload, rename or remove the competing overload first, or update those calls by hand before changing the signature."
                : string.Empty;
            // TODO rebind refusals show file paths with backslashes, unlike other results (paths come from declPath.ToString() and skippedSites FilePath.ToString())
            throw new ToolInvalidArgumentException(CallBindingCheck.FormatRefusal(check, $"change the signature of '{methodName}'") + fix);
        }
    }

    /// <summary>True for the nameof(...) operator (not a method that happens to be called nameof): the name is not bound to a symbol and the whole expression is a constant.</summary>
    internal static bool IsNameofInvocation(InvocationExpressionSyntax invocation, SemanticModel semanticModel)
    {
        return invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" } name
            && semanticModel.GetSymbolInfo(name).Symbol == null
            && semanticModel.GetConstantValue(invocation).HasValue;
    }

    /// <summary>The nearest enclosing node that carries an argument list a ChangeSignature call site could be: an invocation, an object creation (`new T(...)` or target-typed `new(...)`) with an argument list, a constructor initializer, or a primary-constructor base call.</summary>
    internal static SyntaxNode? FindNearestCall(SyntaxToken token) =>
        token.Parent?.AncestorsAndSelf().FirstOrDefault(n => n is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax { ArgumentList: not null } or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax);

    /// <summary>True when <paramref name="token"/> names the thing <paramref name="call"/> calls (the callee of an invocation, the `new` keyword or type of a creation, the `this`/`base` keyword of an initializer, the base type of a primary-constructor base call), not one of its arguments.</summary>
    internal static bool IsCalleeToken(SyntaxNode call, SyntaxToken token) => call switch
    {
        InvocationExpressionSyntax invocation => invocation.Expression.Span.Contains(token.Span),
        ObjectCreationExpressionSyntax creation => token == creation.NewKeyword || creation.Type.Span.Contains(token.Span),
        ImplicitObjectCreationExpressionSyntax implicitCreation => token == implicitCreation.NewKeyword,
        ConstructorInitializerSyntax initializer => token == initializer.ThisOrBaseKeyword,
        PrimaryConstructorBaseTypeSyntax primaryBase => primaryBase.Type.Span.Contains(token.Span),
        _ => false,
    };

    /// <summary>
    /// The parameter list of a doc-comment cref (`&lt;see cref="M(int, string)"/&gt;`) rewritten for the changed signature: the types of the new parameters in new order, with
    /// ref/out/in kept (a cref has no `this`/`params`/`scoped`), `{}` for generic arguments and no nullable-reference annotation (a cref has none). The text is parsed back
    /// as a cref so the result is cref-valid syntax; the surrounding trivia of <paramref name="original"/> is kept. Null when a type cannot be written or parsed as a cref
    /// (the caller then reports the cref as a skipped site rather than writing a broken one).
    /// </summary>
    internal static CrefParameterListSyntax? BuildCrefParameterList(CrefParameterListSyntax original, IReadOnlyList<SignatureParameterSpec> parameters, IReadOnlyList<ParameterSyntax> originalParams, SemanticModel declarationModel, int scopePosition)
    {
        var entries = new List<string>();
        foreach (var spec in parameters)
        {
            TypeSyntax? type;
            var modifier = string.Empty;
            switch (spec)
            {
                case ExistingParameterSpec existing:
                    var kept = originalParams[existing.OriginalIndex];
                    type = kept.Type;
                    modifier = kept.Modifiers.Any(SyntaxKind.RefKeyword) ? (kept.Modifiers.Any(SyntaxKind.ReadOnlyKeyword) ? "in " : "ref ")
                        : kept.Modifiers.Any(SyntaxKind.OutKeyword) ? "out "
                        : kept.Modifiers.Any(SyntaxKind.InKeyword) ? "in "
                        : string.Empty;
                    break;
                case NewParameterSpec added:
                    type = SyntaxFactory.ParseTypeName(added.Type.Trim());
                    break;
                default:
                    return null;
            }

            if (type is null)
            {
                return null;
            }

            // A fresh node (the original is part of the model's tree, which speculative binding does not accept). A `T?` whose T is not a value type is
            // an annotation a cref cannot carry; an element that does not bind is treated the same way.
            var fresh = SyntaxFactory.ParseTypeName(type.ToString().Trim());
            var annotations = fresh.DescendantNodesAndSelf().OfType<NullableTypeSyntax>()
                .Where(nullable => declarationModel.GetSpeculativeTypeInfo(scopePosition, SyntaxFactory.ParseTypeName(nullable.ElementType.ToString()), SpeculativeBindingOption.BindAsTypeOrNamespace).Type is not { IsValueType: true })
                .ToList();
            if (annotations.Count > 0)
            {
                fresh = fresh.ReplaceNodes(annotations, (_, rewritten) => rewritten.ElementType);
            }

            entries.Add(modifier + fresh.ToString().Replace('<', '{').Replace('>', '}'));
        }

        var expected = "(" + string.Join(", ", entries) + ")";
        var docTrivia = SyntaxFactory.ParseLeadingTrivia("/// <see cref=\"M" + expected + "\"/>\n");
        var structure = docTrivia.Select(trivia => trivia.GetStructure()).OfType<DocumentationCommentTriviaSyntax>().FirstOrDefault();
        var parsed = structure?.DescendantNodes().OfType<CrefParameterListSyntax>().FirstOrDefault();
        if (parsed is null || parsed.ToFullString() != expected || parsed.ContainsDiagnostics
            || parsed.DescendantTokens().Any(token => token.IsMissing) || parsed.DescendantTrivia().Any(trivia => trivia.IsKind(SyntaxKind.SkippedTokensTrivia)))
        {
            return null;
        }

        return parsed.WithLeadingTrivia(original.GetLeadingTrivia()).WithTrailingTrivia(original.GetTrailingTrivia());
    }

    /// <summary>
    /// The target-typed `new(...)` calls (their `new` keyword) that bind to <paramref name="constructor"/>, in C# documents where
    /// SymbolFinder did not already report a location (<paramref name="alreadyFound"/>).
    /// </summary>
    internal static async Task<List<(Document Document, Microsoft.CodeAnalysis.Text.TextSpan Span)>> FindTargetTypedConstructorCallsAsync(Solution solution, IMethodSymbol constructor, IEnumerable<(Document Document, Microsoft.CodeAnalysis.Text.TextSpan Span)> alreadyFound, CancellationToken cancellationToken)
    {
        var seen = new HashSet<(string Path, int Start)>(alreadyFound.Select(found => (found.Document.FilePath!, found.Span.Start)));
        var calls = new List<(Document Document, Microsoft.CodeAnalysis.Text.TextSpan Span)>();
        foreach (var document in solution.Projects.Where(project => project.Language == LanguageNames.CSharp).SelectMany(project => project.Documents))
        {
            if (document.FilePath == null || await document.GetSyntaxRootAsync(cancellationToken) is not { } root)
            {
                continue;
            }

            var creations = root.DescendantNodes().OfType<ImplicitObjectCreationExpressionSyntax>().ToList();
            if (creations.Count == 0 || await document.GetSemanticModelAsync(cancellationToken) is not { } model)
            {
                continue;
            }

            foreach (var creation in creations)
            {
                if (model.GetSymbolInfo(creation, cancellationToken).Symbol is IMethodSymbol bound
                    && SymbolEqualityComparer.Default.Equals(bound.OriginalDefinition, constructor.OriginalDefinition)
                    && seen.Add((document.FilePath, creation.NewKeyword.SpanStart)))
                {
                    calls.Add((document, creation.NewKeyword.Span));
                }
            }
        }

        return calls;
    }
}

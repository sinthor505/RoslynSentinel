using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;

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
        if (!(_config ?? new SentinelConfiguration()).IsFeatureEnabled("AddRemoveParams"))
        {
            throw new ToolFeatureDisabledException("AddRemoveParams");
        }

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
}

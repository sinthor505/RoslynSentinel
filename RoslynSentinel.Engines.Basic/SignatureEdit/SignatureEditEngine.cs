using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.EditValidation;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.Basic.SignatureEdit;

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
    /// callSiteFixups path so both locate the class identically. Returns the class; throws NotFoundException when it cannot be resolved.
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

    /// <summary>The class an AddConstructorParameter edit targets and the instance constructor it edits (null when the class declares no instance constructor, so one is synthesized).</summary>
    private sealed record ConstructorTarget(ClassDeclarationSyntax Class, ConstructorDeclarationSyntax? Constructor);

    /// <summary>
    /// Resolves the class and the instance constructor an AddConstructorParameter edit targets, once, for both the
    /// single-file and the callSiteFixups path. One instance constructor is taken without a snippet; with two or more the
    /// snippet must select one (Ambiguous otherwise, the candidates carry the snippet to pass); a snippet that selects
    /// a static constructor is TargetIneligible. A class with no instance constructor yields a null constructor.
    /// </summary>
    private ConstructorTarget ResolveAddConstructorTarget(SyntaxNode root, SourceText sourceText, FilePathWrapper filePath, string className, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken)
    {
        var classDecl = ResolveAddConstructorTargetClass(root, sourceText, filePath, className, contextSnippet, lineBefore, lineAfter, cancellationToken);
        var allConstructors = classDecl.Members.OfType<ConstructorDeclarationSyntax>().ToList();
        var instanceConstructors = allConstructors.Where(c => !c.Modifiers.Any(SyntaxKind.StaticKeyword)).ToList();
        var staticConstructors = allConstructors.Where(c => c.Modifiers.Any(SyntaxKind.StaticKeyword)).ToList();

        if (staticConstructors.Count > 0 && !string.IsNullOrWhiteSpace(contextSnippet))
        {
            var lookup = RoslynSentinel.Engines.Core.SnippetMatching.SnippetLookup.Resolve(sourceText, contextSnippet, lineBefore, lineAfter);
            bool SelectedIn(List<ConstructorDeclarationSyntax> constructors) => lookup.Matches.Any(m =>
            {
                var position = m.Start;
                var end = Math.Min(m.Start + m.Length, sourceText.Length);
                while (position < end && char.IsWhiteSpace(sourceText[position]))
                {
                    position++;
                }

                return constructors.Any(c => c.Span.Contains(position));
            });

            if (SelectedIn(staticConstructors) && !SelectedIn(instanceConstructors))
            {
                throw new TargetIneligibleException($"contextSnippet selects the static constructor of '{className}'; a static constructor takes no parameters, so none can be added. Pass a contextSnippet inside an instance constructor.");
            }
        }

        if (instanceConstructors.Count <= 1)
        {
            return new ConstructorTarget(classDecl, instanceConstructors.FirstInOrderOrDefault());
        }

        var candidates = instanceConstructors.Select(c => SyntaxTargetResolver.DescribeNode(c, className, sourceText)).ToList();
        var selected = SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (cs, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(cs, matches, failureMode), filePath.ToString());
        return new ConstructorTarget(classDecl, (ConstructorDeclarationSyntax)selected!.Node);
    }

    public async Task<DocumentEditResult> AddConstructorParameterAsync(FilePathWrapper filePath, string className, string paramName, string paramType, string? fieldName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default, string? defaultValue = null, bool nullDefault = false)
    {
        if (nullDefault && defaultValue != null)
        {
            throw new InvalidArgumentException("Cannot edit: nullDefault and defaultValue are mutually exclusive - pass only one.");
        }

        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        return await AddConstructorParameterToDocumentAsync(document, filePath, className, paramName, paramType, fieldName, contextSnippet, lineBefore, lineAfter, defaultValue, nullDefault, cancellationToken);
    }

    /// <summary>
    /// Per-document body of <see cref="AddConstructorParameterAsync"/>: adds the parameter, backing field and
    /// assignment to the target class inside <paramref name="document"/>. Split out so the callSiteFixups path
    /// can run it on a document whose call sites were already rewritten, producing one merged text per file.
    /// </summary>
    private async Task<DocumentEditResult> AddConstructorParameterToDocumentAsync(Document document, FilePathWrapper filePath, string className, string paramName, string paramType, string? fieldName, string? contextSnippet, string? lineBefore, string? lineAfter, string? defaultValue, bool nullDefault, CancellationToken cancellationToken, ConstructorTarget? resolvedTarget = null)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var target = resolvedTarget ?? ResolveAddConstructorTarget(root, sourceText, filePath, className, contextSnippet, lineBefore, lineAfter, cancellationToken);
        var classDecl = target.Class;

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

        var ctor = target.Constructor;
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
            ConstructorCreated = ctor == null,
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
    /// real call site is rejected up front. The class and constructor are targeted exactly as <see cref="AddConstructorParameterAsync"/>
    /// targets them (the one instance constructor, the one a snippet selects, or a synthesized one).
    /// </summary>
    public async Task<AddConstructorParameterCascadeResult> AddConstructorParameterWithCallSitesAsync(FilePathWrapper filePath, string className, string paramName, string paramType, Dictionary<string, string> callSiteFixups, string? fieldName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? defaultValue = null, bool nullDefault = false, CancellationToken cancellationToken = default)
    {
        if (nullDefault && defaultValue != null)
        {
            throw new InvalidArgumentException("nullDefault and defaultValue are mutually exclusive - pass only one.");
        }

        var fixupMap = CallSiteFixupMap.Parse(callSiteFixups, _workspaceManager.GetSolutionRoot());

        var badValues = callSiteFixups
            .Select(kv => (Key: kv.Key, Value: (kv.Value ?? string.Empty).Trim()))
            .Where(kv => kv.Value == CallSiteFixupMap.NewKeyword || SyntaxFactory.ParseExpression(kv.Value).ContainsDiagnostics)
            .Select(kv => $"\"{kv.Key}\" -> \"{kv.Value}\"")
            .ToList();
        if (badValues.Count > 0)
        {
            throw new InvalidArgumentException($"{badValues.Count} callSiteFixups value(s) are not a valid C# argument expression: {string.Join(", ", badValues.Take(5))}. Each value is the expression passed for '{paramName}' at that call site, e.g. \"config\" or \"new SentinelConfiguration()\". No changes were made.");
        }

        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (root == null || sourceText == null || semanticModel == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var target = ResolveAddConstructorTarget(root, sourceText, filePath, className, contextSnippet, lineBefore, lineAfter, cancellationToken);
        var classDecl = target.Class;
        var targetCtorDecl = target.Constructor;

        // The call-site rewrite changes arguments only, so the class and constructor are found again in the rewritten
        // document by position among the declarations instead of being picked a second time.
        var classOrdinal = root.DescendantNodes().OfType<ClassDeclarationSyntax>().ToList().IndexOf(classDecl);
        var ctorOrdinal = classDecl.Members.OfType<ConstructorDeclarationSyntax>().ToList().IndexOf(targetCtorDecl!);

        var classSymbol = semanticModel.GetDeclaredSymbol(classDecl, cancellationToken) as INamedTypeSymbol;
        var targetCtor = targetCtorDecl != null
            ? semanticModel.GetDeclaredSymbol(targetCtorDecl, cancellationToken) as IMethodSymbol
            : classSymbol?.InstanceConstructors.FirstOrDefault(c => c.IsImplicitlyDeclared && c.Parameters.Length == 0);
        if (targetCtor == null)
        {
            throw new TargetIneligibleException($"could not resolve the constructor symbol of '{className}' to locate its call sites.");
        }

        var sites = await ConstructorCallSiteFinder.FindAsync(solution, targetCtor, cancellationToken);

        var unmatchedKeys = fixupMap.ExactKeysMatchingNoSite(sites.Select(s => CallSiteFixupMap.SiteKey(s.FilePath, s.Line)).ToHashSet(StringComparer.OrdinalIgnoreCase));
        if (unmatchedKeys.Count > 0)
        {
            const int maxShown = 20;
            var realKeys = sites.Select(s => $"{s.FilePath}:{s.Line}").Distinct().ToList();
            throw new InvalidArgumentException($"{unmatchedKeys.Count} callSiteFixups key(s) match no call site of '{className}' constructor: {string.Join(", ", unmatchedKeys.Take(maxShown))}. "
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
        var classDocumentRoot = await classDocument.GetSyntaxRootAsync(cancellationToken);
        var reboundClass = classDocumentRoot!.DescendantNodes().OfType<ClassDeclarationSyntax>().ElementAt(classOrdinal);
        var reboundCtor = ctorOrdinal < 0 ? null : reboundClass.Members.OfType<ConstructorDeclarationSyntax>().ElementAt(ctorOrdinal);
        var classEdit = await AddConstructorParameterToDocumentAsync(classDocument, filePath, className, paramName, paramType, fieldName, contextSnippet, lineBefore, lineAfter, defaultValue, nullDefault, cancellationToken, new ConstructorTarget(reboundClass, reboundCtor));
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
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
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
            .Where(c => c.ParameterList.Parameters.Any(p => p.Identifier.Text == paramName))
            .ToList();
        ConstructorDeclarationSyntax? ctor = ctorMatches is [var onlyCtorMatch] ? onlyCtorMatch : null;
        if (ctorMatches.Count > 1)
        {
            if (string.IsNullOrWhiteSpace(contextSnippet) && string.IsNullOrWhiteSpace(lineBefore) && string.IsNullOrWhiteSpace(lineAfter))
            {
                ctor = NameTargetLookup.RequireSingle(ctorMatches, "Constructor with parameter", paramName);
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

        var targetParam = ctor.ParameterList.Parameters.ExactlyOne(p => p.Identifier.Text == paramName);

        // Locate the `<field> = <paramName>;` assignment this parameter feeds, so we know which
        // field is the removal candidate and which statement to drop alongside the parameter.
        var assignment = ctor.Body.Statements.OfType<ExpressionStatementSyntax>().FirstInOrderOrDefault(s => s.Expression is AssignmentExpressionSyntax { Right: IdentifierNameSyntax rhs } assign && rhs.Identifier.Text == paramName && (assign.Left is IdentifierNameSyntax || (assign.Left is MemberAccessExpressionSyntax ma && ma.Expression is ThisExpressionSyntax)));
        string? candidateFieldName = assignment != null && assignment.Expression is AssignmentExpressionSyntax a ? a.Left switch
        {
            IdentifierNameSyntax id => id.Identifier.Text,
            MemberAccessExpressionSyntax { Name: IdentifierNameSyntax memberId } => memberId.Identifier.Text,
            _ => null
        } : null;
        var newParams = ctor.ParameterList.WithParameters(SyntaxFactory.SeparatedList(ctor.ParameterList.Parameters.Where(p => p != targetParam)));
        var newStatements = assignment != null ? ctor.Body.Statements.Where(s => s != assignment).ToList() : ctor.Body.Statements.ToList();
        var newCtor = ctor.WithParameterList(newParams).WithBody(ctor.Body.WithStatements(SyntaxFactory.List(newStatements)));
        var fieldDecl = candidateFieldName != null ? classDecl.Members.OfType<FieldDeclarationSyntax>().ExactlyOneOrDefault(f => f.Declaration.Variables.Any(v => v.Identifier.Text == candidateFieldName)) : null;
        // For `int a, b;` only the declarator the assignment feeds is the candidate; the others stay.
        var fieldDeclarator = fieldDecl?.Declaration.Variables.Where(v => v.Identifier.Text == candidateFieldName).ToList() is [var matchedDeclarator] ? matchedDeclarator : null;
        var fieldRemoved = false;
        var newMembers = classDecl.Members.Select(m => m == ctor ? (MemberDeclarationSyntax)newCtor : m).ToList();
        if (fieldDecl != null)
        {
            var semanticModel = await document.Project.GetCompilationAsync(cancellationToken) is { } compilation ? compilation.GetSemanticModel(root.SyntaxTree) : null;
            var fieldSymbol = semanticModel?.GetDeclaredSymbol(fieldDeclarator!, cancellationToken);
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
                fieldRemoved = true;
                newMembers = fieldDecl.Declaration.Variables.Count == 1
                    ? newMembers.Where(m => m != fieldDecl).ToList()
                    : newMembers.Select(m => m == fieldDecl ? fieldDecl.WithDeclaration(fieldDecl.Declaration.WithVariables(SyntaxFactory.SeparatedList(fieldDecl.Declaration.Variables.Where(v => v != fieldDeclarator)))) : m).ToList();
            }
        }

        var newClassNode = classDecl.WithMembers(SyntaxFactory.List(newMembers));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, classDecl, newClassNode, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken),
            Message = fieldDecl != null ? $"// paramName='{paramName}', fieldName='{candidateFieldName}', fieldRemoved='{fieldRemoved}'" : $"// paramName='{paramName}'",
            BackingFieldRemoved = fieldRemoved
        };
    }

    /// <summary>
    /// Lists a class's primary constructor parameters alongside their best-guess backing field,
    /// inferred from a `<field> = <paramName>;` (or `this.<field> = <paramName>;`) assignment
    /// statement in the constructor body -> the same convention AddConstructorParameterAsync writes.
    /// </summary>
    public async Task<ConstructorParameterViewResult> GetConstructorParametersAsync(FilePathWrapper filePath, string className, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException($"Syntax root or source text is unavailable for '{filePath}'; the file did not parse.");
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
            throw new NotFoundException(classMiss.Message + " Searched class, interface, struct, record and enum declarations matching this name and the contextSnippet/lineBefore/lineAfter filter.", MissingTargetKinds.Class, className) { Facts = classMiss.Facts };
        }

        var instanceConstructors = classDecl.Members.OfType<ConstructorDeclarationSyntax>()
            .Where(c => !c.Modifiers.Any(SyntaxKind.StaticKeyword))
            .ToList();
        if (instanceConstructors is not [var firstInstanceConstructor, ..])
        {
            return new ConstructorParameterViewResult([]);
        }

        var ctor = firstInstanceConstructor;
        if (instanceConstructors.Count > 1)
        {
            // A snippet that only picked the class (for example its declaration line) selects no constructor.
            var insideConstructor = !string.IsNullOrWhiteSpace(contextSnippet)
                && RoslynSentinel.Engines.Core.SnippetMatching.SnippetLookup.Resolve(sourceText, contextSnippet, lineBefore, lineAfter).Matches.Any(m =>
                {
                    var position = m.Start;
                    var end = Math.Min(m.Start + m.Length, sourceText.Length);
                    while (position < end && char.IsWhiteSpace(sourceText[position]))
                    {
                        position++;
                    }

                    return instanceConstructors.Any(c => c.Span.Contains(position));
                });
            var candidates = instanceConstructors.Select(c => SyntaxTargetResolver.DescribeNode(c, className, sourceText)).ToList();
            var selected = SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, sourceText,
                insideConstructor ? contextSnippet : null, insideConstructor ? lineBefore : null, insideConstructor ? lineAfter : null,
                (cs, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(cs, matches, failureMode), filePath.ToString());
            ctor = (ConstructorDeclarationSyntax)selected!.Node;
        }

        var assignments = ctor.Body?.Statements.OfType<ExpressionStatementSyntax>().Select(s => s.Expression as AssignmentExpressionSyntax).Where(a => a != null && a!.Right is IdentifierNameSyntax).ToList() ?? [];
        var result = new List<ConstructorParameterInfo>();
        foreach (var param in ctor.ParameterList.Parameters)
        {
            var paramName = param.Identifier.Text;
            var match = assignments.FirstInOrderOrDefault(a => ((IdentifierNameSyntax)a!.Right).Identifier.Text == paramName);
            string? fieldName = match?.Left switch
            {
                IdentifierNameSyntax id => id.Identifier.Text,
                MemberAccessExpressionSyntax { Name: IdentifierNameSyntax memberId } => memberId.Identifier.Text,
                _ => null
            };
            result.Add(new ConstructorParameterInfo(paramName, param.Type?.ToString() ?? "", fieldName));
        }

        return new ConstructorParameterViewResult(result);
    }

    /// <summary>
    /// Lists a method's parameters. methodName is resolved via SyntaxTargetResolver.ResolveCandidates, so
    /// contextSnippet/lineBefore/lineAfter disambiguate overloads the same way every other
    /// member-targeting tool does.
    /// </summary>
    public async Task<MethodSignatureViewResult> GetMethodParametersAsync(FilePathWrapper filePath, string methodName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException($"Syntax root or source text is unavailable for '{filePath}'; the file did not parse.");
        }

        MemberDeclarationSyntax? memberNode;
        var memberCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken)
            .Where(c => c.Kind == CandidateKind.Method).ToList();
        memberNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode), filePath: filePath.ToString())?.Node as MemberDeclarationSyntax;

        if (memberNode is not MethodDeclarationSyntax methodDecl)
        {
            var methodMiss = MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
            throw new NotFoundException($"{methodMiss.Message} Searched: method declarations matching this name and the contextSnippet/lineBefore/lineAfter filter.", MissingTargetKinds.Method, methodName) { Facts = [.. methodMiss.Facts, new NameSearchHint(SearchMode.text, methodName)] };
        }

        return new MethodSignatureViewResult(methodDecl.ParameterList.Parameters.Select(p => new MethodParameterInfo(p.Identifier.Text, p.Type?.ToString() ?? "", p.Default?.Value.ToString())).ToList());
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
            throw new InvalidArgumentException("Cannot edit: nullDefault and defaultValue are mutually exclusive - pass only one.");
        }

        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        MemberDeclarationSyntax? memberNode;
        var memberCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken)
            .Where(c => c.Kind == CandidateKind.Method).ToList();
        memberNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode), filePath: filePath.ToString())?.Node as MemberDeclarationSyntax;

        if (memberNode is not MethodDeclarationSyntax methodDecl)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
        }

        if (methodDecl.ParameterList.Parameters.Any(p => p.Identifier.Text == paramName))
        {
            var declarationLines = methodDecl.GetLocation().GetLineSpan();
            throw new TargetIneligibleException($"Cannot edit: '{methodName}' already has a parameter named '{paramName}'. Choose a different paramName.")
            {
                Facts = [new ReadTargetHint(filePath.ToString(), StartLine: declarationLines.StartLinePosition.Line + 1, EndLine: declarationLines.EndLinePosition.Line + 1)],
            };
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
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var sourceText = await document.GetTextAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (root == null || sourceText == null || semanticModel == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root or semantic model not found.");
        }

        MemberDeclarationSyntax? memberNode;
        var memberCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken)
            .Where(c => c.Kind == CandidateKind.Method).ToList();
        memberNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode), filePath: filePath.ToString())?.Node as MemberDeclarationSyntax;

        if (memberNode is not MethodDeclarationSyntax methodDecl)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
        }

        var parameters = methodDecl.ParameterList.Parameters;
        if (parameters.Count == 0)
        {
            throw new NotFoundException($"Cannot edit: '{methodName}' has no parameters.", MissingTargetKinds.Parameter, paramName);
        }

        var lastParam = parameters[^1];
        if (lastParam.Identifier.Text != paramName)
        {
            throw new TargetIneligibleException($"Cannot remove '{paramName}': only the last parameter of a method can be removed this way (currently '{lastParam.Identifier.Text}') - removing an earlier parameter would require reordering every call site's remaining positional arguments, which cannot always be done safely.");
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
                    var invocation = token.Parent?.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstInOrderOrDefault(i => i.Expression.Span.Contains(span));
                    if (invocation == null)
                    {
                        throw new TargetIneligibleException($"Cannot remove '{paramName}': call site at {refDoc.FilePath}:{refLineNumber} is not a simple invocation expression (e.g. method group or delegate conversion) - cannot safely update it.");
                    }

                    var args = invocation.ArgumentList.Arguments;
                    if (args.Any(a => a.NameColon != null))
                    {
                        throw new TargetIneligibleException($"Cannot remove '{paramName}': call site at {refDoc.FilePath}:{refLineNumber} uses named arguments - cannot safely update it.");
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

    /// <summary>
    /// Sets the accessibility of a type or member declaration, replacing any current access modifiers. A type and its
    /// same-named constructor are told apart by the snippet anchors; without them the lookup is ambiguous.
    /// A level the target cannot take is refused before anything is produced.
    /// </summary>
    public async Task<DocumentEditResult> ChangeAccessibilityAsync(FilePathWrapper filePath, string targetName, AccessibilityLevel accessibility, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        var allCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, targetName, cancellationToken);
        // Own constructors are ordered before the type, so a snippet inside a constructor picks it and not the enclosing type.
        var candidates = SyntaxTargetResolver.SelectForRead(
            allCandidates.Where(c => c.Kind != CandidateKind.EnumMember).ToList(), preferredTarget: null, hasSnippet: true).Candidates;
        var target = SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (found, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(found, matches, failureMode), filePath: filePath.ToString())?.Node as MemberDeclarationSyntax;

        if (target == null)
        {
            if (allCandidates.Any(c => c.Kind == CandidateKind.EnumMember))
            {
                throw new TargetIneligibleException($"'{targetName}' is an enum member; enum members have no accessibility of their own and take their enum's.");
            }

            // TODO: delegates are not collected by SyntaxTargetResolver.ResolveCandidates, so their accessibility cannot be changed here.
            var delegates = root.DescendantNodes().OfType<DelegateDeclarationSyntax>().Where(d => d.Identifier.Text == targetName).ToList();
            if (delegates.Count > 0)
            {
                var lines = string.Join(", ", delegates.Select(d => sourceText.Lines.GetLineFromPosition(d.Identifier.SpanStart).LineNumber + 1));
                throw new TargetIneligibleException($"'{targetName}' is a delegate (line {lines}); changing a delegate's accessibility is not supported here. Change the keyword on its declaration line as a text edit.");
            }

            throw MemberRefactoringNotFound.Target(targetName, root, filePath.ToString());
        }

        RequireAccessibilityAllowed(target, targetName, accessibility);
        await RequireNoAccessibilityOnOtherPartsAsync(document, target, targetName, cancellationToken);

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
        var keywords = string.Join(" ", newKinds.Select(SyntaxFacts.GetText));

        // Only the modifier keywords are edited as text: reformatting a whole type would touch every member in it.
        // The new keywords go where the first modifier or the declaration keyword starts, after any attribute lists.
        var anchor = target.AttributeLists.Count == 0 ? target.GetFirstToken() : target.AttributeLists[^1].GetLastToken().GetNextToken();
        var oldModifiers = target.Modifiers.Where(m => m.Kind() is SyntaxKind.PublicKeyword or SyntaxKind.PrivateKeyword or SyntaxKind.InternalKeyword or SyntaxKind.ProtectedKeyword).ToList();
        var changes = new List<TextChange>();
        if (!oldModifiers.Any(m => m.SpanStart == anchor.SpanStart))
        {
            changes.Add(new TextChange(new TextSpan(anchor.SpanStart, 0), keywords + " "));
        }

        foreach (var modifier in oldModifiers)
        {
            if (modifier.SpanStart == anchor.SpanStart)
            {
                changes.Add(new TextChange(modifier.Span, keywords));
                continue;
            }

            var end = modifier.Span.End;
            while (end < sourceText.Length && sourceText[end] is ' ' or '\t')
            {
                end++;
            }

            changes.Add(new TextChange(TextSpan.FromBounds(modifier.SpanStart, end), string.Empty));
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = sourceText.WithChanges(changes.OrderBy(c => c.Span.Start)).ToString()
        };
    }

    // Refuses a level (or any level) the language does not allow on this declaration, naming the reason.
    private static void RequireAccessibilityAllowed(MemberDeclarationSyntax target, string targetName, AccessibilityLevel accessibility)
    {
        if (target is ConstructorDeclarationSyntax && target.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)))
        {
            throw new TargetIneligibleException($"'{targetName}' is a static constructor, which cannot have an accessibility modifier.");
        }

        if (target.Modifiers.Any(m => m.IsKind(SyntaxKind.FileKeyword)))
        {
            throw new TargetIneligibleException($"'{targetName}' is a file-local type, which cannot have an accessibility modifier. Remove the 'file' modifier first.");
        }

        var needsDerivation = accessibility is AccessibilityLevel.@protected or AccessibilityLevel.protectedInternal or AccessibilityLevel.privateProtected;
        if (target is BaseTypeDeclarationSyntax && target.Parent is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
        {
            if (needsDerivation || accessibility == AccessibilityLevel.@private)
            {
                throw LevelNotAllowed($"'{targetName}' is a top-level type; the valid levels are public and internal.", AccessibilityLevel.@internal);
            }

            return;
        }

        var containerCannotBeDerived = target.Parent is StructDeclarationSyntax
            || target.Parent is RecordDeclarationSyntax record && record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword)
            || target.Parent is ClassDeclarationSyntax container && container.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword));
        if (needsDerivation && containerCannotBeDerived)
        {
            throw LevelNotAllowed(
                $"'{targetName}' is declared in a struct or static class, which cannot have protected members; the valid levels are public, internal and private.",
                accessibility == AccessibilityLevel.protectedInternal ? AccessibilityLevel.@internal : AccessibilityLevel.@private);
        }
    }

    private static InvalidArgumentException LevelNotAllowed(string reason, AccessibilityLevel allowed) =>
        new(reason + " Nothing was changed.")
        {
            Facts = [new RetryInputsHint(new Dictionary<string, string> { ["accessibility"] = allowed.ToString() }, [])],
        };

    // Parts of one partial type must not declare different accessibility (CS0262).
    // TODO: change every declaring part of a partial type instead of refusing when another part declares accessibility.
    private static async Task RequireNoAccessibilityOnOtherPartsAsync(Document document, MemberDeclarationSyntax target, string targetName, CancellationToken cancellationToken)
    {
        if (target is not TypeDeclarationSyntax type || !type.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)))
        {
            return;
        }

        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (model?.GetDeclaredSymbol(type, cancellationToken) is not { } symbol)
        {
            return;
        }

        foreach (var reference in symbol.DeclaringSyntaxReferences.Where(r => r.SyntaxTree != type.SyntaxTree || r.Span != type.Span))
        {
            if (await reference.GetSyntaxAsync(cancellationToken) is MemberDeclarationSyntax part
                && part.Modifiers.Any(m => m.Kind() is SyntaxKind.PublicKeyword or SyntaxKind.PrivateKeyword or SyntaxKind.InternalKeyword or SyntaxKind.ProtectedKeyword))
            {
                var position = part.GetLocation().GetLineSpan();
                throw new TargetIneligibleException(
                    $"'{targetName}' is partial and another part also declares accessibility ({position.Path}:{position.StartLinePosition.Line + 1}); " +
                    "changing one part would conflict with it, and changing all parts is not supported.");
            }
        }
    }

    /// <summary>
    /// Adds or removes the <c>params</c> modifier on a method's last parameter. Adding requires an array (or, from
    /// C# 13, a collection) type. Removing also strips it from overrides and is refused while a call site passes
    /// expanded arguments, because that call would stop compiling.
    /// </summary>
    public async Task<DocumentEditResult> AddRemoveParamsAsync(FilePathWrapper filePath, string methodName, bool addModifier = true, string? paramName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var sourceText = await document.GetTextAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (root == null || semanticModel == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root or semantic model not found.");
        }

        var memberCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken)
            .Where(c => c.Kind == CandidateKind.Method).ToList();
        var memberNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode), filePath: filePath.ToString())?.Node;
        if (memberNode is not MethodDeclarationSyntax method)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
        }

        var parameters = method.ParameterList.Parameters;
        if (parameters.Count == 0)
        {
            throw new TargetIneligibleException("Method '" + methodName + "' has no parameters, so there is nothing to make a params array.");
        }

        var lastParam = parameters[^1];
        if (paramName != null && lastParam.Identifier.Text != paramName)
        {
            if (!parameters.Any(p => p.Identifier.Text == paramName))
            {
                throw new NotFoundException($"Cannot edit: '{methodName}' has no parameter '{paramName}'.", MissingTargetKinds.Parameter, paramName);
            }

            throw new TargetIneligibleException($"Cannot change params on '{paramName}': only the last parameter (currently '{lastParam.Identifier.Text}') can carry it. Options: reorder the parameters first, or target the last one.");
        }

        if (semanticModel.GetDeclaredSymbol(method, cancellationToken) is not IMethodSymbol symbol)
        {
            throw new TargetIneligibleException($"Cannot edit: '{methodName}' has no method symbol.");
        }

        if (symbol.IsOverride)
        {
            throw new TargetIneligibleException($"Cannot change params on '{methodName}': it is an override, and params comes from the base declaration. Options: target the base method.");
        }

        var hasParams = lastParam.Modifiers.Any(m => m.IsKind(SyntaxKind.ParamsKeyword));
        if (hasParams == addModifier)
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                UpdatedText = sourceText.ToString(),
                Message = $"The last parameter of '{methodName}' {(addModifier ? "already has" : "does not have")} params."
            };
        }

        FilePathWrapper declPath = document.FilePath ?? filePath;
        var rootByPath = new Dictionary<FilePathWrapper, SyntaxNode> { [declPath] = root };
        var documentByPath = new Dictionary<FilePathWrapper, Document> { [declPath] = document };
        var editNodesByPath = new Dictionary<FilePathWrapper, HashSet<SyntaxNode>> { [declPath] = [lastParam] };

        if (addModifier)
        {
            if (lastParam.Default != null || lastParam.Modifiers.Any(m => m.IsKind(SyntaxKind.RefKeyword) || m.IsKind(SyntaxKind.OutKeyword) || m.IsKind(SyntaxKind.InKeyword) || m.IsKind(SyntaxKind.ThisKeyword)))
            {
                throw new TargetIneligibleException($"Cannot add params to '{lastParam.Identifier.Text}': params cannot be combined with ref, out, in, this or a default value.");
            }

            var languageVersion = ((CSharpParseOptions)root.SyntaxTree.Options).LanguageVersion;
            if (!IsParamsEligibleType(symbol.Parameters[^1].Type, languageVersion))
            {
                throw new TargetIneligibleException($"Cannot add params to '{lastParam.Identifier.Text}': type '{lastParam.Type}' is not a one-dimensional array{(languageVersion >= LanguageVersion.CSharp13 ? " or a supported collection type" : "")}.");
            }
        }
        else
        {
            await RequireNoExpandedCallSitesAsync(symbol, solution, cancellationToken);

            // Overrides repeat the modifier; leaving it there would not compile once the base drops it.
            foreach (var reference in (await SymbolFinder.FindOverridesAsync(symbol, solution, cancellationToken: cancellationToken)).SelectMany(o => o.DeclaringSyntaxReferences))
            {
                var overrideDoc = solution.GetDocument(reference.SyntaxTree);
                if (overrideDoc?.FilePath == null)
                {
                    continue;
                }

                FilePathWrapper overridePath = overrideDoc.FilePath;
                if (!rootByPath.TryGetValue(overridePath, out var overrideRoot))
                {
                    overrideRoot = await reference.SyntaxTree.GetRootAsync(cancellationToken);
                    rootByPath[overridePath] = overrideRoot;
                    documentByPath[overridePath] = overrideDoc;
                    editNodesByPath[overridePath] = [];
                }

                if (overrideRoot.FindNode(reference.Span) is MethodDeclarationSyntax { ParameterList.Parameters: [.., var overrideLast] }
                    && overrideLast.Modifiers.Any(m => m.IsKind(SyntaxKind.ParamsKeyword)))
                {
                    editNodesByPath[overridePath].Add(overrideLast);
                }
            }
        }

        var result = new DocumentChangeSet();
        foreach (var (path, nodes) in editNodesByPath)
        {
            if (nodes.Count == 0)
            {
                continue;
            }

            var fileDocument = documentByPath[path];
            var newRoot = rootByPath[path].ReplaceNodes(nodes, (_, rewritten) =>
            {
                var parameter = (ParameterSyntax)rewritten;
                var modifiers = addModifier
                    ? parameter.WithoutLeadingTrivia().Modifiers.Insert(0, SyntaxFactory.Token(default, SyntaxKind.ParamsKeyword, SyntaxFactory.TriviaList(SyntaxFactory.Space)))
                    : SyntaxFactory.TokenList(parameter.Modifiers.Where(m => !m.IsKind(SyntaxKind.ParamsKeyword)));
                return parameter.WithoutLeadingTrivia().WithModifiers(modifiers).WithLeadingTrivia(parameter.GetLeadingTrivia()).WithAdditionalAnnotations(Formatter.Annotation);
            });
            var formatted = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(fileDocument, newRoot, await _workspaceManager.ResolveEolAsync(fileDocument, cancellationToken), cancellationToken);
            result[path.Equals(declPath) ? filePath : path] = (await formatted.GetTextAsync(cancellationToken)).ToString();
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = result[filePath],
            Changes = result,
            Message = $"{(addModifier ? "Added params to" : "Removed params from")} '{lastParam.Identifier.Text}' of '{methodName}'."
        };
    }

    private static bool IsParamsEligibleType(ITypeSymbol type, LanguageVersion languageVersion)
    {
        if (type is IArrayTypeSymbol array)
        {
            return array.Rank == 1;
        }

        if (languageVersion < LanguageVersion.CSharp13 || type.SpecialType == SpecialType.System_String)
        {
            return false;
        }

        return type.OriginalDefinition.ToDisplayString() is "System.Span<T>" or "System.ReadOnlySpan<T>"
                or "System.Collections.Generic.IEnumerable<T>" or "System.Collections.Generic.IReadOnlyCollection<T>"
                or "System.Collections.Generic.IReadOnlyList<T>" or "System.Collections.Generic.ICollection<T>"
                or "System.Collections.Generic.IList<T>"
            || (type is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct, IsAbstract: false }
                && type.AllInterfaces.Any(i => i.SpecialType == SpecialType.System_Collections_IEnumerable));
    }

    // Calls that pass the params argument expanded (including passing nothing) stop compiling without the modifier.
    private static async Task RequireNoExpandedCallSitesAsync(IMethodSymbol symbol, Solution solution, CancellationToken cancellationToken)
    {
        var methodId = symbol.OriginalDefinition.GetDocumentationCommentId();
        var sites = new List<string>();
        var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
        foreach (var location in references.SelectMany(r => r.Locations))
        {
            var refRoot = await location.Document.GetSyntaxRootAsync(cancellationToken);
            var model = await location.Document.GetSemanticModelAsync(cancellationToken);
            if (refRoot == null || model == null)
            {
                continue;
            }

            var span = location.Location.SourceSpan;
            var invocation = refRoot.FindNode(span, getInnermostNodeForTie: true).AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstInOrderOrDefault(i => i.Expression.Span.Contains(span));
            if (invocation == null || model.GetOperation(invocation, cancellationToken) is not Microsoft.CodeAnalysis.Operations.IInvocationOperation operation)
            {
                continue;
            }

            // A call bound to an interface member keeps that member's own params, so only this method's chain counts.
            var bound = false;
            for (var target = operation.TargetMethod.ReducedFrom ?? operation.TargetMethod; target != null && !bound; target = target.OverriddenMethod)
            {
                bound = target.OriginalDefinition.GetDocumentationCommentId() == methodId;
            }

            if (bound && operation.Arguments.Any(a => a.ArgumentKind is Microsoft.CodeAnalysis.Operations.ArgumentKind.ParamArray or Microsoft.CodeAnalysis.Operations.ArgumentKind.ParamCollection))
            {
                sites.Add($"{location.Document.FilePath}:{location.Location.GetLineSpan().StartLinePosition.Line + 1}");
            }
        }

        if (sites.Count > 0)
        {
            var more = sites.Count > 5 ? $" and {sites.Count - 5} more" : string.Empty;
            throw new TargetIneligibleException($"Cannot remove params from '{symbol.Name}': {sites.Count} call site(s) pass the arguments expanded: {string.Join(", ", sites.Take(5))}{more}. Options: pass an explicit array or collection at those sites first, or keep params.");
        }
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

    /// <summary>The same check over explicit scopes (a primary constructor's parameters are in scope in the whole type declaration). No scopes means no uses. A use <paramref name="isDropped"/> accepts is not counted.</summary>
    internal static string? RefuseWhenRemovedParameterIsStillUsed(SemanticModel semanticModel, IReadOnlyList<SyntaxNode> scopes, IReadOnlyList<ParameterSyntax> originalParams, IReadOnlyCollection<int> keptIndexes, string methodName, CancellationToken cancellationToken, Func<SyntaxNode, bool>? isDropped = null)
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

                    if (SymbolEqualityComparer.Default.Equals(semanticModel.GetSymbolInfo(identifier, cancellationToken).Symbol, parameterSymbol)
                        && isDropped?.Invoke(identifier) != true)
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
}

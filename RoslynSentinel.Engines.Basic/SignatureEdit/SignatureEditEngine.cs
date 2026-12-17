using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.EditValidation;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core.Hints;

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

        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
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
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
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
    public async Task<List<ConstructorParameterInfo>> GetConstructorParametersAsync(FilePathWrapper filePath, string className, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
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
            return [];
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

        return result;
    }

    /// <summary>
    /// Lists a method's parameters. methodName is resolved via SyntaxTargetResolver.ResolveCandidates, so
    /// contextSnippet/lineBefore/lineAfter disambiguate overloads the same way every other
    /// member-targeting tool does.
    /// </summary>
    public async Task<List<MethodParameterInfo>> GetMethodParametersAsync(FilePathWrapper filePath, string methodName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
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
            throw new NotFoundException($"{methodMiss.Message} Searched: method declarations matching this name and the contextSnippet/lineBefore/lineAfter filter. {ToolCallHint.Call("Search", ("mode", "text"), ("query", methodName))} finds the name as text.", MissingTargetKinds.Method, methodName) { Facts = methodMiss.Facts };
        }

        return methodDecl.ParameterList.Parameters.Select(p => new MethodParameterInfo(p.Identifier.Text, p.Type?.ToString() ?? "", p.Default?.Value.ToString())).ToList();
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

        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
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
            throw new TargetIneligibleException($"Cannot edit: '{methodName}' already has a parameter named '{paramName}'. Choose a different paramName, or call {ToolCallHint.Call("GetMethodSource", ("filePath", filePath.ToString()), ("methodName", methodName))} to see its current parameters.");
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
            throw new TargetIneligibleException($"Cannot remove '{paramName}': MethodSignature(remove) only supports the last parameter (currently '{lastParam.Identifier.Text}') - removing an earlier parameter would require reordering every call site's remaining positional arguments, which cannot always be done safely."); // hint-ok: prose naming the MethodSignature(remove) capability, not a call to make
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

    public async Task<DocumentEditResult> ChangeAccessibilityAsync(FilePathWrapper filePath, string targetName, AccessibilityLevel accessibility, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        MemberDeclarationSyntax? target = null;
        var memberCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, targetName, cancellationToken)
            .Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum or CandidateKind.EnumMember)).ToList();
        target = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode), filePath: filePath.ToString())?.Node as MemberDeclarationSyntax;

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

    /// <summary>
    /// Adds or removes the <c>params</c> modifier on a method's last parameter. Adding requires an array (or, from
    /// C# 13, a collection) type. Removing also strips it from overrides and is refused while a call site passes
    /// expanded arguments, because that call would stop compiling.
    /// </summary>
    public async Task<DocumentEditResult> AddRemoveParamsAsync(FilePathWrapper filePath, string methodName, bool addModifier = true, string? paramName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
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
    /// The method or constructor ChangeSignatureAsync would edit for these arguments (null when none matches), resolved exactly as ChangeSignatureAsync does:
    /// an ambiguous name or an unmatched snippet throws the usual typed error.
    /// </summary>
    internal static async Task<BaseMethodDeclarationSyntax?> FindChangeSignatureTargetAsync(Document document, CompilationUnitSyntax root, FilePathWrapper filePath, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken, string? containerName = null, string? signatureEntry = null)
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
        // A container and/or a signature entry narrows the matches (AND). Narrowing that empties a non-empty set is a not-found; an empty set is left as it was.
        var narrowedByFilter = false;
        if (!string.IsNullOrWhiteSpace(containerName) || signatureEntry is not null)
        {
            var filtered = methodMatches
                .Where(m => string.IsNullOrWhiteSpace(containerName) || SyntaxTargetResolver.ContainerMatches(m, containerName))
                .Where(m => signatureEntry is null || SignatureEntries.MatchesSignature(m, signatureEntry))
                .ToList();
            if (filtered.Count == 0 && methodMatches.Count > 0)
            {
                throw await BuildSignatureNarrowingMissAsync(document, methodName, filePath, containerName, signatureEntry, methodMatches, root, cancellationToken);
            }

            narrowedByFilter = methodMatches.Count > 0;
            methodMatches = filtered;
        }

        if (string.IsNullOrWhiteSpace(contextSnippet) && string.IsNullOrWhiteSpace(lineBefore) && string.IsNullOrWhiteSpace(lineAfter))
        {
            // No snippet: an interface member plus its implementation resolves to the interface member (its TargetIneligible refusal names the interface).
            var interfacePair = await FindInterfaceDeclarationOfPairAsync(document, methodMatches, cancellationToken);
            if (interfacePair is not null)
            {
                return interfacePair;
            }

            // No snippet: an ambiguous name stays Ambiguous, and the retry hint names the real narrowing parameter.
            return RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(methodMatches, "Method", methodName,
                retryCall: firstLine => ToolCallHint.Call("ChangeSignature", ("filePath", filePath.ToString()), ("methodName", methodName), ("contextSnippet", firstLine)));
        }

        // A snippet selects the overload/constructor whose declaration contains it; none or several is the usual snippet error, never a first pick.
        var sourceText = await document.GetTextAsync(cancellationToken);
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Method or CandidateKind.Constructor).ToList();
        if (narrowedByFilter)
        {
            candidates = candidates.Where(c => c.Node is BaseMethodDeclarationSyntax declaration && methodMatches.Contains(declaration)).ToList();
        }
        return SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (c, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(c, matches, failureMode))?.Node as BaseMethodDeclarationSyntax;
    }

    /// <summary>
    /// The not-found error for a container or signature entry that matches none of the declarations named methodName: names the declared signatures,
    /// gives the next call and attaches the declarations as candidates. Nothing is changed.
    /// </summary>
    private static async Task<NotFoundException> BuildSignatureNarrowingMissAsync(Document document, string methodName, FilePathWrapper filePath, string? containerName, string? signatureEntry, IReadOnlyList<BaseMethodDeclarationSyntax> unfilteredMatches, CompilationUnitSyntax root, CancellationToken cancellationToken)
    {
        var target = $"'{methodName}'"
            + (string.IsNullOrWhiteSpace(containerName) ? string.Empty : $" in '{containerName}'")
            + (signatureEntry is null ? string.Empty : $" with signature '{signatureEntry}'");
        var declared = string.Join("; ", unfilteredMatches.Select(SignatureEntries.SignatureEntryOf).OfType<string>());
        var primaryNote = ChangeSignaturePrimaryConstructor.FindTypeWithPrimaryConstructor(root, methodName) is not null
            ? " The primary constructor is not selectable by signature (the signatures listed are of declared constructors)."
            : string.Empty;
        var hasContainer = !string.IsNullOrWhiteSpace(containerName);
        var scoped = hasContainer
            ? unfilteredMatches.Where(m => SyntaxTargetResolver.ContainerMatches(m, containerName!)).ToList()
            : unfilteredMatches.ToList();
        var pool = scoped.Count > 0 ? scoped : unfilteredMatches;
        // The retry offers a signature only when exactly one declaration in the pool carries it, and keeps containerName only when it narrowed the pool (as GetMethodSource does).
        var uniqueEntry = pool.Select(SignatureEntries.SignatureEntryOf).OfType<string>()
            .FirstInOrderOrDefault(entry => pool.Count(m => SignatureEntries.MatchesSignature(m, entry)) == 1);
        var retryPairs = new List<(string Name, string Value)> { ("filePath", filePath.ToString()) };
        if (hasContainer && scoped.Count > 0)
        {
            retryPairs.Add(("containerName", containerName!));
        }
        retryPairs.Add(("methodName", uniqueEntry ?? methodName));
        var next = ToolCallHint.Call("ChangeSignature", retryPairs.ToArray());
        var sourceText = await document.GetTextAsync(cancellationToken);
        var described = unfilteredMatches.Select(m => SyntaxTargetResolver.DescribeNode(m, methodName, sourceText)).ToList();
        var candidates = SyntaxTargetResolver.BuildDeclarationCandidates(described, sourceText, filePath.ToString());
        return new NotFoundException($"No declaration matches {target} in '{filePath}'. Declared signatures: {declared}.{primaryNote} Nothing was changed. Next: {next}", MissingTargetKinds.Method, methodName, candidates: candidates);
    }

    /// <summary>
    /// The interface method when the matches are one interface declaration plus its implementations (explicit implementations included),
    /// so the pair resolves to the interface member whichever declaration comes first; null otherwise.
    /// </summary>
    private static async Task<BaseMethodDeclarationSyntax?> FindInterfaceDeclarationOfPairAsync(Document document, IReadOnlyList<BaseMethodDeclarationSyntax> matches, CancellationToken cancellationToken)
    {
        if (matches.Count < 2)
        {
            return null;
        }

        var interfaceMatches = matches.Where(m => m.Parent is InterfaceDeclarationSyntax).ToList();
        if (interfaceMatches is not [var interfaceMethod])
        {
            return null;
        }

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (semanticModel is null)
        {
            return null;
        }

        if (semanticModel.GetDeclaredSymbol(interfaceMethod, cancellationToken) is not IMethodSymbol interfaceSymbol)
        {
            return null;
        }

        foreach (var match in matches)
        {
            if (ReferenceEquals(match, interfaceMethod))
            {
                continue;
            }

            var implementation = semanticModel.GetDeclaredSymbol(match, cancellationToken);
            var implemented = implementation?.ContainingType?.FindImplementationForInterfaceMember(interfaceSymbol);
            if (implementation is null || !SymbolEqualityComparer.Default.Equals(implemented, implementation))
            {
                return null;
            }
        }

        return interfaceMethod;
    }

    /// <summary>
    /// How many parameters the method or constructor ChangeSignatureAsync would edit declares today, whether it is a constructor, and each parameter's declared type text and
    /// name in order (null when the target is not found), read from the committed solution. Call it before the change is applied; the tool uses it to say whether a change
    /// removed a parameter and to refuse an entry that asks to retype a kept parameter.
    /// </summary>
    public async Task<ChangeSignatureTargetShape?> GetChangeSignatureTargetShapeAsync(FilePathWrapper filePath, string methodName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default, string? containerName = null, string? signatureEntry = null)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        if (await document.GetSyntaxRootAsync(cancellationToken) is not CompilationUnitSyntax root)
        {
            return null;
        }

        var target = await FindChangeSignatureTargetAsync(document, root, filePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken, containerName: containerName, signatureEntry: signatureEntry);
        if (target is null)
        {
            return null;
        }

        return new ChangeSignatureTargetShape(target is ConstructorDeclarationSyntax, DescribeParameters(target.ParameterList));
    }

    /// <summary>
    /// The member ChangeSignatureAsync would edit for these arguments, as a symbol on the committed solution; null when nothing matches.
    /// The lookup, and the typed errors for an ambiguous name or an unmatched snippet, are those of ChangeSignatureAsync.
    /// </summary>
    public async Task<ChangeSignatureTarget?> ResolveChangeSignatureTargetAsync(FilePathWrapper filePath, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, string? containerName, string? signatureEntry, CancellationToken cancellationToken)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (await document.GetSyntaxRootAsync(cancellationToken) is not CompilationUnitSyntax root || semanticModel is null)
        {
            return null;
        }

        var (methodDecl, primaryType) = await FindMethodOrPrimaryConstructorAsync(document, root, filePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken, containerName, signatureEntry);
        if (methodDecl is null && primaryType is null)
        {
            return null;
        }

        var symbol = primaryType is null
            ? semanticModel.GetDeclaredSymbol(methodDecl!, cancellationToken) as IMethodSymbol
            : ChangeSignaturePrimaryConstructor.ResolvePrimaryConstructor(semanticModel, primaryType, cancellationToken);
        if (symbol?.GetDocumentationCommentId() is not { } docCommentId)
        {
            return null;
        }

        var parameterList = (methodDecl?.ParameterList ?? primaryType!.ParameterList)!;
        return new ChangeSignatureTarget(solution, symbol, docCommentId, symbol.MethodKind == MethodKind.Constructor, DescribeParameters(parameterList));
    }

    private static List<MethodParameterInfo> DescribeParameters(BaseParameterListSyntax parameterList) =>
        parameterList.Parameters.Select(p => new MethodParameterInfo(p.Identifier.Text, p.Type?.ToString() ?? string.Empty, p.Default?.Value.ToString())).ToList();

    /// <summary>
    /// The method or constructor declaration ChangeSignature edits for these arguments or, when no declaration has that name, the type
    /// whose primary constructor carries the parameter list. Both are null when nothing matches.
    /// </summary>
    private static async Task<(BaseMethodDeclarationSyntax? Method, TypeDeclarationSyntax? PrimaryType)> FindMethodOrPrimaryConstructorAsync(Document document, CompilationUnitSyntax root, FilePathWrapper filePath, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken, string? containerName, string? signatureEntry)
    {
        var methodDecl = await FindChangeSignatureTargetAsync(document, root, filePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken, containerName: containerName, signatureEntry: signatureEntry);
        if (methodDecl != null)
        {
            return (methodDecl, null);
        }

        var primaryType = ChangeSignaturePrimaryConstructor.FindTypeWithPrimaryConstructor(root, methodName, containerName, await document.GetTextAsync(cancellationToken), contextSnippet);
        if (primaryType != null && signatureEntry is not null)
        {
            throw new NotFoundException($"Type '{methodName}' is a primary constructor with parameters {primaryType.ParameterList?.ToString() ?? "()"}. Parameter types in methodName select only declared methods and constructors. Nothing was changed. The same call with methodName '{methodName}' (no parameter types) edits the primary constructor. Next: {ToolCallHint.Call("ChangeSignature", ("filePath", filePath.ToString()), ("methodName", methodName))}", MissingTargetKinds.Method, methodName);
        }

        return (null, primaryType);
    }

    // TODO: fold ChangeSignatureAsync and RemoveMethodParameterAsync overlap (see RemoveMethodParameterAsync doc comment)
    public async Task<ChangeSignatureResult> ChangeSignatureAsync(FilePathWrapper filePath, string methodName, IReadOnlyList<SignatureParameterSpec> parameters, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default, ChangeSignatureOldSignature oldSignature = ChangeSignatureOldSignature.auto, string? containerName = null, string? signatureEntry = null, RenamedSignatureRequest? renamedBase = null)
    {
        // oldSignature auto is resolved to remove or keepAsDeprecatedWrapper (wrapperMode, below) once the call sites are planned and BEFORE anything is
        // written, so a dry run and the real apply (same planning pass) report the same outcome.
        var keepRequested = oldSignature == ChangeSignatureOldSignature.keepAsDeprecatedWrapper;
        var autoRequested = oldSignature == ChangeSignatureOldSignature.auto;
        // Every early exit names its reason: an empty result with no Error reads to the caller as a successful no-op.
        static ChangeSignatureResult Refuse(string error) => new(new DocumentChangeSet(), new List<SkippedCallSite>(), error);

        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var committed = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        // With renamedBase every text is read, planned from and checked on the solution the rename stage produced.
        var solution = renamedBase?.Solution ?? committed;
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (root == null || semanticModel == null)
        {
            return Refuse($"Could not load the syntax tree or semantic model for '{filePath}'. Nothing was changed.");
        }

        // No method or constructor declaration of that name: the target may be a type with a primary constructor, whose parameter list sits on the type. It is edited
        // through the same planner as an ordinary constructor (call sites, defaults, the call-binding gate); only the declaration, the removed-parameter scope and the
        // wrapper (a primary constructor cannot carry one) differ, and a record is decided by RecordPolicyRefusal.
        // The renamed solution need not match the caller's snippet or signature, so there the target is found by its documentation comment id.
        var (methodDecl, primaryType) = renamedBase is null
            ? await FindMethodOrPrimaryConstructorAsync(document, root, filePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken, containerName, signatureEntry)
            : await ChangeSignatureRenamedBase.LocateAsync(document, renamedBase.TargetDocCommentId, cancellationToken);
        if (methodDecl == null)
        {
            if (primaryType != null)
            {
                if (ChangeSignaturePrimaryConstructor.RecordPolicyRefusal(primaryType, parameters) is { } recordRefusal)
                {
                    return Refuse(ChangeSignatureRenamedBase.Restore(recordRefusal, renamedBase));
                }
            }
            else
            {
                var fileMethodNames = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(methodNode => methodNode.Identifier.Text);
                var fileCtorNames = root.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Select(ctorNode => ctorNode.Identifier.Text);
                var detail = RoslynSentinel.Engines.Core.NotFound.DeclarationNotFound.Describe("method or constructor", nameof(methodName), methodName, fileMethodNames.Concat(fileCtorNames), filePath.ToString());
                return Refuse($"Method or constructor '{methodName}' was not found in '{filePath}' (a constructor is matched by its class name). Nothing was changed. " + detail.Message) with { Facts = detail.Facts };
            }
        }

        // The parameter list being edited: the method's or constructor's own, or the primary constructor's on the type.
        var declaredParameterList = (methodDecl?.ParameterList ?? primaryType!.ParameterList)!;

        var declaredSymbol = primaryType is null
            ? semanticModel.GetDeclaredSymbol(methodDecl!, cancellationToken) as IMethodSymbol
            : ChangeSignaturePrimaryConstructor.ResolvePrimaryConstructor(semanticModel, primaryType, cancellationToken);
        if (declaredSymbol is null)
        {
            // Without the symbol no call site can be found, and editing only the declaration would break them.
            return Refuse($"Could not resolve '{methodName}' to a method or constructor symbol, so its call sites cannot be found. Nothing was changed.");
        }

        var originalParams = declaredParameterList.Parameters.ToList();
        if (methodDecl is ConstructorDeclarationSyntax staticConstructor && staticConstructor.Modifiers.Any(SyntaxKind.StaticKeyword))
        {
            return Refuse($"'{methodName}' is a static constructor: it takes no parameters, so there is no signature to change. Nothing was changed. Narrow the target to an instance constructor with contextSnippet.");
        }

        if (originalParams.Count == 0)
        {
            // Thrown, not returned: a deliberate refusal of this target maps to TargetIneligible (nothing has been planned or written yet).
            throw new TargetIneligibleException($"'{methodName}' declares no parameters, and ChangeSignature cannot add a parameter to a parameterless method. Nothing was changed. Edit the declaration and its call sites directly."); // hint-ok: names the tool in prose, not a call to make
        }

        if (parameters.Count == 0)
        {
            throw new TargetIneligibleException("The parameters list is empty, and ChangeSignature does not remove every parameter in one call. Nothing was changed. Edit the declaration and its call sites directly."); // hint-ok: names the tool in prose, not a call to make
        }

        // Validate: every ExistingParameterSpec.OriginalIndex must be in range and referenced at most once.
        var existingIndexes = parameters.OfType<ExistingParameterSpec>().Select(e => e.OriginalIndex).ToList();
        if (existingIndexes.Any(i => i < 0 || i >= originalParams.Count) || existingIndexes.Distinct().Count() != existingIndexes.Count)
        {
            return Refuse($"parameters contains an originalIndex that is out of range or used more than once. '{methodName}' has {originalParams.Count} parameter(s), so valid originalIndex values are 0..{originalParams.Count - 1}, each used at most once. Nothing was changed.");
        }

        // Every declaration the new parameter list is written to: the target's own, plus its overrides, base declarations, interface members and implementations.
        var hierarchy = await ChangeSignatureHierarchy.FindAsync(solution, declaredSymbol, cancellationToken);
        if (hierarchy.Refusal is not null)
        {
            return Refuse(hierarchy.Refusal);
        }

        // Single pass: every edit in a file (parameter lists and call sites) is planned against ONE original root per file path and applied
        // with one ReplaceNodes, so no edit can shift the span of another (re-locating a call site by span after an earlier edit missed the
        // second site in the same document). The target's file is keyed by the document's own FilePath (not the caller-supplied filePath,
        // which may be a bare file name) so call sites in the same file land on the same entry.
        FilePathWrapper declPath = document.FilePath ?? filePath;
        var rootByPath = new Dictionary<FilePathWrapper, SyntaxNode> { [declPath] = root };
        var documentByPath = new Dictionary<FilePathWrapper, Document> { [declPath] = document };
        var modelByPath = new Dictionary<FilePathWrapper, SemanticModel> { [declPath] = semanticModel };
        // Declaring files are in the write set even when they hold no call site.
        var declarations = await ChangeSignatureHierarchy.OntoRootsAsync(hierarchy.Declarations, rootByPath, documentByPath, modelByPath, cancellationToken);
        if (declarations is null)
        {
            return Refuse($"Could not load every declaration of '{methodName}', so its parameter list cannot be changed across them. Nothing was changed.");
        }

        var changedDeclarations = new Dictionary<ISymbol, HierarchyDeclaration>(SymbolEqualityComparer.Default);
        foreach (var declaration in declarations)
        {
            changedDeclarations.TryAdd(declaration.Symbol.OriginalDefinition, declaration);
        }

        // A removed parameter (an existing one absent from the new list) a body still uses would leave CS0103 behind: refuse before anything is planned, in every oldSignature mode.
        foreach (var declaration in declarations)
        {
            var declarationModel = modelByPath[(FilePathWrapper)declaration.Document.FilePath!];
            if (ChangeSignatureHierarchy.RemovedParameterUseRefusal(declaration, declarationModel, changedDeclarations, existingIndexes, methodName, cancellationToken) is { } removedParameterStillUsed)
            {
                throw new TargetIneligibleException(ChangeSignatureRenamedBase.Restore(removedParameterStillUsed, renamedBase));
            }
        }

        // A new parameter's defaultValue is its declaration default and, where the parameter ends up required, the fill-in argument of every call site, so a new parameter
        // without one is refused up front (keepAsDeprecatedWrapper refuses it in Prepare with the wrapper-specific text).
        if (!keepRequested && parameters.OfType<NewParameterSpec>().FirstInOrderOrDefault(s => string.IsNullOrWhiteSpace(s.DefaultValueExpression)) is { } noDefault)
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
                if (keepRequested && declarations.Count > 1)
                {
                    return Refuse(ChangeSignatureMessages.WrapperAcrossDeclarations(methodName, ToolCallHint.Call("ChangeSignature", ("oldSignature", "remove"))));
                }

                (oldSignatureText, newSignatureText) = (prepared.OldSignature, prepared.NewSignature);
            }
        }

        // A new parameter's defaultValue that names something (_logger, Instance, DateTime.UtcNow) is copied into every call site as its fill-in argument, so it must bind in that
        // site's scope; a site where it does not is unmigratable for this change (skipped below). One that is not a compile-time constant cannot be a declaration default either.
        var newDefaults = ChangeSignatureWrapper.AnalyzeNewDefaults(semanticModel, declaredParameterList, methodDecl is null ? ChangeSignaturePrimaryConstructor.ScopePosition(primaryType!) : ChangeSignatureWrapper.ScopePosition(methodDecl), parameters);
        var scopeCheckedDefaults = newDefaults.Where(d => d.NeedsScopeCheck).ToList();
        var nonConstantDefaultSlots = newDefaults.Where(d => !d.IsConstant).Select(d => d.Slot).ToHashSet();

        // Per call site the argument list is planned twice, because the old-signature decision (wrapperMode, below) is only made once every site is planned and it changes which
        // new parameters the declaration makes optional: Optional is the plan for a change without a wrapper, Filled the one with a wrapper (every new parameter required). A plan
        // is null when its variant leaves the call exactly as written (that call is not edited, not even formatted) or the variant is not needed for this oldSignature.
        var callSitePlansByPath = rootByPath.Keys.ToDictionary(path => path, _ => new Dictionary<SyntaxNode, (List<(int SrcIndex, ExpressionSyntax? Literal, string? Name)>? Optional, List<(int SrcIndex, ExpressionSyntax? Literal, string? Name)>? Filled)>());
        var skippedCallSites = new List<SkippedCallSite>();
        // Per call with a renamed named argument, the old names it takes if it stays on a wrapper (which keeps the old parameter names).
        var oldArgumentNames = new Dictionary<SyntaxNode, Dictionary<int, string>>();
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

            // The same location can be reported for more than one declaration of the hierarchy, or once per project that links the file.
            var seenReferences = new HashSet<(FilePathWrapper Path, Microsoft.CodeAnalysis.Text.TextSpan Span)>();
            foreach (var referenceGroup in referenceGroups)
            {
                foreach (var (refDoc, span) in referenceGroup)
                {
                    var refDocPath = (FilePathWrapper)refDoc.FilePath!;
                    if (!seenReferences.Add((refDocPath, span)))
                    {
                        continue;
                    }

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

                    // One model per path: it must belong to the same tree as the root kept for that path.
                    if (!modelByPath.TryGetValue(refDocPath, out var refSemanticModel))
                    {
                        refSemanticModel = await documentByPath[refDocPath].GetSemanticModelAsync(cancellationToken);
                        if (refSemanticModel == null)
                        {
                            continue;
                        }

                        modelByPath[refDocPath] = refSemanticModel;
                    }

                    var refLineNumber = refRoot.SyntaxTree.GetLineSpan(span, cancellationToken: cancellationToken).StartLinePosition.Line + 1;
                    // A reference inside a doc comment is a cref, not a call: FindToken without findInsideTrivia would land on the token the comment is attached to. A cref
                    // with a parameter list is rewritten from the new signature (it would stop binding, CS1574/CS1580); a name-only cref binds by name and stays as written.
                    var crefToken = refRoot.FindToken(span.Start, findInsideTrivia: true);
                    if (crefToken.Parent?.AncestorsAndSelf().OfType<NameMemberCrefSyntax>().FirstInOrderOrDefault() is { } crefMember && crefMember.Name.Span.Contains(crefToken.Span))
                    {
                        if (crefMember.Parameters is not { } crefParameters)
                        {
                            continue;
                        }

                        var crefSymbol = refSemanticModel.GetSymbolInfo(crefMember, cancellationToken).Symbol as IMethodSymbol;
                        if (crefSymbol == null || !changedDeclarations.TryGetValue(crefSymbol.OriginalDefinition, out var crefTarget))
                        {
                            continue;
                        }

                        // The types are those of the declaration the cref names (a generic override spells them differently).
                        var newCrefParameters = BuildCrefParameterList(crefParameters, parameters, crefTarget.ParameterList.Parameters.ToList(), modelByPath[(FilePathWrapper)crefTarget.Document.FilePath!], crefTarget.ParameterList.SpanStart);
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
                    if (renamedBase is not null && oldSignature != ChangeSignatureOldSignature.remove)
                    {
                        var callArguments = invocation switch
                        {
                            InvocationExpressionSyntax inv => inv.ArgumentList.Arguments,
                            BaseObjectCreationExpressionSyntax obj => obj.ArgumentList!.Arguments,
                            ConstructorInitializerSyntax init => init.ArgumentList.Arguments,
                            PrimaryConstructorBaseTypeSyntax primaryBase => primaryBase.ArgumentList.Arguments,
                            _ => default
                        };
                        var onWrapper = ChangeSignatureRenamedBase.NamesOnWrapper(callArguments, boundMethod, receiverOffset, renamedBase.OldNames);
                        if (onWrapper.Count > 0)
                        {
                            oldArgumentNames[invocation] = onWrapper;
                        }
                    }

                    if (receiverOffset == 1 && !(parameters is [ExistingParameterSpec { OriginalIndex: 0 }, ..]))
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
                            var namedParam = boundMethod.Parameters.ExactlyOneOrDefault(p => p.Name == arg.NameColon.Name.Identifier.Text);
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
                        .FirstInOrderOrDefault(check => check.Problem is not null);
                    if (unboundDefault.Problem is not null)
                    {
                        skippedCallSites.Add(new SkippedCallSite(refDocPath, refLineNumber, $"defaultValue '{unboundDefault.Default.Text}' of new parameter '{unboundDefault.Default.Name}' does not bind in this scope: {unboundDefault.Problem}."));
                        continue;
                    }

                    // Build the new argument list in new-parameter order (PlanCallSiteArguments). An omitted optional parameter stays omitted and a later argument is then written
                    // named (`loopLatch: latch`); a named argument stays named. A new parameter is NOT written into the call when the declaration makes it optional (the call
                    // omits it and keeps compiling); it is filled with its defaultValue only when it ends up required (wrapper mode, a required parameter after it, or a non-constant
                    // default). Only a params argument, which cannot be named, still gets every earlier omitted slot materialized. Decided: no per-call flag.
                    // The plans are computed for the variants this oldSignature can still end up as (remove: no wrapper, keepAsDeprecatedWrapper: wrapper, auto: either), and the
                    // site is skipped when any of them cannot be planned.
                    List<(int SrcIndex, ExpressionSyntax? Literal, string? Name)>? optionalPlan = null;
                    List<(int SrcIndex, ExpressionSyntax? Literal, string? Name)>? filledPlan = null;
                    string? planSkipReason = null;
                    // Names, defaults and required slots are those of the declaration this call binds to, which may differ across the hierarchy.
                    var boundDeclaredParams = ChangeSignatureHierarchy.BoundParameters(boundMethod, changedDeclarations, originalParams);
                    var boundHasParams = boundMethod.Parameters is [.., { IsParams: true }];
                    if (!keepRequested)
                    {
                        var optionalSlots = ClassifySlots(parameters, boundDeclaredParams, nonConstantDefaultSlots, wrapperMode: false);
                        (optionalPlan, planSkipReason) = PlanCallSiteArguments(parameters, boundDeclaredParams, boundHasParams, argsByOriginalIndex, arguments, paramsExtraIndexes, receiverOffset, paramsOrdinal, optionalSlots.AddedRequired, optionalSlots.DefaultDropped);
                    }

                    if (planSkipReason is null && oldSignature != ChangeSignatureOldSignature.remove)
                    {
                        var filledSlots = ClassifySlots(parameters, boundDeclaredParams, nonConstantDefaultSlots, wrapperMode: true);
                        (filledPlan, planSkipReason) = PlanCallSiteArguments(parameters, boundDeclaredParams, boundHasParams, argsByOriginalIndex, arguments, paramsExtraIndexes, receiverOffset, paramsOrdinal, filledSlots.AddedRequired, filledSlots.DefaultDropped);
                    }

                    if (planSkipReason is not null)
                    {
                        skippedCallSites.Add(new SkippedCallSite(refDocPath, refLineNumber, planSkipReason));
                        continue;
                    }

                    // Each plan is over the ORIGINAL node: every slot either carries over the argument at a given index of the (possibly already-rewritten) current argument
                    // list, or inserts a literal expression. Resolving carried arguments from the rewritten node at apply time keeps edits to call sites nested inside an
                    // argument (e.g. Process(Process(...), ...)). A call a plan would leave as written is stored as null: it is no edit, but it is still a planned site for the
                    // call-binding check (it binds to the new member).
                    var optionalEdit = optionalPlan != null && !LeavesCallUnchanged(optionalPlan, arguments) ? optionalPlan : null;
                    var filledEdit = filledPlan != null && !LeavesCallUnchanged(filledPlan, arguments) ? filledPlan : null;
                    if (callSitePlansByPath[refDocPath].TryAdd(invocation, (optionalEdit, filledEdit)))
                    {
                        plannedCallSiteLines.Add((refDocPath.ToString(), refLineNumber));
                        if (filledPlan != null)
                        {
                            migratedCallSites.Add(ChangeSignatureWrapper.DescribeMigratedCall(refDocPath, refLineNumber, invocation, arguments, filledPlan));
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
        var wrapperMode = keepRequested || (autoRequested && skippedCallSites.Count > 0 && wrapperRefusal is null && declarations.Count == 1);
        if (autoRequested && skippedCallSites is [var unmigrated, ..] && wrapperRefusal is null && declarations.Count > 1)
        {
            return new ChangeSignatureResult(new DocumentChangeSet(), skippedCallSites, ChangeSignatureMessages.MethodGroupInHierarchy($"{Path.GetFileName(unmigrated.FilePath)}:{unmigrated.LineNumber} ({unmigrated.Reason})"));
        }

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
        // required parameter are dropped on the new member in every mode (call sites that omitted them pass them explicitly; the wrapper keeps the old list and its defaults).
        // Keyed by the original parameter-list node; each declaration's list is built from its own parameters.
        var newLists = declarations.ToDictionary(
            declaration => declaration.ParameterList,
            declaration => ChangeSignatureHierarchy.BuildParameterList(declaration, parameters, nonConstantDefaultSlots, wrapperMode));

        static SeparatedSyntaxList<ArgumentSyntax> RebuildArguments(SeparatedSyntaxList<ArgumentSyntax> current, List<(int SrcIndex, ExpressionSyntax? Literal, string? Name)> plan)
        {
            // A carried argument keeps its ref/out/in keyword (dropping it would not compile) and is written under its parameter name when the plan names it (the colon carries its
            // own space, so a list that is not formatted needs no formatter pass). A multi-line call keeps its layout (RebuildListKeepingLayout).
            return RebuildListKeepingLayout(current, plan.Select(p =>
            {
                var nameColon = p.Name == null ? null : SyntaxFactory.NameColon(SyntaxFactory.IdentifierName(p.Name), SyntaxFactory.Token(SyntaxKind.ColonToken).WithTrailingTrivia(SyntaxFactory.Space));
                return p.Literal != null
                    ? (SyntaxFactory.Argument(nameColon, default, p.Literal), -1)
                    : (SyntaxFactory.Argument(nameColon, current[p.SrcIndex].RefKindKeyword, current[p.SrcIndex].Expression), p.SrcIndex);
            }).ToList());
        }

        // A multi-line list (the declaration's parameter list, a `: this(...)` / `: base(...)` argument list) keeps its layout from RebuildListKeepingLayout and every token it
        // adds carries its own whitespace, so it is not annotated for formatting: formatting a list that spans lines would also move a body brace on its closing line onto its
        // own line. A single-line list still takes the formatter (its separators need it).
        static ConstructorInitializerSyntax RebuildInitializer(ConstructorInitializerSyntax initializer, List<(int SrcIndex, ExpressionSyntax? Literal, string? Name)> plan)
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
            // A site whose plan for the old-signature outcome is null needs no edit (the call is already right as written); it is never looked up below.
            List<(int SrcIndex, ExpressionSyntax? Literal, string? Name)> PlanFor(SyntaxNode call) => (wrapperMode ? plans[call].Filled : plans[call].Optional)!;
            var nodes = plans.Where(site => (wrapperMode ? site.Value.Filled : site.Value.Optional) != null).Select(site => site.Key).ToList();
            nodes.AddRange(newLists.Keys.Where(list => list.SyntaxTree == rootByPath[path].SyntaxTree));
            // Calls this change leaves on the wrapper (no plan) write their named arguments with the old names.
            var leftOnWrapper = wrapperMode
                ? oldArgumentNames.Where(call => call.Key.SyntaxTree == rootByPath[path].SyntaxTree && !plans.ContainsKey(call.Key)).ToDictionary(call => call.Key, call => call.Value)
                : new Dictionary<SyntaxNode, Dictionary<int, string>>();
            nodes.AddRange(leftOnWrapper.Keys);
            SyntaxNode RewrittenList(ParameterListSyntax original)
            {
                // Only the target's list is annotated as the member a wrapper goes beside (a wrapper exists only for a single declaration).
                var list = original == declaredParameterList ? newLists[original].WithAdditionalAnnotations(memberAnnotation) : newLists[original];
                return ListKeepsLayout(original.Parameters) ? list : list.WithAdditionalAnnotations(Formatter.Annotation);
            }

            crefListsByPath.TryGetValue(path, out var crefListsInFile);
            if (crefListsInFile != null)
            {
                nodes.AddRange(crefListsInFile.Keys);
            }

            var newRoot = rootByPath[path].ReplaceNodes(nodes, (original, rewritten) => leftOnWrapper.TryGetValue(original, out var names) ? ChangeSignatureRenamedBase.WithArgumentNames(rewritten, names) : rewritten switch
            {
                ParameterListSyntax => RewrittenList((ParameterListSyntax)original),
                InvocationExpressionSyntax inv => inv.WithArgumentList(inv.ArgumentList.WithArguments(RebuildArguments(inv.ArgumentList.Arguments, PlanFor(original)))).WithAdditionalAnnotations(Formatter.Annotation),
                BaseObjectCreationExpressionSyntax obj => obj.WithArgumentList(obj.ArgumentList!.WithArguments(RebuildArguments(obj.ArgumentList.Arguments, PlanFor(original)))).WithAdditionalAnnotations(Formatter.Annotation),
                CrefParameterListSyntax => crefListsInFile![(CrefParameterListSyntax)original],
                ConstructorInitializerSyntax init => RebuildInitializer(init, PlanFor(original)),
                PrimaryConstructorBaseTypeSyntax primaryBase => primaryBase.WithArgumentList(primaryBase.ArgumentList.WithArguments(RebuildArguments(primaryBase.ArgumentList.Arguments, PlanFor(original)))).WithAdditionalAnnotations(Formatter.Annotation),
                _ => rewritten
            });
            var eol = await _workspaceManager.ResolveEolAsync(documentByPath[path], cancellationToken);
            if (wrapperMode && path.Equals(declPath))
            {
                // The wrapper (old signature, [Obsolete], forwards to the new member) lands right after the member in the SAME edit set, so it is
                // applied, validated and rolled back together with the call-site edits. A blank line before it and a line end after it come from the text.
                var newMember = newRoot.GetAnnotatedNodes(memberAnnotation).Select(n => n.Parent).OfType<BaseMethodDeclarationSyntax>().ExactlyOneOrDefault();
                var wrapperText = ChangeSignatureWrapper.BuildWrapperText(methodDecl!, declaredSymbol!, parameters, originalParams, newSignatureText, eol, renamedBase?.OldNames);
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
        var changedForCheck = declarations
            .Select(declaration => new ChangedDeclaration(declaration.Symbol, newLists[declaration.ParameterList], declaration.Document.FilePath!))
            .ToList();
        if (renamedBase is not null)
        {
            await ChangeSignatureRenamedBase.RefuseWhenPlaceholderRemainsAsync(committed, renamedBase, trialChanges, cancellationToken);
        }

        try
        {
            await RequireSignatureChangeKeepsCallBindingsAsync(solution, changedForCheck, methodName, trialChanges, wrapperMode, plannedCallSiteLines, skippedCallSites, cancellationToken);
        }
        catch (InvalidArgumentException ex) when (renamedBase is not null)
        {
            throw new InvalidArgumentException(ChangeSignatureRenamedBase.Restore(ex.Message, renamedBase));
        }

        // A call as it was before this change can still carry a placeholder in an argument the change drops.
        migratedCallSites = migratedCallSites
            .Select(site => site with { OldText = ChangeSignatureRenamedBase.Restore(site.OldText, renamedBase), NewText = ChangeSignatureRenamedBase.Restore(site.NewText, renamedBase) })
            .ToList();

        // ActivatorUtilities.CreateInstance(sp, args) and similar bind to no constructor, so they are not call sites above: they compile after the change and fail at runtime. Reported, never rewritten.
        var reflectiveSites = declaredSymbol is { MethodKind: MethodKind.Constructor }
            ? await ConstructionSiteFinder.FindReflectiveConstructionSitesAsync(solution, declaredSymbol.ContainingType, cancellationToken)
            : null;

        return wrapperMode
            ? new ChangeSignatureResult(result, skippedCallSites, null, migratedCallSites, oldSignatureText, newSignatureText, ChangeSignatureOldSignature.keepAsDeprecatedWrapper, reflectiveSites)
            : new ChangeSignatureResult(result, skippedCallSites, OldSignatureOutcome: ChangeSignatureOldSignature.remove, ReflectiveConstructionSites: reflectiveSites);
    }

    /// <summary>
    /// Which slots of the new parameter list are required in the declaration ChangeSignatureAsync writes, per slot. <c>AddedRequired</c>: a new parameter is
    /// declared without a default (wrapper mode, a required parameter after it, or a defaultValue that is not a compile-time constant). <c>DefaultDropped</c>: a kept
    /// parameter loses its default because a required parameter follows it (optional before required is CS1737); it is then required, so a call that omits it passes the original default. The declaration loop and the call-site
    /// planner both read this, so a call site omits a new parameter exactly when the declaration makes it optional.
    /// </summary>
    internal static (bool[] AddedRequired, bool[] DefaultDropped) ClassifySlots(IReadOnlyList<SignatureParameterSpec> parameters, IReadOnlyList<ParameterSyntax> originalParams, HashSet<int> nonConstantDefaultSlots, bool wrapperMode)
    {
        var addedRequired = new bool[parameters.Count];
        var defaultDropped = new bool[parameters.Count];
        var laterParameterRequired = false;
        for (var slot = parameters.Count - 1; slot >= 0; slot--)
        {
            if (parameters[slot] is ExistingParameterSpec keptSpec)
            {
                var kept = originalParams[keptSpec.OriginalIndex];
                if (kept.Default == null)
                {
                    laterParameterRequired |= !kept.Modifiers.Any(SyntaxKind.ParamsKeyword);
                }
                else if (laterParameterRequired)
                {
                    // An optional parameter in front of a required one is CS1737 in every mode, so it becomes required.
                    defaultDropped[slot] = true;
                }
            }
            else if (parameters[slot] is NewParameterSpec)
            {
                addedRequired[slot] = wrapperMode || laterParameterRequired || nonConstantDefaultSlots.Contains(slot);
                laterParameterRequired |= addedRequired[slot];
            }
        }

        return (addedRequired, defaultDropped);
    }

    /// <summary>
    /// Plans the new argument list of one call site as a list of slots, each either carrying the argument at <c>SrcIndex</c> of the call's current argument list or inserting
    /// <c>Literal</c> (SrcIndex -1); <c>Name</c> is the parameter name the argument is written under, or null for a positional one. An omitted optional parameter stays
    /// omitted, and every argument after such a gap is written named, so a later argument still binds to its own parameter. An argument that was named in the source stays
    /// named. A new parameter is written only when <paramref name="addedRequired"/> says its slot is required. A params argument cannot be named, so a call that passes
    /// one is written positionally: every omitted slot before it is materialized with its default value instead. Returns a skip reason (Plan null) when that cannot be done.
    /// </summary>
    private static (List<(int SrcIndex, ExpressionSyntax? Literal, string? Name)>? Plan, string? SkipReason) PlanCallSiteArguments(
        IReadOnlyList<SignatureParameterSpec> parameters,
        IReadOnlyList<ParameterSyntax> originalParams,
        bool hasParams,
        ArgumentSyntax?[] argsByOriginalIndex,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IReadOnlyList<int> paramsExtraIndexes,
        int receiverOffset,
        int paramsOrdinal,
        bool[] addedRequired,
        bool[] defaultDropped)
    {
        const string NoDefaultToMaterialize = "Call site omits a required argument for a parameter that must be materialized in its new position, and the original parameter has no default value to fall back on.";
        var slotCount = parameters.Count;
        var hasArgument = new bool[slotCount];
        var carried = new ArgumentSyntax?[slotCount];
        var literal = new ExpressionSyntax?[slotCount];
        var slotNames = new string[slotCount];
        var paramsSlot = -1;
        // A reduced extension call has no argument slot for the receiver (checked by the caller to stay parameter 0).
        for (var slot = receiverOffset; slot < slotCount; slot++)
        {
            if (parameters[slot] is ExistingParameterSpec existing)
            {
                var original = originalParams[existing.OriginalIndex];
                slotNames[slot] = original.Identifier.Text;
                if (argsByOriginalIndex[existing.OriginalIndex] is { } bound)
                {
                    carried[slot] = bound;
                    hasArgument[slot] = true;
                    // From the bound symbol: an override is a params method without writing the keyword.
                    if (hasParams && existing.OriginalIndex == paramsOrdinal)
                    {
                        paramsSlot = slot;
                    }
                }
                else if (defaultDropped[slot] && original.Default?.Value is { } droppedDefault)
                {
                    // The new declaration makes this parameter required, so the call must pass it: its original default goes in.
                    literal[slot] = droppedDefault;
                    hasArgument[slot] = true;
                }
            }
            else if (parameters[slot] is NewParameterSpec added)
            {
                slotNames[slot] = added.Name;
                if (addedRequired[slot])
                {
                    // (A defaultValue that names something was checked to bind at this site by the caller.)
                    literal[slot] = SyntaxFactory.ParseExpression(added.DefaultValueExpression);
                    hasArgument[slot] = true;
                }
            }
        }

        if (paramsSlot >= 0)
        {
            // Expanded params arguments cannot be named, so no gap may remain before the params slot: materialize every omitted one.
            for (var slot = receiverOffset; slot < paramsSlot; slot++)
            {
                if (hasArgument[slot])
                {
                    continue;
                }

                if (parameters[slot] is ExistingParameterSpec existing)
                {
                    var originalDefault = originalParams[existing.OriginalIndex].Default?.Value;
                    if (originalDefault == null)
                    {
                        return (null, NoDefaultToMaterialize);
                    }

                    literal[slot] = originalDefault;
                }
                else if (parameters[slot] is NewParameterSpec { DefaultValueExpression: { } newDefault } && !string.IsNullOrWhiteSpace(newDefault))
                {
                    literal[slot] = SyntaxFactory.ParseExpression(newDefault);
                }
                else
                {
                    return (null, NoDefaultToMaterialize);
                }

                hasArgument[slot] = true;
            }
        }
        else
        {
            // A required parameter the call omits before a later argument cannot be bridged by a name either: the call was not valid to begin with.
            var lastArgumentSlot = Array.FindLastIndex(hasArgument, has => has);
            for (var slot = receiverOffset; slot < lastArgumentSlot; slot++)
            {
                if (!hasArgument[slot] && parameters[slot] is ExistingParameterSpec existing
                    && originalParams[existing.OriginalIndex].Default is null
                    && !(hasParams && existing.OriginalIndex == paramsOrdinal))
                {
                    return (null, NoDefaultToMaterialize);
                }
            }
        }

        var plan = new List<(int SrcIndex, ExpressionSyntax? Literal, string? Name)>();
        var gapSeen = false;
        for (var slot = receiverOffset; slot < slotCount; slot++)
        {
            if (!hasArgument[slot])
            {
                gapSeen = true;
                continue;
            }

            // Named only where needed: after a gap, or where the source already named it. A call with a params argument is positional throughout.
            var name = paramsSlot < 0 && (gapSeen || carried[slot]?.NameColon != null) ? slotNames[slot] : null;
            if (carried[slot] is { } source)
            {
                plan.Add((arguments.IndexOf(source), null, name));
                if (parameters[slot] is ExistingParameterSpec { } boundSpec && boundSpec.OriginalIndex == paramsOrdinal)
                {
                    // The rest of an expanded params call follows its slot; when the params parameter is removed this branch is never
                    // reached, so all of its arguments go with it.
                    plan.AddRange(paramsExtraIndexes.Select(index => (index, (ExpressionSyntax?)null, (string?)null)));
                }
            }
            else
            {
                plan.Add((-1, literal[slot], name));
            }
        }

        return (plan, null);
    }

    /// <summary>True when rewriting the call with <paramref name="plan"/> would give back its current argument list: same arguments, same order, same names, nothing inserted.</summary>
    private static bool LeavesCallUnchanged(IReadOnlyList<(int SrcIndex, ExpressionSyntax? Literal, string? Name)> plan, SeparatedSyntaxList<ArgumentSyntax> arguments)
    {
        if (plan.Count != arguments.Count)
        {
            return false;
        }

        for (var index = 0; index < plan.Count; index++)
        {
            var (srcIndex, literal, name) = plan[index];
            if (literal != null || srcIndex != index || (name != null) != (arguments[index].NameColon != null)
                || (name != null && arguments[index].NameColon!.Name.Identifier.Text != name))
            {
                return false;
            }
        }

        return true;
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

            // A list with one original item has no separator to copy: the separator comma takes the line end that follows the open parenthesis, and every item copies the indentation of that one item.
            var singleOld = oldCount == 1;
            var ownLeading = sourceIndex >= 0 ? current[sourceIndex].GetLeadingTrivia() : default;
            var leading = ownLeading.Any(IsCommentTrivia) ? ownLeading.ToList()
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
                var separator = singleOld
                    ? SyntaxFactory.Token(SyntaxKind.CommaToken).WithTrailingTrivia(current[0].GetFirstToken().GetPreviousToken().TrailingTrivia.Where(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia)))
                    : current.GetSeparator(Math.Min(position, oldCount - 2));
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

    /// <summary>
    /// The final gate of ChangeSignatureAsync: applies the planned file texts to a trial solution, captures every call of the changed
    /// member's name there and in the original, and refuses the whole change (before anything is written) when a call would bind to a
    /// different method than the plan accounts for, or when the check itself cannot run. Skipped only when the trial has compile errors of
    /// its own: the write's compile gate reports those with their real cause, and unbound calls would only add noise.
    /// </summary>
    internal static async Task RequireSignatureChangeKeepsCallBindingsAsync(Solution solution, IReadOnlyList<ChangedDeclaration> changed, string methodName, Dictionary<FilePathWrapper, string> trialChanges, bool wrapperMode, IReadOnlyCollection<(string FilePath, int Line)> plannedSites, IReadOnlyCollection<SkippedCallSite> skippedSites, CancellationToken cancellationToken)
    {
        CallBindingCheckResult check;
        try
        {
            var trial = await ValidationEngine.ValidateChangesWithCandidateAsync(solution, trialChanges, null, cancellationToken);
            if (trial.Report.IsError)
            {
                return;
            }

            check = await ChangeSignatureCallBindingCheck.CheckAsync(solution, trial.Candidate, changed, methodName, wrapperMode, plannedSites, skippedSites.Select(s => (s.FilePath.ToString(), s.LineNumber)).ToList(), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fails closed. Only the exception type is echoed: its text can carry file paths.
            check = CallBindingCheckResult.Failed($"the trial solution could not be built ({ex.GetType().Name})");
        }

        if (check.IsRefusal)
        {
            var fix = check.Status == CallBindingCheckStatus.Discrepancies
                ? " Fix for this change: pick a parameter list that does not make those calls applicable to another overload, rename or remove the competing overload first, or update those calls by hand before changing the signature."
                : string.Empty;
            throw new InvalidArgumentException(CallBindingCheck.FormatRefusal(check, $"change the signature of '{methodName}'", solutionRoot: Path.GetDirectoryName(solution.FilePath)) + fix);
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
        token.Parent?.AncestorsAndSelf().FirstInOrderOrDefault(n => n is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax { ArgumentList: not null } or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax);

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
        var structure = docTrivia.Select(trivia => trivia.GetStructure()).OfType<DocumentationCommentTriviaSyntax>().FirstInOrderOrDefault();
        var parsed = structure?.DescendantNodes().OfType<CrefParameterListSyntax>().FirstInOrderOrDefault();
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

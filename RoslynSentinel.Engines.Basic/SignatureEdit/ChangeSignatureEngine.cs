using RoslynSentinel.Common.WorkspaceManagement;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic.EditValidation;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Engines.Core.NotFound;

namespace RoslynSentinel.Engines.Basic.SignatureEdit;

/// <summary>Engine for signature changes; skeleton, members follow in later slices.</summary>
public partial class ChangeSignatureEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public ChangeSignatureEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// The method or constructor ChangeSignatureAsync would edit for these arguments (null when none matches), resolved exactly as ChangeSignatureAsync does:
    /// an ambiguous name or an unmatched snippet throws the usual typed error.
    /// </summary>
    internal static async Task<BaseMethodDeclarationSyntax?> FindChangeSignatureTargetAsync(Document document, CompilationUnitSyntax root, FilePathWrapper filePath, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken, string? containerName = null, string? signatureEntry = null, int requiredParameterCount = 0)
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
                .ToList();
            if (signatureEntry is not null)
            {
                var model = await document.GetSemanticModelAsync(cancellationToken);
                filtered = SignatureEntries.SelectBySignature(filtered, signatureEntry, m => m, m => model?.GetDeclaredSymbol(m, cancellationToken) as IMethodSymbol);
            }

            if (filtered.Count == 0 && methodMatches.Count > 0)
            {
                throw await BuildSignatureNarrowingMissAsync(document, methodName, filePath, containerName, signatureEntry, methodMatches, root, requiredParameterCount, cancellationToken);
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

            // No snippet: an ambiguous name stays Ambiguous; each candidate row carries the line that narrows to it.
            return RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(methodMatches, "Method", methodName);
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
    /// reports the changed inputs of the next call and attaches the declarations as candidates. Nothing is changed.
    /// A declaration with fewer than requiredParameterCount parameters cannot take the call's parameters, so neither the retry nor its row offers it.
    /// </summary>
    private static async Task<NotFoundException> BuildSignatureNarrowingMissAsync(Document document, string methodName, FilePathWrapper filePath, string? containerName, string? signatureEntry, IReadOnlyList<BaseMethodDeclarationSyntax> unfilteredMatches, CompilationUnitSyntax root, int requiredParameterCount, CancellationToken cancellationToken)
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

        bool Fits(BaseMethodDeclarationSyntax declaration) => declaration.ParameterList.Parameters.Count >= requiredParameterCount;

        // The retry changes methodName only, so it is offered when exactly one declaration can take the call's parameters and its signature
        // selects it alone; containerName is dropped only when it narrowed nothing. Otherwise the candidate rows carry the calls.
        IReadOnlyList<IEngineHint> facts = [];
        if (pool.Where(Fits).ToList() is [var onlyFit]
            && SignatureEntries.SignatureEntryOf(onlyFit) is { } entry
            && pool.Count(m => SignatureEntries.MatchesSignature(m, entry)) == 1)
        {
            facts = [new RetryInputsHint(new Dictionary<string, string> { ["methodName"] = entry }, hasContainer && scoped.Count == 0 ? ["containerName"] : [])];
        }

        var indexNote = unfilteredMatches.All(Fits)
            ? string.Empty
            : $" The call's parameters use originalIndex {requiredParameterCount - 1}, so only a declaration with at least {requiredParameterCount} parameters can take them.";
        var sourceText = await document.GetTextAsync(cancellationToken);
        var described = unfilteredMatches.Select(m => SyntaxTargetResolver.DescribeNode(m, methodName, sourceText)).ToList();
        // Each row's call names the row's own signature, never the one that matched nothing; a row that cannot take the parameters has no call that selects it.
        var candidates = SyntaxTargetResolver.BuildDeclarationCandidates(described, sourceText, filePath.ToString())
            .Select((row, i) => Fits(unfilteredMatches[i])
                ? SignatureEntries.NameBySignature(row, unfilteredMatches[i], unfilteredMatches)
                : row with
                {
                    Selections = null
                })
            .ToList();
        return new NotFoundException($"No declaration matches {target} in '{filePath}'. Declared signatures: {declared}.{primaryNote}{indexNote} Nothing was changed.", MissingTargetKinds.Method, methodName, candidates: candidates) { Facts = facts };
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
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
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
    public async Task<ChangeSignatureTarget?> ResolveChangeSignatureTargetAsync(FilePathWrapper filePath, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, string? containerName, string? signatureEntry, CancellationToken cancellationToken, int requiredParameterCount = 0)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (await document.GetSyntaxRootAsync(cancellationToken) is not CompilationUnitSyntax root || semanticModel is null)
        {
            return null;
        }

        var (methodDecl, primaryType) = await FindMethodOrPrimaryConstructorAsync(document, root, filePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken, containerName, signatureEntry, requiredParameterCount);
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
    private static async Task<(BaseMethodDeclarationSyntax? Method, TypeDeclarationSyntax? PrimaryType)> FindMethodOrPrimaryConstructorAsync(Document document, CompilationUnitSyntax root, FilePathWrapper filePath, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken, string? containerName, string? signatureEntry, int requiredParameterCount)
    {
        var methodDecl = await FindChangeSignatureTargetAsync(document, root, filePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken, containerName: containerName, signatureEntry: signatureEntry, requiredParameterCount: requiredParameterCount);
        if (methodDecl != null)
        {
            return (methodDecl, null);
        }

        var primaryType = ChangeSignaturePrimaryConstructor.FindTypeWithPrimaryConstructor(root, methodName, containerName, await document.GetTextAsync(cancellationToken), contextSnippet);
        if (primaryType != null && signatureEntry is not null)
        {
            // containerName stays when several types of this name have a primary constructor: without it the repeated call would be refused as ambiguous.
            var sameName = root.DescendantNodes().OfType<TypeDeclarationSyntax>().Count(type => type.Identifier.Text == methodName && type.ParameterList != null);
            var fits = (primaryType.ParameterList?.Parameters.Count ?? 0) >= requiredParameterCount;
            var next = fits
                ? $"The same call with methodName '{methodName}' (no parameter types) edits the primary constructor."
                : $"The call's parameters use originalIndex {requiredParameterCount - 1}, which the primary constructor does not have.";
            throw new NotFoundException($"Type '{methodName}' is a primary constructor with parameters {primaryType.ParameterList?.ToString() ?? "()"}. Parameter types in methodName select only declared methods and constructors. Nothing was changed. {next}", MissingTargetKinds.Method, methodName)
            {
                Facts = fits ? [new RetryInputsHint(new Dictionary<string, string> { ["methodName"] = methodName }, sameName == 1 ? ["containerName"] : [])] : [],
            };
        }

        return (null, primaryType);
    }

    /// <summary>
    /// Removes one parameter of a method, by name, at any position: ChangeSignatureAsync with the old signature removed and every
    /// other parameter kept in order. Unlike ChangeSignatureAsync it may remove the only parameter. Methods only, not constructors.
    /// </summary>
    public async Task<ChangeSignatureResult> RemoveParameterAsync(FilePathWrapper filePath, string methodName, string paramName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (await document.GetSyntaxRootAsync(cancellationToken) is not CompilationUnitSyntax root)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken)
            .Where(c => c.Kind == CandidateKind.Method).ToList();
        var node = SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (all, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(all, matches, failureMode), filePath: filePath.ToString())?.Node;
        if (node is not MethodDeclarationSyntax methodDecl)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
        }

        var names = methodDecl.ParameterList.Parameters.Select(p => p.Identifier.ValueText).ToList();
        if (names.Count == 0)
        {
            throw new NotFoundException($"Cannot remove '{paramName}': '{methodName}' declares no parameters. Nothing was changed.", MissingTargetKinds.Parameter, paramName);
        }

        var index = names.IndexOf(paramName.TrimStart('@'));
        if (index < 0)
        {
            throw DeclarationNotFound.NotFound($"'{methodName}' declares no parameter named '{paramName}' (declared: {string.Join(", ", names)}). Nothing was changed.", "parameter", nameof(paramName), paramName, names, filePath.ToString(), MissingTargetKinds.Parameter, paramName, includeOutlineCall: false);
        }

        var kept = Enumerable.Range(0, names.Count).Where(i => i != index).Select(i => (SignatureParameterSpec)new ExistingParameterSpec(i)).ToList();
        return await ChangeSignatureCoreAsync(filePath, methodName, kept, contextSnippet, lineBefore, lineAfter, cancellationToken, ChangeSignatureOldSignature.remove, null, null, null, singleRemoval: true);
    }

    public Task<ChangeSignatureResult> ChangeSignatureAsync(FilePathWrapper filePath, string methodName, IReadOnlyList<SignatureParameterSpec> parameters, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default, ChangeSignatureOldSignature oldSignature = ChangeSignatureOldSignature.auto, string? containerName = null, string? signatureEntry = null, RenamedSignatureRequest? renamedBase = null) =>
        ChangeSignatureCoreAsync(filePath, methodName, parameters, contextSnippet, lineBefore, lineAfter, cancellationToken, oldSignature, containerName, signatureEntry, renamedBase, singleRemoval: false);

    // singleRemoval: the request is RemoveParameterAsync's, so an empty parameter list is allowed and refusals do not name ChangeSignature's parameter list.
    private async Task<ChangeSignatureResult> ChangeSignatureCoreAsync(FilePathWrapper filePath, string methodName, IReadOnlyList<SignatureParameterSpec> parameters, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken, ChangeSignatureOldSignature oldSignature, string? containerName, string? signatureEntry, RenamedSignatureRequest? renamedBase, bool singleRemoval, Func<MethodDeclarationSyntax, string, MethodDeclarationSyntax>? bodyRewrite = null)
    {
        // oldSignature auto is resolved to remove or keepAsDeprecatedWrapper (wrapperMode, below) once the call sites are planned and BEFORE anything is
        // written, so a dry run and the real apply (same planning pass) report the same outcome.
        var keepRequested = oldSignature == ChangeSignatureOldSignature.keepAsDeprecatedWrapper;
        var autoRequested = oldSignature == ChangeSignatureOldSignature.auto;

        var target = await LoadTargetAsync(filePath, methodName, parameters, contextSnippet, lineBefore, lineAfter, containerName, signatureEntry, renamedBase, cancellationToken);
        var methodDecl = target.MethodDecl;
        var declaredParameterList = target.DeclaredParameterList;
        var declaredSymbol = target.DeclaredSymbol;

        var parameterCheck = PreValidateParameters(target, methodName, parameters, singleRemoval);

        // A body rewrite declares the removed parameter as a local, so its remaining uses are not an error.
        var hierarchyContext = await ResolveHierarchyAsync(target, parameterCheck, filePath, methodName, renamedBase, singleRemoval, cancellationToken, removedUseAllowed: bodyRewrite is not null);
        var declPath = hierarchyContext.DeclPath;
        var changedDeclarations = hierarchyContext.ChangedDeclarations;
        var rootByPath = hierarchyContext.RootByPath;
        var documentByPath = hierarchyContext.DocumentByPath;
        var modelByPath = hierarchyContext.ModelByPath;

        var wrapperGate = GateWrapper(target, parameterCheck, hierarchyContext, parameters, methodName, oldSignature, keepRequested, autoRequested);
        var newSignatureText = wrapperGate.NewSignatureText;

        var defaults = AnalyzeDefaults(target, parameters);
        var scopeCheckedDefaults = defaults.ScopeCheckedDefaults;

        // The request and the results of phases A-F, for the later phases.
        var context = new ChangeContext(filePath, methodName, parameters, oldSignature, autoRequested, keepRequested, renamedBase, cancellationToken, target, parameterCheck, hierarchyContext, wrapperGate, defaults) { BodyRewrite = bodyRewrite };

        // Per call site the argument list is planned twice, because the old-signature decision (wrapperMode, below) is only made once every site is planned and it changes which
        // new parameters the declaration makes optional: Optional is the plan for a change without a wrapper, Filled the one with a wrapper (every new parameter required). A plan
        // is null when its variant leaves the call exactly as written (that call is not edited, not even formatted) or the variant is not needed for this oldSignature.
        // The file set seeds the plans from rootByPath.Keys (its insertion order fixes the order of the result) and shares the three dictionaries of the hierarchy context.
        var files = new FileSet(declPath, rootByPath, documentByPath, modelByPath);
        var findings = new Findings();
        await PlanReferencesAsync(context, files, findings);

        var wrapperMode = DecideOldSignature(context, findings);

        var newLists = BuildNewParameterLists(context, wrapperMode);

        // Apply every planned edit per document in one ReplaceNodes pass, then format. The two annotations find the new member and the wrapper again after the rewrite.
        var rewrite = new DeclarationRewrite(newLists, wrapperMode, newSignatureText, methodDecl, declaredParameterList, declaredSymbol, new SyntaxAnnotation(), new SyntaxAnnotation());
        var applied = await ApplyEditsAsync(context, files, findings, rewrite, cancellationToken);
        return await RunFinalGateAsync(context, findings, applied.Result, newLists, wrapperMode, applied.TrialChanges);
    }

    /// <summary>Phase J of ChangeSignatureAsync: applies every planned edit per document in one ReplaceNodes pass, inserts the deprecated wrapper into the declaration file, then formats. Throws when the wrapper cannot be generated or does not bind to the new member.</summary>
    private async Task<ApplyEditsOutcome> ApplyEditsAsync(ChangeContext ctx, FileSet files, Findings findings, DeclarationRewrite rewrite, CancellationToken ct)
    {
        var result = new DocumentChangeSet();
        // The same texts keyed by the documents' own paths (result is keyed by the caller-supplied path for the declaration file), for the trial solution.
        var trialChanges = new DocumentChangeSet();
        foreach (var (path, plans) in files.PlansByPath)
        {
            var newRoot = RewritePathRoot(path, plans, files, findings, rewrite);
            var eol = await _workspaceManager.ResolveEolAsync(files.DocumentByPath[path], ct);
            if (rewrite.WrapperMode && path.Equals(files.DeclPath))
            {
                newRoot = await InsertDeprecatedWrapperAsync(ctx, files.DocumentByPath[path], newRoot, eol, rewrite, findings.Skipped, ct);
            }

            if (ctx.BodyRewrite is not null && path.Equals(files.DeclPath))
            {
                var declaration = newRoot.GetAnnotatedNodes(rewrite.MemberAnnotation).Select(n => n.Parent).OfType<MethodDeclarationSyntax>().ExactlyOneOrDefault()
                    ?? throw new TargetIneligibleException($"Could not locate the rewritten declaration of '{ctx.MethodName}'. Nothing was changed.");
                newRoot = newRoot.ReplaceNode(declaration, ctx.BodyRewrite(declaration, eol));
            }

            // Only the rewritten parameter list and call sites are formatted (C5c-3); the rest of the file keeps its text and
            // line endings, and every line the rewrite changed takes the resolved line ending (IWorkspaceMutator.ResolveEol).
            var formatted = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(files.DocumentByPath[path], newRoot, eol, ct);
            var formattedText = (await formatted.GetTextAsync(ct)).ToString();
            // A file whose every call site was left alone (skipped, or kept on the wrapper) has nothing to write: it is not a change.
            if (formattedText != (await files.DocumentByPath[path].GetTextAsync(ct)).ToString())
            {
                result[path.Equals(files.DeclPath) ? ctx.FilePath : path] = formattedText;
            }

            trialChanges[path] = formattedText;
        }

        return new ApplyEditsOutcome(result, trialChanges);
    }

    /// <summary>Phase J, one file: rewrites the parameter lists, call sites, crefs and wrapper-bound calls of the path in one ReplaceNodes pass (synchronous).</summary>
    private static SyntaxNode RewritePathRoot(FilePathWrapper path, Dictionary<SyntaxNode, CallSitePlan> plans, FileSet files, Findings findings, DeclarationRewrite rewrite)
    {
        var wrapperMode = rewrite.WrapperMode;
        var newLists = rewrite.NewLists;
        var rootByPath = files.RootByPath;
        // A site whose plan for the old-signature outcome is null needs no edit (the call is already right as written); it is never looked up below.
        List<PlanArgument> PlanFor(SyntaxNode call) => (wrapperMode ? plans[call].Filled : plans[call].Optional)!;
        var nodes = plans.Where(site => (wrapperMode ? site.Value.Filled : site.Value.Optional) != null).Select(site => site.Key).ToList();
        nodes.AddRange(newLists.Keys.Where(list => list.SyntaxTree == rootByPath[path].SyntaxTree));
        // Calls this change leaves on the wrapper (no plan) write their named arguments with the old names.
        var leftOnWrapper = wrapperMode
            ? findings.OldArgumentNames.Where(call => call.Key.SyntaxTree == rootByPath[path].SyntaxTree && !plans.ContainsKey(call.Key)).ToDictionary(call => call.Key, call => call.Value)
            : new Dictionary<SyntaxNode, Dictionary<int, string>>();
        nodes.AddRange(leftOnWrapper.Keys);
        SyntaxNode RewrittenList(ParameterListSyntax original)
        {
            // Only the target's list is annotated as the member a wrapper goes beside (a wrapper exists only for a single declaration).
            var list = original == rewrite.DeclaredParameterList ? newLists[original].WithAdditionalAnnotations(rewrite.MemberAnnotation) : newLists[original];
            return ListKeepsLayout(original.Parameters) ? list : list.WithAdditionalAnnotations(Formatter.Annotation);
        }

        findings.CrefListsByPath.TryGetValue(path, out var crefListsInFile);
        if (crefListsInFile != null)
        {
            nodes.AddRange(crefListsInFile.Keys);
        }

        // A declaration that loses a parameter loses that parameter's doc tag with it (a name the new list reuses keeps it).
        var removedByOwner = new Dictionary<SyntaxNode, HashSet<string>>();
        foreach (var (original, replacement) in newLists)
        {
            if (original.SyntaxTree != rootByPath[path].SyntaxTree || original.Parent is not { } owner)
            {
                continue;
            }

            var removed = original.Parameters.Select(p => p.Identifier.ValueText)
                .Except(replacement.Parameters.Select(p => p.Identifier.ValueText), StringComparer.Ordinal)
                .ToHashSet(StringComparer.Ordinal);
            if (removed.Count > 0)
            {
                removedByOwner[owner] = removed;
                nodes.Add(owner);
            }
        }

        return rootByPath[path].ReplaceNodes(nodes, (original, rewritten) => removedByOwner.TryGetValue(original, out var removedNames) ? ChangeSignatureDocTags.Remove(rewritten, removedNames)
            : leftOnWrapper.TryGetValue(original, out var names) ? ChangeSignatureRenamedBase.WithArgumentNames(rewritten, names) : rewritten switch
            {
            ParameterListSyntax => RewrittenList((ParameterListSyntax)original),
            InvocationExpressionSyntax inv => inv.WithArgumentList(inv.ArgumentList.WithArguments(RebuildArguments(inv.ArgumentList.Arguments, PlanFor(original)))).WithAdditionalAnnotations(Formatter.Annotation),
            BaseObjectCreationExpressionSyntax obj => obj.WithArgumentList(obj.ArgumentList!.WithArguments(RebuildArguments(obj.ArgumentList.Arguments, PlanFor(original)))).WithAdditionalAnnotations(Formatter.Annotation),
            CrefParameterListSyntax => crefListsInFile![(CrefParameterListSyntax)original],
            ConstructorInitializerSyntax init => RebuildInitializer(init, PlanFor(original)),
            PrimaryConstructorBaseTypeSyntax primaryBase => primaryBase.WithArgumentList(primaryBase.ArgumentList.WithArguments(RebuildArguments(primaryBase.ArgumentList.Arguments, PlanFor(original)))).WithAdditionalAnnotations(Formatter.Annotation),
            _ => rewritten
        });
    }

    /// <summary>Phase J, declaration file: inserts the deprecated wrapper right after the new member and proves it binds to the new member; throws when it cannot.</summary>
    private static async Task<SyntaxNode> InsertDeprecatedWrapperAsync(ChangeContext ctx, Document document, SyntaxNode newRoot, string eol, DeclarationRewrite rewrite, IReadOnlyList<SkippedCallSite> skipped, CancellationToken ct)
    {
        // The wrapper (old signature, [Obsolete], forwards to the new member) lands right after the member in the SAME edit set, so it is
        // applied, validated and rolled back together with the call-site edits. A blank line before it and a line end after it come from the text.
        var newMember = newRoot.GetAnnotatedNodes(rewrite.MemberAnnotation).Select(n => n.Parent).OfType<BaseMethodDeclarationSyntax>().ExactlyOneOrDefault();
        var wrapperText = ChangeSignatureWrapper.BuildWrapperText(rewrite.MethodDecl!, rewrite.DeclaredSymbol, ctx.Parameters, ctx.Check.OriginalParams, rewrite.NewSignatureText, eol, ctx.RenamedBase?.OldNames);
        if (newMember == null || SyntaxFactory.ParseMemberDeclaration(eol + wrapperText + eol) is not BaseMethodDeclarationSyntax wrapperNode)
        {
            throw RefuseWrapperRewrite($"Could not generate the deprecated wrapper for '{ctx.MethodName}'.", skipped);
        }

        newRoot = newRoot.InsertNodesAfter(newMember, new[] { wrapperNode.WithAdditionalAnnotations(Formatter.Annotation, rewrite.WrapperAnnotation) });
        // Prove the wrapper's call binds to the new member (never to itself) before anything leaves the engine.
        var verifyDocument = document.WithSyntaxRoot(newRoot);
        var bindingError = ChangeSignatureWrapper.VerifyBinding((await verifyDocument.GetSemanticModelAsync(ct))!, (await verifyDocument.GetSyntaxRootAsync(ct))!, rewrite.WrapperAnnotation, rewrite.MemberAnnotation, rewrite.NewSignatureText);
        if (bindingError is not null)
        {
            throw RefuseWrapperRewrite("oldSignature keepAsDeprecatedWrapper " + bindingError, skipped);
        }

        return newRoot;
    }

    /// <summary>Phase H of ChangeSignatureAsync: the old-signature decision (wrapperMode, computed once here), made from the planned call sites and before any write; a method-group site in a hierarchy or skipped sites without a wrapper end the call.</summary>
    private static bool DecideOldSignature(ChangeContext context, Findings findings)
    {
        var wrapperRefusal = context.Gate.WrapperRefusal;
        var declarations = context.Hierarchy.Declarations;
        // Refuse if any call sites could not be rewritten: report them and do not apply a partial
        // change that would leave the code not compiling. The caller must fix or remove the skipped
        // call sites first, or split the change into smaller steps. Wrapper mode keeps them on the deprecated wrapper instead.
        // The old-signature decision, made here from the planned call sites and before any write (so a dry run decides identically): keepAsDeprecatedWrapper always
        // keeps the wrapper; auto keeps it only when some call site cannot be migrated AND a wrapper is possible; otherwise the old signature is removed.
        var wrapperMode = context.KeepRequested || (context.AutoRequested && findings.Skipped.Count > 0 && wrapperRefusal is null && declarations.Count == 1);
        if (context.AutoRequested && findings.Skipped is [var unmigrated, ..] && wrapperRefusal is null && declarations.Count > 1)
        {
            throw new TargetIneligibleException(ChangeSignatureMessages.MethodGroupInHierarchy($"{Path.GetFileName(unmigrated.FilePath)}:{unmigrated.LineNumber} ({unmigrated.Reason})")) { StructuredDetail = findings.Skipped.Cast<object>().ToList() };
        }

        if (findings.Skipped.Count > 0 && !wrapperMode)
        {
            throw new TargetIneligibleException(BuildSkippedSitesRefusal(findings.Skipped, wrapperRefusal)) { StructuredDetail = findings.Skipped.Cast<object>().ToList() };
        }

        return wrapperMode;
    }

    /// <summary>Phase I of ChangeSignatureAsync: the new parameter list of every declaration, keyed by the original parameter-list node.</summary>
    private static Dictionary<ParameterListSyntax, ParameterListSyntax> BuildNewParameterLists(ChangeContext context, bool wrapperMode)
    {
        // The declaration side. A kept wrapper declares every new parameter REQUIRED (defaultValue only fills call sites and the wrapper body): an optional one
        // would make the new signature compete with the wrapper for old-shaped calls. Without a wrapper a new parameter stays optional unless a later parameter has
        // no default (an optional parameter before a required one is CS1737, and every call site receives the value anyway). Existing defaults in front of a
        // required parameter are dropped on the new member in every mode (call sites that omitted them pass them explicitly; the wrapper keeps the old list and its defaults).
        // Keyed by the original parameter-list node; each declaration's list is built from its own parameters.
        return context.Hierarchy.Declarations.ToDictionary(
            declaration => declaration.ParameterList,
            declaration => ChangeSignatureHierarchy.BuildParameterList(declaration, context.Parameters, context.Defaults.NonConstantDefaultSlots, wrapperMode));
    }

    private static SeparatedSyntaxList<ArgumentSyntax> RebuildArguments(SeparatedSyntaxList<ArgumentSyntax> current, List<PlanArgument> plan)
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
    private static ConstructorInitializerSyntax RebuildInitializer(ConstructorInitializerSyntax initializer, List<PlanArgument> plan)
    {
        var keepsLayout = ListKeepsLayout(initializer.ArgumentList.Arguments);
        var rebuilt = initializer.WithArgumentList(initializer.ArgumentList.WithArguments(RebuildArguments(initializer.ArgumentList.Arguments, plan)));
        return keepsLayout ? rebuilt : rebuilt.WithAdditionalAnnotations(Formatter.Annotation);
    }

    /// <summary>Phase K of ChangeSignatureAsync: the final gate (placeholder check, call-binding check) and the result. Replaces findings.Migrated (the list instance is not stable).</summary>
    private async Task<ChangeSignatureResult> RunFinalGateAsync(ChangeContext context, Findings findings, DocumentChangeSet result, Dictionary<ParameterListSyntax, ParameterListSyntax> newLists, bool wrapperMode, DocumentChangeSet trialChanges)
    {
        var cancellationToken = context.CancellationToken;
        var renamedBase = context.RenamedBase;
        var declaredSymbol = context.Target.DeclaredSymbol;
        var solution = context.Target.Solution;
        // The final gate, before anything leaves the engine (so a dry run and the real apply refuse identically): no call may silently bind to a different method than the plan accounts for.
        var changedForCheck = context.Hierarchy.Declarations
            .Select(declaration => new ChangedDeclaration(declaration.Symbol, newLists[declaration.ParameterList], declaration.Document.FilePath!))
            .ToList();
        if (renamedBase is not null)
        {
            await ChangeSignatureRenamedBase.RefuseWhenPlaceholderRemainsAsync(context.Target.Committed, renamedBase, trialChanges, cancellationToken);
        }

        try
        {
            await RequireSignatureChangeKeepsCallBindingsAsync(solution, changedForCheck, context.MethodName, trialChanges, wrapperMode, findings.PlannedLines, findings.Skipped, cancellationToken);
        }
        catch (InvalidArgumentException ex) when (renamedBase is not null)
        {
            throw new InvalidArgumentException(ChangeSignatureRenamedBase.Restore(ex.Message, renamedBase)) { Facts = ex.Facts };
        }

        // A call as it was before this change can still carry a placeholder in an argument the change drops.
        findings.Migrated = findings.Migrated
            .Select(site => site with { OldText = ChangeSignatureRenamedBase.Restore(site.OldText, renamedBase), NewText = ChangeSignatureRenamedBase.Restore(site.NewText, renamedBase) })
            .ToList();

        // ActivatorUtilities.CreateInstance(sp, args) and similar bind to no constructor, so they are not call sites above: they compile after the change and fail at runtime. Reported, never rewritten.
        var reflectiveSites = declaredSymbol is { MethodKind: MethodKind.Constructor }
            ? await ConstructionSiteFinder.FindReflectiveConstructionSitesAsync(solution, declaredSymbol.ContainingType, cancellationToken)
            : null;

        return wrapperMode
            ? new ChangeSignatureResult(result, findings.Skipped, findings.Migrated, context.Gate.OldSignatureText, context.Gate.NewSignatureText, ChangeSignatureOldSignature.keepAsDeprecatedWrapper, reflectiveSites)
            : new ChangeSignatureResult(result, findings.Skipped, OldSignatureOutcome: ChangeSignatureOldSignature.remove, ReflectiveConstructionSites: reflectiveSites);
    }

    /// <summary>Phases A and B of ChangeSignatureAsync: load the document and resolve the method or primary constructor and its symbol; throws when it cannot.</summary>
    private async Task<TargetResolution> LoadTargetAsync(FilePathWrapper filePath, string methodName, IReadOnlyList<SignatureParameterSpec> parameters, string? contextSnippet, string? lineBefore, string? lineAfter, string? containerName, string? signatureEntry, RenamedSignatureRequest? renamedBase, CancellationToken cancellationToken)
    {
        var committed = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        // With renamedBase every text is read, planned from and checked on the solution the rename stage produced.
        var solution = renamedBase?.Solution ?? committed;
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (root == null || semanticModel == null)
        {
            throw new TargetIneligibleException($"Could not load the syntax tree or semantic model for '{filePath}'. Nothing was changed.");
        }

        // No method or constructor declaration of that name: the target may be a type with a primary constructor, whose parameter list sits on the type. It is edited
        // through the same planner as an ordinary constructor (call sites, defaults, the call-binding gate); only the declaration, the removed-parameter scope and the
        // wrapper (a primary constructor cannot carry one) differ, and a record is decided by RecordPolicyRefusal.
        // The renamed solution need not match the caller's snippet or signature, so there the target is found by its documentation comment id.
        var (methodDecl, primaryType) = renamedBase is null
            ? await FindMethodOrPrimaryConstructorAsync(document, root, filePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken, containerName, signatureEntry,
                parameters.OfType<ExistingParameterSpec>().Select(spec => spec.OriginalIndex + 1).DefaultIfEmpty(0).Max())
            : await ChangeSignatureRenamedBase.LocateAsync(document, renamedBase.TargetDocCommentId, cancellationToken);
        if (methodDecl == null)
        {
            if (primaryType != null)
            {
                if (ChangeSignaturePrimaryConstructor.RecordPolicyRefusal(primaryType, parameters) is { } recordRefusal)
                {
                    throw new TargetIneligibleException(ChangeSignatureRenamedBase.Restore(recordRefusal, renamedBase));
                }
            }
            else
            {
                var fileMethodNames = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(methodNode => methodNode.Identifier.Text);
                var fileCtorNames = root.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Select(ctorNode => ctorNode.Identifier.Text);
                var detail = RoslynSentinel.Engines.Core.NotFound.DeclarationNotFound.Describe("method or constructor", nameof(methodName), methodName, fileMethodNames.Concat(fileCtorNames), filePath.ToString());
                throw new NotFoundException($"Method or constructor '{methodName}' was not found in '{filePath}' (a constructor is matched by its class name). Nothing was changed. " + detail.Message, MissingTargetKinds.Method, methodName) { Facts = detail.Facts };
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
            throw new TargetIneligibleException($"Could not resolve '{methodName}' to a method or constructor symbol, so its call sites cannot be found. Nothing was changed.");
        }

        return new TargetResolution(committed, solution, document, root, semanticModel, methodDecl, primaryType, declaredParameterList, declaredSymbol);
    }

    /// <summary>Phase C of ChangeSignatureAsync: pre-validate the request against the target's parameters; a refusal is thrown (TargetIneligible).</summary>
    private static ParameterCheck PreValidateParameters(TargetResolution target, string methodName, IReadOnlyList<SignatureParameterSpec> parameters, bool singleRemoval)
    {
        var originalParams = target.DeclaredParameterList.Parameters.ToList();
        if (target.MethodDecl is ConstructorDeclarationSyntax staticConstructor && staticConstructor.Modifiers.Any(SyntaxKind.StaticKeyword))
        {
            throw new TargetIneligibleException($"'{methodName}' is a static constructor: it takes no parameters, so there is no signature to change. Nothing was changed. Narrow the target to an instance constructor with contextSnippet.");
        }

        if (originalParams.Count == 0)
        {
            // Thrown, not returned: a deliberate refusal of this target maps to TargetIneligible (nothing has been planned or written yet).
            throw new TargetIneligibleException($"'{methodName}' declares no parameters, and ChangeSignature cannot add a parameter to a parameterless method. Nothing was changed. Edit the declaration and its call sites directly."); // hint-ok: names the tool in prose, not a call to make
        }

        if (parameters.Count == 0 && !singleRemoval && originalParams.Count > 1)
        {
            throw new TargetIneligibleException("The parameters list is empty, and ChangeSignature removes every parameter in one call only from a declaration with one parameter. Nothing was changed. Edit the declaration and its call sites directly."); // hint-ok: names the tool in prose, not a call to make
        }

        // Validate: every ExistingParameterSpec.OriginalIndex must be in range and referenced at most once.
        var existingIndexes = parameters.OfType<ExistingParameterSpec>().Select(e => e.OriginalIndex).ToList();
        if (existingIndexes.Any(i => i < 0 || i >= originalParams.Count) || existingIndexes.Distinct().Count() != existingIndexes.Count)
        {
            throw new TargetIneligibleException($"parameters contains an originalIndex that is out of range or used more than once. '{methodName}' has {originalParams.Count} parameter(s), so valid originalIndex values are 0..{originalParams.Count - 1}, each used at most once. Nothing was changed.");
        }

        return new ParameterCheck(originalParams, existingIndexes);
    }

    /// <summary>Phase D of ChangeSignatureAsync: find every declaration of the hierarchy and load their roots; a removed parameter a body still uses is thrown (TargetIneligible).</summary>
    private async Task<HierarchyContext> ResolveHierarchyAsync(TargetResolution target, ParameterCheck check, FilePathWrapper filePath, string methodName, RenamedSignatureRequest? renamedBase, bool singleRemoval, CancellationToken cancellationToken, bool removedUseAllowed = false)
    {
        // Every declaration the new parameter list is written to: the target's own, plus its overrides, base declarations, interface members and implementations.
        var hierarchy = await ChangeSignatureHierarchy.FindAsync(target.Solution, target.DeclaredSymbol, cancellationToken);
        if (hierarchy.Refusal is not null)
        {
            throw new TargetIneligibleException(hierarchy.Refusal);
        }

        // Single pass: every edit in a file (parameter lists and call sites) is planned against ONE original root per file path and applied
        // with one ReplaceNodes, so no edit can shift the span of another (re-locating a call site by span after an earlier edit missed the
        // second site in the same document). The target's file is keyed by the document's own FilePath (not the caller-supplied filePath,
        // which may be a bare file name) so call sites in the same file land on the same entry.
        FilePathWrapper declPath = target.Document.FilePath ?? filePath;
        var rootByPath = new Dictionary<FilePathWrapper, SyntaxNode> { [declPath] = target.Root };
        var documentByPath = new Dictionary<FilePathWrapper, Document> { [declPath] = target.Document };
        var modelByPath = new Dictionary<FilePathWrapper, SemanticModel> { [declPath] = target.SemanticModel };
        // Declaring files are in the write set even when they hold no call site.
        var declarations = await ChangeSignatureHierarchy.OntoRootsAsync(hierarchy.Declarations, rootByPath, documentByPath, modelByPath, cancellationToken);
        if (declarations is null)
        {
            throw new TargetIneligibleException($"Could not load every declaration of '{methodName}', so its parameter list cannot be changed across them. Nothing was changed.");
        }

        var changedDeclarations = new Dictionary<ISymbol, HierarchyDeclaration>(SymbolEqualityComparer.Default);
        foreach (var declaration in declarations)
        {
            changedDeclarations.TryAdd(declaration.Symbol.OriginalDefinition, declaration);
        }

        // A removed parameter (an existing one absent from the new list) a body still uses would leave CS0103 behind: refuse before anything is planned, in every oldSignature mode.
        if (!removedUseAllowed)
        {
            RequireRemovedParametersUnused(declarations, modelByPath, changedDeclarations, check.ExistingIndexes, methodName, renamedBase, singleRemoval, cancellationToken);
        }

        return new HierarchyContext(declPath, declarations, changedDeclarations, rootByPath, documentByPath, modelByPath);
    }

    /// <summary>Phase E of ChangeSignatureAsync: the new-parameter default guard and the deprecated-wrapper gate, decided before any call site is planned.</summary>
    private static WrapperGate GateWrapper(TargetResolution target, ParameterCheck check, HierarchyContext hierarchy, IReadOnlyList<SignatureParameterSpec> parameters, string methodName, ChangeSignatureOldSignature oldSignature, bool keepRequested, bool autoRequested)
    {
        // A new parameter's defaultValue is its declaration default and, where the parameter ends up required, the fill-in argument of every call site, so a new parameter
        // without one is refused up front (keepAsDeprecatedWrapper refuses it in Prepare with the wrapper-specific text).
        RequireNewParameterDefaults(parameters, keepRequested);

        // keepAsDeprecatedWrapper and auto: every wrapper refusal (partial/extern constructor, virtual/override/abstract/interface member, a new parameter without a default
        // value, old and new signature colliding) is decided here, before any call site is planned or anything is written. An explicit keep refuses on it;
        // auto only remembers it (wrapperRefusal): it matters only if some call site cannot be migrated, and then the change is refused like remove.
        var oldSignatureText = string.Empty;
        var newSignatureText = string.Empty;
        string? wrapperRefusal = null;
        if (oldSignature != ChangeSignatureOldSignature.remove && target.PrimaryType is not null)
        {
            wrapperRefusal = ChangeSignaturePrimaryConstructor.WrapperRefusal(methodName);
            if (keepRequested)
            {
                throw RefuseWrapper(wrapperRefusal + ".", parameters);
            }
        }
        else if (oldSignature != ChangeSignatureOldSignature.remove)
        {
            var prepared = ChangeSignatureWrapper.Prepare(target.SemanticModel, target.MethodDecl!, target.DeclaredSymbol, parameters, check.OriginalParams, methodName);
            if (prepared.Error is not null)
            {
                if (keepRequested)
                {
                    throw RefuseWrapper("oldSignature keepAsDeprecatedWrapper " + prepared.Error, parameters);
                }

                wrapperRefusal = "a deprecated wrapper " + prepared.Error;
            }
            else
            {
                if (keepRequested && hierarchy.Declarations.Count > 1)
                {
                    throw RefuseWrapper(ChangeSignatureMessages.WrapperAcrossDeclarations(methodName), parameters);
                }

                (oldSignatureText, newSignatureText) = (prepared.OldSignature, prepared.NewSignature);
            }
        }

        return new WrapperGate(oldSignatureText, newSignatureText, wrapperRefusal);
    }

    /// <summary>Phase F of ChangeSignatureAsync: analyse the new parameters' default values (it has no refusal, so it returns the analysis itself, not a Phase).</summary>
    private static DefaultsAnalysis AnalyzeDefaults(TargetResolution target, IReadOnlyList<SignatureParameterSpec> parameters)
    {
        // A new parameter's defaultValue that names something (_logger, Instance, DateTime.UtcNow) is copied into every call site as its fill-in argument, so it must bind in that
        // site's scope; a site where it does not is unmigratable for this change (skipped below). One that is not a compile-time constant cannot be a declaration default either.
        var newDefaults = ChangeSignatureWrapper.AnalyzeNewDefaults(target.SemanticModel, target.DeclaredParameterList, target.MethodDecl is null ? ChangeSignaturePrimaryConstructor.ScopePosition(target.PrimaryType!) : ChangeSignatureWrapper.ScopePosition(target.MethodDecl), parameters);
        var scopeCheckedDefaults = newDefaults.Where(d => d.NeedsScopeCheck).ToList();
        var nonConstantDefaultSlots = newDefaults.Where(d => !d.IsConstant).Select(d => d.Slot).ToHashSet();
        return new DefaultsAnalysis(scopeCheckedDefaults, nonConstantDefaultSlots);
    }

    /// <summary>Phase G, driver: plans every reference to the target (and to the rest of its hierarchy) into <paramref name="files"/> and <paramref name="findings"/>.</summary>
    private async Task PlanReferencesAsync(ChangeContext ctx, FileSet files, Findings findings)
    {
        foreach (var location in await FindReferenceLocationsAsync(ctx.Target.DeclaredSymbol, ctx.Target.Solution, ctx.CancellationToken))
        {
            var site = await LoadReferenceFileAsync(location, files, ctx.CancellationToken);
            if (site == null)
            {
                continue;
            }

            PlanReference(site, ctx, files, findings);
        }
    }

    /// <summary>Phase G: every reference location of the declared symbol (SymbolFinder, then target-typed constructor calls), without implicit ones, each (path, span) once, in first-seen order.</summary>
    private static async Task<List<ReferenceLocation>> FindReferenceLocationsAsync(IMethodSymbol declaredSymbol, Solution solution, CancellationToken cancellationToken)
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
        var locations = new List<ReferenceLocation>();
        foreach (var referenceGroup in referenceGroups)
        {
            foreach (var (refDoc, span) in referenceGroup)
            {
                if (seenReferences.Add(((FilePathWrapper)refDoc.FilePath!, span)))
                {
                    locations.Add(new ReferenceLocation(refDoc, span));
                }
            }
        }

        return locations;
    }

    /// <summary>
    /// Phase G: loads the root, document and model of the reference's file into <paramref name="files"/> (lazily, once per path). The root and document are registered BEFORE the
    /// model load, so a later reference to the same path retries a failed model load. Null = silent skip (no root or no model).
    /// </summary>
    private static async Task<ReferenceSite?> LoadReferenceFileAsync(ReferenceLocation location, FileSet files, CancellationToken cancellationToken)
    {
        var refDoc = location.Document;
        var refDocPath = (FilePathWrapper)refDoc.FilePath!;
        if (!files.RootByPath.TryGetValue(refDocPath, out var refRoot))
        {
            var loadedRoot = await refDoc.GetSyntaxRootAsync(cancellationToken);
            if (loadedRoot == null)
            {
                return null;
            }

            refRoot = loadedRoot;
            files.Register(refDocPath, refRoot, refDoc);
        }

        // One model per path: it must belong to the same tree as the root kept for that path.
        if (!files.ModelByPath.TryGetValue(refDocPath, out var refSemanticModel))
        {
            refSemanticModel = await files.DocumentByPath[refDocPath].GetSemanticModelAsync(cancellationToken);
            if (refSemanticModel == null)
            {
                return null;
            }

            files.ModelByPath[refDocPath] = refSemanticModel;
        }

        var refLineNumber = refRoot.SyntaxTree.GetLineSpan(location.Span, cancellationToken: cancellationToken).StartLinePosition.Line + 1;
        return new ReferenceSite(refDocPath, refLineNumber, refRoot, refSemanticModel, location.Span);
    }

    /// <summary>
    /// Phase G: plans one reference: a cref is recorded in Findings.CrefListsByPath, a call site is planned into files.PlansByPath (and Findings.PlannedLines / Migrated), and a
    /// reference that cannot be migrated adds its single entry to Findings.Skipped (added here, nowhere else). A nameof and a name-only cref add nothing.
    /// </summary>
    private static void PlanReference(ReferenceSite site, ChangeContext ctx, FileSet files, Findings findings)
    {
        var cref = PlanCref(site, ctx, files, findings);
        if (cref.Handled)
        {
            if (cref.SkipReason is not null)
            {
                findings.Skipped.Add(new SkippedCallSite(site.Path, site.Line, cref.SkipReason));
            }

            return;
        }

        var resolution = ResolveBoundCall(site, ctx, findings);
        if (resolution.Call is not { } call)
        {
            if (resolution.SkipReason is not null)
            {
                findings.Skipped.Add(new SkippedCallSite(site.Path, site.Line, resolution.SkipReason));
            }

            return;
        }

        var map = MapCallArguments(call, ctx);
        if (map.SkipReason is not null)
        {
            findings.Skipped.Add(new SkippedCallSite(site.Path, site.Line, map.SkipReason));
            return;
        }

        var skipReason = PlanSiteVariants(site, ctx, files, findings, call, map);
        if (skipReason is not null)
        {
            findings.Skipped.Add(new SkippedCallSite(site.Path, site.Line, skipReason));
        }
    }

    /// <summary>
    /// Phase G: the cref branch of PlanReference. A reference inside a doc comment is a cref, not a call: FindToken without findInsideTrivia would land on the token the comment is attached to. A cref
    /// with a parameter list is rewritten from the new signature (it would stop binding, CS1574/CS1580); a name-only cref binds by name and stays as written. Writes Findings.CrefListsByPath, never Skipped.
    /// </summary>
    private static CrefOutcome PlanCref(ReferenceSite site, ChangeContext ctx, FileSet files, Findings findings)
    {
        var crefToken = site.Root.FindToken(site.Span.Start, findInsideTrivia: true);
        if (!(crefToken.Parent?.AncestorsAndSelf().OfType<NameMemberCrefSyntax>().FirstInOrderOrDefault() is { } crefMember && crefMember.Name.Span.Contains(crefToken.Span)))
        {
            return new CrefOutcome(false, null);
        }

        if (crefMember.Parameters is not { } crefParameters)
        {
            return new CrefOutcome(true, null);
        }

        // TODO: in a project that sees a retargeted copy of the symbol this lookup misses, so the cref keeps the old parameter list.
        var crefSymbol = site.Model.GetSymbolInfo(crefMember, ctx.CancellationToken).Symbol as IMethodSymbol;
        if (crefSymbol == null || !ctx.Hierarchy.ChangedDeclarations.TryGetValue(crefSymbol.OriginalDefinition, out var crefTarget))
        {
            return new CrefOutcome(true, null);
        }

        // The types are those of the declaration the cref names (a generic override spells them differently).
        var newCrefParameters = BuildCrefParameterList(crefParameters, ctx.Parameters, crefTarget.ParameterList.Parameters.ToList(), files.ModelByPath[(FilePathWrapper)crefTarget.Document.FilePath!], crefTarget.ParameterList.SpanStart);
        if (newCrefParameters == null)
        {
            return new CrefOutcome(true, "A doc-comment cref to the method has a parameter list that cannot be rewritten for the new signature (a parameter type cannot be written as a cref).");
        }

        if (!findings.CrefListsByPath.TryGetValue(site.Path, out var crefLists))
        {
            crefLists = new();
            findings.CrefListsByPath[site.Path] = crefLists;
        }

        crefLists[crefParameters] = newCrefParameters;
        return new CrefOutcome(true, null);
    }

    /// <summary>
    /// Phase G: finds the call the reference is the callee of and binds it. A constructor reference has no InvocationExpressionSyntax - its call sites are
    /// `new Foo(...)` or `Foo x = new(...)` (BaseObjectCreationExpressionSyntax; ArgumentList is nullable there). The nearest call-like ancestor decides: a constructor
    /// initializer and a primary-constructor base call are call sites too. The reference must be that call's callee, otherwise it is an argument such as a method group.
    /// Writes Findings.OldArgumentNames for a call that names renamed parameters (before any later skip); a nameof is a silent skip (both fields null).
    /// </summary>
    private static CallResolution ResolveBoundCall(ReferenceSite site, ChangeContext ctx, Findings findings)
    {
        var refSemanticModel = site.Model;
        var parameters = ctx.Parameters;
        var renamedBase = ctx.RenamedBase;

        var token = site.Root.FindToken(site.Span.Start);
        var nearestCall = FindNearestCall(token);
        if (nearestCall is InvocationExpressionSyntax possibleNameof && IsNameofInvocation(possibleNameof, refSemanticModel))
        {
            // nameof(Save) is a compile-time string, not a call: there is no argument list to migrate and nothing to skip, so the reference is left as written.
            return new CallResolution(null, null);
        }

        SyntaxNode? invocation = nearestCall != null && IsCalleeToken(nearestCall, token) ? nearestCall : null;
        if (invocation == null)
        {
            return new CallResolution(null, "Reference is not a simple invocation or object-creation expression with an argument list (e.g. method group, delegate conversion, or object-initializer-only construction).");
        }

        var boundMethod = refSemanticModel.GetSymbolInfo(invocation, ctx.CancellationToken).Symbol as IMethodSymbol;
        if (boundMethod == null)
        {
            return new CallResolution(null, "Could not resolve the bound overload for this call site via the semantic model.");
        }

        // A reduced extension call (receiver.M(a)) has no argument for the `this` receiver and numbers boundMethod.Parameters without it,
        // so every bound ordinal is shifted by one to land on the declaration's own parameter index (the receiver is parameter 0).
        // The receiver stays first and unchanged in a reduced call; any other treatment of it cannot be written in that form, so the site is skipped.
        var receiverOffset = boundMethod.ReducedFrom != null ? 1 : 0;
        if (renamedBase is not null && ctx.OldSignature != ChangeSignatureOldSignature.remove)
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
                findings.OldArgumentNames[invocation] = onWrapper;
            }
        }

        if (receiverOffset == 1 && !(parameters is [ExistingParameterSpec { OriginalIndex: 0 }, ..]))
        {
            return new CallResolution(null, "Call is an extension method called on its receiver, and the change moves or removes the receiver (the 'this' parameter), so the call cannot keep that form.");
        }

        return new CallResolution(new BoundCall(invocation, boundMethod, receiverOffset), null);
    }

    /// <summary>
    /// Phase G: maps each original parameter ordinal to the argument syntax actually supplied at this call site (null if the argument was omitted, relying on the parameter's own
    /// default). The null-forgiving ArgumentList access is safe: the object-creation branch only matches nodes whose ArgumentList is non-null. SkipReason is set when the arguments
    /// cannot be re-ordered safely.
    /// </summary>
    private static CallArgumentMap MapCallArguments(BoundCall call, ChangeContext ctx)
    {
        var invocation = call.Invocation;
        var boundMethod = call.BoundMethod;
        var receiverOffset = call.ReceiverOffset;
        var originalParams = ctx.Check.OriginalParams;

        var argsByOriginalIndex = new ArgumentSyntax?[originalParams.Count];
        // Expanded params call: the positional arguments past the last declared parameter all belong to the params parameter
        // (the first one binds to it by ordinal below). They are carried right after that parameter's slot, in source order.
        var paramsExtraIndexes = new List<int>();
        var paramsOrdinal = originalParams.Count - 1;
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

                    return new CallArgumentMap(argsByOriginalIndex, paramsExtraIndexes, arguments, paramsOrdinal, "Call passes more positional arguments than the bound method declares parameters and is not a plain expanded params call, so its arguments cannot be re-ordered safely.");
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

        // Extra params arguments need the params parameter's own first argument to follow; without it (a named argument claimed the slot
        // or the call is malformed) their place in the new list is not known, so the call is left alone instead of guessed at.
        if (paramsExtraIndexes.Count > 0 && argsByOriginalIndex[paramsOrdinal] == null)
        {
            return new CallArgumentMap(argsByOriginalIndex, paramsExtraIndexes, arguments, paramsOrdinal, "Call passes extra positional arguments to a params parameter whose own argument could not be identified, so its arguments cannot be re-ordered safely.");
        }

        return new CallArgumentMap(argsByOriginalIndex, paramsExtraIndexes, arguments, paramsOrdinal, null);
    }

    /// <summary>
    /// Phase G: plans the call's argument list for the variants this oldSignature can still end up as (remove: no wrapper, keepAsDeprecatedWrapper: wrapper, auto: either) and records the
    /// site in files.PlansByPath, Findings.PlannedLines and Findings.Migrated. Returns the reason the site is skipped, or null when it is planned.
    /// </summary>
    private static string? PlanSiteVariants(ReferenceSite site, ChangeContext ctx, FileSet files, Findings findings, BoundCall call, CallArgumentMap map)
    {
        var refDocPath = site.Path;
        var refLineNumber = site.Line;
        var parameters = ctx.Parameters;
        var invocation = call.Invocation;
        var boundMethod = call.BoundMethod;
        var receiverOffset = call.ReceiverOffset;
        var argsByOriginalIndex = map.ByOriginalIndex;
        var paramsExtraIndexes = map.ParamsExtraIndexes;
        var arguments = map.Arguments;
        var paramsOrdinal = map.ParamsOrdinal;
        var originalParams = ctx.Check.OriginalParams;
        var changedDeclarations = ctx.Hierarchy.ChangedDeclarations;
        var nonConstantDefaultSlots = ctx.Defaults.NonConstantDefaultSlots;

        var unboundDefault = ctx.Defaults.ScopeCheckedDefaults
            .Select(d => (Default: d, Problem: ChangeSignatureWrapper.DefaultBindingProblem(site.Model, invocation.SpanStart, d.Expression, d.ParameterType, ChangeSignatureWrapper.IsInstanceContext(invocation))))
            .FirstInOrderOrDefault(check => check.Problem is not null);
        if (unboundDefault.Problem is not null)
        {
            return $"defaultValue '{unboundDefault.Default.Text}' of new parameter '{unboundDefault.Default.Name}' does not bind in this scope: {unboundDefault.Problem}.";
        }

        // Build the new argument list in new-parameter order (PlanCallSiteArguments). An omitted optional parameter stays omitted and a later argument is then written
        // named (`loopLatch: latch`); a named argument stays named. A new parameter is NOT written into the call when the declaration makes it optional (the call
        // omits it and keeps compiling); it is filled with its defaultValue only when it ends up required (wrapper mode, a required parameter after it, or a non-constant
        // default). Only a params argument, which cannot be named, still gets every earlier omitted slot materialized. Decided: no per-call flag.
        // The site is skipped when any of the variants cannot be planned.
        List<PlanArgument>? optionalPlan = null;
        List<PlanArgument>? filledPlan = null;
        string? planSkipReason = null;
        // Names, defaults and required slots are those of the declaration this call binds to, which may differ across the hierarchy.
        var boundDeclaredParams = ChangeSignatureHierarchy.BoundParameters(boundMethod, changedDeclarations, originalParams);
        var boundHasParams = boundMethod.Parameters is [.., { IsParams: true }];
        if (!ctx.KeepRequested)
        {
            var optionalSlots = ClassifySlots(parameters, boundDeclaredParams, nonConstantDefaultSlots, wrapperMode: false);
            (optionalPlan, planSkipReason) = PlanCallSiteArguments(parameters, boundDeclaredParams, boundHasParams, argsByOriginalIndex, arguments, paramsExtraIndexes, receiverOffset, paramsOrdinal, optionalSlots.AddedRequired, optionalSlots.DefaultDropped);
        }

        if (planSkipReason is null && ctx.OldSignature != ChangeSignatureOldSignature.remove)
        {
            var filledSlots = ClassifySlots(parameters, boundDeclaredParams, nonConstantDefaultSlots, wrapperMode: true);
            (filledPlan, planSkipReason) = PlanCallSiteArguments(parameters, boundDeclaredParams, boundHasParams, argsByOriginalIndex, arguments, paramsExtraIndexes, receiverOffset, paramsOrdinal, filledSlots.AddedRequired, filledSlots.DefaultDropped);
        }

        if (planSkipReason is not null)
        {
            return planSkipReason;
        }

        // Each plan is over the ORIGINAL node: every slot either carries over the argument at a given index of the (possibly already-rewritten) current argument
        // list, or inserts a literal expression. Resolving carried arguments from the rewritten node at apply time keeps edits to call sites nested inside an
        // argument (e.g. Process(Process(...), ...)). A call a plan would leave as written is stored as null: it is no edit, but it is still a planned site for the
        // call-binding check (it binds to the new member).
        var optionalEdit = optionalPlan != null && !LeavesCallUnchanged(optionalPlan, arguments) ? optionalPlan : null;
        var filledEdit = filledPlan != null && !LeavesCallUnchanged(filledPlan, arguments) ? filledPlan : null;
        if (files.PlansByPath[refDocPath].TryAdd(invocation, new CallSitePlan(optionalEdit, filledEdit)))
        {
            findings.PlannedLines.Add(new PlannedSite(refDocPath.ToString(), refLineNumber));
            if (filledPlan != null)
            {
                findings.Migrated.Add(ChangeSignatureWrapper.DescribeMigratedCall(refDocPath, refLineNumber, invocation, arguments, filledPlan));
            }
        }

        return null;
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
    private static ArgumentPlan PlanCallSiteArguments(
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
                        return new ArgumentPlan(null, NoDefaultToMaterialize);
                    }

                    literal[slot] = originalDefault;
                }
                else if (parameters[slot] is NewParameterSpec { DefaultValueExpression: { } newDefault } && !string.IsNullOrWhiteSpace(newDefault))
                {
                    literal[slot] = SyntaxFactory.ParseExpression(newDefault);
                }
                else
                {
                    return new ArgumentPlan(null, NoDefaultToMaterialize);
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
                    return new ArgumentPlan(null, NoDefaultToMaterialize);
                }
            }
        }

        var plan = new List<PlanArgument>();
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
                plan.Add(new PlanArgument(arguments.IndexOf(source), null, name));
                if (parameters[slot] is ExistingParameterSpec { } boundSpec && boundSpec.OriginalIndex == paramsOrdinal)
                {
                    // The rest of an expanded params call follows its slot; when the params parameter is removed this branch is never
                    // reached, so all of its arguments go with it.
                    plan.AddRange(paramsExtraIndexes.Select(index => new PlanArgument(index, null, null)));
                }
            }
            else
            {
                plan.Add(new PlanArgument(-1, literal[slot], name));
            }
        }

        return new ArgumentPlan(plan, null);
    }

    /// <summary>True when rewriting the call with <paramref name="plan"/> would give back its current argument list: same arguments, same order, same names, nothing inserted.</summary>
    private static bool LeavesCallUnchanged(IReadOnlyList<PlanArgument> plan, SeparatedSyntaxList<ArgumentSyntax> arguments)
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
    /// Comment rule: an item's own comments are the ones on the lines above it and the ones behind it or behind its comma. A removed item takes its own
    /// comments with it (so a comment or commented-out code directly above a removed item goes too); every comment of a kept item is kept.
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

        // TODO: comments are still lost for comma-first lists (a comment on a comma's leading trivia) and for a call whose only line break is a comment before ')'.
        EndLineComments(current, rebuilt);
        return SyntaxFactory.SeparatedList<TNode>(rebuilt);
    }

    // A `//` comment runs to the end of its line, and it travels with its item while the line break belongs to the slot. A comment that lands where the slot
    // has no line break would swallow the tokens behind it (the next item, a comma, the closing parenthesis), so it gets the list's own line end here,
    // followed by the indentation of an item line when the next element brings none. A moved comment that sat on its own line gets its line back the same way.
    private static void EndLineComments<TNode>(SeparatedSyntaxList<TNode> current, List<SyntaxNodeOrToken> rebuilt) where TNode : SyntaxNode
    {
        var afterOpen = current[0].GetFirstToken().GetPreviousToken().TrailingTrivia;
        var lineEnd = afterOpen
            .Concat(current.GetSeparators().SelectMany(separator => separator.TrailingTrivia))
            .Concat(current.SelectMany(item => item.GetLeadingTrivia().Concat(item.GetTrailingTrivia())))
            .FirstInOrderOrDefault(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia));
        if (!lineEnd.IsKind(SyntaxKind.EndOfLineTrivia))
        {
            return; // a list without any line end holds no `//` comment
        }

        // Leading trivia starts on a line of its own, so a first item that brings a comment there needs the line end the parenthesis does not give it.
        if (rebuilt.Count > 0 && rebuilt[0].GetLeadingTrivia().Any(IsCommentTrivia) && !afterOpen.Any(SyntaxKind.EndOfLineTrivia))
        {
            rebuilt[0] = rebuilt[0].WithLeadingTrivia(rebuilt[0].GetLeadingTrivia().Insert(0, lineEnd));
        }

        var indent = current.Select(item => item.GetLeadingTrivia().LastInOrderOrDefault()).FirstInOrderOrDefault(trivia => trivia.IsKind(SyntaxKind.WhitespaceTrivia));
        for (var index = 0; index < rebuilt.Count; index++)
        {
            var trailing = rebuilt[index].GetTrailingTrivia().ToList();
            var next = index + 1 < rebuilt.Count ? rebuilt[index + 1].GetLeadingTrivia().ToList() : [];
            var comment = trailing.FindLastIndex(trivia => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia));
            var openComment = comment >= 0 && trailing.FindIndex(comment, trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia)) < 0;
            var ownLineComment = next.Any(IsCommentTrivia) && !trailing.Any(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia));
            if ((!openComment && !ownLineComment) || next.FirstInOrderOrDefault(trivia => !trivia.IsKind(SyntaxKind.WhitespaceTrivia)).IsKind(SyntaxKind.EndOfLineTrivia))
            {
                continue;
            }

            while (trailing.Count > 0 && trailing[^1].IsKind(SyntaxKind.WhitespaceTrivia))
            {
                trailing.RemoveAt(trailing.Count - 1);
            }

            trailing.Add(lineEnd);
            if (indent.IsKind(SyntaxKind.WhitespaceTrivia) && (next.Count == 0 || !next[0].IsKind(SyntaxKind.WhitespaceTrivia)))
            {
                trailing.Add(indent);
            }

            rebuilt[index] = rebuilt[index].WithTrailingTrivia(trailing);
        }
    }

    /// <summary>
    /// The final gate of ChangeSignatureAsync: applies the planned file texts to a trial solution, captures every call of the changed
    /// member's name there and in the original, and refuses the whole change (before anything is written) when a call would bind to a
    /// different method than the plan accounts for, or when the check itself cannot run. Skipped only when the trial has compile errors of
    /// its own: the write's compile gate reports those with their real cause, and unbound calls would only add noise.
    /// </summary>
    internal static async Task RequireSignatureChangeKeepsCallBindingsAsync(Solution solution, IReadOnlyList<ChangedDeclaration> changed, string methodName, Dictionary<FilePathWrapper, string> trialChanges, bool wrapperMode, IReadOnlyCollection<PlannedSite> plannedSites, IReadOnlyCollection<SkippedCallSite> skippedSites, CancellationToken cancellationToken)
    {
        CallBindingCheckResult check;
        try
        {
            var trial = await ValidationEngine.ValidateChangesWithCandidateAsync(solution, trialChanges, null, cancellationToken);
            if (trial.Report.IsError)
            {
                return;
            }

            check = await ChangeSignatureCallBindingCheck.CheckAsync(solution, trial.Candidate, changed, methodName, wrapperMode, plannedSites.Select(s => (s.FilePath, s.Line)).ToList(), skippedSites.Select(s => (s.FilePath.ToString(), s.LineNumber)).ToList(), cancellationToken);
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
            throw CallBindingCheck.RefusalException(check, $"change the signature of '{methodName}'", solutionRoot: Path.GetDirectoryName(solution.FilePath), suffix: fix);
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
        var target = constructor.OriginalDefinition;
        var targetId = target.GetDocumentationCommentId();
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
                    && IsTarget(bound.OriginalDefinition)
                    && seen.Add((document.FilePath, creation.NewKeyword.SpanStart)))
                {
                    calls.Add((document, creation.NewKeyword.Span));
                }
            }
        }

        return calls;

        // A referencing project that resolves another version of a shared reference sees a retargeted copy of the symbol,
        // which is not equal to the source one (SymbolFinder handles that; this scan has to).
        bool IsTarget(IMethodSymbol bound) => SymbolEqualityComparer.Default.Equals(bound, target)
            || (targetId is not null && bound.ContainingAssembly?.Name == target.ContainingAssembly?.Name && bound.GetDocumentationCommentId() == targetId);
    }

    /// <summary>The most skipped call sites a refusal lists by file:line; the rest are counted ("... and N more.").</summary>
    internal const int MaxListedSkippedSites = 5;

    /// <summary>The plan of one call site (null Plan with a SkipReason when it cannot be planned).</summary>
    private sealed record ArgumentPlan(List<PlanArgument>? Plan, string? SkipReason);

    /// <summary>The two plan variants of one call site: Optional (change without a wrapper) and Filled (with a wrapper); null when that variant leaves the call as written.</summary>
    private sealed record CallSitePlan(List<PlanArgument>? Optional, List<PlanArgument>? Filled);

    /// <summary>File and 1-based line of a call site the change plans to rewrite.</summary>
    internal sealed record PlannedSite(string FilePath, int Line);

    /// <summary>Phases A and B: the loaded document and the resolved target. MethodDecl is null for a primary constructor (PrimaryType is then set).</summary>
    private sealed record TargetResolution(Solution Committed, Solution Solution, Document Document, CompilationUnitSyntax Root, SemanticModel SemanticModel, BaseMethodDeclarationSyntax? MethodDecl, TypeDeclarationSyntax? PrimaryType, ParameterListSyntax DeclaredParameterList, IMethodSymbol DeclaredSymbol);

    /// <summary>Phase C: the target's own parameters and the original indexes the new list keeps (validated in range and unique).</summary>
    private sealed record ParameterCheck(List<ParameterSyntax> OriginalParams, List<int> ExistingIndexes);

    /// <summary>Phase D: every declaration the new list is written to, and the per-file roots, documents and models they and the call sites are planned against. The three dictionaries are one shared set of instances (never copied).</summary>
    private sealed record HierarchyContext(FilePathWrapper DeclPath, IReadOnlyList<HierarchyDeclaration> Declarations, Dictionary<ISymbol, HierarchyDeclaration> ChangedDeclarations, Dictionary<FilePathWrapper, SyntaxNode> RootByPath, Dictionary<FilePathWrapper, Document> DocumentByPath, Dictionary<FilePathWrapper, SemanticModel> ModelByPath);

    /// <summary>Phase E: the old and new signature text of a possible deprecated wrapper (empty when none is prepared) and why a wrapper is not possible (null when it is or is not needed).</summary>
    private sealed record WrapperGate(string OldSignatureText, string NewSignatureText, string? WrapperRefusal);

    /// <summary>Phase F: the new parameters' defaults that must bind at each call site, and the slots whose default is not a compile-time constant.</summary>
    // DTO-EXEMPT: the tuple list is the element type AnalyzeNewDefaults already returns; internal to ChangeSignature planning, never serialized.
    private sealed record DefaultsAnalysis(List<(int Slot, string Name, string Text, ExpressionSyntax Expression, ITypeSymbol? ParameterType, bool NeedsScopeCheck, bool IsConstant)> ScopeCheckedDefaults, HashSet<int> NonConstantDefaultSlots);

    /// <summary>The request and the results of phases A-F, built once after the defaults analysis and read by the later phases.</summary>
    private sealed record ChangeContext(FilePathWrapper FilePath, string MethodName, IReadOnlyList<SignatureParameterSpec> Parameters, ChangeSignatureOldSignature OldSignature, bool AutoRequested, bool KeepRequested, RenamedSignatureRequest? RenamedBase, CancellationToken CancellationToken, TargetResolution Target, ParameterCheck Check, HierarchyContext Hierarchy, WrapperGate Gate, DefaultsAnalysis Defaults)
    {
        /// <summary>Rewrites the target declaration after its parameter list is changed (the inlined-parameter local); null for a plain signature change.</summary>
        public Func<MethodDeclarationSyntax, string, MethodDeclarationSyntax>? BodyRewrite { get; init; }
    }

    /// <summary>Phase J input: the new parameter lists keyed by the original list node, the old-signature decision, the target's declaration and the two annotations that find the new member and the wrapper again after the rewrite. MethodDecl is null for a primary constructor.</summary>
    private sealed record DeclarationRewrite(Dictionary<ParameterListSyntax, ParameterListSyntax> NewLists, bool WrapperMode, string NewSignatureText, BaseMethodDeclarationSyntax? MethodDecl, ParameterListSyntax DeclaredParameterList, IMethodSymbol DeclaredSymbol, SyntaxAnnotation WrapperAnnotation, SyntaxAnnotation MemberAnnotation);

    /// <summary>Phase J output: the texts by caller path and by document path.</summary>
    private sealed record ApplyEditsOutcome(DocumentChangeSet Result, DocumentChangeSet TrialChanges);

    /// <summary>Phase G: the files the call sites are planned against. RootByPath, DocumentByPath and ModelByPath are the same instances as HierarchyContext's (never copied); PlansByPath is seeded from RootByPath.Keys (its insertion order fixes the order of the result). Register keeps PlansByPath.Keys == RootByPath.Keys == DocumentByPath.Keys; ModelByPath is a subset.</summary>
    private sealed class FileSet
    {
        public FileSet(FilePathWrapper declPath, Dictionary<FilePathWrapper, SyntaxNode> rootByPath, Dictionary<FilePathWrapper, Document> documentByPath, Dictionary<FilePathWrapper, SemanticModel> modelByPath)
        {
            DeclPath = declPath;
            RootByPath = rootByPath;
            DocumentByPath = documentByPath;
            ModelByPath = modelByPath;
            PlansByPath = rootByPath.Keys.ToDictionary(path => path, _ => new Dictionary<SyntaxNode, CallSitePlan>());
        }

        public FilePathWrapper DeclPath
        {
            get;
        }

        public Dictionary<FilePathWrapper, SyntaxNode> RootByPath
        {
            get;
        }

        public Dictionary<FilePathWrapper, Document> DocumentByPath
        {
            get;
        }

        public Dictionary<FilePathWrapper, SemanticModel> ModelByPath
        {
            get;
        }

        public Dictionary<FilePathWrapper, Dictionary<SyntaxNode, CallSitePlan>> PlansByPath
        {
            get;
        }

        /// <summary>Adds a file to the set: its root, its document and an empty plans entry together.</summary>
        public void Register(FilePathWrapper path, SyntaxNode root, Document document)
        {
            RootByPath[path] = root;
            DocumentByPath[path] = document;
            PlansByPath[path] = new();
        }
    }

    /// <summary>Phase G: what the reference planning found. Migrated is settable because the list is replaced after the call-binding check (the list instance is not stable). The same Skipped instance is returned in the result and passed to the call-binding check.</summary>
    private sealed class Findings
    {
        /// <summary>Call sites left alone, in first-seen order (feeds the first-5 message and the method-group check).</summary>
        public List<SkippedCallSite> Skipped { get; } = new();

        /// <summary>File and line of every call site this change plans to rewrite; with Skipped it is the plan the call-binding check holds the result to.</summary>
        public List<PlannedSite> PlannedLines { get; } = new();

        public List<RewrittenCallSite> Migrated { get; set; } = new();

        /// <summary>Per call with a renamed named argument, the old names it takes if it stays on a wrapper (which keeps the old parameter names).</summary>
        public Dictionary<SyntaxNode, Dictionary<int, string>> OldArgumentNames { get; } = new();

        /// <summary>Doc-comment crefs with a parameter list that bind to the changed member: the original list and its replacement, per file.</summary>
        public Dictionary<FilePathWrapper, Dictionary<CrefParameterListSyntax, CrefParameterListSyntax>> CrefListsByPath { get; } = new();
    }

    /// <summary>One reported reference: its document and the span of the referencing token.</summary>
    private readonly record struct ReferenceLocation(Document Document, Microsoft.CodeAnalysis.Text.TextSpan Span);

    /// <summary>A reference whose file is loaded into the FileSet: path, 1-based line, the registered root, the model of that path and the span.</summary>
    private sealed record ReferenceSite(FilePathWrapper Path, int Line, SyntaxNode Root, SemanticModel Model, Microsoft.CodeAnalysis.Text.TextSpan Span);

    /// <summary>Phase G, PlanCref: whether the reference was a doc-comment cref (Handled, even when it is silently ignored) and the reason its parameter list cannot be rewritten (null when none).</summary>
    private sealed record CrefOutcome(bool Handled, string? SkipReason);

    /// <summary>Phase G: the call expression a reference is the callee of, its bound method and the receiver offset (1 for a reduced extension call, else 0).</summary>
    private sealed record BoundCall(SyntaxNode Invocation, IMethodSymbol BoundMethod, int ReceiverOffset);

    /// <summary>Phase G, ResolveBoundCall: the bound call, or the reason the site is skipped; both null is a silent skip (a nameof).</summary>
    private sealed record CallResolution(BoundCall? Call, string? SkipReason);

    /// <summary>Phase G, MapCallArguments: the written arguments by original parameter index (null for an omitted one), the indexes of the extra expanded-params arguments, all written arguments, the params ordinal, and the reason the call cannot be mapped (null when it can).</summary>
    private sealed record CallArgumentMap(ArgumentSyntax?[] ByOriginalIndex, List<int> ParamsExtraIndexes, SeparatedSyntaxList<ArgumentSyntax> Arguments, int ParamsOrdinal, string? SkipReason);

    private static string BuildSkippedSitesRefusal(IReadOnlyList<SkippedCallSite> skippedCallSites, string? wrapperRefusal)
    {
        var lines = new List<string> { $"Nothing was changed. Could not rewrite {skippedCallSites.Count} call site(s)" };
        var count = 0;
        foreach (var site in skippedCallSites)
        {
            if (count >= MaxListedSkippedSites)
            {
                break;
            }
            var fileName = Path.GetFileName(site.FilePath);
            lines.Add($"{fileName}:{site.LineNumber} ({site.Reason})");
            count++;
        }
        if (skippedCallSites.Count > MaxListedSkippedSites)
        {
            lines.Add($"... and {skippedCallSites.Count - MaxListedSkippedSites} more.");
        }
        if (wrapperRefusal is not null)
        {
            lines.Add("oldSignature auto cannot keep the old signature for them because " + wrapperRefusal);
        }

        lines.Add("Fix or remove those call sites first, or split the change.");
        return string.Join("; ", lines);
    }

    private static void RequireRemovedParametersUnused(IReadOnlyList<HierarchyDeclaration> declarations, IReadOnlyDictionary<FilePathWrapper, SemanticModel> modelByPath, IReadOnlyDictionary<ISymbol, HierarchyDeclaration> changedDeclarations, IReadOnlyCollection<int> existingIndexes, string methodName, RenamedSignatureRequest? renamedBase, bool singleRemoval, CancellationToken cancellationToken)
    {
        foreach (var declaration in declarations)
        {
            var declarationModel = modelByPath[(FilePathWrapper)declaration.Document.FilePath!];
            if (ChangeSignatureHierarchy.RemovedParameterUseRefusal(declaration, declarationModel, changedDeclarations, existingIndexes, methodName, cancellationToken, singleRemoval) is { } removedParameterStillUsed)
            {
                throw new TargetIneligibleException(ChangeSignatureRenamedBase.Restore(removedParameterStillUsed, renamedBase));
            }
        }
    }


    /// <summary>The retry that removes the old signature instead of keeping it as a wrapper.</summary>
    private static RetryInputsHint RemoveOldSignatureRetry() =>
        new(new Dictionary<string, string> { ["oldSignature"] = nameof(ChangeSignatureOldSignature.remove) }, []);

    /// <summary>
    /// A wrapper refusal decided before any call site is planned. The remove retry is offered only when every new parameter has a defaultValue:
    /// without one the repeated call would be refused too.
    /// </summary>
    private static TargetIneligibleException RefuseWrapper(string reason, IReadOnlyList<SignatureParameterSpec> parameters)
    {
        if (parameters.OfType<NewParameterSpec>().Any(spec => string.IsNullOrWhiteSpace(spec.DefaultValueExpression)))
        {
            return new TargetIneligibleException(reason + " Nothing was changed. oldSignature remove needs a defaultValue for every new parameter too.");
        }

        return new TargetIneligibleException(reason + " Nothing was changed.") { Facts = [RemoveOldSignatureRetry()] };
    }

    /// <summary>
    /// A refusal of the generated wrapper after the call sites are planned. The remove retry is offered only when every call site can be rewritten:
    /// with skipped sites the repeated call would be refused too, so they are reported instead.
    /// </summary>
    private static TargetIneligibleException RefuseWrapperRewrite(string reason, IReadOnlyList<SkippedCallSite> skipped)
    {
        if (skipped.Count > 0)
        {
            return new TargetIneligibleException($"{reason} Nothing was changed. oldSignature remove is refused too: {skipped.Count} call site(s) cannot be rewritten.")
            {
                StructuredDetail = skipped.Cast<object>().ToList(),
            };
        }

        return new TargetIneligibleException(reason + " Nothing was changed.") { Facts = [RemoveOldSignatureRetry()] };
    }

    private static void RequireNewParameterDefaults(IReadOnlyList<SignatureParameterSpec> parameters, bool keepRequested)
    {
        if (!keepRequested && parameters.OfType<NewParameterSpec>().FirstInOrderOrDefault(s => string.IsNullOrWhiteSpace(s.DefaultValueExpression)) is { } noDefault)
        {
            throw new TargetIneligibleException($"New parameter '{noDefault.Name}' has no defaultValue, and every migrated call site receives it as its fill-in argument. Nothing was changed. Pass defaultValue for '{noDefault.Name}'.");
        }
    }
}

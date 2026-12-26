using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.EditValidation;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.Basic.MemberMove;

public class MemberMoveEngine
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ValidationEngine _validationEngine;

    public MemberMoveEngine(IWorkspaceManager workspaceManager, ValidationEngine validationEngine)
    {
        _workspaceManager = workspaceManager;
        _validationEngine = validationEngine;
    }

    /// <summary>The caller's move with one input set.</summary>
    private static RetryInputsHint SetInput(string name, string value) => new(new Dictionary<string, string> { [name] = value }, []);

    /// <summary>The caller's move without the named inputs.</summary>
    private static RetryInputsHint RemoveInputs(params string[] names) => new(new Dictionary<string, string>(), names);

    /// <summary>A plain move. The inputs that only fit a forwarder go, so the repeated call is not refused for them.</summary>
    private static RetryInputsHint RemoveModeRetry() =>
        new(new Dictionary<string, string> { ["oldMember"] = nameof(MoveMemberOldMember.remove) }, ["forwarderReceiver", "unresolvedSites"]);

    /// <summary>The move into another class. targetFilePath and createStaticTarget describe the refused target, so both go.</summary>
    private static RetryInputsHint OtherTargetRetry(string targetClassName) =>
        new(new Dictionary<string, string> { ["targetClassName"] = targetClassName }, ["targetFilePath", "createStaticTarget"]);

    /// <summary>An array or object input value as the caller writes it.</summary>
    private static string JsonInput(object value) =>
        System.Text.Json.JsonSerializer.Serialize(value, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>The move with one fieldMap entry dropped; an emptied map is removed.</summary>
    private static RetryInputsHint FieldMapWithoutRetry(IReadOnlyDictionary<string, string> fieldMap, string sourceName) =>
        fieldMap.Count == 1
            ? RemoveInputs("fieldMap")
            : SetInput("fieldMap", JsonInput(fieldMap.Where(e => e.Key != sourceName).ToDictionary(e => e.Key, e => e.Value)));

    /// <summary>The move with one fieldMap entry pointing at a target field the engine does not know.</summary>
    private static RetryInputsHint FieldMapOtherTargetRetry(IReadOnlyDictionary<string, string> fieldMap, string sourceName) =>
        SetInput("fieldMap", JsonInput(fieldMap.ToDictionary(e => e.Key, e => e.Key == sourceName ? "<target field of a compatible type>" : e.Value)));

    /// <summary>
    /// The move with every overload of the moved methods listed, so none stays behind. Empty when an overload is declared in another
    /// part of a partial class, because one call selects members from one file only.
    /// </summary>
    private static IReadOnlyList<IEngineHint> AllOverloadsRetry(INamedTypeSymbol classSymbol, IReadOnlyList<MemberDeclarationSyntax> membersToMove)
    {
        var movedMethods = membersToMove.OfType<MethodDeclarationSyntax>().ToList();
        var movedNames = movedMethods.Select(m => m.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
        var overloads = classSymbol.GetMembers().OfType<IMethodSymbol>()
            .Where(s => movedNames.Contains(s.Name))
            .SelectMany(s => s.DeclaringSyntaxReferences)
            .Select(r => r.GetSyntax())
            .OfType<MethodDeclarationSyntax>()
            .ToList();
        if (movedMethods.Count == 0 || overloads.Any(o => o.SyntaxTree != movedMethods[0].SyntaxTree))
        {
            return [];
        }

        var names = membersToMove.Concat(overloads).SelectMany(MoveMemberStaticness.RetryNames).Distinct(StringComparer.Ordinal).ToList();
        return [SetInput("memberNames", JsonInput(names))];
    }

    /// <summary>
    /// Refuses a move that would write a new class file over a file that already exists, either on disk or as a document in the solution.
    /// </summary>
    private static void RequireNewClassFileFree(Solution solution, string newFilePath, string targetClassName)
    {
        if (File.Exists(newFilePath) || solution.GetDocumentIdsWithFilePath(newFilePath).Any())
        {
            throw new InvalidArgumentException($"A new class '{targetClassName}' would be written to '{newFilePath}', but that file already exists. Nothing was written. Options: pass a different targetClassName, or declare class '{targetClassName}' first and move the members into it.")
            {
                Facts = [OtherTargetRetry("<other class name>")],
            };
        }
    }

    /// <summary>
    /// Refuses oldMember keep-mode requests this slice cannot honour, before any route runs or any write.
    /// With oldMember remove it rejects a forwarderReceiver (which would otherwise be a silent no-op). A plain move of an extension
    /// method is refused only when a reduced call site exists (<see cref="RequireNoReducedExtensionCallsAsync"/>, which needs the solution).
    /// Generic methods are eligible; extension methods in the keep modes (owner ruling D7), virtual/abstract/override and
    /// interface-implementing methods are refused. A listed private method moves WITHOUT a forwarder
    /// (<see cref="MovesWithoutForwarder"/>) and is refused only when something that stays in the source class still uses it.
    /// </summary>
    private static void RequireKeepModeEligible(MoveMemberOldMember oldMember, string? forwarderReceiver, IReadOnlyList<MemberDeclarationSyntax> membersToMove, string className, string targetClassName, bool targetIsBaseType, INamedTypeSymbol? classSymbol, SemanticModel? semanticModel, CancellationToken cancellationToken)
    {
        if (oldMember == MoveMemberOldMember.remove)
        {
            if (forwarderReceiver != null)
            {
                throw new InvalidArgumentException("forwarderReceiver needs oldMember keepDelegator or keepAsDeprecatedWrapper. With oldMember remove the source member is deleted and there is no forwarder to receive it. Omit forwarderReceiver or choose a keep mode.")
                {
                    Facts = [RemoveInputs("forwarderReceiver")],
                };
            }

            // D7 (plain move): an extension method is refused only when a reduced call site exists; that needs the solution, so it is
            // checked by RequireNoReducedExtensionCallsAsync, called right after this method. Keep modes refuse every extension method below.
            return;
        }

        if (targetIsBaseType)
        {
            throw new TargetIneligibleException($"oldMember '{oldMember}' cannot be used when '{targetClassName}' is a base type of '{className}': the source already inherits the member and a forwarder would hide the base member. Use oldMember remove.")
            {
                Facts = [RemoveModeRetry()],
            };
        }

        if (membersToMove.Any(m => m is not MethodDeclarationSyntax))
        {
            throw new TargetIneligibleException($"oldMember '{oldMember}' supports only methods in this slice; a property, field or nested type was requested. Move methods only, or use oldMember remove.")
            {
                Facts = [RemoveModeRetry()],
            };
        }

        if (classSymbol != null && classSymbol.DeclaringSyntaxReferences.Length > 1)
        {
            throw new TargetIneligibleException($"oldMember '{oldMember}' cannot be used: class '{className}' is partial ({classSymbol.DeclaringSyntaxReferences.Length} declaration parts) and receiver lookup reads one part only. Use oldMember remove, or move from a non-partial class.")
            {
                Facts = [RemoveModeRetry()],
            };
        }

        foreach (var method in membersToMove.OfType<MethodDeclarationSyntax>())
        {
            var methodSymbol = semanticModel?.GetDeclaredSymbol(method, cancellationToken) as IMethodSymbol;
            // Generic methods are supported: BuildForwarder mirrors the type parameters and constraints and calls the
            // target with explicit type arguments. Extension methods stay refused (checked by syntax too, so a null
            // semantic model cannot let one through).
            var isExtension = methodSymbol?.IsExtensionMethod == true
                || (method.ParameterList.Parameters.Count > 0 && method.ParameterList.Parameters[0].Modifiers.Any(SyntaxKind.ThisKeyword));
            if (isExtension)
            {
                throw new TargetIneligibleException($"oldMember '{oldMember}' does not support extension method '{method.Identifier.Text}': a forwarder would have to call a static target with the receiver as first argument, which keep modes do not generate. Use oldMember remove.")
                {
                    Facts = [RemoveModeRetry()],
                };
            }

            if (methodSymbol != null && (methodSymbol.IsVirtual || methodSymbol.IsAbstract || methodSymbol.IsOverride))
            {
                throw new TargetIneligibleException($"oldMember '{oldMember}' cannot forward '{method.Identifier.Text}': it is virtual, abstract or override, and a forwarder would change dispatch. Use oldMember remove.")
                {
                    Facts = [RemoveModeRetry()],
                };
            }

            if (methodSymbol != null && classSymbol != null && ImplementsInterfaceMember(classSymbol, methodSymbol))
            {
                throw new TargetIneligibleException($"oldMember '{oldMember}' cannot forward '{method.Identifier.Text}': it implements an interface member. Use oldMember remove.")
                {
                    Facts = [RemoveModeRetry()],
                };
            }

            if (MovesWithoutForwarder(method))
            {
                RequireNoStayingUsers(oldMember, method, membersToMove, className, targetClassName, semanticModel, cancellationToken);
                continue;
            }

            // The forwarder calls the target from the source class, so a member that stays protected there is CS0122. Nothing widens it today.
            if (methodSymbol is { DeclaredAccessibility: Accessibility.Protected or Accessibility.ProtectedAndInternal })
            {
                throw new TargetIneligibleException($"oldMember '{oldMember}' cannot forward '{method.Identifier.Text}': it is {methodSymbol.DeclaredAccessibility}, so the forwarder in '{className}' could not call it on '{targetClassName}' (CS0122). Make it internal or public first, or use oldMember remove if nothing in '{className}' still calls it.")
                {
                    Facts = [new AccessibilityChangeHint(method.SyntaxTree.FilePath, method.Identifier.Text), RemoveModeRetry()],
                };
            }
        }

        if (forwarderReceiver != null && membersToMove.All(m => MoveMemberStaticness.IsStatic(m, semanticModel, cancellationToken)))
        {
            throw new InvalidArgumentException("forwarderReceiver applies only to instance moves, and the moved members are static. Omit forwarderReceiver for a static move.")
            {
                Facts = [RemoveInputs("forwarderReceiver")],
            };
        }
    }

    /// <summary>
    /// A private method (not an explicit interface implementation) listed in a keep-mode move: only the source class can call it,
    /// so it moves like a plain move and leaves no forwarder.
    /// </summary>
    private static bool MovesWithoutForwarder(MemberDeclarationSyntax member) =>
        member is MethodDeclarationSyntax { ExplicitInterfaceSpecifier: null } method
        && !method.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword) || m.IsKind(SyntaxKind.InternalKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword));

    /// <summary>
    /// Refuses moving a private helper that something left in the source class still uses. A use inside a moved member leaves with
    /// it; a forwarder keeps only the signature, so of a forwarded member only its parameter defaults still count.
    /// </summary>
    private static void RequireNoStayingUsers(MoveMemberOldMember oldMember, MethodDeclarationSyntax helper, IReadOnlyList<MemberDeclarationSyntax> membersToMove, string className, string targetClassName, SemanticModel? semanticModel, CancellationToken cancellationToken)
    {
        if (helper.Parent is not TypeDeclarationSyntax sourceType || semanticModel?.GetDeclaredSymbol(helper, cancellationToken) is not { } helperSymbol)
        {
            return;
        }

        var helperName = helper.Identifier.ValueText;
        var users = new List<string>();
        foreach (var name in sourceType.DescendantNodes().OfType<SimpleNameSyntax>().Where(n => n.Identifier.ValueText == helperName))
        {
            var movedOwner = membersToMove.FirstInOrderOrDefault(m => m.Span.Contains(name.Span));
            var inKeptDefault = movedOwner is MethodDeclarationSyntax kept && !MovesWithoutForwarder(kept)
                && kept.ParameterList.Parameters.Any(p => p.Default?.Span.Contains(name.Span) == true);
            if (movedOwner != null && !inKeptDefault)
            {
                continue;
            }

            // nameof(Helper) binds only as a candidate (method group), so candidates count too.
            var info = semanticModel.GetSymbolInfo(name, cancellationToken);
            if (!info.CandidateSymbols.Append(info.Symbol).Any(s => SymbolEqualityComparer.Default.Equals(s?.OriginalDefinition, helperSymbol.OriginalDefinition)))
            {
                continue;
            }

            var user = name.Ancestors().OfType<MemberDeclarationSyntax>().FirstInOrder();
            var line = name.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            users.Add($"{MemberSelection.DeclaredNames(user).FirstInOrderOrDefault() ?? user.Kind().ToString()} (line {line})");
        }

        if (users.Count > 0)
        {
            throw new TargetIneligibleException($"oldMember '{oldMember}' cannot move private method '{helperName}': it moves without a forwarder, and member(s) that stay in '{className}' still use it: {string.Join(", ", users.Distinct())}. '{className}' could not call it as a private member of '{targetClassName}' (CS0122). Nothing was written. Options: add those member(s) to memberNames, leave '{helperName}' out of memberNames, or widen it to internal first so it moves with a forwarder.")
            {
                Facts = [new AccessibilityChangeHint(helper.SyntaxTree.FilePath, helperName)],
            };
        }
    }

    /// <summary>
    /// Refuses moving a member that uses the source class's own type parameter, because the target cannot see it. Skipped for a base type
    /// target and when the target declares a type parameter of the same name, since the name still binds there and the compile gate checks the rest.
    /// </summary>
    private static void RequireNoContainingTypeParameters(IReadOnlyList<MemberDeclarationSyntax> membersToMove, string className, string targetClassName, bool targetIsBaseType, INamedTypeSymbol? classSymbol, INamedTypeSymbol? targetClassSymbol, SemanticModel? semanticModel, CancellationToken cancellationToken)
    {
        if (targetIsBaseType || classSymbol == null || semanticModel == null || classSymbol.TypeParameters.Length == 0)
        {
            return;
        }

        foreach (var member in membersToMove)
        {
            foreach (var name in member.DescendantNodes().OfType<SimpleNameSyntax>())
            {
                if (semanticModel.GetSymbolInfo(name, cancellationToken).Symbol is ITypeParameterSymbol parameter
                    && SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, classSymbol)
                    && targetClassSymbol?.TypeParameters.Any(t => t.Name == parameter.Name) != true)
                {
                    throw new TargetIneligibleException($"Cannot move a member out of generic class '{className}': it uses the class's type parameter '{parameter.Name}', which '{targetClassName}' cannot see. Give the method its own type parameter first, or move only members that do not use '{parameter.Name}'.");
                }
            }
        }
    }

    /// <summary>
    /// D7 for a plain move (oldMember remove): an extension method is refused only when at least one REDUCED call site exists
    /// anywhere in the solution (<c>"a".Foo(1)</c>, bound to the method in reduced form). Such a call has no class qualifier to
    /// retarget, so the static-move call-site rewrite would turn it into <c>Target.Foo(1)</c> and drop the receiver (CS7036).
    /// Callers that use the static form (<c>Ext.Foo("a", 1)</c>) or no callers at all move through the normal static path.
    /// Names up to three sites (file:line and the call text). Nothing has been written when this throws.
    /// </summary>
    private static async Task RequireNoReducedExtensionCallsAsync(Solution solution, MoveMemberOldMember oldMember, IReadOnlyList<MemberDeclarationSyntax> membersToMove, SemanticModel? semanticModel, CancellationToken cancellationToken)
    {
        const int MaxSitesListed = 3;
        if (oldMember != MoveMemberOldMember.remove || semanticModel == null)
        {
            return;
        }

        foreach (var method in membersToMove.OfType<MethodDeclarationSyntax>())
        {
            if (semanticModel.GetDeclaredSymbol(method, cancellationToken) is not IMethodSymbol { IsExtensionMethod: true } symbol)
            {
                continue;
            }

            var sites = new List<string>();
            var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
            foreach (var location in references.SelectMany(r => r.Locations).Where(l => !l.IsCandidateLocation))
            {
                var document = location.Document;
                var root = await document.GetSyntaxRootAsync(cancellationToken);
                var model = await document.GetSemanticModelAsync(cancellationToken);
                var name = root?.FindNode(location.Location.SourceSpan, getInnermostNodeForTie: true).AncestorsAndSelf().OfType<SimpleNameSyntax>().FirstInOrderOrDefault();
                if (name == null || model == null || model.GetSymbolInfo(name, cancellationToken).Symbol is not IMethodSymbol { ReducedFrom: not null })
                {
                    continue;
                }

                var call = (SyntaxNode?)name.Ancestors().OfType<InvocationExpressionSyntax>().FirstInOrderOrDefault() ?? name.Parent ?? name;
                var callText = string.Join(" ", call.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (callText.Length > 80)
                {
                    callText = callText[..80] + "...";
                }

                var line = location.Location.GetLineSpan().StartLinePosition.Line + 1;
                sites.Add($"{document.FilePath}:{line} `{callText}`");
            }

            if (sites.Count == 0)
            {
                continue;
            }

            var listed = string.Join("; ", sites.Take(MaxSitesListed));
            var more = sites.Count > MaxSitesListed ? $" and {sites.Count - MaxSitesListed} more" : string.Empty;
            // A class already alone in a file of its own name has nowhere to move to, so no type move is offered then.
            var extensionPath = method.SyntaxTree.FilePath;
            IReadOnlyList<IEngineHint> facts = string.Equals(Path.GetFileNameWithoutExtension(extensionPath), symbol.ContainingType.Name, StringComparison.OrdinalIgnoreCase)
                ? []
                : [new TypeMoveHint(extensionPath, symbol.ContainingType.Name)];
            throw new TargetIneligibleException($"MoveMember does not support extension method '{method.Identifier.Text}' while it has reduced calls (receiver.{method.Identifier.Text}(...)): {sites.Count} call site(s) have no class qualifier to retarget, so the call-site rewrite would drop the receiver. Sites: {listed}{more}. Nothing was written. Rewrite those calls to the static form ({symbol.ContainingType.Name}.{method.Identifier.Text}(receiver, ...)) and retry, move a non-extension method, or move the whole extension class instead.")
            {
                Facts = facts,
            };
        }
    }

    private static bool ImplementsInterfaceMember(INamedTypeSymbol type, IMethodSymbol method) =>
        type.AllInterfaces.Any(i => i.GetMembers().OfType<IMethodSymbol>().Any(im =>
            SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(im), method)));

    /// <summary>
    /// Moves named members from a class into a target class atomically -> one combined change set,
    /// so it validates and writes as a single unit instead of the remove-then-add sequence that
    /// otherwise fails the write-path chokepoint's per-write compiler check (source ends up with
    /// dangling references before the add lands).
    ///
    /// memberNames: each entry is a bare name (a method, property, field variable or nested type) or, for ONE overload, a signature
    /// such as "Save(int)". A bare name matching several overloads is refused as ambiguous, and an entry matching nothing as not found,
    /// before anything is written; listing every overload's signature moves the whole group. See <see cref="MemberSelection"/> for the
    /// signature rule; the dry-run preview uses the same selection.
    ///
    /// Three destination modes, chosen automatically from targetClassName:
    ///  - Existing base type of the source class: reuses PullUpMember's modifier adjustment
    ///    (private members become protected; otherwise removes override, adds virtual) and skips call-site rewriting -> virtual dispatch means
    ///    existing call sites keep working unchanged. Instance OR static members are both fine here.
    ///  - Existing unrelated class: moves the declaration as-is and rewrites call sites solution-wide
    ///    (ClassA.Foo() -> ClassB.Foo()). STATIC MEMBERS ONLY -> an instance member has no such
    ///    unambiguous rewrite (a call site may use the same source-class variable for other members
    ///    that stay behind, so there's no single correct receiver substitution); those are rejected
    ///    up front with a TargetIneligibleException rather than attempting a partial/guessed rewrite.
    ///  - No existing class named targetClassName: synthesizes a new class (same behavior as the
    ///    former ExtractMembers as=class). STATIC MEMBERS ONLY, same reasoning as above.
    /// </summary>
    // Virtual only so a test can subclass the engine and alter the returned Changes after the real edits are
    // computed, to prove the MoveMember tool surfaces CollateralChangeRefused unmasked (the guard compares Changes
    // with the pre-image plus AppliedEdits, and both come from this method). Deliberate deviation: the other
    // engine methods are not virtual. Do not override it in production code.

    public virtual async Task<MoveMemberResult> MoveMemberAsync(FilePathWrapper filePath, string className, string[] memberNames, string targetClassName, FilePathWrapper? targetFilePath = null, CancellationToken cancellationToken = default, bool autoResolveCallSites = true, Dictionary<string, string>? callSiteFixups = null, IReadOnlyDictionary<string, string>? fieldMap = null, MoveMemberOldMember oldMember = MoveMemberOldMember.remove, string? forwarderReceiver = null, bool createStaticTarget = false)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        if (root == null)
        {
            throw MemberRefactoringNotFound.Unavailable("syntax root", filePath.ToString());
        }

        // Deviation: not on the pick helpers - the helper miss would drop MemberRefactoringNotFound.Class's other-kind reason (records are matched too, so RequireClass does not fit).
        TypeDeclarationSyntax? classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(FindClassOrRecords(root, className), "Class", className);
        if (classNode == null)
        {
            throw MemberRefactoringNotFound.Class(className, root, filePath.ToString());
        }

        // memberNames entries are bare names or signatures like "Save(int)" (see MemberSelection). One shared selection, also used by
        // the dry-run preview, so the two cannot disagree: an overloaded bare name is refused as ambiguous and an entry matching nothing
        // is refused as not found, all before any write.
        List<MemberDeclarationSyntax> membersToMove;
        string? sourcePartNote = null;
        try
        {
            membersToMove = MemberSelection.SelectMembers(classNode.Members, memberNames, className, filePath: filePath.ToString());
        }
        catch (NotFoundException)
        {
            // A partial source class: the requested members may be declared in a part in another file. One such file is the source
            // of this move (stated in the result notes); members spread over several files are refused by FindSourcePartAsync.
            var part = await FindSourcePartAsync(solution, document, classNode, className, memberNames, cancellationToken);
            if (part == null)
            {
                // An entry naming an operator, conversion, delegate or event is not selectable; say which kind it is instead of a bare not-found.
                await RefuseUnselectableMemberKindsAsync(solution, filePath, classNode, await document.GetSemanticModelAsync(cancellationToken), className, targetClassName, memberNames, cancellationToken);
                throw;
            }

            sourcePartNote = $"'{className}' is a partial class: the requested members are declared in '{part.Value.Node.SyntaxTree.FilePath}', which was used as the source file.";
            document = part.Value.Document;
            root = part.Value.Root;
            classNode = part.Value.Node;
            filePath = document.FilePath!;
            membersToMove = MemberSelection.SelectMembers(classNode.Members, memberNames, className, filePath: filePath.ToString());
        }

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        var classSymbol = semanticModel?.GetDeclaredSymbol(classNode, cancellationToken) as INamedTypeSymbol;
        var baseType = classSymbol?.BaseType;
        // A same-named base is the target only when targetFilePath (if given) is a file that declares it; otherwise the target is the
        // same-named class in targetFilePath, resolved below.
        bool targetIsBaseType = baseType != null && baseType.SpecialType != SpecialType.System_Object && baseType.Name == targetClassName
            && (!targetFilePath.HasValue || baseType.OriginalDefinition.DeclaringSyntaxReferences.Any(r => PathComparison.Comparer.Equals(r.SyntaxTree.FilePath, targetFilePath.Value.ToString())));
        RequireKeepModeEligible(oldMember, forwarderReceiver, membersToMove, className, targetClassName, targetIsBaseType, classSymbol, semanticModel, cancellationToken);
        await RequireNoReducedExtensionCallsAsync(solution, oldMember, membersToMove, semanticModel, cancellationToken);
        // Resolved BEFORE RequireNoUnmovedDependencies so that guardrail can tell "must move with
        // this member" apart from "already satisfied by an existing same-name/compatible-type field
        // on the target" -> see RequireNoUnmovedDependencies's own doc comment for why this ordering
        // matters (moving it later reproduces the duplicate-field collision this exists to prevent).
        INamedTypeSymbol? targetClassSymbol = null;
        if (!targetIsBaseType)
        {
            var targetSearchDocs = targetFilePath.HasValue ? solution.GetDocumentIdsWithFilePath(targetFilePath.Value).Select(solution.GetDocument).Where(d => d != null) : solution.Projects.SelectMany(p => p.Documents);
            var targetClassMatches = new List<TypeDeclarationSyntax>();
            foreach (var doc in targetSearchDocs)
            {
                if (doc?.FilePath == null)
                {
                    continue;
                }

                var docRoot = await doc.GetSyntaxRootAsync(cancellationToken);
                targetClassMatches.AddRange(docRoot == null ? Enumerable.Empty<TypeDeclarationSyntax>() : FindClassOrRecords(docRoot, targetClassName));
            }

            var matchedTargetNode = RoslynSentinel.Engines.Core.Resolution.PartialPartsGuard.RequireOneFile(RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingleWithParts(targetClassMatches, "Class", targetClassName), "Class", targetClassName);
            if (matchedTargetNode != null)
            {
                var matchedTargetDoc = solution.GetDocument(matchedTargetNode.SyntaxTree);
                var candidateModel = matchedTargetDoc == null ? null : await matchedTargetDoc.GetSemanticModelAsync(cancellationToken);
                targetClassSymbol = candidateModel?.GetDeclaredSymbol(matchedTargetNode, cancellationToken) as INamedTypeSymbol;
            }
            else if (targetFilePath.HasValue)
            {
                await RequireTargetFilePathIsNewClassPathAsync(solution, targetFilePath.Value.ToString(), filePath.ToString(), targetClassName, cancellationToken);
            }
        }

        RequireNoContainingTypeParameters(membersToMove, className, targetClassName, targetIsBaseType, classSymbol, targetClassSymbol, semanticModel, cancellationToken);

        List<MemberDeclarationSyntax> instanceMembersToConvert = new();
        if (!targetIsBaseType && targetClassSymbol is { IsStatic: true } && semanticModel != null)
        {
            // A static class can only hold static members. Refuse here, naming the instance state, unless every moved
            // instance method/property can be made static (that conversion happens in the existing-class path below).
            instanceMembersToConvert = RequireInstanceMembersConvertibleToStatic(semanticModel, membersToMove, targetClassName, cancellationToken);
        }

        // createStaticTarget: the new target is emitted as a static class, so every instance member of the batch must be convertible (checked here, before
        // the dependency checks, like the existing-static-class case above); static members just move. Refusals carry the per-member classification.
        var createdStaticTarget = false;
        if (createStaticTarget)
        {
            if (targetIsBaseType || targetClassSymbol != null)
            {
                var existingKind = targetIsBaseType ? $"is the base type of '{className}'" : $"already exists ('{targetClassSymbol!.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}')";
                throw new TargetIneligibleException($"createStaticTarget applies only when the target is a new class, but '{targetClassName}' {existingKind}. The members of '{className}' can move to it without createStaticTarget (an existing static class converts stateless instance members by itself), or targetClassName can name a class that does not exist yet.")
                {
                    Facts = [RemoveInputs("createStaticTarget")],
                };
            }

            if (semanticModel != null)
            {
                try
                {
                    instanceMembersToConvert = RequireInstanceMembersConvertibleToStatic(semanticModel, membersToMove, targetClassName, cancellationToken);
                }
                catch (SentinelException refusal)
                {
                    foreach (var row in MoveMemberStaticness.Classify(membersToMove, semanticModel, (_, isStatic) => isStatic ? MoveMemberRoute.StaticDirectRewrite : MoveMemberRoute.StaticTargetConversion, cancellationToken))
                    {
                        refusal.AttachDetail(row);
                    }

                    throw;
                }
            }

            createdStaticTarget = true;
        }

        HashSet<string> alreadySatisfiedFields = new(StringComparer.Ordinal);
        if (classSymbol != null && semanticModel != null)
        {
            ValidateFieldMap(classSymbol, semanticModel, membersToMove, className, targetClassName, targetIsBaseType, targetClassSymbol, fieldMap);
            alreadySatisfiedFields = RequireNoUnmovedDependencies(classSymbol, semanticModel, membersToMove, MovedSymbolsOf(membersToMove, semanticModel, cancellationToken), className, targetClassName, targetClassSymbol, fieldMap, stayingUsersRequalified: oldMember == MoveMemberOldMember.remove && !targetIsBaseType,
                // The static routes qualify an accessible staying name (CollectStayingStaticQualifyEditsAsync), so it needs no companion.
                qualifiesStayingNames: !targetIsBaseType && (createdStaticTarget || targetClassSymbol is { IsStatic: true } || membersToMove.All(m => MoveMemberStaticness.IsStatic(m, semanticModel, cancellationToken))));
            RequireCtorAssignedFieldsNotMoved(classNode, classSymbol, semanticModel, membersToMove, alreadySatisfiedFields, className);
        }

        if (alreadySatisfiedFields.Count > 0)
        {
            // The dependency is satisfied by the target's own existing field of the same name/
            // compatible type -> exclude its declaration from the move so it is never duplicated
            // onto the target. The moved bodies already reference it by bare name, which resolves
            // correctly post-move against the target's pre-existing field - no rewrite needed.
            membersToMove = membersToMove.Where(m => !(m is FieldDeclarationSyntax fd && fd.Declaration.Variables.Any(v => alreadySatisfiedFields.Contains(v.Identifier.Text)))).ToList();
        }

        // Every route below ends in this check on its planned changes, before anything is written (the tool writes only what
        // MoveMemberAsync returns, and a dry run takes the same path): a call that would silently bind to a different method is refused.
        // Static-ness is decided by symbol in one place (MoveMemberStaticness): a const field is static, a nested type has no receiver.
        var nonStaticMembers = membersToMove.Where(m => !MoveMemberStaticness.IsStatic(m, semanticModel, cancellationToken)).ToList();
        // Per moved member: detected static or instance, and the route that will handle it. Computed once, before routing: it is typed on the
        // result (one Notes line carries it to the wire, dry run and apply alike) and attached to any refusal that leaves this method.
        var classification = MoveMemberStaticness.Classify(membersToMove, semanticModel, (_, isStatic) =>
            targetIsBaseType ? MoveMemberRoute.BaseTypePullUp
            : nonStaticMembers.Count == 0 ? MoveMemberRoute.StaticDirectRewrite
            : targetClassSymbol is { IsStatic: true } || createdStaticTarget ? (isStatic ? MoveMemberRoute.StaticDirectRewrite : MoveMemberRoute.StaticTargetConversion)
            : isStatic && oldMember == MoveMemberOldMember.remove ? MoveMemberRoute.StaticDirectRewrite
            : MoveMemberRoute.InstanceCallSiteRewrite, cancellationToken);
        // Filled by the static routes in remove mode: moved member name -> accessibility before and after widening.
        var widenings = new Dictionary<string, (string From, string To)>();
        async Task<MoveMemberResult> CheckedAsync(MoveMemberResult planned, string? targetTypeId = null)
        {
            await PruneUnusedUsingsInNewFilesAsync(solution, filePath, planned, cancellationToken);
            var checkedResult = await RequireMoveKeepsCallBindingsAsync(solution, planned, semanticModel, membersToMove, className, targetClassName, memberNames, oldMember, cancellationToken, targetTypeId ?? (targetFilePath.HasValue ? targetClassSymbol?.OriginalDefinition.GetDocumentationCommentId() : null));
            var notes = new List<string>(checkedResult.Notes ?? Array.Empty<string>());
            var rows = classification.Select(r => widenings.TryGetValue(r.MemberName, out var widened) ? r with { WidenedFrom = widened.From, WidenedTo = widened.To } : r).ToList();
            if (rows.Count > 0)
            {
                notes.Add(MoveMemberStaticness.Describe(rows));
            }

            if (sourcePartNote != null)
            {
                notes.Add(sourcePartNote);
            }

            return checkedResult with { Notes = notes, MovedMembers = rows };
        }

        try
        {
            if (targetIsBaseType)
            {
                // The staying-overload pull-up check below stays: it gives that case its own refusal text; CheckedAsync covers the rest.
                if (classSymbol != null && semanticModel != null)
                {
                    await RequireBaseTypePullUpKeepsCallBindingsAsync(filePath, className, memberNames, targetClassName, classSymbol, semanticModel, membersToMove, cancellationToken);
                }

                // The real base is pinned by its documentation id (namespace and arity), so a same-named type in the changed files is not mistaken for it.
                return await CheckedAsync(await MoveMembersToBaseTypeAsync(solution, filePath, root, classNode, membersToMove, baseType!, _workspaceManager, cancellationToken, targetFilePath), baseType!.OriginalDefinition.GetDocumentationCommentId());
            }

            // Moving an INSTANCE member to anywhere other than an existing base class requires rewriting
            // every call site's receiver expression. autoResolveCallSites (default true) drives that
            // rewrite through MoveInstanceMembersAsync: unambiguous sites are fixed automatically, and
            // anything left over must be named in callSiteFixups or the whole call is rejected -> see
            // Decision 4 of docs/current/plans/closed/plan_scoped_operation_ledger.md. STATIC members have no
            // such ambiguity (ClassA.Foo() -> ClassB.Foo() is unambiguous everywhere) and always use the
            // direct rewrite path below.
            // Look for an existing (non-base) class named targetClassName, optionally narrowed by targetFilePath.
            var candidateDocs = targetFilePath.HasValue ? solution.GetDocumentIdsWithFilePath(targetFilePath.Value).Select(solution.GetDocument).Where(d => d != null) : solution.Projects.SelectMany(p => p.Documents);
            var candidateClassMatches = new List<TypeDeclarationSyntax>();
            foreach (var doc in candidateDocs)
            {
                if (doc?.FilePath == null)
                {
                    continue;
                }

                var docRoot = await doc.GetSyntaxRootAsync(cancellationToken);
                candidateClassMatches.AddRange(docRoot == null ? Enumerable.Empty<TypeDeclarationSyntax>() : FindClassOrRecords(docRoot, targetClassName));
            }

            TypeDeclarationSyntax? targetClassNode = RoslynSentinel.Engines.Core.Resolution.PartialPartsGuard.RequireOneFile(RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingleWithParts(candidateClassMatches, "Class", targetClassName), "Class", targetClassName);
            Document? targetDoc = targetClassNode == null ? null : solution.GetDocument(targetClassNode.SyntaxTree);

            if (createdStaticTarget)
            {
                // A new static class: instance members were verified convertible above, static members just move; the existing conversion route does the rest.
                return await CheckedAsync(await MoveMembersToNewStaticClassAsync(solution, filePath, root, classNode, membersToMove, targetClassName, instanceMembersToConvert, oldMember, widenings, _workspaceManager, cancellationToken));
            }

            if (nonStaticMembers.Count > 0 && targetClassSymbol is { IsStatic: true } && targetDoc?.FilePath != null && targetClassNode != null)
            {
                // Static target class: the instance methods/properties were verified stateless above, so they move as STATIC
                // members (a static modifier is added to each) and every instance-qualified caller is rewritten to the target type.
                // Keep modes: the source keeps an instance forwarder to the static target and callers are left untouched
                // (MoveMembersToExistingClassAsync keeps only the conversion edits inside the moved text).
                var staticTargetMemberSymbols = MoveMemberStaticness.DeclaredSymbols(membersToMove, semanticModel, cancellationToken);
                var conversionNotes = new List<string>();
                var moved = await MoveMembersToExistingClassAsync(solution, filePath, root, classNode, membersToMove, targetDoc.FilePath, targetClassNode, targetClassName, staticTargetMemberSymbols, instanceMembersToConvert, conversionNotes, oldMember, _workspaceManager, cancellationToken, widenings);
                return await CheckedAsync(moved with { Notes = conversionNotes });
            }

            if (nonStaticMembers.Count > 0)
            {
                if (!autoResolveCallSites && oldMember == MoveMemberOldMember.remove)
                {
                    var names = string.Join(", ", nonStaticMembers.Select(m => m switch
                    {
                        MethodDeclarationSyntax meth => meth.Identifier.Text,
                        PropertyDeclarationSyntax prop => prop.Identifier.Text,
                        FieldDeclarationSyntax field => string.Join(", ", field.Declaration.Variables.Select(v => v.Identifier.Text)),
                        _ => "?"
                    }));
                    throw new TargetIneligibleException($"Cannot move instance member(s) [{names}] to '{targetClassName}': it is not an existing base class of '{className}'. " + "Moving an instance member elsewhere requires rewriting every call site's receiver expression. Pass " + "autoResolveCallSites:true (the default) to have this resolved automatically where unambiguous, or " + "make the member(s) static first, or move to an existing base class of the source type.")
                    {
                        Facts = [SetInput("autoResolveCallSites", "true")],
                    };
                }

                return await CheckedAsync(await MoveInstanceMembersAsync(solution, filePath, className, membersToMove, targetClassName, memberNames, targetFilePath, targetDoc, targetClassNode, callSiteFixups, fieldMap, oldMember, forwarderReceiver, cancellationToken, widenings));
            }

            if (targetDoc?.FilePath != null && targetClassNode != null)
            {
                var existingClassMemberSymbols = MoveMemberStaticness.DeclaredSymbols(membersToMove, semanticModel, cancellationToken);
                return await CheckedAsync(await MoveMembersToExistingClassAsync(solution, filePath, root, classNode, membersToMove, targetDoc.FilePath, targetClassNode, targetClassName, existingClassMemberSymbols, null, null, oldMember, _workspaceManager, cancellationToken, widenings));
            }

            var newClassMemberSymbols = MoveMemberStaticness.DeclaredSymbols(membersToMove, semanticModel, cancellationToken);
            return await CheckedAsync(await MoveMembersToNewClassAsync(solution, filePath, root, classNode, membersToMove, targetClassName, newClassMemberSymbols, oldMember, _workspaceManager, cancellationToken, widenings));
        }
        catch (SentinelException refusal)
        {
            // The single enrichment point: any refusal from the routes above carries the per-member classification as a typed structuredDetail
            // row. The same exception is rethrown unchanged (not translated, nothing dropped); ToolErrorDetail appends AttachedDetail to the wire detail.
            foreach (var row in classification)
            {
                refusal.AttachDetail(row);
            }

            throw;
        }
    }

    /// <summary>
    /// Refuses, by symbol kind and before any write, a memberNames entry that names a member kind MoveMember cannot move and that
    /// <see cref="MemberSelection"/> therefore never selects: a user-defined operator or conversion (it must stay in one of its operand types),
    /// a delegate (a type, not a member) and an event (a hand move gives CS0070 where the source class raises it). Called when the selection
    /// found nothing for an entry, so the refusal states the kind instead of a bare not-found. Rows are <see cref="MoveMemberBlockedSite"/>s;
    /// the retry names the other requested members. Does nothing when no entry names such a member.
    /// </summary>
    // NOTE: only the operator refusal is covered by a test; add tests for conversions, delegates and raised events when a caller hits one.
    private static async Task RefuseUnselectableMemberKindsAsync(Solution solution, FilePathWrapper filePath, TypeDeclarationSyntax classNode, SemanticModel? semanticModel, string className, string targetClassName, string[] memberNames, CancellationToken cancellationToken)
    {
        static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        var requested = classNode.Members
            .Where(m => m is OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax or DelegateDeclarationSyntax or EventFieldDeclarationSyntax or EventDeclarationSyntax
                && MoveMemberStaticness.Names(m).Any(n => memberNames.Any(e => Squash(e) == Squash(n))))
            .ToList();
        if (requested.Count == 0)
        {
            return;
        }

        var sourcePath = filePath.ToString();
        var sites = new List<MoveMemberBlockedSite>();
        var facts = new List<string>();
        foreach (var member in requested)
        {
            var name = MoveMemberStaticness.Names(member)[0];
            var declarationLine = member.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            var header = member.ToString().Split('\n')[0].Trim();
            sites.Add(new MoveMemberBlockedSite(sourcePath, declarationLine, header, null, null));
            if (member is OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax)
            {
                facts.Add($"'{name}' is a user-defined operator or conversion: it must be declared in one of its operand types (CS0563, CS0556), so it cannot live in '{targetClassName}' and stays in '{className}'.");
            }
            else if (member is DelegateDeclarationSyntax)
            {
                facts.Add($"'{name}' is a delegate declaration: a member move covers methods, properties, fields and nested types, and a type move covers class, struct, record, interface and enum declarations only, so no tool moves a delegate. By hand: declare '{name}' at namespace level or in '{targetClassName}', delete it from '{className}' and change references written '{className}.{name}'.");
            }
            else
            {
                var raiseSites = semanticModel == null ? new List<MoveMemberBlockedSite>() : await FindEventRaiseSitesAsync(solution, member, semanticModel, cancellationToken);
                sites.AddRange(raiseSites);
                var raisers = raiseSites.Select(s => s.RetryMemberName).OfType<string>().Distinct().ToList();
                facts.Add($"'{name}' is an event; a member move covers methods, properties, fields and nested types. An event can be raised only inside its declaring type, so a hand move leaves CS0070 at " + (raiseSites.Count == 0 ? "any site that raises it (none found now)." : $"{string.Join(", ", raiseSites.Select(s => $"{s.FilePath}:{s.Line}"))}; those sites are in member(s) {string.Join(", ", raisers.Select(r => $"'{r}'"))}, which have to move with it.") + $" '{name}' stays in '{className}'.");
            }
        }

        var remaining = memberNames.Where(e => !requested.Any(m => MoveMemberStaticness.Names(m).Any(n => Squash(n) == Squash(e)))).ToList();
        var others = remaining.Count > 0 ? " The other requested members can move without the entry above." : " No other member was requested.";
        throw new TargetIneligibleException($"Cannot move from '{className}' to '{targetClassName}': {string.Join(" ", facts)}{others} Nothing was written.")
        {
            StructuredDetail = sites.Cast<object>().ToList(),
            Facts = remaining.Count > 0 ? [SetInput("memberNames", JsonInput(remaining))] : [],
        };
    }

    /// <summary>The references to an event's symbol outside += and -= (raising, reading, comparing): each is CS0070 once the event is declared in another type.</summary>
    private static async Task<List<MoveMemberBlockedSite>> FindEventRaiseSitesAsync(Solution solution, MemberDeclarationSyntax eventMember, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        var eventSymbols = eventMember is BaseFieldDeclarationSyntax field
            ? field.Declaration.Variables.Select(v => semanticModel.GetDeclaredSymbol(v, cancellationToken)).OfType<ISymbol>().ToList()
            : semanticModel.GetDeclaredSymbol(eventMember, cancellationToken) is { } single ? [single] : new List<ISymbol>();
        var raiseSites = new List<MoveMemberBlockedSite>();
        foreach (var eventSymbol in eventSymbols)
        {
            foreach (var location in (await SymbolFinder.FindReferencesAsync(eventSymbol, solution, cancellationToken)).SelectMany(r => r.Locations))
            {
                var span = location.Location.SourceSpan;
                var root = await location.Document.GetSyntaxRootAsync(cancellationToken);
                if (root == null || location.Document.FilePath == null || MoveMemberAttributeNameof.FindEnclosingNameof(root, span) != null)
                {
                    continue;
                }

                var identifier = root.FindNode(span, findInsideTrivia: false, getInnermostNodeForTie: true).AncestorsAndSelf().OfType<SimpleNameSyntax>().FirstInOrderOrDefault(n => n.Identifier.Span == span);
                if (identifier == null)
                {
                    continue;
                }

                ExpressionSyntax use = identifier.Parent is MemberAccessExpressionSyntax access && access.Name == identifier ? access : identifier;
                if (use.Parent is AssignmentExpressionSyntax assignment && assignment.Left == use && (assignment.IsKind(SyntaxKind.AddAssignmentExpression) || assignment.IsKind(SyntaxKind.SubtractAssignmentExpression)))
                {
                    continue;
                }

                var enclosing = use.Ancestors().OfType<MemberDeclarationSyntax>().FirstInOrderOrDefault();
                var retryName = enclosing is BaseTypeDeclarationSyntax or null ? null : MoveMemberStaticness.Names(enclosing)[0];
                raiseSites.Add(new MoveMemberBlockedSite(location.Document.FilePath, location.Location.GetLineSpan().StartLinePosition.Line + 1, use.Parent?.ToString() ?? use.ToString(), null, retryName));
            }
        }

        return raiseSites;
    }

    /// <summary>
    /// Every class or record (<c>record</c>, <c>record class</c>, <c>record struct</c>) under <paramref name="root"/> named
    /// <paramref name="name"/>: the source types a move can take members out of. Plain structs and interfaces stay excluded, as before.
    /// </summary>
    private static List<TypeDeclarationSyntax> FindClassOrRecords(SyntaxNode root, string name) => root.DescendantNodes().OfType<TypeDeclarationSyntax>().Where(t => IsClassOrRecord(t) && t.Identifier.Text == name).ToList();

    /// <summary>
    /// For a partial source class whose requested members are not all in <paramref name="classNode"/>'s file: the one other part (its document, root
    /// and first declaration in that file) that holds every member found anywhere. Null when the class has parts in one file only, or a requested
    /// member is declared in no part (the caller keeps its not-found error). Members found in two or more files throw AmbiguousTargetException,
    /// one row per file, and nothing is written.
    /// </summary>
    private static async Task<(Document Document, CompilationUnitSyntax Root, TypeDeclarationSyntax Node)?> FindSourcePartAsync(Solution solution, Document document, TypeDeclarationSyntax classNode, string className, string[] memberNames, CancellationToken cancellationToken)
    {
        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (model?.GetDeclaredSymbol(classNode, cancellationToken) is not INamedTypeSymbol symbol)
        {
            return null;
        }

        var byFile = new List<(string File, List<TypeDeclarationSyntax> Nodes)>();
        foreach (var reference in symbol.DeclaringSyntaxReferences)
        {
            if (await reference.GetSyntaxAsync(cancellationToken) is not TypeDeclarationSyntax part)
            {
                continue;
            }

            var fileIndex = byFile.FindIndex(e => PathComparison.Comparer.Equals(e.File, part.SyntaxTree.FilePath));
            if (fileIndex < 0)
            {
                byFile.Add((part.SyntaxTree.FilePath, new List<TypeDeclarationSyntax> { part }));
            }
            else
            {
                byFile[fileIndex].Nodes.Add(part);
            }
        }

        if (byFile.Count < 2)
        {
            return null;
        }

        var foundNames = new HashSet<string>(StringComparer.Ordinal);
        var hitParts = new List<TypeDeclarationSyntax>();
        foreach (var (file, nodes) in byFile)
        {
            var members = nodes.SelectMany(n => n.Members).ToList();
            var foundHere = false;
            foreach (var name in memberNames)
            {
                try
                {
                    MemberSelection.SelectMembers(members, new[] { name }, className, filePath: file);
                    foundNames.Add(name);
                    foundHere = true;
                }
                catch (NotFoundException)
                {
                    // Not declared in this file's parts; another file may hold it.
                }
            }

            if (foundHere && nodes is [var firstPart, ..])
            {
                hitParts.Add(firstPart);
            }
        }

        if (foundNames.Count < memberNames.Distinct(StringComparer.Ordinal).Count())
        {
            return null;
        }

        RoslynSentinel.Engines.Core.Resolution.PartialPartsGuard.RequireOneFile(hitParts, "Source class", className);
        if (hitParts is not [var chosen])
        {
            return null;
        }

        var chosenDocument = solution.GetDocument(chosen.SyntaxTree);
        if (chosenDocument == null || await chosenDocument.GetSyntaxRootAsync(cancellationToken) is not CompilationUnitSyntax chosenRoot)
        {
            return null;
        }

        return (chosenDocument, chosenRoot, chosen);
    }

    private static bool IsClassOrRecord(TypeDeclarationSyntax type) => type is ClassDeclarationSyntax or RecordDeclarationSyntax;

    /// <summary>
    /// The symbols (original definitions) of the declarations a move actually relocates: one per method, property or nested
    /// type, one per field VARIABLE, plus both parts of a partial method. Used to tell a moved overload from a same-named
    /// member that stays, which a name comparison cannot.
    /// </summary>
    private static HashSet<ISymbol> MovedSymbolsOf(IEnumerable<MemberDeclarationSyntax> membersToMove, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        var moved = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        void AddSymbol(ISymbol? symbol)
        {
            if (symbol == null)
            {
                return;
            }

            moved.Add(symbol.OriginalDefinition);
            if (symbol is IMethodSymbol method)
            {
                if (method.PartialDefinitionPart != null)
                {
                    moved.Add(method.PartialDefinitionPart.OriginalDefinition);
                }

                if (method.PartialImplementationPart != null)
                {
                    moved.Add(method.PartialImplementationPart.OriginalDefinition);
                }
            }
        }

        foreach (var member in membersToMove)
        {
            if (member is BaseFieldDeclarationSyntax field)
            {
                foreach (var variable in field.Declaration.Variables)
                {
                    AddSymbol(semanticModel.GetDeclaredSymbol(variable, cancellationToken));
                }
            }
            else
            {
                AddSymbol(semanticModel.GetDeclaredSymbol(member, cancellationToken));
            }
        }

        return moved;
    }

    /// <summary>
    /// MoveMember into a STATIC target class (keep modes supported: the source keeps an instance forwarder to the static
    /// target): every moved instance method/property must be convertible to static
    /// (see <see cref="StaticConversionEdits"/>) and must use no instance state. Runs before
    /// <see cref="RequireNoUnmovedDependencies"/> so the refusal names the real cause (the instance state) instead of
    /// the CS0708 the unconverted copy would produce in the static class, or a dependency hint that points at a field
    /// a static class cannot hold anyway. Returns the instance members that will be made static.
    /// </summary>
    private static List<MemberDeclarationSyntax> RequireInstanceMembersConvertibleToStatic(SemanticModel semanticModel, List<MemberDeclarationSyntax> membersToMove, string targetClassName, CancellationToken cancellationToken)
    {
        var instanceMembers = membersToMove.Where(m => (m is MethodDeclarationSyntax || m is PropertyDeclarationSyntax || m is FieldDeclarationSyntax) && !MoveMemberStaticness.IsStatic(m, semanticModel, cancellationToken)).ToList();
        var fieldNames = instanceMembers.OfType<FieldDeclarationSyntax>().SelectMany(f => f.Declaration.Variables.Select(v => v.Identifier.Text)).ToList();
        if (fieldNames.Count > 0)
        {
            throw new TargetIneligibleException($"Cannot move instance field(s) [{string.Join(", ", fieldNames)}] into static class '{targetClassName}': a static class cannot hold instance state. Make the field(s) static first, or choose a non-static target class.")
            {
                Facts = [OtherTargetRetry("<existing non-static class>")],
            };
        }

        var candidates = instanceMembers.Select(m => (Declaration: m, Symbol: semanticModel.GetDeclaredSymbol(m, cancellationToken))).Where(t => t.Symbol != null).ToList();
        var refusals = new List<string>();
        var refusedDeclarations = new HashSet<MemberDeclarationSyntax>();
        foreach (var (declaration, symbol) in candidates)
        {
            var reason = StaticConversionEdits.GetIneligibilityReason(declaration, symbol!);
            if (reason != null)
            {
                refusals.Add($"'{symbol!.ContainingType?.Name}.{symbol.Name}': {reason}");
                refusedDeclarations.Add(declaration);
            }
        }

        // Members that use instance state are found to a fixed point: a member that calls a refused sibling stops being convertible once that sibling stays,
        // so the members left in the batch (the retry named below) are convertible together.
        var convertible = candidates.Where(t => !refusedDeclarations.Contains(t.Declaration)).ToList();
        var converted = new HashSet<ISymbol>(convertible.Select(t => t.Symbol!.OriginalDefinition), SymbolEqualityComparer.Default);
        bool changed;
        do
        {
            changed = false;
            foreach (var (declaration, symbol) in convertible)
            {
                if (!converted.Contains(symbol!.OriginalDefinition))
                {
                    continue;
                }

                var uses = StaticConversionEdits.FindInstanceStateUses(declaration, semanticModel, symbol.ContainingType, converted, cancellationToken);
                if (uses.Count > 0)
                {
                    refusals.Add($"'{symbol.ContainingType.Name}.{symbol.Name}' uses instance state: {string.Join(", ", uses.Select(u => u.ToString()))}");
                    refusedDeclarations.Add(declaration);
                    converted.Remove(symbol.OriginalDefinition);
                    changed = true;
                }
            }
        }
        while (changed);

        if (refusals.Count > 0)
        {
            var remaining = membersToMove.Where(m => !refusedDeclarations.Contains(m)).SelectMany(MoveMemberStaticness.RetryNames).ToList();
            var withoutThose = remaining.Count > 0 ? $"the same call with memberNames [{string.Join(", ", remaining)}] (the members left use no instance state), or " : string.Empty;
            throw new TargetIneligibleException($"Cannot move instance member(s) into static class '{targetClassName}', which can only hold static members - {string.Join("; ", refusals)}. Members that use no instance state are made static and their callers rewritten automatically. Retry options: {withoutThose}the same call with targetClassName naming an existing non-static class (callSiteFixups resolve the receivers); to move the refused members into a static class, first pass the state in as parameters.")
            {
                Facts = remaining.Count > 0
                    ? [SetInput("memberNames", JsonInput(remaining)), OtherTargetRetry("<existing non-static class>")]
                    : [OtherTargetRetry("<existing non-static class>")],
            };
        }

        return instanceMembers;
    }

    /// <summary>
    /// Refuses up front when a moved member's body references a private or internal sibling member
    /// of the source class (including nested types) that is not itself part of this move -&gt; without
    /// this check, MoveMemberAsync pastes the body into the target file verbatim and the reference
    /// only fails to compile afterward, as an unexplained CS0246/CS0103 pointing at the target file
    /// rather than at the real cause (an un-moved dependency back in the source class).
    /// </summary>
    private static HashSet<string> RequireNoUnmovedDependencies(INamedTypeSymbol classSymbol, SemanticModel semanticModel, List<MemberDeclarationSyntax> membersToMove, HashSet<ISymbol> movedSymbols, string className, string targetClassName, INamedTypeSymbol? targetClassSymbol, IReadOnlyDictionary<string, string>? fieldMap, bool stayingUsersRequalified, bool qualifiesStayingNames)
    {
        var alreadySatisfiedFields = new HashSet<string>(StringComparer.Ordinal);
        // A protected static member (a constant included) is out of reach of any target that does not derive from the source class.
        var targetDerives = DerivesFrom(targetClassSymbol, classSymbol);
        var targetInSourceAssembly = targetClassSymbol == null || targetClassSymbol.ContainingAssembly?.Name == classSymbol.ContainingAssembly?.Name;
        var siblingsByName = classSymbol.GetMembers().Where(s => s.DeclaredAccessibility is Accessibility.Private or Accessibility.Internal or Accessibility.NotApplicable
            || (!targetDerives && s.IsStatic && s.DeclaredAccessibility is Accessibility.Protected or Accessibility.ProtectedAndInternal)).Where(s => !movedSymbols.Contains(s.OriginalDefinition)).ToLookup(s => s.Name, StringComparer.Ordinal);
        if (siblingsByName.Count == 0)
        {
            return alreadySatisfiedFields;
        }

        var missingDependencies = new SortedSet<string>(StringComparer.Ordinal);
        var missingSymbols = new List<ISymbol>();
        string? incompatibleFieldName = null;
        ITypeSymbol? incompatibleSourceType = null;
        ITypeSymbol? incompatibleTargetType = null;
        string? conflictingHelper = null;
        foreach (var member in membersToMove)
        {
            var identifiers = member.DescendantNodes().OfType<SimpleNameSyntax>();
            foreach (var identifier in identifiers)
            {
                if (!siblingsByName.Contains(identifier.Identifier.Text))
                {
                    continue;
                }

                // An ambiguous name counts every candidate: over-including a dependency is safe, skipping one is not.
                foreach (var resolved in BoundOrCandidateSymbols(semanticModel.GetSymbolInfo(identifier)))
                {
                    // A name shared with a moved overload stays in siblingsByName when another overload stays behind, so the symbol itself decides.
                    // Only real members count: a parameter, local or local function that shares a sibling's name also has ContainingType == classSymbol.
                    if (!SymbolEqualityComparer.Default.Equals(resolved.ContainingSymbol, classSymbol) || movedSymbols.Contains(resolved.OriginalDefinition))
                    {
                        continue;
                    }

                    if (resolved is IFieldSymbol mappedField && fieldMap != null && fieldMap.ContainsKey(mappedField.Name))
                    {
                        // Mapped by fieldMap (validated in ValidateFieldMap): satisfied via the same mechanism as a same-name target field.
                        alreadySatisfiedFields.Add(mappedField.Name);
                        continue;
                    }

                    if (resolved is IFieldSymbol sourceField && targetClassSymbol != null)
                    {
                        var targetField = RoslynSentinel.Engines.Core.Resolution.SingleElement.OrAmbiguous(targetClassSymbol.GetMembers(sourceField.Name).OfType<IFieldSymbol>(), "Field", sourceField.Name);
                        if (targetField != null)
                        {
                            if (AreFieldTypesCompatible(semanticModel.Compilation, sourceField.Type, targetField.Type))
                            {
                                alreadySatisfiedFields.Add(sourceField.Name);
                            }
                            else
                            {
                                incompatibleFieldName = sourceField.Name;
                                incompatibleSourceType = sourceField.Type;
                                incompatibleTargetType = targetField.Type;
                            }

                            continue;
                        }
                    }

                    if (resolved is IMethodSymbol sourceHelper && targetClassSymbol != null)
                    {
                        // A staying static helper the target already declares with the same signature and body is satisfied: the moved call binds to the target's copy.
                        var equivalent = MatchTargetHelper(sourceHelper, targetClassSymbol);
                        if (equivalent == true)
                        {
                            continue;
                        }

                        if (equivalent == false)
                        {
                            conflictingHelper ??= sourceHelper.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat);
                            continue;
                        }
                    }

                    if (qualifiesStayingNames && targetInSourceAssembly && resolved is IFieldSymbol { IsConst: true, DeclaredAccessibility: Accessibility.Internal })
                    {
                        // Qualified with the source type in the moved text.
                        continue;
                    }

                    missingDependencies.Add(identifier.Identifier.Text);
                    missingSymbols.Add(resolved.OriginalDefinition);
                }
            }
        }

        if (incompatibleFieldName != null)
        {
            throw new InvalidArgumentException($"Cannot move the requested member(s) out of '{className}': their bodies reference field " + $"'{incompatibleFieldName}' of '{className}' (type '{incompatibleSourceType}'), but '{targetClassName}' " + $"already declares its own field named '{incompatibleFieldName}' of an incompatible type " + $"('{incompatibleTargetType}'). Rename one of the two fields first so they no longer collide, then retry.");
        }

        if (conflictingHelper != null)
        {
            throw new InvalidArgumentException($"Cannot move the requested member(s) out of '{className}': their bodies call '{conflictingHelper}' of '{className}', but '{targetClassName}' " + $"already declares a method with the same signature and a different body, so the moved call would bind to different code. " + $"Make the two bodies identical, or rename one of the two methods, then retry.");
        }

        if (missingDependencies.Count > 0)
        {
            // Every companion reached from the moved members, including those reached only through other companions.
            var companions = CollectTransitiveCompanions(classSymbol, semanticModel, movedSymbols, missingSymbols, targetClassSymbol, fieldMap);
            var movedOnly = companions.Where(c => !c.Shared).Select(c => CompanionDisplayName(c.Symbol, classSymbol)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var shared = companions.Where(c => c.Shared).Select(c => CompanionDisplayName(c.Symbol, classSymbol)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var allNames = movedOnly.Concat(shared).OrderBy(n => n, StringComparer.Ordinal);
            var visibility = companions.Any(c => c.Symbol.DeclaredAccessibility is Accessibility.Protected or Accessibility.ProtectedAndInternal) ? "non-public" : "private/internal";
            var message = $"Cannot move the requested member(s) out of '{className}': their bodies reference {visibility} " + $"member(s) [{string.Join(", ", allNames)}] of '{className}' that are not included in this move " + $"and would no longer be reachable from '{targetClassName}'. ";
            // The one-call retry moves the requested members and every companion. A companion that staying members also use is safe to move only when those
            // users can be requalified: a receiver-free companion (static, const, nested type) on a remove-mode move to a class other than a base type, where the
            // static routes rewrite the staying references and widen the companion. Otherwise the staying users would break, and the refusal says why.
            var sharedUsers = companions.Where(c => c.Shared).Select(c => (Name: CompanionDisplayName(c.Symbol, classSymbol), Receiverless: c.Symbol is INamedTypeSymbol || c.Symbol.IsStatic, Users: classSymbol.GetMembers().Where(m => !movedSymbols.Contains(m) && !companions.Any(o => SymbolEqualityComparer.Default.Equals(o.Symbol, m)) && SymbolsReferencedBy(m, semanticModel).Any(r => SymbolEqualityComparer.Default.Equals(r, c.Symbol))).Select(m => m.Name).Distinct().ToList())).ToList();
            var blocked = sharedUsers.Where(s => !s.Receiverless || !stayingUsersRequalified).ToList();
            if (blocked.Count == 0)
            {
                var retryNames = membersToMove.SelectMany(MoveMemberStaticness.RetryNames).Concat(allNames).Distinct(StringComparer.Ordinal).ToList();
                if (movedOnly.Count > 0 && shared.Count == 0)
                {
                    var quoted = movedOnly.Select(n => "\"" + n + "\"");
                    message += $"Companions used only by the moved members (directly or through each other) - add them to memberNames: [{string.Join(",", quoted)}]. ";
                }

                if (shared.Count > 0)
                {
                    message += $"Companions also used by members that stay in '{className}': [{string.Join(", ", shared)}]; the staying users are requalified to the new location and the companions widened where they stay referenced. ";
                }

                message += "A memberNames list holding the requested members plus every companion moves them together. Or leave the referencing member(s) behind.";
                throw new InvalidArgumentException(message)
                {
                    StructuredDetail = new List<object> { new MoveMemberCompanionRetry(retryNames) },
                    Facts = [SetInput("memberNames", JsonInput(retryNames))],
                };
            }

            var reasons = blocked.Select(b => $"'{b.Name}' is used by staying member(s) [{string.Join(", ", b.Users)}] of '{className}' and " + (!stayingUsersRequalified
                ? "this move leaves staying callers untouched (keep mode or base-type pull-up), so they cannot be requalified"
                : "it is an instance member, so the staying members would need a receiver for it that MoveMember does not insert"));
            message += $"Companions also used by members that stay in '{className}' cannot move with them: {string.Join("; ", reasons)}. Options: widen the companion(s) in '{className}' by hand, or leave the referencing member(s) behind.";
            throw new InvalidArgumentException(message);
        }

        return alreadySatisfiedFields;
    }

    /// <summary>
    /// Yields the original definition of every symbol that a declaration's syntax names. Each declaration is resolved
    /// against the semantic model of the tree that declares it, because a partial class may split it across files.
    /// </summary>
    private static IEnumerable<ISymbol> SymbolsReferencedBy(ISymbol declaration, SemanticModel semanticModel)
    {
        foreach (var syntaxReference in declaration.DeclaringSyntaxReferences)
        {
            var syntax = syntaxReference.GetSyntax();
            var model = syntaxReference.SyntaxTree == semanticModel.SyntaxTree ? semanticModel : semanticModel.Compilation.GetSemanticModel(syntaxReference.SyntaxTree);
            foreach (var identifier in syntax.DescendantNodes().OfType<SimpleNameSyntax>())
            {
                foreach (var resolved in BoundOrCandidateSymbols(model.GetSymbolInfo(identifier)))
                {
                    yield return resolved.OriginalDefinition;
                }
            }
        }
    }

    /// <summary>The bound symbol, or every candidate when the name is ambiguous.</summary>
    private static IEnumerable<ISymbol> BoundOrCandidateSymbols(SymbolInfo info) => info.Symbol != null ? [info.Symbol] : info.CandidateSymbols;

    /// <summary>True when <paramref name="type"/> has <paramref name="baseType"/> in its base chain. Compared by display name: the two may come from different compilations.</summary>
    private static bool DerivesFrom(INamedTypeSymbol? type, INamedTypeSymbol baseType)
    {
        var wanted = baseType.OriginalDefinition.ToDisplayString();
        for (var current = type?.BaseType; current != null; current = current.BaseType)
        {
            if (current.OriginalDefinition.ToDisplayString() == wanted)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Expands the direct missing dependencies to the transitive closure of private/internal siblings of the source class
    /// that they reach through each other. A companion is Shared when a member that stays in the source class also
    /// references it; otherwise it is used only by the moved members and their companions. Fields that fieldMap maps or
    /// that the target already declares are skipped, as the direct scan skips them.
    /// </summary>
    private static List<(ISymbol Symbol, bool Shared)> CollectTransitiveCompanions(INamedTypeSymbol classSymbol, SemanticModel semanticModel, HashSet<ISymbol> movedSymbols, IEnumerable<ISymbol> directSymbols, INamedTypeSymbol? targetClassSymbol, IReadOnlyDictionary<string, string>? fieldMap)
    {
        var companions = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var pending = new Queue<ISymbol>();
        foreach (var direct in directSymbols)
        {
            if (companions.Add(direct))
            {
                pending.Enqueue(direct);
            }
        }

        while (pending.Count > 0)
        {
            foreach (var resolved in SymbolsReferencedBy(pending.Dequeue(), semanticModel))
            {
                if (!SymbolEqualityComparer.Default.Equals(resolved.ContainingSymbol, classSymbol)
                    || movedSymbols.Contains(resolved)
                    || !(resolved.DeclaredAccessibility is Accessibility.Private or Accessibility.Internal or Accessibility.NotApplicable
                        || (!DerivesFrom(targetClassSymbol, classSymbol) && resolved.IsStatic && resolved.DeclaredAccessibility is Accessibility.Protected or Accessibility.ProtectedAndInternal)))
                {
                    continue;
                }

                if (resolved is IFieldSymbol field && (fieldMap?.ContainsKey(field.Name) == true || targetClassSymbol?.GetMembers(field.Name).OfType<IFieldSymbol>().Any() == true))
                {
                    continue;
                }

                if (companions.Add(resolved))
                {
                    pending.Enqueue(resolved);
                }
            }
        }

        var referencedByStaying = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var member in classSymbol.GetMembers())
        {
            if (movedSymbols.Contains(member) || companions.Contains(member))
            {
                continue;
            }

            foreach (var referenced in SymbolsReferencedBy(member, semanticModel))
            {
                referencedByStaying.Add(referenced);
            }
        }

        return companions.Select(companion => (Symbol: companion, Shared: referencedByStaying.Contains(companion))).ToList();
    }

    /// <summary>
    /// The name a caller would pass for a companion: the bare name when it is unique among the source class's members,
    /// otherwise the printed method signature that MemberSelection matches overloads by.
    /// </summary>
    private static string CompanionDisplayName(ISymbol companion, INamedTypeSymbol classSymbol)
    {
        if (companion is IMethodSymbol && classSymbol.GetMembers(companion.Name).Length > 1
                // NOTE: first-match on a companion's declaration takes the first reference; a partial companion may need the matching file.
                && companion.DeclaringSyntaxReferences.AnyOneOrDefault()?.GetSyntax() is MethodDeclarationSyntax declaration)
        {
            return MemberSelection.SignatureOf(declaration);
        }

        return companion.Name;
    }

    /// <summary>
    /// True when a source field's type can stand in for a target field's type. The two symbols may come from different
    /// projects' compilations (a cross-project move), where the same declared type is two symbols that
    /// <see cref="SymbolEqualityComparer.Default"/> calls unequal, so identity is decided by metadata name plus containing
    /// assembly (recursively for type arguments and array elements) before the implicit-conversion fallback, which runs in
    /// the source compilation on both types re-resolved by metadata name where that is possible.
    /// </summary>
    private static bool AreFieldTypesCompatible(Compilation sourceCompilation, ITypeSymbol sourceType, ITypeSymbol targetType)
    {
        if (SymbolEqualityComparer.Default.Equals(sourceType, targetType) || IsSameTypeAcrossCompilations(sourceType, targetType))
        {
            return true;
        }

        var resolvedSource = ResolveInCompilation(sourceCompilation, sourceType);
        var resolvedTarget = ResolveInCompilation(sourceCompilation, targetType);
        return SymbolEqualityComparer.Default.Equals(resolvedSource, resolvedTarget) || sourceCompilation.ClassifyConversion(resolvedSource, resolvedTarget).IsImplicit;
    }

    /// <summary>
    /// Decides whether a staying static helper that a moved body calls is already provided by the target class: true when the target
    /// declares a method with the same name, parameter types and names, return type and a syntax-equal body (whitespace-normalized);
    /// false when it declares one with that signature but a different body; null when there is no such method or the helper is
    /// outside what is compared (instance or generic helpers), which leaves the helper an unmoved dependency.
    /// Types compare by <see cref="IsSameTypeAcrossCompilations"/>, because source and target may come from different projects' compilations.
    /// </summary>
    private static bool? MatchTargetHelper(IMethodSymbol sourceHelper, INamedTypeSymbol targetClassSymbol)
    {
        // TODO: instance and generic helpers are not matched against the target (the helper's receiver state and type parameters would need mapping); they stay unmoved dependencies.
        if (!sourceHelper.IsStatic || sourceHelper.IsGenericMethod || sourceHelper.MethodKind != MethodKind.Ordinary)
        {
            return null;
        }

        var sourceBody = NormalizedBodyOf(sourceHelper);
        bool? result = null;
        foreach (var candidate in targetClassSymbol.GetMembers(sourceHelper.Name).OfType<IMethodSymbol>())
        {
            if (!candidate.IsStatic || candidate.IsGenericMethod || candidate.Parameters.Length != sourceHelper.Parameters.Length || !IsSameTypeAcrossCompilations(sourceHelper.ReturnType, candidate.ReturnType))
            {
                continue;
            }

            var sameParameters = true;
            for (var i = 0; i < candidate.Parameters.Length && sameParameters; i++)
            {
                sameParameters = candidate.Parameters[i].Name == sourceHelper.Parameters[i].Name && candidate.Parameters[i].RefKind == sourceHelper.Parameters[i].RefKind && IsSameTypeAcrossCompilations(sourceHelper.Parameters[i].Type, candidate.Parameters[i].Type);
            }

            if (!sameParameters)
            {
                continue;
            }

            if (sourceBody != null && sourceBody == NormalizedBodyOf(candidate))
            {
                return true;
            }

            result = false;
        }

        return result;
    }

    private static string? NormalizedBodyOf(IMethodSymbol method)
    {
        if (method.DeclaringSyntaxReferences is not [var only] || only.GetSyntax() is not MethodDeclarationSyntax declaration)
        {
            return null;
        }

        SyntaxNode? body = declaration.Body ?? (SyntaxNode?)declaration.ExpressionBody;
        return body?.NormalizeWhitespace().ToFullString();
    }

    private static bool IsSameTypeAcrossCompilations(ITypeSymbol left, ITypeSymbol right)
    {
        if (left is IArrayTypeSymbol leftArray && right is IArrayTypeSymbol rightArray)
        {
            return leftArray.Rank == rightArray.Rank && IsSameTypeAcrossCompilations(leftArray.ElementType, rightArray.ElementType);
        }

        if (left is not INamedTypeSymbol leftNamed || right is not INamedTypeSymbol rightNamed)
        {
            return SymbolEqualityComparer.Default.Equals(left, right);
        }

        var leftDefinition = leftNamed.OriginalDefinition;
        var rightDefinition = rightNamed.OriginalDefinition;
        if (leftDefinition.ContainingAssembly?.Name != rightDefinition.ContainingAssembly?.Name || leftDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) != rightDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
        {
            return false;
        }

        if (leftNamed.TypeArguments.Length != rightNamed.TypeArguments.Length)
        {
            return false;
        }

        for (var i = 0; i < leftNamed.TypeArguments.Length; i++)
        {
            if (!IsSameTypeAcrossCompilations(leftNamed.TypeArguments[i], rightNamed.TypeArguments[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Re-resolves a non-generic named type in the given compilation by metadata name; any other type, or one the compilation cannot see, is returned unchanged.</summary>
    private static ITypeSymbol ResolveInCompilation(Compilation compilation, ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol { IsGenericType: false } named || named.ContainingType != null || named.ContainingNamespace == null)
        {
            return type;
        }

        var metadataName = named.ContainingNamespace.IsGlobalNamespace ? named.MetadataName : named.ContainingNamespace.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", string.Empty) + "." + named.MetadataName;
        return compilation.GetTypeByMetadataName(metadataName) ?? type;
    }

    /// <summary>
    /// Validates a caller-supplied fieldMap (source-class private field name -> target-class field name)
    /// before any edit is built. Only the instance-move route into an existing class accepts a map. Each key
    /// must be a field of the source class that the moved members reference (and is not itself moved), and
    /// each value must be a field of the target class whose type is the same as, or implicitly convertible
    /// from, the source field's type. Throws InvalidArgumentException on the first violation.
    /// </summary>
    private static void ValidateFieldMap(INamedTypeSymbol classSymbol, SemanticModel semanticModel, List<MemberDeclarationSyntax> membersToMove, string className, string targetClassName, bool targetIsBaseType, INamedTypeSymbol? targetClassSymbol, IReadOnlyDictionary<string, string>? fieldMap)
    {
        if (fieldMap == null || fieldMap.Count == 0)
        {
            return;
        }

        bool hasInstanceMember = membersToMove.Any(m => !MoveMemberStaticness.IsStatic(m, semanticModel));
        bool instanceRoute = !targetIsBaseType && targetClassSymbol is { IsStatic: false } && hasInstanceMember;
        if (!instanceRoute)
        {
            throw new InvalidArgumentException($"fieldMap is only supported for instance moves into an existing class. The move of '{className}' to '{targetClassName}' resolves to a base-type, static or new-class route, so omit fieldMap for this move.")
            {
                Facts = [RemoveInputs("fieldMap")],
            };
        }

        foreach (var (sourceName, targetName) in fieldMap)
        {
            var sourceField = RoslynSentinel.Engines.Core.Resolution.SingleElement.OrAmbiguous(classSymbol.GetMembers(sourceName).OfType<IFieldSymbol>(), "field", sourceName);
            if (sourceField == null)
            {
                throw new InvalidArgumentException($"fieldMap key '{sourceName}' is not a field of '{className}'. Keys must name a private field of the source class.");
            }

            if (membersToMove.Any(m => m is FieldDeclarationSyntax fd && fd.Declaration.Variables.Any(v => v.Identifier.Text == sourceName)))
            {
                throw new InvalidArgumentException($"fieldMap key '{sourceName}' names a field that is itself being moved. Remove it from memberNames or from fieldMap.")
                {
                    Facts = [FieldMapWithoutRetry(fieldMap, sourceName)],
                };
            }

            bool referenced = membersToMove.SelectMany(m => m.DescendantNodes().OfType<SimpleNameSyntax>()).Any(id => semanticModel.GetSymbolInfo(id).Symbol is IFieldSymbol f && SymbolEqualityComparer.Default.Equals(f, sourceField));
            if (!referenced)
            {
                throw new InvalidArgumentException($"fieldMap key '{sourceName}' is not referenced by the moved member(s). Remove it from fieldMap; only fields the moved bodies use can be mapped.")
                {
                    Facts = [FieldMapWithoutRetry(fieldMap, sourceName)],
                };
            }

            var targetField = RoslynSentinel.Engines.Core.Resolution.SingleElement.OrAmbiguous(targetClassSymbol!.GetMembers(targetName).OfType<IFieldSymbol>(), "field", targetName);
            if (targetField == null)
            {
                throw new InvalidArgumentException($"fieldMap value '{targetName}' (for key '{sourceName}') is not a field of '{targetClassName}'. Values must name a field of the target class.")
                {
                    Facts = [FieldMapOtherTargetRetry(fieldMap, sourceName)],
                };
            }

            if (!AreFieldTypesCompatible(semanticModel.Compilation, sourceField.Type, targetField.Type))
            {
                throw new InvalidArgumentException($"fieldMap maps '{sourceName}' (type '{sourceField.Type}') to '{targetName}' of '{targetClassName}' (type '{targetField.Type}'), which is neither the same type nor implicitly convertible. Map it to a target field of a compatible type.")
                {
                    Facts = [FieldMapOtherTargetRetry(fieldMap, sourceName)],
                };
            }
        }

        foreach (var (sourceName, targetName) in fieldMap)
        {
            foreach (var member in membersToMove)
            {
                foreach (var node in member.DescendantNodes())
                {
                    var declaredName = DeclaredLocalOrParameterName(node);
                    if (declaredName == targetName)
                    {
                        var memberName = member switch
                        {
                            MethodDeclarationSyntax meth => meth.Identifier.Text,
                            PropertyDeclarationSyntax prop => prop.Identifier.Text,
                            FieldDeclarationSyntax fld => fld.Declaration.Variables.First().Identifier.Text,
                            _ => member.Kind().ToString()
                        };
                        throw new InvalidArgumentException($"fieldMap maps '{sourceName}' to '{targetName}', but moved member '{memberName}' declares a local, parameter or pattern variable named '{declaredName}', which would capture the rewritten reference to '{targetName}'. Rename that local or choose another mapping.");
                    }
                }
            }
        }
    }

    /// <summary>
    /// Returns the name a syntax node declares as a local, parameter, pattern, foreach, catch or local-function
    /// identifier, or null when the node declares none of those. Field declarators are excluded.
    /// </summary>
    private static string? DeclaredLocalOrParameterName(SyntaxNode node) => node switch
    {
        VariableDeclaratorSyntax v when v.Parent?.Parent is not FieldDeclarationSyntax => v.Identifier.Text,
        ParameterSyntax p => p.Identifier.Text,
        SingleVariableDesignationSyntax d => d.Identifier.Text,
        ForEachStatementSyntax f => f.Identifier.Text,
        CatchDeclarationSyntax c => c.Identifier.Text,
        LocalFunctionStatementSyntax l => l.Identifier.Text,
        _ => null
    };

    /// <summary>
    /// Refuses when a moved field has no declaration initializer and is assigned inside a constructor
    /// of the source class. The field declaration moves but the constructor assignment does not, so the
    /// target would get a field that is never assigned. Fields already satisfied by the target's own
    /// field are dropped from the move and are skipped here.
    /// </summary>
    private static void RequireCtorAssignedFieldsNotMoved(TypeDeclarationSyntax classNode, INamedTypeSymbol classSymbol, SemanticModel semanticModel, List<MemberDeclarationSyntax> membersToMove, HashSet<string> alreadySatisfiedFields, string className)
    {
        var movedFieldNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in membersToMove.OfType<FieldDeclarationSyntax>())
        {
            foreach (var variable in field.Declaration.Variables)
            {
                if (variable.Initializer == null && !alreadySatisfiedFields.Contains(variable.Identifier.Text))
                {
                    movedFieldNames.Add(variable.Identifier.Text);
                }
            }
        }

        if (movedFieldNames.Count == 0)
        {
            return;
        }

        foreach (var constructor in classNode.Members.OfType<ConstructorDeclarationSyntax>())
        {
            foreach (var assignment in constructor.DescendantNodes().OfType<AssignmentExpressionSyntax>())
            {
                if (semanticModel.GetSymbolInfo(assignment.Left).Symbol is not IFieldSymbol assignedField
                    || !SymbolEqualityComparer.Default.Equals(assignedField.ContainingType, classSymbol)
                    || !movedFieldNames.Contains(assignedField.Name))
                {
                    continue;
                }

                throw new InvalidArgumentException($"Field '{assignedField.Name}' is assigned in the constructor of '{className}' but the constructor assignment is not moved with it. " + "Move the dependency to the target through its constructor first, then map the field with fieldMap, or remove the assignment.");
            }
        }
    }

    private static async Task<MoveMemberResult> MoveMembersToBaseTypeAsync(Solution solution, FilePathWrapper filePath, CompilationUnitSyntax root, TypeDeclarationSyntax classNode, List<MemberDeclarationSyntax> membersToMove, INamedTypeSymbol baseType, IEolResolver eolResolver, CancellationToken cancellationToken, FilePathWrapper? targetFilePath = null)
    {
        if (baseType.DeclaringSyntaxReferences.Length == 0)
        {
            throw MemberRefactoringNotFound.Unresolved(MissingTargetKinds.Class, baseType.Name, $"Base class '{baseType.Name}' is declared in an external assembly, so it has no source in the loaded solution to move members into.", filePath.ToString());
        }

        // A partial base split across files: the part in targetFilePath, else refused (one candidate row per part).
        // NOTE: deliberately refused: MoveMember does not pick a split base part itself, the caller names the file.
        if (!targetFilePath.HasValue)
        {
            var parts = baseType.OriginalDefinition.DeclaringSyntaxReferences.Select(r => r.GetSyntax(cancellationToken)).ToList();
            RoslynSentinel.Engines.Core.Resolution.PartialPartsGuard.RequireOneFile(parts, "Class", baseType.Name);
        }

        string? baseFile = null;
        foreach (var reference in baseType.DeclaringSyntaxReferences)
        {
            if (!targetFilePath.HasValue || PathComparison.Comparer.Equals(reference.SyntaxTree.FilePath, targetFilePath.Value.ToString()))
            {
                baseFile = reference.SyntaxTree.FilePath;
                break;
            }
        }
        if (baseFile == null)
        {
            throw MemberRefactoringNotFound.Unresolved(MissingTargetKinds.Class, baseType.Name, $"The declaration of base class '{baseType.Name}' carries no source file path, so the file to move members into cannot be located.");
        }

        var baseDoc = DocumentLookup.FindDocumentOrNull(solution, baseFile);
        if (baseDoc == null)
        {
            throw MemberRefactoringNotFound.Unresolved(MissingTargetKinds.Class, baseType.Name, $"Base class '{baseType.Name}' is declared in '{baseFile}', which is not a document of the loaded solution.");
        }

        var baseRoot = await baseDoc.GetSyntaxRootAsync(cancellationToken);
        if (baseRoot == null)
        {
            throw MemberRefactoringNotFound.Unavailable("syntax root", baseFile);
        }

        // The base's own declaration in baseFile: a same-named type elsewhere in the file (another namespace or generic arity) is not it.
        // OriginalDefinition covers a constructed generic base; a partial base is matched by its file.
        TypeDeclarationSyntax? baseClassNode = null;
        foreach (var declaration in baseType.OriginalDefinition.DeclaringSyntaxReferences)
        {
            if (PathComparison.Comparer.Equals(declaration.SyntaxTree.FilePath, baseFile) && declaration.GetSyntax(cancellationToken) is TypeDeclarationSyntax declared)
            {
                baseClassNode = declared;
                break;
            }
        }
        if (baseClassNode == null)
        {
            throw MemberRefactoringNotFound.Class(baseType.Name, baseRoot, baseFile, "targetClassName");
        }

        // Base and derived class routinely live in the same file (a small hierarchy kept together
        // rather than split one-type-per-file); then both edits target the same document's text.
        var sourceDocument = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument).FirstInOrder()!;
        bool sameFile = sourceDocument.Id == baseDoc.Id;
        var sourceText = await sourceDocument.GetTextAsync(cancellationToken);
        var baseText = sameFile ? sourceText : await baseDoc.GetTextAsync(cancellationToken);

        var sourceEdits = MoveMemberTextEdits.BuildSourceEdits(sourceText, membersToMove, Array.Empty<TextChange>(), out _);

        var baseEol = eolResolver.ResolveEol(baseFile, baseText.ToString());
        var baseIndent = MoveMemberTextEdits.GetTargetMemberIndentation(baseText, baseClassNode);
        var blocks = membersToMove.Select(m => MoveMemberTextEdits.BuildMovedMemberText(sourceText, m, MoveMemberTextEdits.BuildPullUpModifierEdits(m), MoveMemberTextEdits.GetMemberIndentation(sourceText, m), baseIndent, baseEol)).ToList();
        var insertion = MoveMemberTextEdits.BuildInsertion(baseText, baseClassNode, MoveMemberTextEdits.JoinMovedMembers(membersToMove, blocks, baseEol), baseEol);
        if (sameFile)
        {
            sourceEdits.Add(insertion);
            var sameFileModel = await sourceDocument.GetSemanticModelAsync(cancellationToken);
            if (sameFileModel != null && MoveMemberUsings.BuildMissingUsingsEdit(sameFileModel, membersToMove, baseClassNode, baseText, baseEol) is { } sameFileUsings)
            {
                MoveMemberUsings.AddUsingsEdit(sourceEdits, sameFileUsings, baseEol);
            }

            return new MoveMemberResult(new DocumentChangeSet { { filePath, MoveMemberTextEdits.ApplyChanges(sourceText, sourceEdits) } }, new List<SkippedCallSite>(), AppliedEdits: new Dictionary<FilePathWrapper, IReadOnlyList<TextChange>> { { filePath, sourceEdits.ToList() } });
        }

        // The moved code may need usings the base type's file lacks (the source file's usings do not travel with it).
        var baseEdits = new List<TextChange> { insertion };
        var sourceModel = await sourceDocument.GetSemanticModelAsync(cancellationToken);
        var usingsEdit = sourceModel == null ? null : MoveMemberUsings.BuildMissingUsingsEdit(sourceModel, membersToMove, baseClassNode, baseText, baseEol);
        if (usingsEdit != null)
        {
            baseEdits.Add(usingsEdit.Value);
        }

        return new MoveMemberResult(new DocumentChangeSet { { filePath, MoveMemberTextEdits.ApplyChanges(sourceText, sourceEdits) }, { baseFile, MoveMemberTextEdits.ApplyChanges(baseText, baseEdits) } }, new List<SkippedCallSite>(), AppliedEdits: new Dictionary<FilePathWrapper, IReadOnlyList<TextChange>> { { filePath, sourceEdits.ToList() }, { baseFile, baseEdits } });
    }

    /// <summary>
    /// Collects one minimal reference edit (qualifier replaced or inserted, see MoveMemberTextEdits.BuildReferenceEdit)
    /// per SymbolFinder reference location of the moved static members, grouped by document, with spans in each
    /// document's ORIGINAL text. Bare-name insertions inside the moved members themselves are skipped: those members
    /// move together, so their bare names still resolve at the destination. A site outside them keeps a namespace-qualified
    /// name when it had one, and its document gets a using for the target's namespace when the target is not visible there.
    /// </summary>
    private static async Task<Dictionary<DocumentId, List<TextChange>>> CollectStaticMoveSiteEditsAsync(Solution solution, DocumentId sourceDocumentId, IReadOnlyList<MemberDeclarationSyntax> membersToMove, IEnumerable<ISymbol> memberSymbols, string qualifierName, string? targetNamespace, string targetQualifiedName, DocumentId? targetDocumentId, IEolResolver eolResolver, CancellationToken cancellationToken,
        // Deliberate deviation from the token-last rule: an optional sink appended after the token so the instance-route caller stays unchanged.
        Dictionary<ISymbol, HashSet<ProjectId>>? outsideReferences = null)
    {
        var movedSpans = membersToMove.Select(m => m.FullSpan).ToList();
        var editsByDocument = new Dictionary<DocumentId, List<TextChange>>();
        var needUsing = new HashSet<DocumentId>();
        // When outsideReferences is given (remove mode), every reference outside the moved members is recorded per moved symbol with its project,
        // so the caller can widen a private member that staying code still uses (MoveMemberAccessibility). A cref is not an access and is skipped.
        async Task NoteOutsideReferenceAsync(Document document, SyntaxNode documentRoot, TextSpan span)
        {
            if (outsideReferences == null || (document.Id == sourceDocumentId && movedSpans.Any(s => s.Contains(span))))
            {
                return;
            }

            await MoveMemberAccessibility.NoteReferenceAsync(document, documentRoot, span, outsideReferences, cancellationToken);
        }

        // nameof in an attribute argument: [TestCaseSource]/[ValueSource] are rewritten to the (typeof(Dest), nameof(Dest.X)) form, any other attribute refuses (shared with the static-class conversion route).
        var attributeScan = await MoveMemberAttributeNameof.ScanAsync(solution, sourceDocumentId, membersToMove, memberSymbols, targetQualifiedName, cancellationToken);
        MoveMemberAttributeNameof.RequireNoRefusals(attributeScan, targetQualifiedName);
        foreach (var (attributeDocumentId, attributeEdits) in attributeScan.Edits)
        {
            editsByDocument[attributeDocumentId] = attributeEdits.ToList();
        }

        await foreach (var (location, documentRoot) in InstanceMoveCrefEdits.EnumerateReferenceLocationsAsync(solution, memberSymbols, cancellationToken))
        {
            var document = location.Document;
            var span = location.Location.SourceSpan;
            if (attributeScan.IsHandled(document.Id, span))
            {
                await NoteOutsideReferenceAsync(document, documentRoot, span);
                continue;
            }

            var nameofInvocation = MoveMemberAttributeNameof.FindEnclosingNameof(documentRoot, span);
            // A candidate-only binding is skipped, except a nameof(Member) argument: it is qualified below so it still compiles.
            if (location.IsCandidateLocation && nameofInvocation == null)
            {
                continue;
            }

            await NoteOutsideReferenceAsync(document, documentRoot, span);
            var edit = MoveMemberTextEdits.BuildReferenceEdit(documentRoot, span, qualifierName);
            if (edit == null)
            {
                continue;
            }

            var insideMovedMember = document.Id == sourceDocumentId && movedSpans.Any(s => s.Contains(span));
            if (insideMovedMember && edit.Value.Span.Length == 0)
            {
                continue;
            }

            if (!editsByDocument.TryGetValue(document.Id, out var documentEdits))
            {
                documentEdits = new List<TextChange>();
                editsByDocument[document.Id] = documentEdits;
            }

            if (documentEdits.Any(e => e.Span == edit.Value.Span))
            {
                continue;
            }

            var siteEdit = edit.Value;
            var model = insideMovedMember ? null : await document.GetSemanticModelAsync(cancellationToken);
            if (model != null)
            {
                // The target's own file can get the moved code's usings at the same position, so it takes the full name instead.
                var canAddUsing = document.Id == sourceDocumentId || document.Id != targetDocumentId;
                var (adjusted, needsUsing) = MoveMemberSiteQualification.ForSite(model, documentRoot, siteEdit, qualifierName, targetNamespace, targetQualifiedName, canAddUsing);
                siteEdit = adjusted;
                if (needsUsing)
                {
                    needUsing.Add(document.Id);
                }
            }

            documentEdits.Add(siteEdit);
        }

        foreach (var documentId in needUsing)
        {
            var document = solution.GetDocument(documentId)!;
            if (await document.GetSyntaxRootAsync(cancellationToken) is not CompilationUnitSyntax root)
            {
                continue;
            }

            var text = await document.GetTextAsync(cancellationToken);
            var eol = eolResolver.ResolveEol(document.FilePath ?? string.Empty, text.ToString());
            editsByDocument[documentId].Add(MoveMemberUsings.BuildUsingsInsertion(root, text, [$"using {targetNamespace};"], eol));
        }

        return editsByDocument;
    }

    /// <summary>
    /// Insertions (in the source document's original text) that qualify, inside the moved members, each bare name of an accessible static
    /// member or nested type that stays in the source class (or its base and outer classes): a constant, a helper, a nested type. Private and
    /// protected ones are left to RequireNoUnmovedDependencies. An internal one whose name the target already declares binds to the target's.
    /// </summary>
    // TODO: the instance route and the base-type pull-up do not qualify these names; the compile check refuses them.
    private static async Task<IReadOnlyList<TextChange>> CollectStayingStaticQualifyEditsAsync(Document sourceDocument, TypeDeclarationSyntax classNode, List<MemberDeclarationSyntax> membersToMove, string? targetNamespace, INamedTypeSymbol? targetType, CancellationToken cancellationToken)
    {
        var model = await sourceDocument.GetSemanticModelAsync(cancellationToken);
        if (model?.GetDeclaredSymbol(classNode, cancellationToken) is not INamedTypeSymbol sourceType)
        {
            return Array.Empty<TextChange>();
        }

        var movedSymbols = MovedSymbolsOf(membersToMove, model, cancellationToken);
        var reachable = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        for (var outer = sourceType; outer != null; outer = outer.ContainingType)
        {
            for (var type = outer; type != null && type.SpecialType != SpecialType.System_Object; type = type.BaseType)
            {
                reachable.Add(type.OriginalDefinition);
            }
        }

        var edits = new List<TextChange>();
        foreach (var name in membersToMove.SelectMany(m => m.DescendantNodes().OfType<SimpleNameSyntax>()))
        {
            var qualified = name.Parent switch
            {
                MemberAccessExpressionSyntax memberAccess => memberAccess.Name == name,
                QualifiedNameSyntax qualifiedName => qualifiedName.Right == name,
                AliasQualifiedNameSyntax aliasQualified => aliasQualified.Name == name,
                MemberBindingExpressionSyntax => true,
                _ => false,
            };
            if (qualified || name is IdentifierNameSyntax { IsVar: true } || model.GetAliasInfo(name, cancellationToken) != null)
            {
                continue;
            }

            var symbol = CandidateSymbolPick.FromSymbolInfo(model.GetSymbolInfo(name, cancellationToken));
            var isStaticMember = symbol is INamedTypeSymbol || symbol is IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary } && symbol.IsStatic;
            if (!isStaticMember
                || symbol!.ContainingType is not { IsGenericType: false } declaringType
                || !reachable.Contains(declaringType.OriginalDefinition)
                || movedSymbols.Contains(symbol.OriginalDefinition)
                || symbol.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal)
                || (symbol.DeclaredAccessibility != Accessibility.Public && targetType?.GetMembers(symbol.Name).Length > 0))
            {
                continue;
            }

            var typeNamespace = declaringType.ContainingNamespace.IsGlobalNamespace ? null : declaringType.ContainingNamespace.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
            var visibleByShortName = typeNamespace == null || typeNamespace == targetNamespace || targetNamespace?.StartsWith(typeNamespace + ".", StringComparison.Ordinal) == true;
            var qualifier = declaringType.Name;
            for (var outer = declaringType.ContainingType; outer != null; outer = outer.ContainingType)
            {
                qualifier = outer.Name + "." + qualifier;
            }

            if (!visibleByShortName)
            {
                qualifier = typeNamespace + "." + qualifier;
            }

            edits.Add(new TextChange(new TextSpan(name.SpanStart, 0), qualifier + "."));
        }

        return edits;
    }

    /// <summary>
    /// Qualifies the crefs in the moved members' doc comments that name members staying in the source class, so they still
    /// resolve from the target. The source type is written in full when the target sits in another namespace.
    /// </summary>
    private static async Task<IReadOnlyList<TextChange>> CollectStayingCrefEditsAsync(Document sourceDocument, TypeDeclarationSyntax classNode, List<MemberDeclarationSyntax> membersToMove, string? targetNamespace, CancellationToken cancellationToken)
    {
        if (!InstanceMoveCrefQualifyEdits.HasBareCrefInMovedDocs(membersToMove))
        {
            return Array.Empty<TextChange>();
        }

        var model = await sourceDocument.GetSemanticModelAsync(cancellationToken);
        if (model?.GetDeclaredSymbol(classNode, cancellationToken) is not INamedTypeSymbol sourceType)
        {
            return Array.Empty<TextChange>();
        }

        var movedSymbols = MovedSymbolsOf(membersToMove, model, cancellationToken).ToList();
        var edits = (await InstanceMoveCrefQualifyEdits.CollectMovedDocQualifyEditsAsync(sourceDocument, sourceType, movedSymbols, membersToMove, cancellationToken)).Edits;
        var sourceNamespace = sourceType.ContainingNamespace.IsGlobalNamespace ? null : sourceType.ContainingNamespace.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
        if (sourceNamespace == targetNamespace)
        {
            return edits;
        }

        var fullPrefix = sourceType.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat).Replace('<', '{').Replace('>', '}') + ".";
        return edits.Select(e => new TextChange(e.Span, fullPrefix)).ToList();
    }

    /// <summary>
    /// The edits for moving methods/properties into a STATIC target class when some of them are instance members:
    /// every reference to a moved member gets its receiver replaced by the target type (a bare reference outside the
    /// moved members gets the type name inserted, one inside them is left alone because the members travel together),
    /// and each instance member gets a <c>static</c> modifier inside the text that moves. Spans are in each document's
    /// ORIGINAL text. Throws when a call site cannot be rewritten safely (for example a null-conditional chain).
    /// </summary>
    private static async Task<(Dictionary<DocumentId, List<TextChange>> Edits, List<string> Notes)> CollectConversionMoveEditsAsync(Solution solution, Document sourceDocument, Document targetDocument, TypeDeclarationSyntax targetClassNode, IReadOnlyList<MemberDeclarationSyntax> membersToMove, IReadOnlyList<MemberDeclarationSyntax> convertToStatic, IEnumerable<ISymbol> memberSymbols, CancellationToken cancellationToken,
        // Deliberate deviation from the token-last rule: an optional sink appended after the token so existing callers stay unchanged.
        Dictionary<ISymbol, HashSet<ProjectId>>? outsideReferences = null)
    {
        var targetModel = await targetDocument.GetSemanticModelAsync(cancellationToken);
        var targetSymbol = targetModel?.GetDeclaredSymbol(targetClassNode, cancellationToken);
        if (targetSymbol == null)
        {
            throw MemberRefactoringNotFound.Unresolved(MissingTargetKinds.Class, targetClassNode.Identifier.Text, $"Target class '{targetClassNode.Identifier.Text}' did not resolve to a symbol, so the call sites of the moved members cannot be rewritten against it.", targetDocument.FilePath);
        }

        var movedSpans = membersToMove.Select(m => m.FullSpan).ToList();
        var collector = new StaticConversionReferenceCollector(solution);
        foreach (var symbol in memberSymbols)
        {
            await collector.AddReferencesAsync(symbol, targetSymbol, skipAllBareReferences: false, isInsideMovedMember: (documentId, span) => documentId == sourceDocument.Id && movedSpans.Any(s => s.Contains(span)), cancellationToken: cancellationToken, onOutsideReference: outsideReferences == null ? null : (document, documentRoot, span) => MoveMemberAccessibility.NoteReferenceAsync(document, documentRoot, span, outsideReferences, cancellationToken));
        }

        if (collector.Problems.Count > 0)
        {
            throw new TargetIneligibleException($"Cannot rewrite every caller of the member(s) being moved into static class '{targetSymbol.Name}' - {string.Join("; ", collector.Problems)}.");
        }

        // nameof in an attribute argument: same rewrite/refusal as the static route. Its replacement of the whole argument wins over the collector's smaller edit at that reference (FinalizeAsync drops nested edits).
        var targetQualifiedName = targetSymbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
        var attributeScan = await MoveMemberAttributeNameof.ScanAsync(solution, sourceDocument.Id, membersToMove, memberSymbols, targetQualifiedName, cancellationToken);
        MoveMemberAttributeNameof.RequireNoRefusals(attributeScan, targetQualifiedName);
        foreach (var (attributeDocumentId, attributeEdits) in attributeScan.Edits)
        {
            foreach (var attributeEdit in attributeEdits)
            {
                collector.AddEdit(attributeDocumentId, attributeEdit);
            }
        }

        await collector.FinalizeAsync(cancellationToken);
        foreach (var member in convertToStatic)
        {
            collector.AddEdit(sourceDocument.Id, StaticConversionEdits.BuildStaticModifierEdit(member));
        }

        return (collector.EditsByDocument, collector.Notes);
    }

    /// <summary>
    /// Moves STATIC members into an existing, unrelated class. Static-only because the call-site
    /// rewrite is then unambiguous everywhere (ClassA.Foo() -> TargetClassName.Foo(), no receiver
    /// instance involved) -> MoveMemberAsync's caller already guarantees every member here is static.
    /// </summary>
    private static async Task<MoveMemberResult> MoveMembersToExistingClassAsync(Solution solution, FilePathWrapper filePath, CompilationUnitSyntax root, TypeDeclarationSyntax classNode, List<MemberDeclarationSyntax> membersToMove, FilePathWrapper targetFilePath, TypeDeclarationSyntax targetClassNode, string targetClassName, List<ISymbol> memberSymbols, List<MemberDeclarationSyntax>? convertToStatic, List<string>? notesSink, MoveMemberOldMember oldMember, IEolResolver eolResolver, CancellationToken cancellationToken,
        // Deliberate deviation from the token-last rule: an optional sink appended after the token so the conversion-route caller stays unchanged.
        Dictionary<string, (string From, string To)>? widenings = null)
    {
        var sourceDocument = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument).FirstInOrder()!;
        var targetDocument = solution.GetDocumentIdsWithFilePath(targetFilePath).Select(solution.GetDocument).FirstInOrder()!;
        bool sameFile = sourceDocument.Id == targetDocument.Id;
        var sourceText = await sourceDocument.GetTextAsync(cancellationToken);
        var targetText = sameFile ? sourceText : await targetDocument.GetTextAsync(cancellationToken);

        var targetType = (await targetDocument.GetSemanticModelAsync(cancellationToken))?.GetDeclaredSymbol(targetClassNode, cancellationToken) as INamedTypeSymbol;
        var targetNamespace = targetType == null || targetType.ContainingNamespace.IsGlobalNamespace ? null : targetType.ContainingNamespace.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
        var targetQualifiedName = targetType?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) ?? targetClassName;

        // Remove mode on the direct static route: references outside the moved members decide which private members must be widened.
        var outsideReferences = oldMember == MoveMemberOldMember.remove && widenings != null ? new Dictionary<ISymbol, HashSet<ProjectId>>(SymbolEqualityComparer.Default) : null;
        Dictionary<DocumentId, List<TextChange>> editsByDocument;
        if (convertToStatic is { Count: > 0 })
        {
            // Instance members moving into a static class: they become static and their callers are rewritten too.
            var conversion = await CollectConversionMoveEditsAsync(solution, sourceDocument, targetDocument, targetClassNode, membersToMove, convertToStatic, memberSymbols, cancellationToken, outsideReferences);
            editsByDocument = conversion.Edits;
            notesSink?.AddRange(conversion.Notes);
        }
        else
        {
            editsByDocument = await CollectStaticMoveSiteEditsAsync(solution, sourceDocument.Id, membersToMove, memberSymbols, targetClassName, targetNamespace, targetQualifiedName, targetDocument.Id, eolResolver, cancellationToken, outsideReferences);
        }

        var crefEdits = await CollectStayingCrefEditsAsync(sourceDocument, classNode, membersToMove, targetNamespace, cancellationToken);
        if (crefEdits.Count > 0)
        {
            if (!editsByDocument.TryGetValue(sourceDocument.Id, out var withCrefs))
            {
                editsByDocument[sourceDocument.Id] = withCrefs = new List<TextChange>();
            }

            withCrefs.AddRange(crefEdits);
        }

        var stayingEdits = await CollectStayingStaticQualifyEditsAsync(sourceDocument, classNode, membersToMove, targetNamespace, targetType, cancellationToken);
        if (stayingEdits.Count > 0)
        {
            if (!editsByDocument.TryGetValue(sourceDocument.Id, out var withStaying))
            {
                editsByDocument[sourceDocument.Id] = withStaying = new List<TextChange>();
            }

            withStaying.AddRange(stayingEdits);
        }

        // Source document: cut the moved members out; reference edits that fall inside them travel with them.
        if (oldMember != MoveMemberOldMember.remove)
        {
            // Keep modes leave callers untouched: only the edits inside the moved bodies survive, and no other document is touched.
            var movedBodyEdits = editsByDocument.TryGetValue(sourceDocument.Id, out var keepSourceEdits) ? keepSourceEdits.Where(e => membersToMove.Any(m => m.FullSpan.Contains(e.Span))).ToList() : new List<TextChange>();
            editsByDocument = new Dictionary<DocumentId, List<TextChange>> { [sourceDocument.Id] = movedBodyEdits };
        }

        var sourceReferenceEdits = editsByDocument.TryGetValue(sourceDocument.Id, out var existingSourceEdits) ? existingSourceEdits : new List<TextChange>();
        List<TextChange> sourceEdits;
        List<TextChange> insideMovedMemberEdits;
        if (oldMember == MoveMemberOldMember.remove)
        {
            if (outsideReferences != null)
            {
                await MoveMemberAccessibility.ApplyAsync(solution, targetDocument.Project, membersToMove, outsideReferences, sourceReferenceEdits, widenings!, cancellationToken);
            }

            sourceEdits = MoveMemberTextEdits.BuildSourceEdits(sourceText, membersToMove, sourceReferenceEdits, out insideMovedMemberEdits);
        }
        else
        {
            var deprecated = oldMember == MoveMemberOldMember.keepAsDeprecatedWrapper;
            var eol = eolResolver.ResolveEol(sourceDocument.FilePath ?? string.Empty, sourceText.ToString());
            var targetSymbol = (await targetDocument.GetSemanticModelAsync(cancellationToken))?.GetDeclaredSymbol(targetClassNode, cancellationToken) as INamedTypeSymbol;
            var qualifiedReceiver = targetSymbol?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ?? $"global::{targetClassName}";
            sourceEdits = MoveMemberTextEdits.BuildSourceEdits(sourceText, membersToMove, sourceReferenceEdits, membersToMove.Where(m => !MovesWithoutForwarder(m)).ToHashSet(), m => MoveMemberTextEdits.BuildForwarder((MethodDeclarationSyntax)m, qualifiedReceiver, deprecated, targetClassName, eol), out insideMovedMemberEdits);
        }

        // Target document: append the moved members, re-indented to the target class and in its EOL.
        var targetEol = eolResolver.ResolveEol(targetDocument.FilePath ?? string.Empty, targetText.ToString());
        var targetIndent = MoveMemberTextEdits.GetTargetMemberIndentation(targetText, targetClassNode);
        var blocks = membersToMove.Select(m => MoveMemberTextEdits.BuildMovedMemberText(sourceText, m, insideMovedMemberEdits.Where(e => m.FullSpan.Contains(e.Span)).ToList(), MoveMemberTextEdits.GetMemberIndentation(sourceText, m), targetIndent, targetEol)).ToList();
        var insertion = MoveMemberTextEdits.BuildInsertion(targetText, targetClassNode, MoveMemberTextEdits.JoinMovedMembers(membersToMove, blocks, targetEol), targetEol);
        List<TextChange>? targetEdits = sameFile ? sourceEdits : null;
        if (targetEdits == null && !editsByDocument.TryGetValue(targetDocument.Id, out targetEdits))
        {
            targetEdits = new List<TextChange>();
            editsByDocument[targetDocument.Id] = targetEdits;
        }

        targetEdits.Add(insertion);

        // The moved code may need usings the target lacks (the source's namespace and usings do not travel with it).
        var sourceModel = await sourceDocument.GetSemanticModelAsync(cancellationToken);
        var usingsEdit = sourceModel == null ? null : MoveMemberUsings.BuildMissingUsingsEdit(sourceModel, membersToMove, targetClassNode, targetText, targetEol);
        if (usingsEdit != null)
        {
            MoveMemberUsings.AddUsingsEdit(targetEdits, usingsEdit.Value, targetEol);
        }

        editsByDocument[sourceDocument.Id] = sourceEdits;

        // Materialize each touched document's new text from its original text.
        var result = new DocumentChangeSet();
        var appliedEdits = new Dictionary<FilePathWrapper, IReadOnlyList<TextChange>>();
        foreach (var (documentId, edits) in editsByDocument)
        {
            var document = solution.GetDocument(documentId);
            if (document?.FilePath == null || edits.Count == 0)
            {
                continue;
            }

            var originalText = document.Id == sourceDocument.Id ? sourceText : document.Id == targetDocument.Id ? targetText : await document.GetTextAsync(cancellationToken);
            result[document.FilePath] = MoveMemberTextEdits.ApplyChanges(originalText, edits);
            appliedEdits[document.FilePath] = edits.ToList();
        }

        return new MoveMemberResult(result, new List<SkippedCallSite>(), AppliedEdits: appliedEdits);
    }

    /// <summary>
    /// Moves members into a NEW static class (createStaticTarget). The existing-class route needs a target class to resolve call sites against, so the new class is
    /// first added as a stub document to a copy of the solution (the source file's usings and namespace, <c>public static class</c>, empty body), and that route runs
    /// against the copy: instance members in <paramref name = "convertToStatic"/> become static, every caller is rewritten to the new type, private members that staying
    /// code still uses are widened. The stub's text plus the route's insertion is the new file's content, so the new file gets no applied-edits entry (it has no original text).
    /// </summary>
    private static async Task<MoveMemberResult> MoveMembersToNewStaticClassAsync(Solution solution, FilePathWrapper filePath, CompilationUnitSyntax root, TypeDeclarationSyntax classNode, List<MemberDeclarationSyntax> membersToMove, string newClassName, List<MemberDeclarationSyntax> convertToStatic, MoveMemberOldMember oldMember, Dictionary<string, (string From, string To)> widenings, IEolResolver eolResolver, CancellationToken cancellationToken)
    {
        var sourceDocument = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument).FirstInOrder()!;
        var sourceText = await sourceDocument.GetTextAsync(cancellationToken);
        var eol = eolResolver.ResolveEol(sourceDocument.FilePath ?? string.Empty, sourceText.ToString());
        var ns = classNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
        var newFilePath = Path.Combine(Path.GetDirectoryName(filePath)!, $"{newClassName}.cs");
        RequireNewClassFileFree(solution, newFilePath, newClassName);
        var stubText = MoveMemberTextEdits.BuildNewClassFileText(root.Usings.Select(u => u.ToString()).ToList(), ns?.Name.ToString(), ns is FileScopedNamespaceDeclarationSyntax, newClassName, sourceText, Array.Empty<MemberDeclarationSyntax>(), Array.Empty<TextChange>(), eol, isStatic: true);
        var stubDocumentId = DocumentId.CreateNewId(sourceDocument.Project.Id);
        var withStub = solution.AddDocument(stubDocumentId, $"{newClassName}.cs", SourceText.From(stubText), filePath: newFilePath);
        var stubRoot = await withStub.GetDocument(stubDocumentId)!.GetSyntaxRootAsync(cancellationToken);
        var stubClass = stubRoot!.DescendantNodes().OfType<ClassDeclarationSyntax>().ExactlyOne();
        var sourceModel = await withStub.GetDocument(sourceDocument.Id)!.GetSemanticModelAsync(cancellationToken);
        var notes = new List<string>();
        var moved = await MoveMembersToExistingClassAsync(withStub, filePath, root, classNode, membersToMove, newFilePath, stubClass, newClassName, MoveMemberStaticness.DeclaredSymbols(membersToMove, sourceModel, cancellationToken), convertToStatic, notes, oldMember, eolResolver, cancellationToken, widenings);
        var appliedEdits = moved.AppliedEdits?.Where(entry => !PathComparison.Comparer.Equals(entry.Key.ToString(), newFilePath)).ToDictionary(entry => entry.Key, entry => entry.Value);
        return moved with { AppliedEdits = appliedEdits, Notes = notes };
    }

    private static async Task<MoveMemberResult> MoveMembersToNewClassAsync(Solution solution, FilePathWrapper filePath, CompilationUnitSyntax root, TypeDeclarationSyntax classNode, List<MemberDeclarationSyntax> membersToMove, string newClassName, List<ISymbol> memberSymbols, MoveMemberOldMember oldMember, IEolResolver eolResolver, CancellationToken cancellationToken,
        // Deliberate deviation from the token-last rule: an optional sink appended after the token so existing callers stay unchanged.
        Dictionary<string, (string From, string To)>? widenings = null)
    {
        // Static members only (guaranteed by MoveMemberAsync's caller) -> no `this.Member()` case to
        // rewrite, and no accessor property needed; bare Member() becomes NewClassName.Member() directly.
        var sourceDocument = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument).FirstInOrder()!;
        var sourceText = await sourceDocument.GetTextAsync(cancellationToken);
        var eol = eolResolver.ResolveEol(sourceDocument.FilePath ?? string.Empty, sourceText.ToString());

        // The new class goes into the source class's namespace.
        var declaredNamespace = string.Join(".", classNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString()));
        var targetNamespace = declaredNamespace.Length == 0 ? null : declaredNamespace;
        var targetQualifiedName = targetNamespace == null ? newClassName : $"{targetNamespace}.{newClassName}";
        var outsideReferences = oldMember == MoveMemberOldMember.remove && widenings != null ? new Dictionary<ISymbol, HashSet<ProjectId>>(SymbolEqualityComparer.Default) : null;
        var editsByDocument = await CollectStaticMoveSiteEditsAsync(solution, sourceDocument.Id, membersToMove, memberSymbols, newClassName, targetNamespace, targetQualifiedName, null, eolResolver, cancellationToken, outsideReferences);
        var movedBodyEdits = editsByDocument.TryGetValue(sourceDocument.Id, out var existingSourceEdits) ? existingSourceEdits : new List<TextChange>();
        movedBodyEdits.AddRange(await CollectStayingCrefEditsAsync(sourceDocument, classNode, membersToMove, targetNamespace, cancellationToken));
        movedBodyEdits.AddRange(await CollectStayingStaticQualifyEditsAsync(sourceDocument, classNode, membersToMove, targetNamespace, null, cancellationToken));
        if (oldMember != MoveMemberOldMember.remove)
        {
            // Keep modes leave callers untouched: only the edits inside the moved bodies survive, and no other document is touched.
            movedBodyEdits = movedBodyEdits.Where(e => membersToMove.Any(m => m.FullSpan.Contains(e.Span))).ToList();
            editsByDocument.Clear();
        }

        List<TextChange> sourceEdits;
        List<TextChange> insideMovedMemberEdits;
        if (oldMember == MoveMemberOldMember.remove)
        {
            if (outsideReferences != null)
            {
                // The new class goes into the source class's project.
                await MoveMemberAccessibility.ApplyAsync(solution, sourceDocument.Project, membersToMove, outsideReferences, movedBodyEdits, widenings!, cancellationToken);
            }

            sourceEdits = MoveMemberTextEdits.BuildSourceEdits(sourceText, membersToMove, movedBodyEdits, out insideMovedMemberEdits);
        }
        else
        {
            var newClassNamespace = classNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault()?.Name.ToString();
            var qualifiedReceiver = newClassNamespace == null ? $"global::{newClassName}" : $"global::{newClassNamespace}.{newClassName}";
            var deprecated = oldMember == MoveMemberOldMember.keepAsDeprecatedWrapper;
            sourceEdits = MoveMemberTextEdits.BuildSourceEdits(sourceText, membersToMove, movedBodyEdits, membersToMove.Where(m => !MovesWithoutForwarder(m)).ToHashSet(), m => MoveMemberTextEdits.BuildForwarder((MethodDeclarationSyntax)m, qualifiedReceiver, deprecated, newClassName, eol), out insideMovedMemberEdits);
        }

        editsByDocument[sourceDocument.Id] = sourceEdits;

        var ns = classNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
        var newFilePath = Path.Combine(Path.GetDirectoryName(filePath)!, $"{newClassName}.cs");
        RequireNewClassFileFree(sourceDocument.Project.Solution, newFilePath, newClassName);
        // Edits are reported only for EXISTING files (the source and any caller files). The new class file has no original
        // text to apply edits to, so it never gets an entry and the write chokepoint leaves it unchecked.
        var appliedEdits = new Dictionary<FilePathWrapper, IReadOnlyList<TextChange>>();
        var result = new DocumentChangeSet
        {
            {
                newFilePath,
                MoveMemberTextEdits.BuildNewClassFileText(root.Usings.Select(u => u.ToString()).ToList(), ns?.Name.ToString(), ns is FileScopedNamespaceDeclarationSyntax, newClassName, sourceText, membersToMove, insideMovedMemberEdits, eol)
            }
        };
        foreach (var (documentId, edits) in editsByDocument)
        {
            var document = solution.GetDocument(documentId);
            if (document?.FilePath == null || edits.Count == 0)
            {
                continue;
            }

            var originalText = document.Id == sourceDocument.Id ? sourceText : await document.GetTextAsync(cancellationToken);
            result[document.FilePath] = MoveMemberTextEdits.ApplyChanges(originalText, edits);
            appliedEdits[document.FilePath] = edits.ToList();
        }

        return new MoveMemberResult(result, new List<SkippedCallSite>(), AppliedEdits: appliedEdits);
    }

    /// <summary>
    /// Adds the structural half of an instance move to <paramref name = "editsByDocument"/> (which may already hold
    /// call-site receiver edits): the moved members are cut out of the source class and appended to the existing
    /// target class (same file or not), or - only when <paramref name = "createNewClassFile"/> is set and there is no
    /// existing target - written into a brand-new class file returned in NewFiles. Everything is a TextChange against
    /// the original text, so apply and preview share one definition of "what a move edits".
    /// Texts returns the original text of every document that has edits. MovedRegions lists one region per moved member
    /// written into an existing target (empty for a brand-new class file): the data MovePositionMap needs to map
    /// source positions into the trial text.
    /// </summary>
    // TODO: Q8: carried tuple return; consider a result record
    internal static async Task<(Dictionary<DocumentId, SourceText> Texts, DocumentChangeSet NewFiles, List<MovedMemberRegion> MovedRegions)> AddInstanceMoveStructuralEditsAsync(Dictionary<DocumentId, List<TextChange>> editsByDocument, Document sourceDocument, CompilationUnitSyntax root, TypeDeclarationSyntax classNode, List<MemberDeclarationSyntax> membersToMove, string targetClassName, Document? targetDocument, TypeDeclarationSyntax? targetClassNode, bool createNewClassFile, IEolResolver eolResolver, CancellationToken cancellationToken,
        // Deliberate deviation from the token-last rule: an existing test caller passes the token positionally, so the keep-mode parameters were appended after it instead of before.
        ISet<MemberDeclarationSyntax>? keptMembers = null, Func<MemberDeclarationSyntax, string>? forwarderText = null)
    {
        var sourceText = await sourceDocument.GetTextAsync(cancellationToken);
        var texts = new Dictionary<DocumentId, SourceText> { [sourceDocument.Id] = sourceText };
        var newFiles = new DocumentChangeSet();
        var movedRegions = new List<MovedMemberRegion>();
        var sourceEdits = MoveMemberTextEdits.BuildSourceEdits(sourceText, membersToMove, editsByDocument.TryGetValue(sourceDocument.Id, out var existingSourceEdits) ? existingSourceEdits : new List<TextChange>(), keptMembers ?? new HashSet<MemberDeclarationSyntax>(), forwarderText ?? (_ => string.Empty), out var insideMovedMemberEdits);
        editsByDocument[sourceDocument.Id] = sourceEdits;
        if (targetDocument is { FilePath: { } targetFilePath } && targetClassNode != null)
        {
            bool sameFile = targetDocument.Id == sourceDocument.Id;
            var targetText = sameFile ? sourceText : await targetDocument.GetTextAsync(cancellationToken);
            texts[targetDocument.Id] = targetText;
            var targetEol = eolResolver.ResolveEol(targetFilePath, targetText.ToString());
            var targetIndent = MoveMemberTextEdits.GetTargetMemberIndentation(targetText, targetClassNode);
            var blocks = membersToMove.Select(m => MoveMemberTextEdits.BuildMovedMemberText(sourceText, m, insideMovedMemberEdits.Where(e => m.FullSpan.Contains(e.Span)).ToList(), MoveMemberTextEdits.GetMemberIndentation(sourceText, m), targetIndent, targetEol)).ToList();
            var insertion = MoveMemberTextEdits.BuildInsertion(targetText, targetClassNode, MoveMemberTextEdits.JoinMovedMembers(membersToMove, blocks, targetEol), targetEol);
            if (sourceDocument.FilePath is { } sourceFilePath)
            {
                // One region per moved member, in insertion order, each carrying the same block text and in-member edits the
                // builders just used, so MovePositionMap sees exactly what the engine wrote.
                for (var i = 0; i < membersToMove.Count; i++)
                {
                    var member = membersToMove[i];
                    movedRegions.Add(new MovedMemberRegion(sourceFilePath, MoveMemberTextEdits.GetMovedSpan(member), targetFilePath, insertion.Span.Start, blocks[i], insideMovedMemberEdits.Where(e => member.FullSpan.Contains(e.Span)).ToList()));
                }
            }

            List<TextChange>? targetEdits = sameFile ? sourceEdits : null;
            if (targetEdits == null && !editsByDocument.TryGetValue(targetDocument.Id, out targetEdits))
            {
                targetEdits = new List<TextChange>();
                editsByDocument[targetDocument.Id] = targetEdits;
            }

            targetEdits.Add(insertion);

            // The moved code may need usings the target lacks (the source's namespace and usings do not travel with it).
            // An ordinary edit in the target's list, so MovePositionMap (built from these edits) shifts through it.
            var sourceModel = await sourceDocument.GetSemanticModelAsync(cancellationToken);
            var usingsEdit = sourceModel == null ? null : MoveMemberUsings.BuildMissingUsingsEdit(sourceModel, membersToMove, targetClassNode, targetText, targetEol);
            if (usingsEdit != null)
            {
                MoveMemberUsings.AddUsingsEdit(targetEdits, usingsEdit.Value, targetEol);
            }
        }
        else if (createNewClassFile)
        {
            var ns = classNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
            var newFilePath = Path.Combine(Path.GetDirectoryName(sourceDocument.FilePath)!, $"{targetClassName}.cs");
            RequireNewClassFileFree(sourceDocument.Project.Solution, newFilePath, targetClassName);
            newFiles[newFilePath] = MoveMemberTextEdits.BuildNewClassFileText(root.Usings.Select(u => u.ToString()).ToList(), ns?.Name.ToString(), ns is FileScopedNamespaceDeclarationSyntax, targetClassName, sourceText, membersToMove, insideMovedMemberEdits, eolResolver.ResolveEol(newFilePath, string.Empty));
        }

        return (texts, newFiles, movedRegions);
    }

    /// <summary>
    /// Text edits that retarget every reference, inside the moved members' bodies, to a source-class field named in
    /// <paramref name = "fieldMap"/> onto the mapped target field name. A reference is rewritten only when the semantic model
    /// binds it to that exact source field (so a same-named local or an unrelated symbol is never touched) and it is
    /// a bare name or a `this.`-qualified one (only the name token changes). Qualification by any other receiver is left
    /// alone: after the move it cannot bind to the target field either way, so the compile gate reports it.
    /// </summary>
    private static List<TextChange> CollectFieldMapRewriteEdits(SemanticModel semanticModel, INamedTypeSymbol sourceType, IReadOnlyList<MemberDeclarationSyntax> membersToMove, IReadOnlyDictionary<string, string> fieldMap, CancellationToken cancellationToken)
    {
        var edits = new List<TextChange>();
        foreach (var member in membersToMove)
        {
            foreach (var name in member.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (!IsFieldMapRewritableReference(name))
                {
                    continue;
                }

                if (semanticModel.GetSymbolInfo(name, cancellationToken).Symbol is IFieldSymbol field && SymbolEqualityComparer.Default.Equals(field.ContainingType.OriginalDefinition, sourceType) && fieldMap.TryGetValue(field.Name, out var targetName) && targetName != field.Name)
                {
                    edits.Add(new TextChange(name.Identifier.Span, targetName));
                }
            }
        }

        return edits;
    }

    /// <summary>
    /// True when an identifier that binds to a source field names it as the current instance's field: a bare name or
    /// `this.Name`. False for `other.Name`, `?.Name`, a property-pattern/named-argument label and an object-initializer
    /// member label, none of which are a use of the moving instance's field.
    /// </summary>
    private static bool IsFieldMapRewritableReference(IdentifierNameSyntax name) => name.Parent switch
    {
        MemberAccessExpressionSyntax memberAccess when memberAccess.Name == name => memberAccess.Expression is ThisExpressionSyntax,
        MemberBindingExpressionSyntax => false,
        NameColonSyntax => false,
        AssignmentExpressionSyntax assignment when assignment.Left == name && assignment.Parent.IsKind(SyntaxKind.ObjectInitializerExpression) => false,
        _ => true
    };

    private async Task<MoveMemberResult> MoveInstanceMembersAsync(Solution solution, FilePathWrapper filePath, string className, List<MemberDeclarationSyntax> membersToMove, string targetClassName, string[] memberNames, FilePathWrapper? targetFilePath, Document? existingTargetDoc, TypeDeclarationSyntax? existingTargetClassNode, Dictionary<string, string>? callSiteFixups, IReadOnlyDictionary<string, string>? fieldMap, MoveMemberOldMember oldMember, string? forwarderReceiver, CancellationToken cancellationToken,
        // Deliberate deviation from the token-last rule: an optional sink appended after the token so existing callers stay unchanged.
        Dictionary<string, (string From, string To)>? widenings = null)
    {
        var silentFallbacks = new Dictionary<(string FilePath, int Line), string>();
        // Remove mode: references outside the moved members decide which private members must be widened (instance members from the preview, static members of a mixed batch from the static collector).
        var outsideReferences = oldMember == MoveMemberOldMember.remove && widenings != null ? new Dictionary<ISymbol, HashSet<ProjectId>>(SymbolEqualityComparer.Default) : null;
        var rows = await PreviewInstanceMoveCallSitesAsync(filePath, className, memberNames, targetClassName, targetFilePath, cancellationToken, silentFallbacks, excludeStaticMembers: true, outsideReferences: outsideReferences);
        if (oldMember != MoveMemberOldMember.remove)
        {
            // Keep modes leave every caller untouched: no receiver rewrites and no pending ledger entries for caller sites.
            rows = rows.Take(0).ToList();
        }
        // Call-site matching below is by the moved declarations' names (memberNames may hold signatures like "Save(int)") and, for a name
        // a member that stays behind also carries (an overload), by binding: name plus line cannot tell `a.Save(1)` from `a.Save("x")` on
        // one line, so only a site that binds to a MOVED symbol is rewritten. A name with no staying namesake keeps the name-and-line match.
        var movedNames = membersToMove.SelectMany(MemberSelection.DeclaredNames).ToHashSet(StringComparer.Ordinal);
        var callSiteSourceDocument = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument).FirstInOrder()!;
        var callSiteSourceModel = await callSiteSourceDocument.GetSemanticModelAsync(cancellationToken);
        var movedSymbolSet = callSiteSourceModel == null ? new HashSet<ISymbol>(SymbolEqualityComparer.Default) : MovedSymbolsOf(membersToMove, callSiteSourceModel, cancellationToken);
        var overloadSharedNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var movedSymbol in movedSymbolSet)
        {
            if (movedSymbol.ContainingType != null && movedSymbol.ContainingType.GetMembers(movedSymbol.Name).Any(other => !movedSymbolSet.Contains(other.OriginalDefinition)))
            {
                overloadSharedNames.Add(movedSymbol.Name);
            }
        }

        bool BindsToMovedSymbol(SemanticModel? model, SyntaxNode site, string name)
        {
            if (!overloadSharedNames.Contains(name))
            {
                return true;
            }

            if (model == null)
            {
                return false;
            }

            var info = model.GetSymbolInfo(site, cancellationToken);
            if (info.Symbol != null)
            {
                return movedSymbolSet.Contains(((info.Symbol as IMethodSymbol)?.ReducedFrom ?? info.Symbol).OriginalDefinition);
            }

            return info.CandidateSymbols.Length > 0 && info.CandidateSymbols.All(c => movedSymbolSet.Contains(((c as IMethodSymbol)?.ReducedFrom ?? c).OriginalDefinition));
        }

        var fixups = CallSiteFixupMap.Parse(callSiteFixups, _workspaceManager.GetSolutionRoot());
        // Caller-supplied fixups actually applied, keyed by CallerFixupSiteKey(file, original line).
        // Auto-resolved (Valid) rows are deliberately absent: only a caller's own value can be blamed
        // for errors on the line it rewrote.
        var callerFixupSources = new Dictionary<string, (string Key, string Value)>(StringComparer.OrdinalIgnoreCase);
        var appliedFixups = new List<AppliedCallSiteFixup>();
        var resolvedReceivers = new Dictionary<(string FilePath, int Line), string>();
        foreach (var row in rows)
        {
            if (row.Status == CallSiteStatus.Valid)
            {
                if (row.Receiver != null)
                {
                    resolvedReceivers[(row.FilePath, row.Line)] = row.Receiver;
                }

                continue;
            }

            // Only apply a fixup if this line doesn't already have a receiver (from a Valid row).
            // This prevents wildcard fixups from overwriting valid receivers on lines with multiple moved-member calls.
            if (!resolvedReceivers.ContainsKey((row.FilePath, row.Line)) && fixups.Match(row.FilePath, row.Line) is { } fixup)
            {
                resolvedReceivers[(row.FilePath, row.Line)] = fixup.Value;
                callerFixupSources[CallerFixupSiteKey(row.FilePath, row.Line)] = fixup;
            }
        }

        // Refuse BEFORE building or validating any change set - a bad "new" would otherwise surface
        // only as one undifferentiated CS7036 per fixed-up site from the compile gate.
        await EnsureNewFixupsAreConstructibleAsync(callerFixupSources.Values, existingTargetDoc, existingTargetClassNode, cancellationToken);
        // Remove mode only: a bare same-class call to a moved member (`M(x)` in a remaining member of the source class) cannot
        // resolve once M leaves. Exactly one non-static instance field/property of the target type in the source class is
        // rewritten to `this.<field>.M(x)` (reported in RewrittenCallSites); several are refused as unresolved with the candidates
        // named; none, or a static enclosing member, leaves the row as it was. Rows are selected by call shape (a bare identifier invocation), not by status.
        var sameClassRewriteRecords = new List<RewrittenCallSite>();
        var sameClassRewriteEdits = new List<(DocumentId DocumentId, TextChange Change)>();
        var sameClassRewriteKeys = new HashSet<(FilePathWrapper FilePath, int Line)>();
        var sameClassAmbiguousReasons = new Dictionary<(FilePathWrapper FilePath, int Line), string>();
        if (oldMember == MoveMemberOldMember.remove && rows.Count > 0)
        {
            var sameClassDocument = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument).FirstInOrder()!;
            var sameClassRoot = (CompilationUnitSyntax)(await sameClassDocument.GetSyntaxRootAsync(cancellationToken))!;
            var sameClassText = await sameClassDocument.GetTextAsync(cancellationToken);
            var sameClassModel = await sameClassDocument.GetSemanticModelAsync(cancellationToken);
            var sameClassNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(FindClassOrRecords(sameClassRoot, className), "Class", className) ?? throw MemberRefactoringNotFound.Class(className, sameClassRoot, filePath.ToString());
            // Match the receiver's type SYMBOL against the existing target class (a same-named type in another namespace is not the target).
            // A not-yet-existing target class cannot be held by any field, so there are no candidates then.
            var receiverTargetType = existingTargetDoc is null || existingTargetClassNode is null
                ? null
                : (await existingTargetDoc.GetSemanticModelAsync(cancellationToken))?.GetDeclaredSymbol(existingTargetClassNode, cancellationToken) as INamedTypeSymbol;
            var receiverCandidates = receiverTargetType is not null && sameClassModel?.GetDeclaredSymbol(sameClassNode, cancellationToken) is { } sameClassSymbol
                ? sameClassSymbol.GetMembers().Where(m => !m.IsStatic && !m.IsImplicitlyDeclared && (m is IFieldSymbol || m is IPropertySymbol) && SymbolEqualityComparer.Default.Equals((m is IFieldSymbol f ? f.Type : ((IPropertySymbol)m).Type).OriginalDefinition, receiverTargetType.OriginalDefinition)).Select(m => m.Name).ToList()
                : new List<string>();
            foreach (var row in rows.Where(r => (r.Status == CallSiteStatus.NoCandidateIntroducible || r.Status == CallSiteStatus.Valid || r.Status == CallSiteStatus.Ambiguous) && solution.GetDocumentIdsWithFilePath(r.FilePath).Contains(sameClassDocument.Id)))
            {
                var invocation = sameClassRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().FirstInOrderOrDefault(inv => inv.Expression is IdentifierNameSyntax callName && movedNames.Contains(callName.Identifier.Text) && callName.GetLocation().GetLineSpan().StartLinePosition.Line + 1 == row.Line && BindsToMovedSymbol(sameClassModel, inv, callName.Identifier.Text));
                if (invocation == null
                    || invocation.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault(IsClassOrRecord) != sameClassNode
                    // Deliberately syntactic: this asks about the ENCLOSING member of the call site (is `this` available there?), not a moved member.
                    || invocation.Ancestors().OfType<MemberDeclarationSyntax>().FirstInOrderOrDefault()?.Modifiers.Any(SyntaxKind.StaticKeyword) == true
                    || membersToMove.Any(m => m.Span.Contains(invocation.Span)))
                {
                    continue;
                }

                var invocationText = sameClassText.ToString(invocation.Span);
                if (receiverCandidates is [var onlyReceiver])
                {
                    var rewrittenText = $"this.{onlyReceiver}.{invocationText}";
                    sameClassRewriteEdits.Add((sameClassDocument.Id, new TextChange(invocation.Span, rewrittenText)));
                    sameClassRewriteRecords.Add(new RewrittenCallSite(sameClassDocument.FilePath!, row.Line, invocationText, rewrittenText));
                    sameClassRewriteKeys.Add((row.FilePath, row.Line));
                }
                else if (receiverCandidates.Count > 1)
                {
                    sameClassAmbiguousReasons[(row.FilePath, row.Line)] = $"Bare same-class call; multiple candidate receivers: {string.Join(", ", receiverCandidates)}; specify callSiteFixups.";
                }
            }
        }

        var unresolvedRows = rows.Where(r => sameClassAmbiguousReasons.ContainsKey((r.FilePath, r.Line)) || (r.Status != CallSiteStatus.Valid && !resolvedReceivers.ContainsKey((r.FilePath, r.Line)) && !sameClassRewriteKeys.Contains((r.FilePath, r.Line)))).Select(r => sameClassAmbiguousReasons.TryGetValue((r.FilePath, r.Line), out var ambiguousReason) ? r with { BlockReason = ambiguousReason } : r).ToList();
        // A call that bound to a moved overload and would now silently bind to one that stays compiles, so the compile gate cannot
        // catch it and skipping it (below) would leave it running a different method. Refuse the whole move instead, before any write.
        var strandedFallbacks = unresolvedRows.Where(r => silentFallbacks.ContainsKey((r.FilePath, r.Line))).ToList();
        if (strandedFallbacks.Count > 0)
        {
            var strandedSites = string.Join("; ", strandedFallbacks.Select(r => $"{r.FilePath}:{r.Line} [{r.CallExpression}] would bind to '{silentFallbacks[(r.FilePath, r.Line)]}'"));
            // The caller's own entries stay in the repeated value; each stranded site gets a placeholder receiver.
            var fixupRetry = new Dictionary<string, string>(callSiteFixups ?? new Dictionary<string, string>());
            foreach (var site in strandedFallbacks)
            {
                fixupRetry[$"{site.FilePath}:{site.Line}"] = "<receiver expression>";
            }

            throw new InvalidArgumentException($"Cannot move [{string.Join(", ", memberNames)}] out of '{className}' to '{targetClassName}': {strandedFallbacks.Count} call(s) bind to the moved method today but would silently bind to a method that stays behind, and no single '{targetClassName}' receiver could be chosen to rewrite them: {strandedSites}. Nothing was written. Options: a callSiteFixups entry for each site (key \"FilePath:Line\", value a receiver expression of type '{targetClassName}'), or the other overload(s) of that method in memberNames so they move together. Alternative that leaves every caller untouched and compiling: oldMember keepAsDeprecatedWrapper keeps each moved method in '{className}' as an [Obsolete] forwarder to '{targetClassName}' (plain non-virtual methods of a non-partial class only); it needs forwarderReceiver, an expression valid inside '{className}', unless '{className}' has exactly one field or property of type '{targetClassName}'.")
            {
                Facts =
                [
                    SetInput("callSiteFixups", JsonInput(fixupRetry)),
                    new RetryInputsHint(new Dictionary<string, string> { ["oldMember"] = nameof(MoveMemberOldMember.keepAsDeprecatedWrapper) }, ["unresolvedSites"]),
                ],
            };
        }

        var skippedCallSites = new List<SkippedCallSite>();
        List<CallSiteLedgerEntry>? pendingLedgerEntries = null;
        string? pendingLedgerOperationName = null;
        if (unresolvedRows.Count > 0)
        {
            // Deliberately NOT opened here via TryOpen: this method only returns a proposed change
            // set, it does not write anything. The caller (MoveMember MCP tool) applies Changes via
            // ValidateAndApplyAsync first, and only opens the ledger once that atomic write has
            // actually succeeded -> opening it here would make IsBlocked refuse the move's own
            // source/target file write in the same apply, since neither necessarily has an
            // unresolved ledger entry for itself (see Decision 5 plan notes).
            pendingLedgerEntries = unresolvedRows.Select(r => new CallSiteLedgerEntry { EntryId = Guid.NewGuid().ToString("n")[..8], FilePath = r.FilePath, Line = r.Line, BrokenExpression = r.CallExpression, OldStaticType = className, Status = r.Status, BlockReason = r.BlockReason, CandidatesInScope = r.Candidates, }).ToList();
            pendingLedgerOperationName = $"MoveMember [{string.Join(", ", memberNames)}] '{className}' -> '{targetClassName}'";
            skippedCallSites = pendingLedgerEntries.Select(e => new SkippedCallSite(e.FilePath, e.Line, $"{e.Status}: {e.BlockReason} (ledger entry {e.EntryId})")).ToList();
        }

        var document = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument).FirstInOrder()!;
        var root = (CompilationUnitSyntax)(await document.GetSyntaxRootAsync(cancellationToken))!;
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(FindClassOrRecords(root, className), "Class", className) ?? throw MemberRefactoringNotFound.Class(className, root, filePath.ToString());

        // Receiver rewrites (`oldReceiver.Member` -> `resolvedReceiver.Member`) are minimal edits: only the receiver
        // expression's own span is replaced, against each document's ORIGINAL text, so the rest of every caller file
        // (and the source/target files) stays byte-identical.
        var editsByDocument = new Dictionary<DocumentId, List<TextChange>>();
        // Static members of a mixed batch: their receiver is just the destination class name, so every site (qualified, bare, nameof, attribute) takes
        // the static route's rewrite, added first so later receiver edits that overlap it are skipped. Remove mode only; keep modes leave callers untouched.
        var staticMembersOfBatch = membersToMove.Where(m => MoveMemberStaticness.IsStatic(m, callSiteSourceModel, cancellationToken)).ToList();
        if (staticMembersOfBatch.Count > 0 && oldMember == MoveMemberOldMember.remove && callSiteSourceModel != null)
        {
            var staticSymbols = MoveMemberStaticness.DeclaredSymbols(staticMembersOfBatch, callSiteSourceModel, cancellationToken);
            var existingTargetType = existingTargetDoc is null || existingTargetClassNode is null
                ? null
                : (await existingTargetDoc.GetSemanticModelAsync(cancellationToken))?.GetDeclaredSymbol(existingTargetClassNode, cancellationToken) as INamedTypeSymbol;
            var declaredNamespace = string.Join(".", classNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString()));
            var staticTargetNamespace = existingTargetType != null
                ? (existingTargetType.ContainingNamespace.IsGlobalNamespace ? null : existingTargetType.ContainingNamespace.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat))
                : (declaredNamespace.Length == 0 ? null : declaredNamespace);
            var staticTargetQualifiedName = existingTargetType?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) ?? (staticTargetNamespace == null ? targetClassName : $"{staticTargetNamespace}.{targetClassName}");
            foreach (var (staticDocumentId, staticEdits) in await CollectStaticMoveSiteEditsAsync(solution, document.Id, membersToMove, staticSymbols, targetClassName, staticTargetNamespace, staticTargetQualifiedName, existingTargetDoc?.Id, _workspaceManager, cancellationToken, outsideReferences))
            {
                editsByDocument[staticDocumentId] = staticEdits;
            }
        }

        foreach (var (rewriteDocumentId, rewriteChange) in sameClassRewriteEdits)
        {
            if (!editsByDocument.TryGetValue(rewriteDocumentId, out var rewriteDocEdits))
            {
                rewriteDocEdits = new List<TextChange>();
                editsByDocument[rewriteDocumentId] = rewriteDocEdits;
            }

            rewriteDocEdits.Add(rewriteChange);
        }

        var fixupSites = new List<(DocumentId DocumentId, string DocumentPath, string ReportPath, int Position, string SiteKey)>();
        foreach (var group in resolvedReceivers.GroupBy(kv => kv.Key.FilePath, StringComparer.OrdinalIgnoreCase))
        {
            var docFilePath = group.Key;
            var doc = solution.GetDocumentIdsWithFilePath(docFilePath).Select(solution.GetDocument).FirstInOrderOrDefault();
            if (doc?.FilePath == null)
            {
                continue;
            }

            var docRoot = await doc.GetSyntaxRootAsync(cancellationToken);
            if (docRoot == null)
            {
                continue;
            }

            var linesToFix = group.ToDictionary(kv => kv.Key.Line, kv => kv.Value);
            // A preview row's line is the line of the referenced member NAME (the reference identifier), so sites are matched by
            // the name's line, not the member access's start line: for a wrapped call (`a` on one line, `.Count(x)` on the next)
            // those differ and the receiver would never be rewritten.
            var docSemanticModel = overloadSharedNames.Count > 0 ? await doc.GetSemanticModelAsync(cancellationToken) : null;
            var memberAccesses = docRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Where(ma => movedNames.Contains(ma.Name.Identifier.Text) && linesToFix.ContainsKey(ma.Name.GetLocation().GetLineSpan().StartLinePosition.Line + 1) && BindsToMovedSymbol(docSemanticModel, ma.Parent is InvocationExpressionSyntax callInvocation && callInvocation.Expression == ma ? callInvocation : ma, ma.Name.Identifier.Text)).ToList();
            foreach (var memberAccess in memberAccesses)
            {
                var line = memberAccess.Name.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                var receiverExpr = linesToFix[line];
                var newReceiver = receiverExpr == CallSiteFixupMap.NewKeyword ? $"new {targetClassName}()" : receiverExpr;
                var receiverSpan = memberAccess.Expression.Span;
                if (!editsByDocument.TryGetValue(doc.Id, out var docEdits))
                {
                    docEdits = new List<TextChange>();
                    editsByDocument[doc.Id] = docEdits;
                }

                if (docEdits.Any(e => e.Span.OverlapsWith(receiverSpan)))
                {
                    continue;
                }

                docEdits.Add(new TextChange(receiverSpan, newReceiver));
                var siteKey = CallerFixupSiteKey(docFilePath, line);
                if (callerFixupSources.ContainsKey(siteKey))
                {
                    fixupSites.Add((doc.Id, doc.FilePath, docFilePath, receiverSpan.Start, siteKey));
                }
            }
        }

        // Doc-comment crefs that name a moved member go stale once it leaves this class, so they are retargeted here.
        // The collector skips bare crefs inside the moved members (they move together and still resolve at the destination).
        // Receiver rewrites above win: a collector edit that equals or overlaps one is dropped.
        // A null semantic model yields no moved symbols, so retargeting is skipped (the collector gets an empty list).
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        var movedSymbols = new List<ISymbol>();
        foreach (var member in membersToMove)
        {
            if (member is BaseFieldDeclarationSyntax field)
            {
                foreach (var variable in field.Declaration.Variables)
                {
                    if (semanticModel?.GetDeclaredSymbol(variable, cancellationToken) is { } fieldSymbol)
                    {
                        movedSymbols.Add(fieldSymbol);
                    }
                }
            }
            else if (semanticModel?.GetDeclaredSymbol(member, cancellationToken) is { } memberSymbol)
            {
                movedSymbols.Add(memberSymbol);
            }
        }

        var crefEdits = await InstanceMoveCrefEdits.CollectRetargetEditsAsync(solution, document.Id, membersToMove, movedSymbols, targetClassName, cancellationToken);
        var notes = new List<string>();
        var retargeted = 0;
        // Keep modes leave callers untouched, so caller cref retargeting is skipped: the forwarder keeps the old name valid.
        foreach (var (crefDocId, crefDocEdits) in crefEdits.EditsByDocument.Where(_ => oldMember == MoveMemberOldMember.remove))
        {
            if (!editsByDocument.TryGetValue(crefDocId, out var docEdits))
            {
                docEdits = new List<TextChange>();
                editsByDocument[crefDocId] = docEdits;
            }

            foreach (var crefEdit in crefDocEdits)
            {
                if (docEdits.Any(e => e.Span == crefEdit.Span || e.Span.OverlapsWith(crefEdit.Span)))
                {
                    continue;
                }

                docEdits.Add(crefEdit);
                retargeted++;
            }
        }

        if (retargeted > 0)
        {
            notes.Add($"Retargeted {retargeted} doc-comment cref(s) from '{className}' to '{targetClassName}'.");
        }

        if (crefEdits.SkippedCandidates > 0)
        {
            notes.Add($"{crefEdits.SkippedCandidates} ambiguous (candidate) cref(s) were not retargeted.");
        }

        // Doc-comment crefs that use a bare name for a member of the source class would stop resolving once the member
        // moves, so the moved members' own docs are qualified with the source class name. The collector returns edits
        // only for the moved members' docs; the same skip rule as the retarget loop applies (receiver and retarget edits win).
        // A null semantic model or symbol skips qualification: there is no declared source type to qualify against.
        var qualified = 0;
        var sourceType = semanticModel?.GetDeclaredSymbol(classNode, cancellationToken);
        if (sourceType is not null)
        {
            var qualifyResult = await InstanceMoveCrefQualifyEdits.CollectMovedDocQualifyEditsAsync(document, sourceType, movedSymbols, membersToMove, cancellationToken);
            foreach (var qualifyEdit in qualifyResult.Edits)
            {
                if (!editsByDocument.TryGetValue(document.Id, out var docEdits))
                {
                    docEdits = new List<TextChange>();
                    editsByDocument[document.Id] = docEdits;
                }

                if (docEdits.Any(e => e.Span == qualifyEdit.Span || e.Span.OverlapsWith(qualifyEdit.Span)))
                {
                    continue;
                }

                docEdits.Add(qualifyEdit);
                qualified++;
            }

            if (qualified > 0)
            {
                notes.Add($"Qualified {qualified} doc-comment cref(s) in the moved member(s) with the source class name so they still resolve at '{targetClassName}'.");
            }

            if (qualifyResult.DroppedByRebind > 0)
            {
                notes.Add($"{qualifyResult.DroppedByRebind} cref qualification(s) in the source file were dropped because the qualified form did not rebind to the same member.");
            }
        }

        // fieldMap (validated in MoveMemberAsync): the moved bodies still say `_a` / `this._a` for a private source field
        // that stays behind, so every such reference is retargeted to the mapped target field. These edits sit inside the
        // moved members, so BuildSourceEdits routes them into the moved text (like the doc-comment qualification above):
        // the source file's own edit list only gains the member removal, the target gets the rewritten text.
        if (fieldMap is { Count: > 0 } && semanticModel is not null && sourceType is not null)
        {
            if (!editsByDocument.TryGetValue(document.Id, out var fieldMapDocEdits))
            {
                fieldMapDocEdits = new List<TextChange>();
                editsByDocument[document.Id] = fieldMapDocEdits;
            }

            var fieldRewrites = 0;
            foreach (var fieldEdit in CollectFieldMapRewriteEdits(semanticModel, sourceType, membersToMove, fieldMap, cancellationToken))
            {
                if (fieldMapDocEdits.Any(e => e.Span.OverlapsWith(fieldEdit.Span)))
                {
                    continue;
                }

                fieldMapDocEdits.Add(fieldEdit);
                fieldRewrites++;
            }

            if (fieldRewrites > 0)
            {
                notes.Add($"Rewrote {fieldRewrites} reference(s) in the moved member(s) from source field(s) to the mapped field(s) of '{targetClassName}' per fieldMap.");
            }
        }

        if (outsideReferences is { Count: > 0 })
        {
            // Widen a private (or protected) moved member that code outside the moved members still uses; the edit sits inside the moved text, so BuildSourceEdits routes it there.
            if (!editsByDocument.TryGetValue(document.Id, out var wideningDocEdits))
            {
                wideningDocEdits = new List<TextChange>();
                editsByDocument[document.Id] = wideningDocEdits;
            }

            await MoveMemberAccessibility.ApplyAsync(solution, existingTargetDoc?.Project ?? document.Project, membersToMove, outsideReferences, wideningDocEdits, widenings!, cancellationToken);
        }

        if (existingTargetDoc is not null && !string.Equals(existingTargetDoc.FilePath, document.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            notes.Add("The target class is in a different file; doc-comment crefs were not re-verified against its namespace and using directives.");
        }

        if (InstanceMoveCrefQualifyEdits.HasBareCrefInMovedDocs(membersToMove))
        {
            notes.Add("Bare doc-comment crefs in the moved member(s) could not be verified against inherited members of the source class; check any that name one.");
        }

        // Keep modes: each moved method is replaced over its Span by a forwarder to <receiver>.M(...). Instance members forward
        // through the receiver: forwarderReceiver when given; else, for a NEW target class, a fresh `new global::<Ns>.<Target>()`;
        // else the single non-static field/property of the source class whose type is the target. Static members forward to the
        // type-qualified target (staticReceiver), since an instance receiver cannot call a static method. When every moved member
        // is static, no receiver is needed, so no source field is looked up.
        var keptMembers = new HashSet<MemberDeclarationSyntax>();
        Func<MemberDeclarationSyntax, string>? forwarderText = null;
        if (oldMember != MoveMemberOldMember.remove)
        {
            var targetType = existingTargetDoc is null || existingTargetClassNode is null
                ? null
                : (await existingTargetDoc.GetSemanticModelAsync(cancellationToken))?.GetDeclaredSymbol(existingTargetClassNode, cancellationToken) as INamedTypeSymbol;
            // The namespace is the one AddInstanceMoveStructuralEditsAsync writes the new class file into.
            var newClassNamespace = classNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault()?.Name.ToString();
            var staticReceiver = existingTargetDoc is null || existingTargetClassNode is null
                ? (newClassNamespace == null ? $"global::{targetClassName}" : $"global::{newClassNamespace}.{targetClassName}")
                : targetType?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ?? targetClassName;
            string receiver;
            if (forwarderReceiver != null)
            {
                receiver = SyntaxFacts.IsValidIdentifier(forwarderReceiver) ? $"this.{forwarderReceiver}" : forwarderReceiver;
            }
            else if (existingTargetDoc is null || existingTargetClassNode is null)
            {
                // New target class: no source field can hold it. The moved members are methods that use no source instance
                // state (RequireKeepModeEligible, RequireNoUnmovedDependencies), so a fresh instance is equivalent.
                receiver = newClassNamespace == null ? $"new global::{targetClassName}()" : $"new global::{newClassNamespace}.{targetClassName}()";
            }
            else if (membersToMove.Where(m => !MovesWithoutForwarder(m)).All(m => MoveMemberStaticness.IsStatic(m, callSiteSourceModel, cancellationToken)))
            {
                // Every forwarded member is static: the instance receiver is never used, so no source field is needed.
                receiver = staticReceiver;
            }
            else
            {
                var candidates = sourceType is null || targetType is null
                    ? new List<string>()
                    : sourceType.GetMembers()
                        .Where(s => !s.IsStatic && !s.IsImplicitlyDeclared && (s is IFieldSymbol { Type: var ft } ? ft : s is IPropertySymbol { Type: var pt } ? pt : null) is { } memberType && SymbolEqualityComparer.Default.Equals(memberType, targetType))
                        .Select(s => s.Name).ToList();
                if (candidates is not [var onlyCandidate])
                {
                    var listed = candidates.Count == 0 ? "none" : string.Join(", ", candidates);
                    throw new InvalidArgumentException($"oldMember '{oldMember}' needs a forwarder receiver in '{className}': found {candidates.Count} field or property of type '{targetClassName}' ({listed}). Pass forwarderReceiver with the receiver expression to use inside '{className}'.")
                    {
                        Facts = candidates.Count == 0
                            ? [SetInput("forwarderReceiver", "<receiver expression>")]
                            : [.. candidates.Select(c => SetInput("forwarderReceiver", c))],
                    };
                }

                receiver = $"this.{onlyCandidate}";
            }

            var deprecated = oldMember == MoveMemberOldMember.keepAsDeprecatedWrapper;
            var eol = await _workspaceManager.ResolveEolAsync(document, cancellationToken);
            keptMembers = membersToMove.Where(m => !MovesWithoutForwarder(m)).ToHashSet();
            // A static member cannot be called through an instance receiver, so it forwards to the type-qualified target.
            forwarderText = m => MoveMemberTextEdits.BuildForwarder((MethodDeclarationSyntax)m, MoveMemberStaticness.IsStatic(m, callSiteSourceModel, cancellationToken) ? staticReceiver : receiver, deprecated, targetClassName, eol);
        }

        var (texts, newFiles, _) = await AddInstanceMoveStructuralEditsAsync(editsByDocument, document, root, classNode, membersToMove, targetClassName, existingTargetDoc, existingTargetClassNode, true, _workspaceManager, cancellationToken, keptMembers, forwarderText);
        // AppliedEdits covers every existing file the move touches (source, target and caller documents); the brand-new
        // class file in newFiles has no original text, so it is added to the result below but gets no edit entry.
        var (result, appliedEdits) = await MoveMemberTextEdits.MaterializeDocumentEditsWithAppliedEditsAsync(solution, editsByDocument, texts, cancellationToken);
        foreach (var (newFilePath, newFileText) in newFiles)
        {
            result[newFilePath] = newFileText;
        }

        // AppliedCallSiteFixup.Line is the 1-based line in the FINAL text (what the compile gate reports against), so each
        // fixed-up site's original position is mapped through that document's edits. A site inside a moved member lands in
        // the target document instead, so it is not reported here.
        foreach (var site in fixupSites)
        {
            if (site.DocumentId == document.Id && membersToMove.Any(m => m.FullSpan.Contains(site.Position)))
            {
                continue;
            }

            var finalText = SourceText.From(result[site.DocumentPath]);
            var finalPosition = MoveMemberTextEdits.MapPositionThroughEdits(editsByDocument[site.DocumentId], site.Position);
            var finalLine = finalText.Lines.GetLinePosition(finalPosition).Line + 1;
            var source = callerFixupSources[site.SiteKey];
            appliedFixups.Add(new AppliedCallSiteFixup(site.ReportPath, finalLine, source.Key, source.Value));
        }

        return new MoveMemberResult(result, skippedCallSites, pendingLedgerEntries, pendingLedgerOperationName, appliedFixups, AppliedEdits: appliedEdits, Notes: notes.Count > 0 ? notes : null, RewrittenCallSites: sameClassRewriteRecords);
    }

    /// <summary>
    /// A new file starts with all of the source file's usings; this removes those the compiler reports unnecessary (CS8019) in the planned
    /// solution, in every project that compiles the file. Kept as they are when the new file has errors or preprocessor directives, or
    /// when an unresolved call site points into it (its line numbers must not move). Rewrites <paramref name="planned"/>'s new file text in place.
    /// </summary>
    private static async Task PruneUnusedUsingsInNewFilesAsync(Solution solution, FilePathWrapper sourceFilePath, MoveMemberResult planned, CancellationToken cancellationToken)
    {
        var newFiles = planned.Changes.Keys.Where(k => solution.GetDocumentIdsWithFilePath(k.ToString()).IsEmpty)
            .Where(k => !planned.SkippedCallSites.Any(s => PathComparison.Comparer.Equals(s.FilePath.ToString(), k.ToString()))
                && planned.PendingLedgerEntries?.Any(e => PathComparison.Comparer.Equals(e.FilePath.ToString(), k.ToString())) != true)
            .ToList();
        if (newFiles.Count == 0)
        {
            return;
        }

        var sourceProjects = solution.GetDocumentIdsWithFilePath(sourceFilePath.ToString()).Select(id => id.ProjectId).Distinct().ToList();
        var candidate = solution;
        var added = newFiles.ToDictionary(k => k, _ => new List<DocumentId>());
        foreach (var (path, text) in planned.Changes)
        {
            var existing = solution.GetDocumentIdsWithFilePath(path.ToString());
            foreach (var id in existing)
            {
                candidate = candidate.WithDocumentText(id, SourceText.From(text));
            }

            if (added.TryGetValue(path, out var ids))
            {
                foreach (var projectId in sourceProjects)
                {
                    var id = DocumentId.CreateNewId(projectId);
                    candidate = candidate.AddDocument(id, Path.GetFileName(path.ToString()), SourceText.From(text), filePath: path.ToString());
                    ids.Add(id);
                }
            }
        }

        foreach (var path in newFiles)
        {
            var text = planned.Changes[path];
            // A using needed only by a cref is reported as used when doc comments are bound.
            var probe = candidate;
            if (text.Contains("cref=", StringComparison.Ordinal))
            {
                foreach (var projectId in sourceProjects)
                {
                    if (probe.GetProject(projectId)?.ParseOptions is { } options)
                    {
                        probe = probe.WithProjectParseOptions(projectId, options.WithDocumentationMode(DocumentationMode.Diagnose));
                    }
                }
            }

            HashSet<TextSpan>? unused = null;
            CompilationUnitSyntax? fileRoot = null;
            foreach (var id in added[path])
            {
                var document = probe.GetDocument(id)!;
                var model = await document.GetSemanticModelAsync(cancellationToken);
                fileRoot = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
                if (model == null || fileRoot == null || fileRoot.ContainsDirectives)
                {
                    unused = null;
                    break;
                }

                var diagnostics = model.GetDiagnostics(cancellationToken: cancellationToken);
                if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
                {
                    unused = null;
                    break;
                }

                var reported = diagnostics.Where(d => d.Id == "CS8019").Select(d => d.Location.SourceSpan).ToHashSet();
                if (unused == null)
                {
                    unused = reported;
                }
                else
                {
                    unused.IntersectWith(reported);
                }
            }

            if (unused is not { Count: > 0 } || fileRoot == null)
            {
                continue;
            }

            var sourceText = SourceText.From(text);
            var removed = fileRoot.Usings.Where(u => unused.Any(span => u.Span.Contains(span) || span.Contains(u.Span))).ToList();
            var edits = removed.Select(u => new TextChange(sourceText.Lines.GetLineFromPosition(u.SpanStart).SpanIncludingLineBreak, string.Empty)).ToList();
            // With no using left, the blank line that separated the block from the code goes too.
            if (removed.Count == fileRoot.Usings.Count && removed.Count > 0)
            {
                var next = sourceText.Lines.GetLineFromPosition(removed[^1].SpanStart).LineNumber + 1;
                if (next < sourceText.Lines.Count && string.IsNullOrWhiteSpace(sourceText.Lines[next].ToString()))
                {
                    edits.Add(new TextChange(sourceText.Lines[next].SpanIncludingLineBreak, string.Empty));
                }
            }

            planned.Changes[path] = sourceText.WithChanges(edits.OrderBy(e => e.Span.Start)).ToString();
        }
    }

    /// <summary>
    /// The final gate of every MoveMember route: applies the planned changes to a trial solution, captures every call of the moved
    /// members' names there and in the original, and refuses the whole move (before anything is written) when a call would bind to a
    /// different method than the move accounts for, or when the check itself cannot run. Skipped only when the trial has compile errors
    /// of its own: the write's compile gate reports those with their real cause, and unbound calls would only add noise.
    /// </summary>
    private static async Task<MoveMemberResult> RequireMoveKeepsCallBindingsAsync(Solution solution, MoveMemberResult planned, SemanticModel? semanticModel, List<MemberDeclarationSyntax> membersToMove, string className, string targetClassName, string[] memberNames, MoveMemberOldMember oldMember, CancellationToken cancellationToken, string? targetTypeId = null)
    {
        var operation = $"move [{string.Join(", ", memberNames)}] from '{className}' to '{targetClassName}'";
        if (membersToMove.Count == 0 || planned.Changes.Count == 0)
        {
            return planned;
        }

        CallBindingCheckResult check;
        if (semanticModel == null)
        {
            check = CallBindingCheckResult.Failed("the source file has no semantic model");
        }
        else
        {
            try
            {
                var movedSymbols = MovedSymbolsOf(membersToMove, semanticModel, cancellationToken).ToList();
                var trial = await ValidationEngine.ValidateChangesWithCandidateAsync(solution, planned.Changes, null, cancellationToken);
                if (trial.Report.IsError)
                {
                    return planned;
                }

                check = await MoveMemberCallBindingCheck.CheckAsync(solution, trial.Candidate, movedSymbols, targetClassName, planned.Changes.Keys.Select(k => k.ToString()).ToList(), oldMember != MoveMemberOldMember.remove, cancellationToken, targetTypeId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Fails closed. Only the exception type is echoed: its text can carry file paths.
                check = CallBindingCheckResult.Failed($"the trial solution could not be built ({ex.GetType().Name})");
            }
        }

        if (check.IsRefusal)
        {
            throw CallBindingCheck.RefusalException(check, operation, solutionRoot: Path.GetDirectoryName(solution.FilePath));
        }

        return planned;
    }

    /// <summary>
    /// A pull-up to the base type rewrites no call site, so a call that bound to a pulled-up METHOD must still bind to it. It does not
    /// when the class keeps a same-named overload: a method declared on the more derived type wins overload resolution whenever it is
    /// applicable, so `d.Save(1)` would silently run the overload that stays. Binds every reference in the move's trial text (the
    /// same trial the instance preview uses) and refuses the whole move, before anything is written, when one would. Skipped only when no
    /// same-named method stays behind (nothing to fall back to). When one does stay and the trial cannot run, the move is refused too:
    /// the bindings could not be checked, and that is exactly when a silent fallback is possible.
    /// </summary>
    private async Task RequireBaseTypePullUpKeepsCallBindingsAsync(FilePathWrapper filePath, string className, string[] memberNames, string baseTypeName, INamedTypeSymbol classSymbol, SemanticModel semanticModel, List<MemberDeclarationSyntax> membersToMove, CancellationToken cancellationToken)
    {
        if (_validationEngine == null)
        {
            return;
        }

        var movedSymbols = MovedSymbolsOf(membersToMove, semanticModel, cancellationToken);
        var hasStayingNamesake = movedSymbols.OfType<IMethodSymbol>().Any(moved => classSymbol.GetMembers(moved.Name).Any(other => other is IMethodSymbol && !movedSymbols.Contains(other.OriginalDefinition)));
        if (!hasStayingNamesake)
        {
            return;
        }

        var silentFallbacks = new Dictionary<(string FilePath, int Line), string>();
        List<PreviewCallSite> rows;
        try
        {
            rows = await PreviewInstanceMoveCallSitesAsync(filePath, className, memberNames, baseTypeName, null, cancellationToken, silentFallbacks);
        }
        catch (SentinelException ex)
        {
            // Fails closed: a same-named method stays, so an unchecked pull-up could silently rebind a call. Only the error code is
            // echoed (the exception text can carry file paths); the usual cause is a base type name that is not unique in the solution.
            throw new InvalidArgumentException($"Cannot pull [{string.Join(", ", memberNames)}] up from '{className}' to '{baseTypeName}': a same-named method stays in '{className}' and the call bindings after the pull-up could not be checked (trial setup failed: {ex.ErrorCode}; a base type name that is not unique in the solution is the usual cause). Nothing was written. With every same-named overload of that method in memberNames, they all move together and no overload stays to capture a call.")
            {
                Facts = AllOverloadsRetry(classSymbol, membersToMove),
            };
        }

        if (silentFallbacks.Count == 0)
        {
            return;
        }

        var sites = string.Join("; ", silentFallbacks.Select(kv => $"{kv.Key.FilePath}:{kv.Key.Line} [{string.Join(" / ", rows.Where(r => string.Equals(r.FilePath, kv.Key.FilePath, StringComparison.OrdinalIgnoreCase) && r.Line == kv.Key.Line).Select(r => r.CallExpression).Distinct())}] would bind to '{kv.Value}'"));
        throw new InvalidArgumentException($"Cannot pull [{string.Join(", ", memberNames)}] up from '{className}' to '{baseTypeName}': {silentFallbacks.Count} call(s) bind to the pulled-up method today but would silently bind to a method that stays in '{className}' (a method declared on the more derived type wins overload resolution): {sites}. Nothing was written. Options: every same-named overload of that method in memberNames, so they all move together, or leave the method where it is.")
        {
            Facts = AllOverloadsRetry(classSymbol, membersToMove),
        };
    }

    /// <summary>
    /// When a reference to the moved METHOD <paramref name="movedSymbol"/> (so it bound to that method before the move) binds in the
    /// trial text to a different method of the SAME NAME, the call still compiles but would silently run that method. Returns its
    /// display string (the original definition behind an extension call); null for every other outcome, a different name, or a moved
    /// member that is not a method, which keep their existing handling.
    /// </summary>
    private static string? SilentFallbackTarget(MoveBindCheckResult bind, ISymbol movedSymbol)
    {
        if (bind.Outcome != MoveBindOutcome.BindsToOtherSymbol || movedSymbol is not IMethodSymbol || bind.BoundSymbol is not IMethodSymbol boundMethod || !string.Equals(boundMethod.Name, movedSymbol.Name, StringComparison.Ordinal))
        {
            return null;
        }

        return (boundMethod.ReducedFrom ?? boundMethod).ToDisplayString();
    }

    /// <summary>
    /// Reporting-only preview for moving instance member(s) to a destination that is not an existing
    /// base type (the one case MoveMemberAsync itself still rejects outright). Does not write anything
    /// and does not lift MoveMemberAsync's static-only guard -> see
    /// docs/current/plans/closed/plan_scoped_operation_ledger.md sections 1, 5, 6.
    ///
    /// For each call site of the member(s) being moved: builds an in-memory trial change set with the
    /// member relocated but that call site NOT rewritten, maps each reference's position into that trial text
    /// (MovePositionMap, built from the engine's own edits and validated line by line) and binds it there
    /// (MoveBindCheck), so the compiler's own binder decides whether the site still resolves (rather than a
    /// hand-rolled prediction or a diagnostic line match). Sites that no longer bind are classified by scanning for
    /// in-scope fields/properties/parameters of the destination type via SemanticModel.LookupSymbols (which already
    /// respects C# shadowing). A site whose position cannot be mapped, or that binds to something unexpected, is
    /// reported Ambiguous with a note and never silently Valid.
    ///
    /// A call that bound to a moved METHOD before the move and binds to a same-named method that stays behind in the trial text
    /// (a wider, nullable, base-typed, params or optional-parameter overload, an inherited or extension method) still compiles but
    /// would run a different method. It is classified like a call that no longer binds (receiver candidates), and each such site is
    /// recorded in <paramref name="silentFallbacks"/> (file, line) -> the method it would bind to, so the caller can refuse the move
    /// when the site cannot be rewritten.
    /// </summary>
    internal async Task<List<PreviewCallSite>> PreviewInstanceMoveCallSitesAsync(FilePathWrapper filePath, string className, string[] memberNames, string targetClassName, FilePathWrapper? targetFilePath = null, CancellationToken cancellationToken = default, Dictionary<(string FilePath, int Line), string>? silentFallbacks = null, bool excludeStaticMembers = false,
        // Moved symbol -> projects that reference it from outside the moved members (cref references excluded); filled for the instance move's accessibility widening.
        Dictionary<ISymbol, HashSet<ProjectId>>? outsideReferences = null)
    {
        if (_validationEngine == null)
        {
            throw new InvalidOperationException("PreviewInstanceMoveCallSitesAsync requires a ValidationEngine - this StructuralRefactoringEngine instance was constructed without one.");
        }

        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        if (root == null)
        {
            throw MemberRefactoringNotFound.Unavailable("syntax root", filePath.ToString());
        }

        // Deviation: not on the pick helpers - the helper miss would drop MemberRefactoringNotFound.Class's other-kind reason (records are matched too, so RequireClass does not fit).
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(FindClassOrRecords(root, className), "Class", className);
        if (classNode == null)
        {
            throw MemberRefactoringNotFound.Class(className, root, filePath.ToString());
        }

        // The same selection MoveMemberAsync makes (bare names and signatures like "Save(int)"), so a dry run refuses exactly what the real move refuses.
        var membersToMove = MemberSelection.SelectMembers(classNode.Members, memberNames, className, filePath: filePath.ToString());

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (semanticModel == null)
        {
            throw MemberRefactoringNotFound.Unavailable("semantic model", filePath.ToString());
        }

        // excludeStaticMembers: a static member of a mixed batch needs only the destination class name as receiver, so it has no call-site row here (MoveInstanceMembersAsync rewrites its sites directly).
        var memberSymbols = membersToMove.Where(m => !excludeStaticMembers || !MoveMemberStaticness.IsStatic(m, semanticModel)).Select(m => semanticModel.GetDeclaredSymbol(m is FieldDeclarationSyntax f ? f.Declaration.Variables.First() : m)).Where(s => s != null).Cast<ISymbol>().ToList();
        INamedTypeSymbol? destinationType = null;
        Document? destinationDoc = null;
        TypeDeclarationSyntax? destinationClassNode = null;
        var destinationClassMatches = new List<TypeDeclarationSyntax>();
        // Narrowed by targetFilePath like MoveMemberAsync's own target lookup, so a same-named class elsewhere is not a candidate.
        var destinationSearchDocs = targetFilePath.HasValue ? solution.GetDocumentIdsWithFilePath(targetFilePath.Value).Select(solution.GetDocument).Where(d => d != null) : solution.Projects.SelectMany(p => p.Documents);
        foreach (var doc in destinationSearchDocs)
        {
            var docRoot = doc == null ? null : await doc.GetSyntaxRootAsync(cancellationToken);
            destinationClassMatches.AddRange(docRoot == null ? Enumerable.Empty<TypeDeclarationSyntax>() : FindClassOrRecords(docRoot, targetClassName));
        }

        destinationClassNode = RoslynSentinel.Engines.Core.Resolution.PartialPartsGuard.RequireOneFile(RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingleWithParts(destinationClassMatches, "Class", targetClassName), "Class", targetClassName);
        if (destinationClassNode != null)
        {
            destinationDoc = solution.GetDocument(destinationClassNode.SyntaxTree);
            var candidateModel = destinationDoc == null ? null : await destinationDoc.GetSemanticModelAsync(cancellationToken);
            destinationType = candidateModel?.GetDeclaredSymbol(destinationClassNode, cancellationToken) as INamedTypeSymbol;
        }

        // previewChanges must reflect the COMPLETE post-move state (member removed from the source
        // class AND added to the destination class), not just the removal -> otherwise the trial
        // compile does not reproduce the same diagnostics the real two-file apply would produce, and
        // every call site gets misclassified as already-Valid. See
        // docs/current/blockers/blocking_error_movemember_instance_callsite_not_rewritten.md.
        // Built from the same text-edit definition the apply path uses (no new class file is previewed), so the
        // trial compile sees exactly the structural edits a real move would write.
        var previewEdits = new Dictionary<DocumentId, List<TextChange>>();
        var (previewTexts, _, movedRegions) = await AddInstanceMoveStructuralEditsAsync(previewEdits, document, root, classNode, membersToMove, targetClassName, destinationDoc, destinationClassNode, false, _workspaceManager, cancellationToken);
        var (previewChanges, previewAppliedEdits) = await MoveMemberTextEdits.MaterializeDocumentEditsWithAppliedEditsAsync(solution, previewEdits, previewTexts, cancellationToken);
        var validationOutcome = await _validationEngine.ValidateChangesWithCandidateAsync(previewChanges, cancellationToken: cancellationToken);
        // The candidate Solution the trial diagnostics were computed from: its text for each previewChanges path is exactly the
        // trial text. Each reference is bound in it (MoveBindCheck); the diagnostics themselves are deliberately not consulted.
        var trialSolution = validationOutcome.Candidate;

        // Source-to-trial position map from the engine's own edits. If it cannot be built or fails line-text validation it is
        // dropped and every reference becomes Ambiguous with the reason (never silently Valid).
        MovePositionMap? positionMap = null;
        string? positionMapNote = null;
        // A brand-new destination class has no type to bind against, but the trial text is then the removal-only text (the moved members
        // are added nowhere), which is all that is needed to see whether an UNREWRITTEN call falls back to a member that stays. The map is
        // only built for that (silentFallbacks != null) and has no moved regions: references inside the moved members stay unmapped.
        if (destinationType != null || silentFallbacks != null)
        {
            var originalTexts = new Dictionary<FilePathWrapper, SourceText>();
            foreach (var (previewDocumentId, previewText) in previewTexts)
            {
                var previewPath = solution.GetDocument(previewDocumentId)?.FilePath;
                if (previewPath != null)
                {
                    originalTexts[previewPath] = previewText;
                }
            }

            if (destinationType != null && movedRegions.Count != membersToMove.Count)
            {
                positionMapNote = "the moved members' positions in the trial text are unavailable";
            }
            else if (!MovePositionMap.TryBuild(originalTexts, previewAppliedEdits, destinationType == null ? new List<MovedMemberRegion>() : movedRegions, out var builtMap, out var buildError))
            {
                positionMapNote = $"the position map for the trial text could not be built ({buildError})";
            }
            else
            {
                var mapValidation = builtMap!.Validate(previewChanges);
                if (mapValidation.IsTrusted)
                {
                    positionMap = builtMap;
                }
                else
                {
                    positionMapNote = $"the position map failed validation ({mapValidation.FirstMismatch?.Describe() ?? "no detail"})";
                }
            }
        }

        var results = new List<PreviewCallSite>();
        var movingMemberDeclarationSpans = new HashSet<TextSpan>(membersToMove.Select(m => m.Span));
        foreach (var symbol in memberSymbols)
        {
            var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
            var movedIdentity = destinationType == null ? null : MovedMemberIdentity.From(symbol, destinationType);
            var locations = references.SelectMany(r => r.Locations).Where(l => l.Document.FilePath != null).ToList();
            foreach (var refLocation in locations)
            {
                var refDoc = refLocation.Document;
                var refRoot = await refDoc.GetSyntaxRootAsync(cancellationToken);
                var refNode = refRoot?.FindNode(refLocation.Location.SourceSpan);
                var memberAccess = refNode?.Ancestors().OfType<MemberAccessExpressionSyntax>().FirstInOrderOrDefault(ma => ma.Name.Span.Contains(refLocation.Location.SourceSpan)) ?? refNode?.Parent as MemberAccessExpressionSyntax;
                var lineSpan = refLocation.Location.GetLineSpan();
                var callExpression = memberAccess?.ToString() ?? refNode?.ToString() ?? symbol.Name;
                // TextSpan carries no document identity, so this must not compare spans across
                // documents: a call site in an unrelated (often short) file can coincidentally
                // fall inside the same byte-offset range as the moved method's declaration span
                // in the SOURCE file, producing a false MoveOrderDependent classification (seen
                // for BatteryFifteenTests.cs/BatteryThirtyTests.cs call sites during MoveMember
                // testing). Only the source document's own span comparisons are meaningful.
                bool isSameDocAsSource = string.Equals(refDoc.FilePath, document.FilePath, StringComparison.OrdinalIgnoreCase);
                var isMoveOrderDependent = isSameDocAsSource && refNode != null && movingMemberDeclarationSpans.Any(span => span.Contains(refNode.Span));
                // A reference inside a documentation comment (cref) is not a call site and is never rewritten by this move; binding
                // it in the trial text would only report it as broken and turn it into a blocking ledger entry. It is deliberately
                // left Valid with an explanatory note: retargeting stale crefs is a separate step (see plan_cref_qualifier_helper_and_tool.md).
                var refToken = refRoot?.FindToken(refLocation.Location.SourceSpan.Start, findInsideTrivia: true);
                if (refToken?.Parent?.AncestorsAndSelf().Any(n => n is CrefSyntax) == true)
                {
                    results.Add(new PreviewCallSite(refDoc.FilePath!, lineSpan.StartLinePosition.Line + 1, callExpression, CallSiteStatus.Valid, "Documentation reference (cref): not a call site. A MoveMember instance move retargets or qualifies doc-comment crefs itself; this preview does not list those edits.", null, []));
                    continue;
                }

                if (outsideReferences != null && !isMoveOrderDependent)
                {
                    if (!outsideReferences.TryGetValue(symbol.OriginalDefinition, out var referencingProjects))
                    {
                        outsideReferences[symbol.OriginalDefinition] = referencingProjects = new HashSet<ProjectId>();
                    }

                    referencingProjects.Add(refDoc.Project.Id);
                }

                string? fallbackNote = null;
                if (movedIdentity != null)
                {
                    string? unverifiableReason = null;
                    if (positionMap == null)
                    {
                        unverifiableReason = positionMapNote;
                    }
                    else
                    {
                        var mapped = positionMap.MapOffset(refDoc.FilePath!, refLocation.Location.SourceSpan.Start);
                        if (!mapped.IsMapped)
                        {
                            unverifiableReason = $"its position cannot be mapped into the trial text ({mapped.Reason})";
                        }
                        else
                        {
                            var bind = await MoveBindCheck.CheckAsync(trialSolution, mapped.Document, mapped.Offset, movedIdentity, cancellationToken);
                            if (bind.Outcome == MoveBindOutcome.BindsToMovedMember)
                            {
                                // Still resolves to the moved member on the destination type: nothing to rewrite.
                                results.Add(new PreviewCallSite(refDoc.FilePath!, lineSpan.StartLinePosition.Line + 1, callExpression, CallSiteStatus.Valid, null, null, []));
                                continue;
                            }

                            // BindFailed falls through to the receiver-candidate classification below, and so does a METHOD call that
                            // now binds to a same-named method (this reference was found for the moved method, so it bound to it before
                            // the move): it compiles but would silently run the overload that stays, so it needs the same receiver
                            // rewrite and is recorded for the caller to refuse when it cannot be rewritten. A different name or kind of
                            // symbol, and every other outcome, is not trusted.
                            var fellBackTo = SilentFallbackTarget(bind, symbol);
                            if (fellBackTo != null)
                            {
                                fallbackNote = $" Without a rewrite this call would silently bind to '{fellBackTo}' instead of the moved '{symbol.Name}'.";
                                if (silentFallbacks != null)
                                {
                                    silentFallbacks[(refDoc.FilePath!, lineSpan.StartLinePosition.Line + 1)] = fellBackTo;
                                }
                            }
                            else if (bind.Outcome != MoveBindOutcome.BindFailed)
                            {
                                unverifiableReason = $"after the move it is classified {bind.Outcome} ({bind.Note})";
                            }
                        }
                    }

                    // An unverifiable site that is left unrewritten and still compiles is caught by MoveMemberAsync's final CallBindingCheck (it compares the planned result with the original).
                    if (unverifiableReason != null)
                    {
                        results.Add(new PreviewCallSite(refDoc.FilePath!, lineSpan.StartLinePosition.Line + 1, callExpression, CallSiteStatus.Ambiguous, $"Could not confirm how this call site resolves after the move ({Path.GetFileName(refDoc.FilePath!)} line {lineSpan.StartLinePosition.Line + 1}): {unverifiableReason}. Specify the receiver via callSiteFixups if it needs one.", null, []));
                        continue;
                    }
                }
                else if (silentFallbacks != null && positionMap != null && !isMoveOrderDependent)
                {
                    // Brand-new destination class: every call site stays unresolved (below), but an unrewritten call that would silently
                    // bind to a same-named method that stays behind is recorded so the move can be refused instead of leaving it there.
                    var removalOnlyOffset = positionMap.MapOffset(refDoc.FilePath!, refLocation.Location.SourceSpan.Start);
                    if (removalOnlyOffset.IsMapped)
                    {
                        var removalOnlyBind = await MoveBindCheck.CheckAsync(trialSolution, removalOnlyOffset.Document, removalOnlyOffset.Offset, new MovedMemberIdentity(string.Empty, symbol.Name, symbol.Kind, 0, Array.Empty<string>()), cancellationToken);
                        var removalOnlyFellBackTo = SilentFallbackTarget(removalOnlyBind, symbol);
                        if (removalOnlyFellBackTo != null)
                        {
                            fallbackNote = $" Without a rewrite this call would silently bind to '{removalOnlyFellBackTo}' instead of the moved '{symbol.Name}'.";
                            silentFallbacks[(refDoc.FilePath!, lineSpan.StartLinePosition.Line + 1)] = removalOnlyFellBackTo;
                        }
                    }
                }

                if (isMoveOrderDependent)
                {
                    results.Add(new PreviewCallSite(refDoc.FilePath!, lineSpan.StartLinePosition.Line + 1, callExpression, CallSiteStatus.MoveOrderDependent, "This call site is inside a method that is itself being moved in the same batch - whether it can be resolved depends on move order.", null, []));
                    continue;
                }

                if (destinationType == null)
                {
                    // The destination is a class this very call would create, so nothing of its type can be in scope at the site.
                    results.Add(new PreviewCallSite(refDoc.FilePath!, lineSpan.StartLinePosition.Line + 1, callExpression, CallSiteStatus.DestinationNotCreatedYet, $"Destination class '{targetClassName}' does not exist yet (this call creates it), so an instance member's call site cannot be bound to a receiver of that type.{fallbackNote}", null, []));
                    continue;
                }

                var refSemanticModel = await refDoc.GetSemanticModelAsync(cancellationToken);
                var refCompilation = refSemanticModel?.Compilation;
                bool sameAssembly = refCompilation != null && SymbolEqualityComparer.Default.Equals(refCompilation.Assembly, destinationType.ContainingAssembly);
                bool accessible = destinationType.DeclaredAccessibility == Accessibility.Public || sameAssembly;
                if (!accessible)
                {
                    results.Add(new PreviewCallSite(refDoc.FilePath!, lineSpan.StartLinePosition.Line + 1, callExpression, CallSiteStatus.NoCandidateBlocked, $"Destination type '{targetClassName}' is not accessible from this call site's compilation context.", null, []));
                    continue;
                }

                // The cross-compilation resolution of destinationType (metadata-name re-lookup) lives in ReceiverCandidateLookup.FindCandidates.
                // LookupSymbols must be called at a position that reflects general lexical/member
                // scope, not refNode.SpanStart itself: refNode is the referenced member's own
                // identifier token (e.g. "AnalyzeSemaphoreUsageAsync" in "_engine.AnalyzeSemaphoreUsageAsync(...)"),
                // which sits inside a MemberAccessExpressionSyntax's right-hand .Name. Roslyn's
                // LookupSymbols treats a position there as a member lookup scoped to the receiver's
                // OWN type (here, the source class being moved FROM), not the enclosing lexical
                // scope - so sibling fields/locals of the destination type declared in the
                // surrounding class/method were structurally invisible from that position, even
                // when correctly typed and in scope everywhere else. Using the receiver expression's
                // own SpanStart (falling back to refNode's when there is no member-access receiver,
                // e.g. a bare identifier call) evaluates lexical scope correctly.
                var lookupPosition = memberAccess?.Expression.SpanStart ?? refNode?.SpanStart;
                // The type-identity comparison and the unqualified-reachability check (CS0120 guard) live in ReceiverCandidateLookup.FindCandidates.
                var candidates = refSemanticModel == null || lookupPosition == null ? new List<string>() : ReceiverCandidateLookup.FindCandidates(refSemanticModel, lookupPosition.Value, destinationType, cancellationToken).Select(s => s.Name).Distinct().ToList();
                if (candidates.Count == 0)
                {
                    results.Add(new PreviewCallSite(refDoc.FilePath!, lineSpan.StartLinePosition.Line + 1, callExpression, CallSiteStatus.NoCandidateIntroducible, $"No in-scope reference of type '{targetClassName}' found at this call site. Add a 'using' directive or introduce a field/parameter of that type.{fallbackNote} {PreviewCallSite.InitializeNewFieldSentence}", null, []));
                    continue;
                }

                if (candidates is [var onlyCandidate])
                {
                    // Receiver (like a callSiteFixups value) is a receiver-only expression: the rewrite in
                    // MoveInstanceMembersAsync calls original.WithExpression(...) on the existing
                    // member-access node, which keeps its own .Name segment. A value that already
                    // includes ".{symbol.Name}" here produced a doubled method name on apply (e.g.
                    // "_apiGenerationEngine.AddValidationToPocoAsync.AddValidationToPocoAsync").
                    results.Add(new PreviewCallSite(refDoc.FilePath!, lineSpan.StartLinePosition.Line + 1, callExpression, CallSiteStatus.Valid, null, onlyCandidate, candidates));
                    continue;
                }

                results.Add(new PreviewCallSite(refDoc.FilePath!, lineSpan.StartLinePosition.Line + 1, callExpression, CallSiteStatus.Ambiguous, $"Multiple in-scope references of type '{targetClassName}' found; specify which one via callSiteFixups.{fallbackNote}", null, candidates));
            }
        }

        return results;
    }
    private static string CallerFixupSiteKey(string filePath, int line) => $"{filePath}|{line}";

    /// <summary>
    /// Enforces the documented "new" contract (docs/current/plans/closed/plan_scoped_operation_ledger.md
    /// section 2): "new" emits exactly 'new Target()' and nothing more. If Target has no accessible
    /// instance constructor callable with zero arguments, refuse up front naming the offending keys and
    /// the real constructor signature(s), instead of letting every fixed-up site fail the compile gate
    /// with an undifferentiated CS7036. Deliberately does NOT infer constructor arguments from scope: a
    /// guessed argument list can compile while silently dropping configuration (e.g. a per-test
    /// SentinelConfiguration), which no compile gate can catch. A synthesized destination class (no
    /// existing target) always has an implicit public parameterless constructor, so it needs no check.
    /// </summary>
    private static async Task EnsureNewFixupsAreConstructibleAsync(IEnumerable<(string Key, string Value)> callerFixups, Document? existingTargetDoc, TypeDeclarationSyntax? existingTargetClassNode, CancellationToken cancellationToken)
    {
        var newKeys = callerFixups.Where(f => f.Value == CallSiteFixupMap.NewKeyword).Select(f => f.Key).Distinct(StringComparer.Ordinal).ToList();
        if (newKeys.Count == 0 || existingTargetDoc == null || existingTargetClassNode == null)
        {
            return;
        }

        var model = await existingTargetDoc.GetSemanticModelAsync(cancellationToken);
        if (model?.GetDeclaredSymbol(existingTargetClassNode, cancellationToken) is not INamedTypeSymbol targetType)
        {
            // Symbol unresolvable - leave it to the compile gate rather than refusing on a guess.
            return;
        }

        bool zeroArgCallable = !targetType.IsAbstract && !targetType.IsStatic && targetType.InstanceConstructors.Any(c => c.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal && c.Parameters.All(p => p.IsOptional || p.IsParams));
        if (zeroArgCallable)
        {
            return;
        }

        const int maxKeysShown = 3;
        var name = targetType.Name;
        var keyList = string.Join(", ", newKeys.Take(maxKeysShown).Select(k => $"\"{k}\"")) + (newKeys.Count > maxKeysShown ? $" (+{newKeys.Count - maxKeysShown} more)" : "");
        var signatures = targetType.InstanceConstructors.Length == 0 ? "(none)" : string.Join("; ", targetType.InstanceConstructors.Select(c => FormatConstructorSignature(c, name)));
        var widest = targetType.InstanceConstructors.OrderByDescending(c => c.Parameters.Length).FirstInOrderOrDefault();
        var example = widest is { Parameters.Length: > 0 } ? $"new {name}({string.Join(", ", widest.Parameters.Select(p => $"<{p.Name}>"))})" : $"new {name}(<args>)";
        var kindNote = targetType.IsStatic ? " (it is static)" : targetType.IsAbstract ? " (it is abstract)" : "";
        var replacement = targetType.IsStatic || targetType.IsAbstract ? "<receiver expression>" : example;
        var fixupRetry = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in callerFixups)
        {
            fixupRetry[key] = value == CallSiteFixupMap.NewKeyword ? replacement : value;
        }

        throw new InvalidArgumentException($"{newKeys.Count} callSiteFixups key(s) use the value \"new\": {keyList}. \"new\" means a zero-argument constructor call only ('new {name}()'), " + $"but '{name}' has no accessible constructor callable with zero arguments{kindNote}. Its constructor(s): {signatures}. " + $"Pass a full receiver expression instead, e.g. \"{example}\", or the name of an existing in-scope field/property of type '{name}'. " + "Supply ALL constructor arguments explicitly, including configuration/options arguments: omitting an optional one can compile but silently change behavior. " + "No changes were made.")
        {
            Facts = [SetInput("callSiteFixups", JsonInput(fixupRetry))],
        };
    }

    private static string FormatConstructorSignature(IMethodSymbol constructor, string typeName)
    {
        var parameters = constructor.Parameters.Select(p =>
        {
            var text = (p.IsParams ? "params " : "") + p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) + " " + p.Name;
            if (p.HasExplicitDefaultValue)
            {
                text += " = " + (p.ExplicitDefaultValue switch
                {
                    null => "null",
                    string s => $"\"{s}\"",
                    bool b => b ? "true" : "false",
                    var v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture),
                });
            }

            return text;
        });
        return $"{SyntaxFacts.GetText(constructor.DeclaredAccessibility)} {typeName}({string.Join(", ", parameters)})".TrimStart();
    }

    /// <summary>
    /// Refuses a targetFilePath that holds no class or record named targetClassName and is not the path a new class would get
    /// (the source file's folder plus targetClassName.cs). Without this, a misspelt path or a right file name in another folder
    /// reads as "no existing class" and the move silently synthesizes a new class. Writes nothing.
    /// </summary>
    private static async Task RequireTargetFilePathIsNewClassPathAsync(Solution solution, string targetFilePath, string sourceFilePath, string targetClassName, CancellationToken cancellationToken)
    {
        var newClassPath = Path.Combine(Path.GetDirectoryName(sourceFilePath)!, $"{targetClassName}.cs");
        if (string.Equals(Path.GetFullPath(targetFilePath), Path.GetFullPath(newClassPath), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var declaringPaths = new List<string>();
        foreach (var document in solution.Projects.SelectMany(p => p.Documents))
        {
            if (document.FilePath == null)
            {
                continue;
            }

            var root = await document.GetSyntaxRootAsync(cancellationToken);
            if (root != null && FindClassOrRecords(root, targetClassName).Count > 0 && !declaringPaths.Contains(document.FilePath, StringComparer.OrdinalIgnoreCase))
            {
                declaringPaths.Add(document.FilePath);
            }
        }

        var declared = declaringPaths.Count == 0
            ? $"No loaded document declares a class or record named '{targetClassName}'."
            : $"A class or record named '{targetClassName}' is declared in: {string.Join(", ", declaringPaths.Take(5).Select(p => $"'{p}'"))}.";
        var options = declaringPaths.Count == 0
            ? string.Empty
            : "pass the declaring file as targetFilePath, ";
        throw new InvalidArgumentException($"No class or record named '{targetClassName}' was found at '{targetFilePath}'. {declared} A new class '{targetClassName}' would be written to '{newClassPath}'. Nothing was written. Options: {options}omit targetFilePath, or pass '{newClassPath}' to create the class there.")
        {
            Facts = [.. declaringPaths.Take(3).Select(p => SetInput("targetFilePath", p)), RemoveInputs("targetFilePath")],
        };
    }
}

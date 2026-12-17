using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic;

public class StaticConversionEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public StaticConversionEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// ModifyModifier add static for methods and properties: makes each requested member static and rewrites every
    /// instance-qualified caller (<c>receiver.M(...)</c> becomes <c>Type.M(...)</c>) in ONE change set made of minimal
    /// TextChanges against each document's original text. Refuses, naming each offending use, when a member still uses
    /// instance state (this/base, instance fields, properties, methods or events of its type, including through an
    /// implicit this); a member that only uses other members converted in the same call is fine. Requests the
    /// conversion does not apply to (targets that are not methods or properties, or are already static, or do not
    /// resolve) are left out of <see cref="StaticConversionResult.HandledIndexes"/> for the plain modifier path to report.
    /// </summary>
    public async Task<StaticConversionResult> ConvertMembersToStaticAsync(IReadOnlyList<StaticConversionRequest> requests, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var targets = new List<(StaticConversionRequest Request, Document Document, SemanticModel Model, MemberDeclarationSyntax Declaration, ISymbol Symbol)>();
        foreach (var request in requests)
        {
            var document = DocumentLookup.FindDocumentOrNull(solution, request.FilePath);
            var root = document == null ? null : await document.GetSyntaxRootAsync(cancellationToken);
            var sourceText = document == null ? null : await document.GetTextAsync(cancellationToken);
            var model = document == null ? null : await document.GetSemanticModelAsync(cancellationToken);
            if (document == null || root == null || sourceText == null || model == null)
            {
                continue;
            }

            MemberDeclarationSyntax? declaration;
            try
            {
                var memberCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, request.TargetName, cancellationToken).Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum or CandidateKind.EnumMember)).ToList();
                declaration = SyntaxTargetResolver.ResolveBySnippetOrThrow(memberCandidates, sourceText, request.ContextSnippet, request.LineBefore, request.LineAfter, (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode), filePath: request.FilePath.ToString())?.Node as MemberDeclarationSyntax;
            }
            catch (SentinelException)
            {
                // Not resolvable here: the plain modifier path reports the real resolution error for this request.
                continue;
            }

            if (declaration is not (MethodDeclarationSyntax or PropertyDeclarationSyntax) || declaration.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)))
            {
                continue;
            }

            var symbol = model.GetDeclaredSymbol(declaration, cancellationToken);
            if (symbol != null)
            {
                targets.Add((request, document, model, declaration, symbol));
            }
        }

        var handled = new HashSet<int>(targets.Select(t => t.Request.Index));
        if (targets.Count == 0)
        {
            return new StaticConversionResult(handled, new DocumentChangeSet(), new List<string>());
        }

        var duplicate = targets.GroupBy(t => t.Symbol, SymbolEqualityComparer.Default).FirstInOrderOrDefault(g => g.Count() > 1);
        if (duplicate != null)
        {
            throw new InvalidArgumentException($"edits [{string.Join(", ", duplicate.Select(t => t.Request.Index))}] all resolve to '{duplicate.Key!.ContainingType?.Name}.{duplicate.Key.Name}'. List each member once.");
        }

        var refusals = new List<string>();
        foreach (var target in targets)
        {
            var reason = StaticConversionEdits.GetIneligibilityReason(target.Declaration, target.Symbol);
            if (reason != null)
            {
                refusals.Add($"'{target.Symbol.ContainingType?.Name}.{target.Symbol.Name}': {reason}");
            }
        }

        if (refusals.Count > 0)
        {
            throw new TargetIneligibleException($"Cannot make the member(s) static - {string.Join("; ", refusals)}.");
        }

        var converted = new HashSet<ISymbol>(targets.Select(t => t.Symbol.OriginalDefinition), SymbolEqualityComparer.Default);
        var stateRefusals = new List<string>();
        foreach (var target in targets)
        {
            var uses = StaticConversionEdits.FindInstanceStateUses(target.Declaration, target.Model, target.Symbol.ContainingType!, converted, cancellationToken);
            if (uses.Count > 0)
            {
                stateRefusals.Add($"'{target.Symbol.ContainingType!.Name}.{target.Symbol.Name}' uses instance state: {string.Join(", ", uses.Select(u => u.ToString()))}");
            }
        }

        if (stateRefusals.Count > 0)
        {
            throw new TargetIneligibleException($"Cannot make the member(s) static - {string.Join("; ", stateRefusals)}. A static member cannot read instance state: pass what it needs in as parameters, or add the members it uses to the same ModifyModifier call if they are themselves stateless.");
        }

        var collector = new StaticConversionReferenceCollector(solution);
        foreach (var target in targets)
        {
            await collector.AddReferencesAsync(target.Symbol, target.Symbol.ContainingType!, skipAllBareReferences: true, isInsideMovedMember: null, cancellationToken);
        }

        if (collector.Problems.Count > 0)
        {
            throw new TargetIneligibleException($"Cannot rewrite every caller of the member(s) being made static - {string.Join("; ", collector.Problems)}.");
        }

        await collector.FinalizeAsync(cancellationToken);
        foreach (var target in targets)
        {
            collector.AddEdit(target.Document.Id, StaticConversionEdits.BuildStaticModifierEdit(target.Declaration));
        }

        var changes = await MoveMemberTextEdits.MaterializeDocumentEditsAsync(solution, collector.EditsByDocument, new Dictionary<DocumentId, SourceText>(), cancellationToken);
        return new StaticConversionResult(handled, changes, collector.Notes);
    }

    // NOTE: MakeMethodStaticAsync does not delegate to the ConvertMembersToStaticAsync conversion path (no caller rewrite; test text pins "Method is already static.", see CodeTransformMissMethodTypeTests in Tests.Server); it stays a separate method by decision.
    /// <summary>
    /// Makes a method static if it doesn't access any instance members.
    /// </summary>
    public async Task<DocumentEditResult> MakeMethodStaticAsync(FilePathWrapper filePath, string methodName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        var methodNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root?.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList() ?? [], "Method", methodName);

        if (methodNode == null)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
        }

        if (methodNode.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)))
        {
            throw new TargetIneligibleException("Method is already static.");
        }

        // Check for instance access
        var hasInstanceAccess = methodNode.DescendantNodes().Any(node =>
        {
            if (node is ThisExpressionSyntax || node is BaseExpressionSyntax)
            {
                return true;
            }

            var symbol = semanticModel?.GetSymbolInfo(node, cancellationToken).Symbol;
            return symbol != null && !symbol.IsStatic && (symbol.Kind == SymbolKind.Field || symbol.Kind == SymbolKind.Property || symbol.Kind == SymbolKind.Method);
        });

        if (!hasInstanceAccess)
        {
            var newMethodNode = methodNode.AddModifiers(SyntaxFactory.Token(SyntaxKind.StaticKeyword));
            return new DocumentEditResult
            {
                Outcome = EditOutcome.Modified,
                FilePath = filePath,
                UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, methodNode, newMethodNode, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
            };
        }

        throw new TargetIneligibleException($"Method accesses instance members and cannot be made static. Call {ToolCallHint.Call("GetMethodSource", ("filePath", filePath.ToString()), ("methodName", methodName))} to see which instance members it uses; move them or pass them as parameters first.");
    }
}

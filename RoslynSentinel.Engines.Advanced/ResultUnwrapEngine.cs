using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Advanced.Meta;

/// <summary>Plans the conversion of result-envelope forwarders into plain task-returning methods.</summary>
public class ResultUnwrapEngine
{
    // The envelope and its companions are matched by name: an engine must not reference the envelope type itself.
    private const string EnvelopeNamespace = "RoslynSentinel.Common";
    private const string EnvelopeTypeName = "SentinelCallToolResult";
    private const string ErrorTypeFullName = "RoslynSentinel.Common.ResultError";
    private const string ThrowNamespace = "RoslynSentinel.Common.ErrorVocabulary";
    private const string RunnerNamespace = "RoslynSentinel.Tools.Core";

    private readonly IWorkspaceManager _workspaceManager;

    public ResultUnwrapEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// Plans the unwrap for a class. A null methodNames means every method of the class that returns the
    /// result envelope. The engine takes no error policy: it always returns every acceptable method's change
    /// and every refusal.
    /// </summary>
    public async Task<ResultUnwrapPlan> PlanAsync(
        FilePathWrapper filePath, string className, IReadOnlyList<string>? methodNames, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var model = await document.GetSemanticModelAsync(cancellationToken)
            ?? throw new InvalidOperationException($"No semantic model for {filePath}.");
        var root = await model.SyntaxTree.GetRootAsync(cancellationToken);

        var typeDeclarations = root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Where(t => t is not InterfaceDeclarationSyntax && t.Identifier.Text == className)
            .ToList();
        var type = NameTargetLookup.RequireSingleWithParts(typeDeclarations, "Class", className)
            ?? throw new NotFoundException($"Class '{className}' not found in {filePath}.", MissingTargetKinds.Type, className);

        // NOTE: parts of a partial class declared in other files are not scanned; run the tool once per file.
        var selected = type.Parts
            .SelectMany(p => p.Members.OfType<MethodDeclarationSyntax>())
            .Select(declaration => (Declaration: declaration, Symbol: model.GetDeclaredSymbol(declaration, cancellationToken)))
            .Where(m => m.Symbol is not null && ReturnsEnvelope(m.Symbol.ReturnType)
                && (methodNames is null || methodNames.Contains(m.Declaration.Identifier.Text)))
            .Select(m => new Candidate(m.Declaration, m.Symbol!))
            .ToList();

        var declaringPath = PathOf(document);
        var refused = new List<ResultUnwrapRefusal>();
        foreach (var missing in (methodNames ?? []).Distinct()
            .Where(name => selected.All(c => c.Declaration.Identifier.Text != name)))
        {
            refused.Add(new ResultUnwrapRefusal(declaringPath, missing, ResultUnwrapRefusalReason.MethodNotFound, LineOf(type.Node.Identifier)));
        }

        var symbols = new HashSet<ISymbol>(selected.Select(c => (ISymbol)c.Symbol), SymbolEqualityComparer.Default);
        foreach (var candidate in selected)
        {
            candidate.Refusal = Analyze(candidate, model, symbols, declaringPath, cancellationToken);
        }

        foreach (var candidate in selected.Where(c => c.Refusal is null))
        {
            await CollectReferencesAsync(candidate, solution, cancellationToken);
        }

        Settle(selected, declaringPath);

        var accepted = selected.Where(c => c.Refusal is null).ToList();
        refused.AddRange(selected.Where(c => c.Refusal is not null).Select(c =>
            new ResultUnwrapRefusal(declaringPath, c.Declaration.Identifier.Text, c.Refusal!.Value, LineOf(c.Declaration.Identifier))));

        var changes = await BuildChangesAsync(accepted, document, declaringPath, cancellationToken);
        return new ResultUnwrapPlan(changes, accepted.Select(c => c.Declaration.Identifier.Text).ToList(), refused);
    }

    // A refused method can make another one unconvertible, so repeat until the accepted set stops shrinking.
    private static void Settle(List<Candidate> candidates, FilePathWrapper declaringPath)
    {
        bool changed;
        do
        {
            changed = false;
            var accepted = candidates.Where(c => c.Refusal is null).ToList();
            var acceptedSymbols = new HashSet<ISymbol>(accepted.Select(c => (ISymbol)c.Symbol), SymbolEqualityComparer.Default);
            var keptCalls = accepted.SelectMany(c => c.KeptCalls).ToHashSet();
            foreach (var candidate in accepted)
            {
                if (candidate.Helpers.Any(h => !acceptedSymbols.Contains(h)))
                {
                    candidate.Refusal = ResultUnwrapRefusalReason.ReturnShapeNotSupported;
                    changed = true;
                }
                else if (candidate.References.Any(r => r.LoggerExpression is null
                    && !(string.Equals(r.Path.Absolute, declaringPath.Absolute, StringComparison.OrdinalIgnoreCase) && keptCalls.Contains(r.Span))))
                {
                    candidate.Refusal = ResultUnwrapRefusalReason.CallerNotForwarder;
                    changed = true;
                }
            }
        }
        while (changed);
    }

    // Everything that can be decided from the method itself. Records the edits and returns null when acceptable.
    private static ResultUnwrapRefusalReason? Analyze(
        Candidate candidate, SemanticModel model, HashSet<ISymbol> selected, FilePathWrapper path, CancellationToken cancellationToken)
    {
        var declaration = candidate.Declaration;
        var symbol = candidate.Symbol;

        // A tool method's envelope is its wire contract; converting it would still compile.
        if (symbol.GetAttributes().Any(a => a.AttributeClass?.Name.StartsWith("McpServerTool", StringComparison.Ordinal) == true))
        {
            return ResultUnwrapRefusalReason.UnsupportedMethodShape;
        }

        if (IsEnvelope(symbol.ReturnType))
        {
            return ResultUnwrapRefusalReason.SynchronousMethod;
        }

        if (!IsTaskOfSingleArgumentEnvelope(symbol.ReturnType, out var envelope)
            || symbol.IsVirtual || symbol.IsOverride || symbol.IsAbstract || symbol.IsExtern
            || declaration.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword) || m.IsKind(SyntaxKind.NewKeyword))
            || declaration.ExplicitInterfaceSpecifier is not null
            || ImplementsInterfaceMember(symbol)
            || declaration.Body is null
            || declaration.Body.ContainsDirectives)
        {
            return ResultUnwrapRefusalReason.UnsupportedMethodShape;
        }

        if (!symbol.IsAsync)
        {
            return ResultUnwrapRefusalReason.ReturnShapeNotSupported;
        }

        if (IsEnvelope(envelope.TypeArguments[0]))
        {
            return ResultUnwrapRefusalReason.EnvelopeInPayload;
        }

        var taskName = declaration.ReturnType is QualifiedNameSyntax qualified ? qualified.Right : declaration.ReturnType as SimpleNameSyntax;
        if (taskName is not GenericNameSyntax { TypeArgumentList.Arguments: [var envelopeSyntax] })
        {
            return ResultUnwrapRefusalReason.UnsupportedMethodShape;
        }

        var envelopeName = envelopeSyntax is QualifiedNameSyntax qualifiedEnvelope ? qualifiedEnvelope.Right : envelopeSyntax as SimpleNameSyntax;
        if (envelopeName is not GenericNameSyntax { TypeArgumentList.Arguments: [var payloadSyntax] })
        {
            return ResultUnwrapRefusalReason.UnsupportedMethodShape;
        }

        candidate.Edits.Add(new Edit(path, envelopeSyntax.Span, payloadSyntax.ToString()));

        var tries = OwnNodes<TryStatementSyntax>(declaration).ToList();
        var deleted = new HashSet<CatchClauseSyntax>();
        var labels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var clause in tries.SelectMany(t => t.Catches))
        {
            if (!OwnNodes<ReturnStatementSyntax>(clause).Any() || !IsCatchAll(clause, model))
            {
                continue;
            }

            if (clause.Filter is not null || !TryMatchDeletableCatch(clause, model, envelope, out var label))
            {
                return ResultUnwrapRefusalReason.CatchNotSupported;
            }

            deleted.Add(clause);
            labels.Add(label);
        }

        if (labels.Count > 1)
        {
            return ResultUnwrapRefusalReason.CatchNotSupported;
        }

        candidate.Label = labels.Count == 1 ? labels.ExactlyOne()
            : symbol.Name.EndsWith("Tool", StringComparison.Ordinal) && symbol.Name.Length > 4 ? symbol.Name[..^4]
            : symbol.Name;

        foreach (var emptied in tries.Where(t => t.Catches.Any(deleted.Contains)))
        {
            // Without the catch-all, exceptions reach the outer catches, which never saw them before.
            if (TriesProtecting(emptied, declaration).Any(t => t.Catches.Any(c => !deleted.Contains(c))))
            {
                return ResultUnwrapRefusalReason.ThrowInsideRemainingCatch;
            }

            if (emptied.Finally is null && emptied.Catches.All(deleted.Contains) && !CanSplice(emptied, model))
            {
                return ResultUnwrapRefusalReason.UnsupportedMethodShape;
            }
        }

        foreach (var clause in deleted)
        {
            candidate.Edits.Add(new Edit(path, DeletionSpan(clause), string.Empty));
        }

        var text = declaration.SyntaxTree.GetText(cancellationToken);
        foreach (var statement in OwnNodes<ReturnStatementSyntax>(declaration))
        {
            if (statement.Ancestors().OfType<CatchClauseSyntax>().Any(deleted.Contains))
            {
                continue;
            }

            var remaining = TriesProtecting(statement, declaration)
                .SelectMany(t => t.Catches)
                .Where(c => !deleted.Contains(c))
                .ToList();

            if (statement.Expression is null)
            {
                return ResultUnwrapRefusalReason.ReturnShapeNotSupported;
            }

            if (AwaitedInvocation(statement.Expression) is { } call
                && model.GetSymbolInfo(call, cancellationToken).Symbol is IMethodSymbol helper
                && selected.Contains(helper.OriginalDefinition))
            {
                // The helper now throws what it used to return or swallow, so no catch may stand in the way.
                if (remaining.Count > 0)
                {
                    return ResultUnwrapRefusalReason.ThrowInsideRemainingCatch;
                }

                candidate.KeptCalls.Add(call.Span);
                candidate.Helpers.Add(helper.OriginalDefinition);
                continue;
            }

            if (!TryReadEnvelope(statement.Expression, model, envelope, out var isError, out var value))
            {
                return ResultUnwrapRefusalReason.ReturnShapeNotSupported;
            }

            if (isError)
            {
                if (!IsErrorValue(value, model))
                {
                    return ResultUnwrapRefusalReason.ReturnShapeNotSupported;
                }

                if (remaining.Any(c => TakesCarriedThrow(c, model)))
                {
                    return ResultUnwrapRefusalReason.ThrowInsideRemainingCatch;
                }

                candidate.WritesThrow = true;
            }
            else if (HoldsEnvelope(value, model))
            {
                return ResultUnwrapRefusalReason.EnvelopeInPayload;
            }

            var valueText = Reindent(value, statement, text);
            // TODO: the converted code still throws ResultErrorException; switch it to a typed SentinelException subtype when Phase 5 removes ResultErrorException (plan_exception_taxonomy, "Out of scope").
            var replacement = isError ? $"throw new {nameof(ResultErrorException)}({valueText});" : $"return {valueText};";
            candidate.Edits.Add(new Edit(path, statement.Span, HoistedComments(statement, value, text) + replacement));
        }

        return null;
    }

    private async Task CollectReferencesAsync(Candidate candidate, Solution solution, CancellationToken cancellationToken)
    {
        var references = await SymbolFinder.FindReferencesAsync(candidate.Symbol, solution, cancellationToken);
        var seen = new HashSet<(string, TextSpan)>();
        foreach (var location in references.SelectMany(r => r.Locations))
        {
            var document = location.Document;

            // A test call neither blocks nor gets rewritten; the compile check still rejects an edit that breaks it.
            // NOTE: a forwarder in a test project is skipped too, so unwrapping a class declared there fails the compile check.
            if (TestProjectDetector.IsTestProject(document.Project))
            {
                continue;
            }

            var root = await document.GetSyntaxRootAsync(cancellationToken);
            var model = await document.GetSemanticModelAsync(cancellationToken);
            if (root is null || model is null)
            {
                candidate.Refusal = ResultUnwrapRefusalReason.CallerNotForwarder;
                return;
            }

            var node = root.FindNode(location.Location.SourceSpan, findInsideTrivia: true, getInnermostNodeForTie: true);

            // Doc comment references and nameof(M) are not calls and keep compiling.
            if (node.AncestorsAndSelf().Any(a => a is CrefSyntax) || node.Ancestors().OfType<InvocationExpressionSyntax>()
                    .Any(i => i.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" }))
            {
                continue;
            }

            var target = node as ExpressionSyntax;
            if (target?.Parent is MemberAccessExpressionSyntax access && access.Name == target)
            {
                target = access;
            }

            var path = PathOf(document);
            if (document is SourceGeneratedDocument
                || target?.Parent is not InvocationExpressionSyntax invocation || invocation.Expression != target)
            {
                candidate.References.Add(new Reference(path, location.Location.SourceSpan, document, null));
                continue;
            }

            if (seen.Add((path.Absolute, invocation.Span)))
            {
                var logger = ForwarderLogger(invocation, model, cancellationToken);
                candidate.References.Add(new Reference(path, invocation.Span, document, logger));
            }
        }
    }

    // The logger field to hand to the runner when the call is the whole body of a pure forwarder, else null.
    private static string? ForwarderLogger(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken cancellationToken)
    {
        if (invocation.Parent is not ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax forwarder }
            || invocation.Expression is not MemberAccessExpressionSyntax access
            || model.GetSymbolInfo(access.Expression, cancellationToken).Symbol is not IFieldSymbol
            || model.GetDeclaredSymbol(forwarder, cancellationToken) is not { IsAsync: false } symbol
            || !IsTaskOfSingleArgumentEnvelope(symbol.ReturnType, out _)
            || !SymbolEqualityComparer.Default.Equals(symbol.ReturnType, model.GetTypeInfo(invocation, cancellationToken).Type)
            || invocation.ArgumentList.Arguments.Any(a => !a.RefKindKeyword.IsKind(SyntaxKind.None)))
        {
            return null;
        }

        var loggers = symbol.ContainingType.GetMembers().OfType<IFieldSymbol>()
            .Where(f => !f.IsImplicitlyDeclared && IsLogger(f.Type) && (f.IsStatic || !symbol.IsStatic))
            .ToList();
        return loggers.Count == 1 && symbol.Parameters.All(p => p.Name != loggers.ExactlyOne().Name)
            ? loggers.ExactlyOne().Name
            : null;
    }

    private async Task<IReadOnlyDictionary<FilePathWrapper, string>> BuildChangesAsync(
        List<Candidate> accepted, Document declaringDocument, FilePathWrapper declaringPath, CancellationToken cancellationToken)
    {
        var documents = new Dictionary<string, (FilePathWrapper Path, Document Document)>(StringComparer.OrdinalIgnoreCase);
        var edits = new Dictionary<string, Dictionary<TextSpan, string>>(StringComparer.OrdinalIgnoreCase);
        var usings = new Dictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);

        void Add(Edit edit, Document document)
        {
            documents.TryAdd(edit.Path.Absolute, (edit.Path, document));
            if (!edits.TryGetValue(edit.Path.Absolute, out var spans))
            {
                edits[edit.Path.Absolute] = spans = [];
            }

            spans[edit.Span] = edit.NewText;
        }

        void Require(string path, string namespaceName)
        {
            if (!usings.TryGetValue(path, out var names))
            {
                usings[path] = names = new SortedSet<string>(StringComparer.Ordinal);
            }

            names.Add(namespaceName);
        }

        foreach (var candidate in accepted)
        {
            foreach (var edit in candidate.Edits)
            {
                Add(edit, declaringDocument);
            }

            if (candidate.WritesThrow)
            {
                Require(declaringPath.Absolute, ThrowNamespace);
            }

            foreach (var forwarder in candidate.References.Where(r => r.LoggerExpression is not null))
            {
                var text = await forwarder.Document.GetTextAsync(cancellationToken);
                var call = text.ToString(forwarder.Span);
                var label = SymbolDisplay.FormatLiteral(candidate.Label, quote: true);
                Add(new Edit(forwarder.Path, forwarder.Span, $"ToolCall.RunAsync({label}, {forwarder.LoggerExpression}, () => {call})"), forwarder.Document);
                Require(forwarder.Path.Absolute, RunnerNamespace);
            }
        }

        var changes = new Dictionary<FilePathWrapper, string>();
        foreach (var (key, (path, document)) in documents)
        {
            var text = await document.GetTextAsync(cancellationToken);
            var textChanges = edits[key].Select(e => new TextChange(e.Key, e.Value)).ToList();
            if (usings.TryGetValue(key, out var names)
                && await document.GetSyntaxRootAsync(cancellationToken) is CompilationUnitSyntax unit)
            {
                var eol = await _workspaceManager.ResolveEolAsync(document, cancellationToken);
                if (UsingInsertion(unit, names, eol) is { } insertion)
                {
                    textChanges.Add(insertion);
                }
            }

            var changed = text.WithChanges(textChanges.OrderBy(c => c.Span.Start).ThenBy(c => c.Span.Length));
            changes[path] = SpliceEmptiedTries(changed, (CSharpParseOptions?)document.Project.ParseOptions, cancellationToken).ToString();
        }

        return changes;
    }

    private static TextChange? UsingInsertion(CompilationUnitSyntax unit, IEnumerable<string> names, string eol)
    {
        var present = unit.DescendantNodes().OfType<UsingDirectiveSyntax>()
            .Where(u => u.Alias is null && u.StaticKeyword.IsKind(SyntaxKind.None))
            .Select(u => u.Name?.ToString())
            .ToHashSet();
        var lines = string.Concat(names.Where(n => !present.Contains(n)).Select(n => $"using {n};{eol}"));
        if (lines.Length == 0)
        {
            return null;
        }

        return unit.Usings.Count > 0
            ? new TextChange(new TextSpan(unit.Usings[^1].FullSpan.End, 0), lines)
            : new TextChange(new TextSpan(unit.Members.Count > 0 ? unit.Members[0].SpanStart : 0, 0), lines + eol);
    }

    // Source that compiled has no try without a catch or finally, so any such try is one whose catch was deleted.
    private static SourceText SpliceEmptiedTries(SourceText text, CSharpParseOptions? options, CancellationToken cancellationToken)
    {
        while (true)
        {
            var root = CSharpSyntaxTree.ParseText(text, options, cancellationToken: cancellationToken).GetRoot(cancellationToken);
            // The parser gives a try with neither clause a synthetic finally whose keyword is missing.
            var emptied = root.DescendantNodes().OfType<TryStatementSyntax>()
                .FirstInOrderOrDefault(t => t.Catches.Count == 0 && (t.Finally is null || t.Finally.FinallyKeyword.IsMissing));
            if (emptied is null)
            {
                return text;
            }

            text = text.WithChanges(Splice(emptied, text, root));
        }
    }

    // Replaces the try with its block's statements; falls back to keeping the braces when the layout is unusual.
    private static TextChange Splice(TryStatementSyntax statement, SourceText text, SyntaxNode root)
    {
        var block = statement.Block;
        var tryLine = text.Lines.GetLineFromPosition(statement.TryKeyword.SpanStart);
        var openLine = text.Lines.GetLineFromPosition(block.OpenBraceToken.SpanStart);
        var closeLine = text.Lines.GetLineFromPosition(block.CloseBraceToken.SpanStart);

        if (statement.Parent is BlockSyntax or SwitchSectionSyntax
            && tryLine.ToString().Trim() == "try"
            && openLine.LineNumber == tryLine.LineNumber + 1
            && openLine.ToString().Trim() == "{"
            && closeLine.ToString().Trim() == "}")
        {
            var inner = text.Lines.Skip(openLine.LineNumber + 1).Take(closeLine.LineNumber - openLine.LineNumber - 1).ToList();
            var first = inner.FirstInOrderOrDefault(l => !string.IsNullOrWhiteSpace(l.ToString()));
            var dedent = first.Text is null ? 0 : Indent(first.ToString()) - Indent(tryLine.ToString());
            var spliced = string.Concat(inner.Select(line =>
            {
                var content = text.ToString(line.SpanIncludingLineBreak);
                return dedent > 0 && Indent(line.ToString()) >= dedent && !IsInsideString(root, line.Start)
                    ? content[dedent..]
                    : content;
            }));
            return new TextChange(TextSpan.FromBounds(tryLine.Start, closeLine.EndIncludingLineBreak), spliced);
        }

        var between = TextSpan.FromBounds(statement.TryKeyword.Span.End, block.OpenBraceToken.SpanStart);
        var end = string.IsNullOrWhiteSpace(text.ToString(between)) ? between.End : between.Start;
        return new TextChange(TextSpan.FromBounds(statement.TryKeyword.SpanStart, end), string.Empty);
    }

    // Splicing widens the scope of the try block's locals to the rest of the enclosing block.
    private static bool CanSplice(TryStatementSyntax statement, SemanticModel model)
    {
        var siblings = statement.Parent switch
        {
            BlockSyntax block => block.Statements,
            SwitchSectionSyntax section => section.Statements,
            _ => default,
        };
        var following = siblings.SkipWhile(s => s != statement).Skip(1).ToList();
        if (following.Count == 0)
        {
            return true;
        }

        if (statement.Block.Statements.OfType<LocalDeclarationStatementSyntax>().Any(l => !l.UsingKeyword.IsKind(SyntaxKind.None)))
        {
            return false;
        }

        var declared = statement.Block.DescendantNodes().Select(n => n switch
        {
            VariableDeclaratorSyntax variable => variable.Identifier.Text,
            SingleVariableDesignationSyntax designation => designation.Identifier.Text,
            _ => null,
        }).OfType<string>().ToHashSet();

        // A later use of a same-named member would silently bind to the local instead.
        return !following.SelectMany(s => s.DescendantNodes().OfType<IdentifierNameSyntax>())
            .Any(id => declared.Contains(id.Identifier.Text)
                && !(id.Parent is MemberAccessExpressionSyntax access && access.Name == id)
                && model.GetSymbolInfo(id).Symbol is IFieldSymbol or IPropertySymbol or IMethodSymbol);
    }

    // A catch-all may be deleted only when all it does is log, map the exception and return that error.
    private static bool TryMatchDeletableCatch(CatchClauseSyntax clause, SemanticModel model, INamedTypeSymbol envelope, out string label)
    {
        label = string.Empty;
        if (clause.Declaration is null || model.GetDeclaredSymbol(clause.Declaration) is not { } exception)
        {
            return false;
        }

        var span = DeletionSpan(clause);
        var trivia = clause.CatchKeyword.GetPreviousToken().TrailingTrivia.Concat(clause.DescendantTrivia())
            .Where(t => t.SpanStart >= span.Start && t.SpanStart < span.End);
        if (trivia.Any(t => IsComment(t) || t.IsDirective))
        {
            return false;
        }

        var statements = clause.Block.Statements;
        if (statements.Count == 0 || statements[^1] is not ReturnStatementSyntax { Expression: { } returned })
        {
            return false;
        }

        ISymbol? local = null;
        ExpressionSyntax? mapping = null;
        foreach (var statement in statements.Take(statements.Count - 1))
        {
            if (IsLogCall(statement, model))
            {
                continue;
            }

            if (local is not null
                || statement is not LocalDeclarationStatementSyntax { Declaration.Variables: [{ Initializer.Value: { } initial } variable] })
            {
                return false;
            }

            local = model.GetDeclaredSymbol(variable);
            mapping = initial;
        }

        if (!TryReadEnvelope(returned, model, envelope, out var isError, out var value) || !isError)
        {
            return false;
        }

        if (local is null)
        {
            mapping = value;
        }
        else if (value is not IdentifierNameSyntax used || !SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(used).Symbol, local))
        {
            return false;
        }

        if (mapping is not InvocationExpressionSyntax invocation
            || model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol { Name: "ToResultError", ContainingType.Name: "ToolErrorMapper" })
        {
            return false;
        }

        var arguments = invocation.ArgumentList.Arguments;
        if (arguments.Count < 2 || arguments.Any(a => a.NameColon is not null)
            || !SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(arguments[0].Expression).Symbol, exception)
            || model.GetConstantValue(arguments[^1].Expression) is not { HasValue: true, Value: string constant })
        {
            return false;
        }

        label = constant;
        return true;
    }

    private static bool IsLogCall(StatementSyntax statement, SemanticModel model) =>
        statement is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } invocation }
        && access.Name.Identifier.Text.StartsWith("Log", StringComparison.Ordinal)
        && IsLogger(model.GetTypeInfo(access.Expression).Type)
        && !invocation.ArgumentList.DescendantNodes().Any(n => n is AssignmentExpressionSyntax or AwaitExpressionSyntax
            || n.IsKind(SyntaxKind.PreIncrementExpression) || n.IsKind(SyntaxKind.PostIncrementExpression)
            || n.IsKind(SyntaxKind.PreDecrementExpression) || n.IsKind(SyntaxKind.PostDecrementExpression));

    // Accepts exactly: SuccessData with a literal IsError = false, or ErrorData with IsError = true or omitted.
    private static bool TryReadEnvelope(
        ExpressionSyntax expression, SemanticModel model, INamedTypeSymbol envelope, out bool isError, out ExpressionSyntax value)
    {
        isError = false;
        value = expression;
        if (expression is not BaseObjectCreationExpressionSyntax { Initializer: { } initializer } creation
            || creation.ArgumentList is { Arguments.Count: > 0 }
            || !SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(creation).Type, envelope))
        {
            return false;
        }

        ExpressionSyntax? flag = null;
        ExpressionSyntax? success = null;
        ExpressionSyntax? error = null;
        foreach (var member in initializer.Expressions)
        {
            if (member is not AssignmentExpressionSyntax { Left: IdentifierNameSyntax name, Right: var right }
                || right is InitializerExpressionSyntax)
            {
                return false;
            }

            switch (name.Identifier.Text)
            {
                case "IsError" when flag is null:
                    flag = right;
                    break;
                case "SuccessData" when success is null:
                    success = right;
                    break;
                case "ErrorData" when error is null:
                    error = right;
                    break;
                default:
                    return false;
            }
        }

        if (success is not null && error is null && flag?.IsKind(SyntaxKind.FalseLiteralExpression) == true)
        {
            value = success;
            return true;
        }

        if (error is not null && success is null && (flag is null || flag.IsKind(SyntaxKind.TrueLiteralExpression)))
        {
            isError = true;
            value = error;
            return true;
        }

        return false;
    }

    private static bool IsErrorValue(ExpressionSyntax value, SemanticModel model) =>
        model.GetTypeInfo(value).Type is { } type && FullName(type) == ErrorTypeFullName
        && model.GetConstantValue(value is PostfixUnaryExpressionSyntax suppressed ? suppressed.Operand : value) is not { HasValue: true, Value: null };

    // An envelope used only as the receiver of a member access is not itself part of the payload.
    private static bool HoldsEnvelope(ExpressionSyntax value, SemanticModel model) =>
        value.DescendantNodesAndSelf(n => n is not AnonymousFunctionExpressionSyntax)
            .OfType<ExpressionSyntax>()
            .Where(e => e is not TypeSyntax || e is IdentifierNameSyntax)
            .Any(e => IsEnvelope(model.GetTypeInfo(e).Type)
                && !(e.Parent is MemberAccessExpressionSyntax access && access.Expression == e)
                && !(e.Parent is ConditionalAccessExpressionSyntax conditional && conditional.Expression == e));

    private static bool TakesCarriedThrow(CatchClauseSyntax clause, SemanticModel model)
    {
        if (clause.Declaration is null)
        {
            return true;
        }

        var type = model.GetTypeInfo(clause.Declaration.Type).Type;
        return type is null || FullName(type) is "System.Exception" or ThrowNamespace + ".SentinelException"
            or ThrowNamespace + "." + nameof(ResultErrorException);
    }

    private static bool IsCatchAll(CatchClauseSyntax clause, SemanticModel model) =>
        clause.Declaration is null
        || (model.GetTypeInfo(clause.Declaration.Type).Type is { } type && FullName(type) == "System.Exception");

    private static InvocationExpressionSyntax? AwaitedInvocation(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        if (expression is not AwaitExpressionSyntax { Expression: InvocationExpressionSyntax invocation })
        {
            return null;
        }

        return invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "ConfigureAwait", Expression: InvocationExpressionSyntax inner }
            ? inner
            : invocation;
    }

    // The method's own nodes: nothing inside a lambda or a local function, which return on their own behalf.
    private static IEnumerable<T> OwnNodes<T>(SyntaxNode scope) where T : SyntaxNode =>
        scope.DescendantNodes(n => n is not AnonymousFunctionExpressionSyntax and not LocalFunctionStatementSyntax).OfType<T>();

    // The try statements, inside the method, whose catches would see an exception thrown by this node.
    private static IEnumerable<TryStatementSyntax> TriesProtecting(SyntaxNode node, MethodDeclarationSyntax method) =>
        node.Ancestors().TakeWhile(a => a != method).OfType<TryStatementSyntax>().Where(t => t.Block.Span.Contains(node.Span));

    private static TextSpan DeletionSpan(CatchClauseSyntax clause) =>
        TextSpan.FromBounds(clause.CatchKeyword.GetPreviousToken().Span.End, clause.Span.End);

    // Continuation lines of the kept expression move left by as much as its first line did.
    private static string Reindent(ExpressionSyntax value, ReturnStatementSyntax statement, SourceText text)
    {
        var shift = Indent(text.Lines.GetLineFromPosition(value.SpanStart).ToString())
            - Indent(text.Lines.GetLineFromPosition(statement.SpanStart).ToString());
        if (shift <= 0)
        {
            return text.ToString(value.Span);
        }

        var root = value.SyntaxTree.GetRoot();
        var firstLine = text.Lines.GetLineFromPosition(value.SpanStart).LineNumber;
        var lastLine = text.Lines.GetLineFromPosition(value.Span.End).LineNumber;
        return string.Concat(Enumerable.Range(firstLine, lastLine - firstLine + 1).Select(number =>
        {
            var line = text.Lines[number];
            var start = Math.Max(line.Start, value.SpanStart);
            var content = text.ToString(TextSpan.FromBounds(start, Math.Min(line.EndIncludingLineBreak, value.Span.End)));
            return number != firstLine && Indent(line.ToString()) >= shift && !IsInsideString(root, line.Start)
                ? content[shift..]
                : content;
        }));
    }

    // Comments inside the replaced statement but outside the kept expression would otherwise be dropped.
    private static string HoistedComments(ReturnStatementSyntax statement, ExpressionSyntax value, SourceText text)
    {
        var comments = statement.DescendantTrivia()
            .Where(t => IsComment(t) && statement.Span.Contains(t.Span) && !value.Span.Contains(t.Span))
            .ToList();
        if (comments.Count == 0)
        {
            return string.Empty;
        }

        var line = text.Lines.GetLineFromPosition(statement.SpanStart);
        var indent = line.ToString()[..Indent(line.ToString())];
        var eol = text.ToString(TextSpan.FromBounds(line.End, line.EndIncludingLineBreak));
        return string.Concat(comments.Select(c => c.ToString() + eol + indent));
    }

    private static bool IsInsideString(SyntaxNode root, int position)
    {
        var token = root.FindToken(position);
        return (token.SpanStart < position && position < token.Span.End)
            || token.Parent?.AncestorsAndSelf().OfType<InterpolatedStringExpressionSyntax>()
                .Any(s => s.SpanStart < position && position < s.Span.End) == true;
    }

    private static int Indent(string line) => line.Length - line.TrimStart().Length;

    private static bool IsComment(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
        || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    private static bool IsEnvelope(ITypeSymbol? type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.Name == EnvelopeTypeName && current.ContainingNamespace?.ToDisplayString() == EnvelopeNamespace)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ReturnsEnvelope(ITypeSymbol type) =>
        IsEnvelope(type)
        || (type is INamedTypeSymbol { Name: "Task" or "ValueTask", TypeArguments: [var result] } && IsEnvelope(result));

    private static bool IsTaskOfSingleArgumentEnvelope(ITypeSymbol type, out INamedTypeSymbol envelope)
    {
        if (type is INamedTypeSymbol { Name: "Task", TypeArguments: [INamedTypeSymbol { Name: EnvelopeTypeName, Arity: 1 } result] }
            && IsEnvelope(result))
        {
            envelope = result;
            return true;
        }

        envelope = null!;
        return false;
    }

    private static bool ImplementsInterfaceMember(IMethodSymbol method) =>
        method.ContainingType.AllInterfaces
            .SelectMany(i => i.GetMembers(method.Name))
            .Any(m => SymbolEqualityComparer.Default.Equals(method.ContainingType.FindImplementationForInterfaceMember(m), method));

    private static bool IsLogger(ITypeSymbol? type) => type is { Name: "ILogger", TypeKind: TypeKind.Interface };

    private static string FullName(ITypeSymbol type) => $"{type.ContainingNamespace?.ToDisplayString()}.{type.MetadataName}";

    private static int LineOf(SyntaxToken token) => token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    private FilePathWrapper PathOf(Document document) =>
        new(document.FilePath ?? document.Name, _workspaceManager.GetSolutionRoot());

    private sealed class Candidate(MethodDeclarationSyntax declaration, IMethodSymbol symbol)
    {
        public MethodDeclarationSyntax Declaration { get; } = declaration;
        public IMethodSymbol Symbol { get; } = symbol;
        public ResultUnwrapRefusalReason? Refusal { get; set; }
        public string Label { get; set; } = string.Empty;
        public bool WritesThrow { get; set; }
        public List<Edit> Edits { get; } = [];
        public List<TextSpan> KeptCalls { get; } = [];
        public List<ISymbol> Helpers { get; } = [];
        public List<Reference> References { get; } = [];
    }

    private sealed class Edit(FilePathWrapper path, TextSpan span, string newText)
    {
        public FilePathWrapper Path { get; } = path;
        public TextSpan Span { get; } = span;
        public string NewText { get; } = newText;
    }

    // A use of a candidate method; LoggerExpression is set only when the use is a pure forwarder.
    private sealed class Reference(FilePathWrapper path, TextSpan span, Document document, string? loggerExpression)
    {
        public FilePathWrapper Path { get; } = path;
        public TextSpan Span { get; } = span;
        public Document Document { get; } = document;
        public string? LoggerExpression { get; } = loggerExpression;
    }
}

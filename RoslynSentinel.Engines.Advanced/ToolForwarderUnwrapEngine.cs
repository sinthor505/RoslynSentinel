using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Advanced.Meta;

/// <summary>
/// Meta-tool engine for this repository's own conventions: plans the conversion of [McpServerTool] ToolCall
/// forwarders into plain returns and the wrapping of awaited test call sites in TestCall.Run.
/// </summary>
public class ToolForwarderUnwrapEngine
{
    // The envelope and the runner are matched by name: an engine must not reference Common's envelope or Tools.Core.
    // TODO: these helpers are copies of private ones in ResultUnwrapEngine; unify them when that file is next touched.
    private const string EnvelopeNamespace = "RoslynSentinel.Common";
    private const string EnvelopeTypeName = "SentinelCallToolResult";
    private const string RunnerNamespace = "RoslynSentinel.Tools.Core";

    private readonly IWorkspaceManager _workspaceManager;

    public ToolForwarderUnwrapEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// Plans the unwrap for a class. A null methodNames means every method of the class that returns the result
    /// envelope. The engine takes no error policy: it always returns every acceptable method's change, every refusal,
    /// and the test call sites it wraps or lists as manual.
    /// </summary>
    public async Task<ToolForwarderUnwrapPlan> PlanAsync(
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

        // TODO: parts of a partial class declared in other files are not scanned; run the tool once per file.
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

        foreach (var candidate in selected)
        {
            candidate.Refusal = Analyze(candidate, model, declaringPath, cancellationToken);
        }

        foreach (var candidate in selected.Where(c => c.Refusal is null))
        {
            await CollectReferencesAsync(candidate, solution, cancellationToken);
        }

        // A tool of the same class that only forwards to a converted one is retyped as a delegator, not refused.
        // TODO: the callers of a delegator are not retyped or checked (one level only); the compile check rejects a break.
        var delegatorSymbols = selected.Where(c => c.Refusal is null)
            .SelectMany(c => c.Delegators)
            .Select(d => (ISymbol)d.Symbol.OriginalDefinition)
            .ToHashSet(SymbolEqualityComparer.Default);
        foreach (var forwarding in selected.Where(c => c.Refusal == ResultUnwrapRefusalReason.NoToolCall
            && delegatorSymbols.Contains(c.Symbol.OriginalDefinition)))
        {
            forwarding.Refusal = null;
            forwarding.IsDelegator = true;
        }

        var accepted = selected.Where(c => c.Refusal is null && !c.IsDelegator).ToList();
        refused.AddRange(selected.Where(c => c.Refusal is not null).Select(c =>
            new ResultUnwrapRefusal(declaringPath, c.Declaration.Identifier.Text, c.Refusal!.Value, LineOf(c.Declaration.Identifier))));

        var converted = accepted.Select(c => c.Declaration.Identifier.Text).ToList();
        converted.AddRange(accepted.SelectMany(c => c.Delegators)
            .Select(d => $"{d.Symbol.ContainingType.Name}.{d.Symbol.Name}")
            .Distinct());

        var changes = await BuildChangesAsync(accepted, document, cancellationToken);
        var notes = await UnusedLoggerNotesAsync(model.GetDeclaredSymbol(type.Node, cancellationToken), accepted, document, solution, cancellationToken);

        // TODO: slice 3C fills Wrapped and Manual with the test-project call-site pass.
        return new ToolForwarderUnwrapPlan(changes, converted, refused, [], [], notes);
    }

    // Everything that can be decided from the method itself. Records the edits and returns null when acceptable.
    private static ResultUnwrapRefusalReason? Analyze(
        Candidate candidate, SemanticModel model, FilePathWrapper path, CancellationToken cancellationToken)
    {
        var declaration = candidate.Declaration;
        var symbol = candidate.Symbol;

        if (!IsTaskOfSingleArgumentEnvelope(symbol.ReturnType) && !IsSingleArgumentEnvelope(symbol.ReturnType))
        {
            return ResultUnwrapRefusalReason.ReturnShapeNotSupported;
        }

        if (IsRetypeBlocked(symbol, declaration) || (declaration.Body?.ContainsDirectives ?? false))
        {
            return ResultUnwrapRefusalReason.UnsupportedMethodShape;
        }

        if (symbol.IsAsync)
        {
            return ResultUnwrapRefusalReason.NoToolCall;
        }

        ExpressionSyntax bodyExpression;
        var block = declaration.Body;
        ReturnStatementSyntax? returnStatement = null;
        if (declaration.ExpressionBody is { } arrow)
        {
            bodyExpression = arrow.Expression;
        }
        else if (block is not null)
        {
            if (block.Statements.Count != 1)
            {
                return ResultUnwrapRefusalReason.OtherStatements;
            }

            if (block.Statements[0] is not ReturnStatementSyntax { Expression: { } returned } statement)
            {
                return ResultUnwrapRefusalReason.NoToolCall;
            }

            returnStatement = statement;
            bodyExpression = returned;
        }
        else
        {
            return ResultUnwrapRefusalReason.UnsupportedMethodShape;
        }

        if (StripParentheses(bodyExpression) is not InvocationExpressionSyntax call
            || model.GetSymbolInfo(call, cancellationToken).Symbol is not IMethodSymbol { TypeArguments.Length: 1 } runner
            || !IsToolCallRunner(runner)
            || call.ArgumentList.Arguments is not [_, _, { NameColon: null, Expression: ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 0 } lambda }])
        {
            return ResultUnwrapRefusalReason.NoToolCall;
        }

        var isAsyncLambda = lambda.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword);
        ExpressionSyntax value;
        if (lambda.Block is { } lambdaBlock)
        {
            if (lambdaBlock.Statements is not [ReturnStatementSyntax { Expression: { } lambdaReturn }])
            {
                return isAsyncLambda ? ResultUnwrapRefusalReason.AsyncLambdaWithStatements : ResultUnwrapRefusalReason.OtherStatements;
            }

            value = lambdaReturn;
        }
        else
        {
            value = lambda.ExpressionBody!;
        }

        // `async () => await x` becomes `x` when x is already Task<T>; when the types differ (an object payload fed by
        // a more specific task, ValueTask, ConfigureAwait) the method itself becomes async and awaits.
        ExpressionSyntax kept;
        var needsAsync = false;
        if (isAsyncLambda)
        {
            if (StripParentheses(value) is not AwaitExpressionSyntax awaited)
            {
                return ResultUnwrapRefusalReason.ReturnShapeNotSupported;
            }

            if (IsTaskOf(model.GetTypeInfo(awaited.Expression, cancellationToken).Type, runner.TypeArguments[0]))
            {
                kept = awaited.Expression;
            }
            else
            {
                kept = awaited;
                needsAsync = true;
            }
        }
        else
        {
            kept = value;
        }

        // Comments or directives of the dropped ToolCall wrapper would be lost silently.
        if (call.DescendantTrivia().Any(t => call.Span.Contains(t.Span) && (IsComment(t) || t.IsDirective) && !kept.Span.Contains(t.Span)))
        {
            return ResultUnwrapRefusalReason.UnsupportedMethodShape;
        }

        if (RetypeEdit(declaration, path) is not { } retype)
        {
            return ResultUnwrapRefusalReason.UnsupportedMethodShape;
        }

        var text = declaration.SyntaxTree.GetText(cancellationToken);
        var newBody = text.ToString(kept.Span);
        TextSpan bodySpan;
        string bodyText;
        if (block is not null && returnStatement is not null)
        {
            var previous = block.GetFirstToken().GetPreviousToken();
            var blockIsPlain = !previous.IsKind(SyntaxKind.None)
                && string.IsNullOrWhiteSpace(text.ToString(TextSpan.FromBounds(previous.Span.End, block.SpanStart)))
                && !block.DescendantTrivia().Any(t => block.Span.Contains(t.Span) && (IsComment(t) || t.IsDirective) && !kept.Span.Contains(t.Span));
            if (blockIsPlain)
            {
                bodySpan = TextSpan.FromBounds(previous.Span.End, block.Span.End);
                bodyText = " => " + newBody + ";";
            }
            else
            {
                bodySpan = returnStatement.Expression!.Span;
                bodyText = newBody;
            }
        }
        else
        {
            bodySpan = declaration.ExpressionBody!.Expression.Span;
            bodyText = newBody;
        }

        candidate.Edits.Add(retype);
        if (needsAsync)
        {
            candidate.Edits.Add(new Edit(path, new TextSpan(declaration.ReturnType.SpanStart, 0), "async "));
        }

        candidate.Edits.Add(new Edit(path, bodySpan, bodyText));
        candidate.ReplacedSpans.Add(bodySpan);
        return null;
    }

    // The envelope type argument becomes the whole return type (sync) or the task's argument (async).
    private static Edit? RetypeEdit(MethodDeclarationSyntax declaration, FilePathWrapper path)
    {
        var returnType = declaration.ReturnType;
        var name = returnType is QualifiedNameSyntax qualified ? qualified.Right : returnType as SimpleNameSyntax;
        if (name is not GenericNameSyntax { TypeArgumentList.Arguments: [var first] } generic)
        {
            return null;
        }

        if (generic.Identifier.Text != "Task")
        {
            return new Edit(path, returnType.Span, first.ToString());
        }

        var envelopeName = first is QualifiedNameSyntax qualifiedEnvelope ? qualifiedEnvelope.Right : first as SimpleNameSyntax;
        return envelopeName is GenericNameSyntax { TypeArgumentList.Arguments: [var payload] }
            ? new Edit(path, first.Span, payload.ToString())
            : null;
    }

    private static bool IsRetypeBlocked(IMethodSymbol symbol, MethodDeclarationSyntax declaration) =>
        symbol.IsVirtual || symbol.IsOverride || symbol.IsAbstract || symbol.IsExtern
        || declaration.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword) || m.IsKind(SyntaxKind.NewKeyword))
        || declaration.ExplicitInterfaceSpecifier is not null
        || ImplementsInterfaceMember(symbol);

    private async Task CollectReferencesAsync(Candidate candidate, Solution solution, CancellationToken cancellationToken)
    {
        var references = await SymbolFinder.FindReferencesAsync(candidate.Symbol, solution, cancellationToken);
        foreach (var location in references.SelectMany(r => r.Locations))
        {
            var document = location.Document;

            // The test-project call-site pass is slice 3C; a test call neither blocks nor gets rewritten here.
            if (TestProjectDetector.IsTestProject(document.Project))
            {
                continue;
            }

            var root = await document.GetSyntaxRootAsync(cancellationToken);
            var model = await document.GetSemanticModelAsync(cancellationToken);
            if (root is null || model is null || document is SourceGeneratedDocument)
            {
                candidate.Refusal = ResultUnwrapRefusalReason.EnvelopeReadByCaller;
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

            // A method-group use, or any call whose result is read, needs the envelope.
            if (target?.Parent is not InvocationExpressionSyntax invocation || invocation.Expression != target
                || AsDelegator(invocation, document, model, cancellationToken) is not { } delegator)
            {
                candidate.Refusal = ResultUnwrapRefusalReason.EnvelopeReadByCaller;
                return;
            }

            candidate.Delegators.Add(delegator);
        }
    }

    // A method whose whole body forwards the call (`=> x.M()`, `=> await x.M()`, `return x.M();`) with the same envelope type.
    private Delegator? AsDelegator(InvocationExpressionSyntax invocation, Document document, SemanticModel model, CancellationToken cancellationToken)
    {
        SyntaxNode forwarded = invocation.Parent is AwaitExpressionSyntax awaited ? awaited : invocation;
        var method = forwarded.Parent switch
        {
            ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax arrowOwner } => arrowOwner,
            ReturnStatementSyntax { Parent: BlockSyntax { Statements.Count: 1, Parent: MethodDeclarationSyntax blockOwner } } => blockOwner,
            _ => null,
        };
        if (method is null || model.GetDeclaredSymbol(method, cancellationToken) is not { } symbol
            || !(IsTaskOfSingleArgumentEnvelope(symbol.ReturnType) || IsSingleArgumentEnvelope(symbol.ReturnType))
            || !SymbolEqualityComparer.Default.Equals(symbol.ReturnType, model.GetTypeInfo(invocation, cancellationToken).Type)
            || IsRetypeBlocked(symbol, method))
        {
            return null;
        }

        var path = PathOf(document);
        return RetypeEdit(method, path) is { } edit ? new Delegator(path, document, symbol, edit) : null;
    }

    private async Task<IReadOnlyDictionary<FilePathWrapper, string>> BuildChangesAsync(
        List<Candidate> accepted, Document declaringDocument, CancellationToken cancellationToken)
    {
        var documents = new Dictionary<string, (FilePathWrapper Path, Document Document)>(StringComparer.OrdinalIgnoreCase);
        var edits = new Dictionary<string, Dictionary<TextSpan, string>>(StringComparer.OrdinalIgnoreCase);

        void Add(Edit edit, Document document)
        {
            documents.TryAdd(edit.Path.Absolute, (edit.Path, document));
            if (!edits.TryGetValue(edit.Path.Absolute, out var spans))
            {
                edits[edit.Path.Absolute] = spans = [];
            }

            spans[edit.Span] = edit.NewText;
        }

        foreach (var candidate in accepted)
        {
            foreach (var edit in candidate.Edits)
            {
                Add(edit, declaringDocument);
            }

            foreach (var delegator in candidate.Delegators)
            {
                Add(delegator.Edit, delegator.Document);
            }
        }

        var changes = new Dictionary<FilePathWrapper, string>();
        foreach (var (key, (path, document)) in documents)
        {
            var text = await document.GetTextAsync(cancellationToken);
            var textChanges = edits[key].Select(e => new TextChange(e.Key, e.Value)).OrderBy(c => c.Span.Start).ThenBy(c => c.Span.Length);
            changes[path] = text.WithChanges(textChanges).ToString();
        }

        return changes;
    }

    // A logger field whose every use sat inside a replaced body is reported, never deleted. The constructor assignment is not a use.
    private static async Task<IReadOnlyList<string>> UnusedLoggerNotesAsync(
        ISymbol? classSymbol, List<Candidate> accepted, Document declaringDocument, Solution solution, CancellationToken cancellationToken)
    {
        var notes = new List<string>();
        if (classSymbol is not INamedTypeSymbol type || accepted.Count == 0)
        {
            return notes;
        }

        var replaced = accepted.SelectMany(c => c.ReplacedSpans).ToList();
        foreach (var field in type.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsImplicitlyDeclared && IsLogger(f.Type)))
        {
            var remaining = 0;
            var removed = 0;
            var references = await SymbolFinder.FindReferencesAsync(field, solution, cancellationToken);
            foreach (var location in references.SelectMany(r => r.Locations))
            {
                var span = location.Location.SourceSpan;
                if (string.Equals(location.Document.FilePath, declaringDocument.FilePath, StringComparison.OrdinalIgnoreCase)
                    && replaced.Any(r => r.Contains(span)))
                {
                    removed++;
                    continue;
                }

                var root = await location.Document.GetSyntaxRootAsync(cancellationToken);
                var node = root?.FindNode(span, getInnermostNodeForTie: true);
                if (!(node?.Parent is AssignmentExpressionSyntax assignment && assignment.Left == node))
                {
                    remaining++;
                }
            }

            if (removed > 0 && remaining == 0)
            {
                notes.Add($"{type.Name}: field '{field.Name}' has no uses left after the rewrite; remove it and its constructor assignment.");
            }
        }

        return notes;
    }

    private static ExpressionSyntax StripParentheses(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }

    private static bool IsToolCallRunner(IMethodSymbol method) =>
        method.Name is "Run" or "RunAsync"
        && method.ContainingType is { Name: "ToolCall" } owner
        && owner.ContainingNamespace?.ToDisplayString() == RunnerNamespace;

    private static bool IsTaskOf(ITypeSymbol? type, ITypeSymbol payload) =>
        type is INamedTypeSymbol { Name: "Task", TypeArguments: [var argument] }
        && SymbolEqualityComparer.Default.Equals(argument, payload);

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

    private static bool IsSingleArgumentEnvelope(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: EnvelopeTypeName, Arity: 1 } && IsEnvelope(type);

    private static bool IsTaskOfSingleArgumentEnvelope(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: "Task", TypeArguments: [var result] } && IsSingleArgumentEnvelope(result);

    private static bool ImplementsInterfaceMember(IMethodSymbol method) =>
        method.ContainingType.AllInterfaces
            .SelectMany(i => i.GetMembers(method.Name))
            .Any(m => SymbolEqualityComparer.Default.Equals(method.ContainingType.FindImplementationForInterfaceMember(m), method));

    private static bool IsLogger(ITypeSymbol? type) => type is { Name: "ILogger", TypeKind: TypeKind.Interface };

    private static int LineOf(SyntaxToken token) => token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    private FilePathWrapper PathOf(Document document) =>
        new(document.FilePath ?? document.Name, _workspaceManager.GetSolutionRoot());

    private sealed class Candidate(MethodDeclarationSyntax declaration, IMethodSymbol symbol)
    {
        public MethodDeclarationSyntax Declaration { get; } = declaration;
        public IMethodSymbol Symbol { get; } = symbol;
        public ResultUnwrapRefusalReason? Refusal
        {
            get; set;
        }
        public bool IsDelegator
        {
            get; set;
        }
        public List<Edit> Edits { get; } = [];
        public List<TextSpan> ReplacedSpans { get; } = [];
        public List<Delegator> Delegators { get; } = [];
    }

    private sealed class Edit(FilePathWrapper path, TextSpan span, string newText)
    {
        public FilePathWrapper Path { get; } = path;
        public TextSpan Span { get; } = span;
        public string NewText { get; } = newText;
    }

    // A method of another class that only forwards to a converted one; its return type is unwrapped by Edit.
    private sealed class Delegator(FilePathWrapper path, Document document, IMethodSymbol symbol, Edit edit)
    {
        public FilePathWrapper Path { get; } = path;
        public Document Document { get; } = document;
        public IMethodSymbol Symbol { get; } = symbol;
        public Edit Edit { get; } = edit;
    }
}

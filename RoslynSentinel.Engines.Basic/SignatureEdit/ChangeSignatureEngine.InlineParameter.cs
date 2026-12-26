using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Operations;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.Basic.SignatureEdit;

/// <summary>
/// The constant-parameter case of a signature change: the call sites are checked here, then the removal runs through the same
/// planner as ChangeSignature with one extra rewrite of the target's body, so it is one change.
/// </summary>
public partial class ChangeSignatureEngine : IConstantParameterInliner
{
    public async Task<InlinedParameterChange> InlineConstantParameterAsync(FilePathWrapper filePath, string methodName, string parameterName, string? containerName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (await document.GetSyntaxRootAsync(cancellationToken) is not CompilationUnitSyntax root || model is null)
        {
            throw new TargetIneligibleException($"Could not load the syntax tree or semantic model for '{filePath}'. Nothing was changed.");
        }

        // A signature entry ("Run(int)") is what a container miss offers as the retry, so it is taken as one here too.
        var signatureEntry = SignatureEntries.IsSignatureEntry(methodName) ? methodName : null;
        var name = signatureEntry is null ? methodName : methodName[..methodName.IndexOf('(')].Trim();
        var found = await FindChangeSignatureTargetAsync(document, root, filePath, name, contextSnippet, lineBefore, lineAfter, cancellationToken, containerName: containerName, signatureEntry: signatureEntry);
        if (found is ConstructorDeclarationSyntax)
        {
            throw new TargetIneligibleException($"'{name}' is a constructor, and a parameter is inlined only into a method. Nothing was changed.");
        }

        if (found is not MethodDeclarationSyntax method || model.GetDeclaredSymbol(method, cancellationToken) is not IMethodSymbol symbol)
        {
            throw MemberRefactoringNotFound.Method(name, root, filePath.ToString());
        }

        var parameter = NameTargetLookup.RequireDeclared<ParameterSyntax>(method.ParameterList, parameterName, p => p.Identifier.ValueText, "parameter", nameof(parameterName), filePath, MissingTargetKinds.Parameter);
        var index = method.ParameterList.Parameters.IndexOf(parameter);
        var parameterSymbol = symbol.Parameters[index];
        var subject = $"parameter '{parameterSymbol.Name}' of '{name}'";

        await RequireSingleDeclarationAsync(solution, symbol, name, cancellationToken);
        RequireInlinableParameter(method, symbol, parameterSymbol, parameter, subject);

        var (representative, callCount) = await RequireSameConstantAsync(solution, symbol, parameterSymbol, parameter, model, subject, cancellationToken);

        SyntaxNode body = (SyntaxNode?)method.Body ?? method.ExpressionBody!.Expression;
        var used = body.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
            .Any(identifier => identifier.Identifier.ValueText == parameterSymbol.Name && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(identifier, cancellationToken).Symbol, parameterSymbol));
        var flow = body is BlockSyntax block ? model.AnalyzeDataFlow(block) : model.AnalyzeDataFlow((ExpressionSyntax)body);
        var reassigned = used && flow is { Succeeded: true } && flow.WrittenInside.Contains(parameterSymbol, SymbolEqualityComparer.Default);

        var position = method.Body is { } statements ? statements.OpenBraceToken.Span.End : method.ExpressionBody!.Expression.SpanStart;
        var constantText = ConstantText(representative, parameterSymbol.Type, model, position, cancellationToken);
        var declaration = $"{parameter.Type!.ToString().Trim()} {parameter.Identifier.Text} = {constantText};";
        var returnsNothing = symbol.ReturnsVoid || symbol.IsAsync && symbol.ReturnType is INamedTypeSymbol { IsGenericType: false };

        var kept = Enumerable.Range(0, symbol.Parameters.Length).Where(i => i != index).Select(i => (SignatureParameterSpec)new ExistingParameterSpec(i)).ToList();
        var changed = await ChangeSignatureCoreAsync(filePath, name, kept, contextSnippet, lineBefore, lineAfter, cancellationToken, ChangeSignatureOldSignature.remove, containerName, signatureEntry, renamedBase: null, singleRemoval: true,
            bodyRewrite: (rewritten, eol) => !used ? rewritten : DeclareLocal(rewritten, declaration, returnsNothing, eol));

        return new InlinedParameterChange
        {
            Outcome = EditOutcome.Modified,
            Changes = changed.Changes,
            ConstantText = constantText,
            CallSiteCount = callCount,
            LocalDeclared = used,
            ParameterReassigned = reassigned
        };
    }

    // TODO: a method with overrides, interface members or a partial pair is refused; each body would need its own local.
    private static async Task RequireSingleDeclarationAsync(Solution solution, IMethodSymbol symbol, string methodName, CancellationToken cancellationToken)
    {
        var hierarchy = await ChangeSignatureHierarchy.FindAsync(solution, symbol, cancellationToken);
        if (hierarchy.Refusal is not null)
        {
            throw new TargetIneligibleException(hierarchy.Refusal);
        }

        // One per path and span: a linked file lists a declaration twice, and two declarations can share a line.
        var declarations = hierarchy.Declarations
            .Select(d => d.ParameterList)
            .DistinctBy(list => (list.SyntaxTree.FilePath, list.Span))
            .Select(list => list.SyntaxTree.GetLineSpan(list.Span, cancellationToken))
            .Select(span => $"{Path.GetFileName(span.Path)}:{span.StartLinePosition.Line + 1}")
            .ToList();
        if (declarations.Count > 1)
        {
            throw new TargetIneligibleException($"'{methodName}' is declared {declarations.Count} times through overrides, interface members or partial parts ({string.Join(", ", declarations.Take(MaxListedSkippedSites))}), and a parameter is inlined only into a method with one declaration. Nothing was changed.");
        }
    }

    private static void RequireInlinableParameter(MethodDeclarationSyntax method, IMethodSymbol symbol, IParameterSymbol parameter, ParameterSyntax syntax, string subject)
    {
        string? reason = null;
        if (method.Body is null && method.ExpressionBody is null)
        {
            reason = "the method has no body to declare a local in";
        }
        else if (parameter.RefKind != RefKind.None)
        {
            reason = "it is passed by reference (ref, out or in), so a local copy is not the same variable";
        }
        else if (parameter.IsParams)
        {
            reason = "it is a params parameter, which takes a varying number of arguments";
        }
        else if (symbol.IsExtensionMethod && parameter.Ordinal == 0)
        {
            reason = "it is the 'this' receiver of an extension method";
        }
        else if (syntax.Type is null || UsesTypeParameter(parameter.Type))
        {
            // TODO: a parameter typed by a type parameter is refused; 'default' could be inlined when inference still works.
            reason = $"its type '{parameter.Type.ToDisplayString()}' uses a type parameter";
        }
        else if (parameter.GetAttributes().Any(a => a.AttributeClass?.Name is "CallerMemberNameAttribute" or "CallerFilePathAttribute" or "CallerLineNumberAttribute" or "CallerArgumentExpressionAttribute"))
        {
            reason = "a caller-information attribute gives each call that omits it a different value";
        }
        else if (symbol.Parameters.Any(other => other.GetAttributes().Any(a => a.AttributeClass?.Name == "CallerArgumentExpressionAttribute"
            && a.ConstructorArguments is [{ Value: string named }] && named == parameter.Name)))
        {
            reason = "another parameter captures its argument text with CallerArgumentExpression";
        }

        if (reason is not null)
        {
            throw new TargetIneligibleException($"Cannot inline {subject}: {reason}. Nothing was changed.");
        }

        static bool UsesTypeParameter(ITypeSymbol type) => type switch
        {
            ITypeParameterSymbol => true,
            IArrayTypeSymbol array => UsesTypeParameter(array.ElementType),
            INamedTypeSymbol named => named.TypeArguments.Any(UsesTypeParameter),
            _ => false
        };
    }

    /// <summary>
    /// Checks every reference in every project that sees the method: each must be a call passing (or omitting, for the default)
    /// the same compile-time constant. Returns one such argument and the call count.
    /// </summary>
    // TODO: reflection and string-based invocation of the method cannot be seen here and are not checked.
    private static async Task<(ConstantArgument Argument, int CallCount)> RequireSameConstantAsync(Solution solution, IMethodSymbol symbol, IParameterSymbol parameter, ParameterSyntax syntax, SemanticModel declarationModel, string subject, CancellationToken cancellationToken)
    {
        var bad = new List<SkippedCallSite>();
        var calls = new List<(SkippedCallSite Site, string Key, ConstantArgument Argument)>();
        var seen = new HashSet<(DocumentId, int)>();
        foreach (var reference in await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken))
        {
            foreach (var location in reference.Locations)
            {
                if (location.IsImplicit || location.Document.FilePath is not { } path || !seen.Add((location.Document.Id, location.Location.SourceSpan.Start)))
                {
                    continue;
                }

                var root = (await location.Document.GetSyntaxRootAsync(cancellationToken))!;
                var model = (await location.Document.GetSemanticModelAsync(cancellationToken))!;
                var line = location.Location.GetLineSpan().StartLinePosition.Line + 1;
                var token = root.FindToken(location.Location.SourceSpan.Start, findInsideTrivia: true);
                if (token.Parent?.AncestorsAndSelf().OfType<CrefSyntax>().Any() == true)
                {
                    continue;
                }

                var call = FindNearestCall(token);
                if (call is InvocationExpressionSyntax possibleNameof && IsNameofInvocation(possibleNameof, model))
                {
                    continue;
                }

                if (call is not InvocationExpressionSyntax invocation || !IsCalleeToken(invocation, token) || model.GetOperation(invocation, cancellationToken) is not IInvocationOperation operation)
                {
                    bad.Add(new SkippedCallSite(path, line, "uses the method without calling it (method group or delegate)"));
                    continue;
                }

                var argument = operation.Arguments.ExactlyOneOrDefault(a => a.Parameter?.Ordinal == parameter.Ordinal);
                ExpressionSyntax? expression;
                var expressionModel = model;
                if (argument is { ArgumentKind: ArgumentKind.Explicit, Syntax: ArgumentSyntax written })
                {
                    expression = written.Expression;
                }
                else if (argument is { ArgumentKind: ArgumentKind.DefaultValue } && parameter.HasExplicitDefaultValue)
                {
                    expression = syntax.Default?.Value;
                    expressionModel = declarationModel;
                }
                else
                {
                    bad.Add(new SkippedCallSite(path, line, "passes no single readable argument for the parameter"));
                    continue;
                }

                var omitted = argument.ArgumentKind == ArgumentKind.DefaultValue;
                if (TryConstantKey(expression, omitted, parameter, expressionModel, cancellationToken, out var key, out var value, out var valueType))
                {
                    calls.Add((new SkippedCallSite(path, line, omitted ? "omits it (default)" : $"passes {expression}"), key, new ConstantArgument(expression, expressionModel, value, valueType)));
                }
                else
                {
                    bad.Add(new SkippedCallSite(path, line, $"passes '{expression}', which is not a compile-time constant"));
                }
            }
        }

        if (bad.Count > 0)
        {
            throw Refusal($"Cannot inline {subject}: {bad.Count} reference(s) do not pass a constant", bad);
        }

        if (calls.Count == 0)
        {
            throw new TargetIneligibleException($"Cannot inline {subject}: no call to the method was found in the loaded solution, so there is no constant to inline. Nothing was changed.");
        }

        if (calls.Select(c => c.Key).Distinct(StringComparer.Ordinal).Count() > 1)
        {
            throw Refusal($"Cannot inline {subject}: the calls pass different values", calls.GroupBy(c => c.Key, StringComparer.Ordinal).Select(g => g.FirstInOrder().Site).ToList());
        }

        // A written argument is preferred over a defaulted one: it usually reads better.
        var representative = calls.OrderBy(c => c.Site.Reason.StartsWith("omits", StringComparison.Ordinal)).FirstInOrder().Argument;
        return (representative, calls.Count);

        static TargetIneligibleException Refusal(string lead, IReadOnlyList<SkippedCallSite> sites)
        {
            var listed = string.Join("; ", sites.Take(MaxListedSkippedSites).Select(s => $"{Path.GetFileName(s.FilePath)}:{s.LineNumber} {s.Reason}"));
            var more = sites.Count > MaxListedSkippedSites ? $"; and {sites.Count - MaxListedSkippedSites} more" : string.Empty;
            return new TargetIneligibleException($"{lead}: {listed}{more}. Nothing was changed.") { StructuredDetail = sites.Cast<object>().ToList() };
        }
    }

    // Two calls pass the same constant when their keys are equal: the value as the parameter's type receives it.
    private static bool TryConstantKey(ExpressionSyntax? expression, bool omitted, IParameterSymbol parameter, SemanticModel model, CancellationToken cancellationToken, out string key, out object? value, out ITypeSymbol? valueType)
    {
        key = "default";
        value = null;
        valueType = parameter.Type;
        if (expression is not null && model.GetConversion(expression, cancellationToken).IsUserDefined)
        {
            return false;
        }

        if (omitted)
        {
            value = parameter.ExplicitDefaultValue;
            valueType = expression is null ? parameter.Type : model.GetTypeInfo(expression, cancellationToken).Type ?? parameter.Type;
        }
        else
        {
            valueType = model.GetTypeInfo(expression!, cancellationToken).Type ?? parameter.Type;
            var constant = model.GetConstantValue(expression!, cancellationToken);
            if (constant.HasValue)
            {
                value = constant.Value;
            }
            else if (!expression!.IsKind(SyntaxKind.DefaultLiteralExpression) && !expression.IsKind(SyntaxKind.DefaultExpression))
            {
                return false;
            }
        }

        var target = parameter.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : parameter.Type;
        if (value is null)
        {
            // 'default' of a struct passed to a wider type is a boxed value, not null.
            if (valueType is { IsValueType: true } && !SymbolEqualityComparer.Default.Equals(valueType, parameter.Type) && parameter.Type.IsReferenceType)
            {
                key = "default:" + valueType.ToDisplayString();
            }

            return true;
        }

        var underlying = target is INamedTypeSymbol { EnumUnderlyingType: { } enumType } ? enumType : target;
        if (ClrTypeOf(underlying.SpecialType) is { } clrType)
        {
            key = Convert.ToString(Convert.ChangeType(value, clrType, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)!;
        }
        else
        {
            // The parameter boxes or wraps the value, so its own type is part of what the body receives.
            key = valueType!.ToDisplayString() + ":" + Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        return true;
    }

    private static Type? ClrTypeOf(SpecialType type) => type switch
    {
        SpecialType.System_Boolean => typeof(bool),
        SpecialType.System_Char => typeof(char),
        SpecialType.System_SByte => typeof(sbyte),
        SpecialType.System_Byte => typeof(byte),
        SpecialType.System_Int16 => typeof(short),
        SpecialType.System_UInt16 => typeof(ushort),
        SpecialType.System_Int32 => typeof(int),
        SpecialType.System_UInt32 => typeof(uint),
        SpecialType.System_Int64 => typeof(long),
        SpecialType.System_UInt64 => typeof(ulong),
        SpecialType.System_Single => typeof(float),
        SpecialType.System_Double => typeof(double),
        SpecialType.System_Decimal => typeof(decimal),
        SpecialType.System_String => typeof(string),
        _ => null
    };

    /// <summary>
    /// The initializer of the local, valid at <paramref name="position"/> of the declaring method: the caller's literal or constant
    /// name when it means the same there, else the name qualified by its type, else the value written as a literal.
    /// </summary>
    private static string ConstantText(ConstantArgument argument, ITypeSymbol parameterType, SemanticModel declarationModel, int position, CancellationToken cancellationToken)
    {
        var expression = argument.Expression;
        if (expression is LiteralExpressionSyntax literal && !literal.IsKind(SyntaxKind.DefaultLiteralExpression) && !literal.IsKind(SyntaxKind.NullLiteralExpression)
            || expression is PrefixUnaryExpressionSyntax { Operand: LiteralExpressionSyntax } prefix && prefix.IsKind(SyntaxKind.UnaryMinusExpression))
        {
            return expression.ToString();
        }

        var valueType = argument.ValueType ?? parameterType;
        if (argument.Value is null)
        {
            if (parameterType.IsReferenceType && valueType.IsValueType && !SymbolEqualityComparer.Default.Equals(valueType, parameterType))
            {
                return $"default({valueType.ToMinimalDisplayString(declarationModel, position)})";
            }

            return parameterType.IsValueType ? "default" : "null";
        }

        if (expression is IdentifierNameSyntax or MemberAccessExpressionSyntax
            && argument.Model.GetSymbolInfo(expression, cancellationToken).Symbol is IFieldSymbol { IsConst: true } field)
        {
            string[] spellings = [expression.ToString(), field.ContainingType.ToMinimalDisplayString(declarationModel, position) + "." + field.Name];
            foreach (var spelling in spellings)
            {
                var bound = declarationModel.GetSpeculativeSymbolInfo(position, SyntaxFactory.ParseExpression(spelling), SpeculativeBindingOption.BindAsExpression).Symbol;
                if (bound?.GetDocumentationCommentId() == field.GetDocumentationCommentId())
                {
                    return spelling;
                }
            }
        }

        var target = parameterType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : parameterType;
        var written = ClrTypeOf(target.SpecialType) is not null || target.TypeKind == TypeKind.Enum ? target : valueType;
        if (written is INamedTypeSymbol { TypeKind: TypeKind.Enum } enumType)
        {
            return $"({enumType.ToMinimalDisplayString(declarationModel, position)})({Convert.ToString(argument.Value, CultureInfo.InvariantCulture)})";
        }

        var clrType = ClrTypeOf(written.SpecialType);
        var value = clrType is null ? argument.Value : Convert.ChangeType(argument.Value, clrType, CultureInfo.InvariantCulture);
        // A boxing parameter keeps the value's own type, so the literal must spell it.
        var boxed = !SymbolEqualityComparer.Default.Equals(written, target);
        return value switch
        {
            string text => SyntaxFactory.Literal(text).Text,
            char character => SyntaxFactory.Literal(character).Text,
            bool flag => flag ? "true" : "false",
            int number => SyntaxFactory.Literal(number).Text,
            long number => SyntaxFactory.Literal(number).Text,
            uint number => SyntaxFactory.Literal(number).Text,
            ulong number => SyntaxFactory.Literal(number).Text,
            float number when float.IsFinite(number) => SyntaxFactory.Literal(number).Text,
            float number => "float." + (float.IsNaN(number) ? "NaN" : number > 0 ? "PositiveInfinity" : "NegativeInfinity"),
            double number when double.IsFinite(number) => boxed ? SyntaxFactory.Literal(number).Text.TrimEnd('D') + "D" : SyntaxFactory.Literal(number).Text,
            double number => "double." + (double.IsNaN(number) ? "NaN" : number > 0 ? "PositiveInfinity" : "NegativeInfinity"),
            decimal number => SyntaxFactory.Literal(number).Text,
            _ => boxed ? $"({written.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)})({Convert.ToString(value, CultureInfo.InvariantCulture)})" : Convert.ToString(value, CultureInfo.InvariantCulture)!
        };
    }

    // Builds the text with its own whitespace and line ends, so only the added lines differ from the source.
    private static MethodDeclarationSyntax DeclareLocal(MethodDeclarationSyntax method, string declaration, bool returnsNothing, string eol)
    {
        if (method.Body is { Statements: [var first, ..] } body)
        {
            var onOwnLine = body.OpenBraceToken.TrailingTrivia.Any(t => t.IsKind(SyntaxKind.EndOfLineTrivia));
            var indent = IndentOf(first.GetLeadingTrivia());
            var statement = SyntaxFactory.ParseStatement(onOwnLine ? indent + declaration + eol : declaration + " ");
            return method.WithBody(body.WithStatements(body.Statements.Insert(0, statement)));
        }

        var arrow = method.ExpressionBody!.ArrowToken;
        var expression = method.ExpressionBody.Expression;
        var outer = IndentOf(method.GetLeadingTrivia());
        var inner = outer + (outer.Contains('\t') ? "\t" : "    ");
        var comments = arrow.TrailingTrivia.Concat(expression.GetLeadingTrivia())
            .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
            .Select(t => inner + t + eol);
        var line = expression is ThrowExpressionSyntax thrown ? $"throw {thrown.Expression};" : returnsNothing ? $"{expression};" : $"return {expression};";
        var blockText = outer + "{" + eol + inner + declaration + eol + string.Concat(comments) + inner + line + eol + outer + "}";
        var block = ((BlockSyntax)SyntaxFactory.ParseStatement(blockText)).WithTrailingTrivia(method.SemicolonToken.TrailingTrivia);
        var before = arrow.GetPreviousToken();
        return method.ReplaceToken(before, before.WithTrailingTrivia(SyntaxFactory.ParseTrailingTrivia(eol)))
            .WithExpressionBody(null)
            .WithSemicolonToken(default)
            .WithBody(block);

        static string IndentOf(SyntaxTriviaList leading) =>
            leading.Count > 0 && leading[^1].IsKind(SyntaxKind.WhitespaceTrivia) ? leading[^1].ToString() : string.Empty;
    }

    private sealed record ConstantArgument(ExpressionSyntax? Expression, SemanticModel Model, object? Value, ITypeSymbol? ValueType);
}

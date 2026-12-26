using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic.CopyAndObsolete;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Engines.Basic.TestRefactor;

public sealed record IntroductionResult(IReadOnlyList<IntroductionPlan> Plans, IReadOnlyDictionary<DocumentId, IReadOnlyList<TextChange>> Edits, IReadOnlyList<IntroducedField> Introduced, IReadOnlyList<UnresolvedSite> Refused);

public static class FixtureFieldIntroducer
{
    public const string OldArgsPlaceholder = "{oldArgs}";
    public const string ArgPlaceholderPrefix = "{arg";
    public const string ArgPlaceholderSuffix = "}";

    public static string ArgPlaceholder(int oneBasedIndex) => ArgPlaceholderPrefix + oneBasedIndex + ArgPlaceholderSuffix;

    public static async Task<IntroductionResult> PlanAsync(Solution solution, string? solutionRoot, INamedTypeSymbol oldClass, IReadOnlyList<ForwarderMethod> forwarders, IReadOnlyDictionary<string, string> initializerTemplates, Dictionary<string, string>? callSiteFixups, bool deriveInitializers, CancellationToken cancellationToken)
    {
        var fixupMap = CallSiteFixupMap.Parse(callSiteFixups, solutionRoot);
        var plans = new List<IntroductionPlan>();
        var introduced = new List<IntroducedField>();
        var refused = new List<UnresolvedSite>();
        var editsByDocument = new Dictionary<DocumentId, SortedDictionary<int, StringBuilder>>();
        var oldFieldByPlanKey = new Dictionary<string, IFieldSymbol>(StringComparer.Ordinal);
        var plannedNames = new Dictionary<INamedTypeSymbol, HashSet<string>>(SymbolEqualityComparer.Default);
        var sources = new Dictionary<IFieldSymbol, ExpressionSyntax?>(SymbolEqualityComparer.Default);
        var seenSites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var forwarder in forwarders)
        {
            // A static forwarder is retargeted by qualifier, so it needs no receiver and no introduced field.
            if (forwarder.ReceiverKind == ForwarderReceiverKind.StaticType)
            {
                continue;
            }

            var locations = await ForwarderReferenceFilter.FindLocationsAsync(solution, forwarder.Symbol, cancellationToken);
            foreach (var location in locations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var document = location.Document;
                if (location.IsImplicit || document.FilePath is null)
                {
                    continue;
                }

                var root = await document.GetSyntaxRootAsync(cancellationToken);
                var semanticModel = await document.GetSemanticModelAsync(cancellationToken);

                // Only `simpleName.Forwarder(...)` is considered here; a non-simple receiver, method group, nameof or conditional access is the retargeter's.
                if (root?.FindNode(location.Location.SourceSpan) is not SimpleNameSyntax name
                    || semanticModel is null
                    || name.Parent is not MemberAccessExpressionSyntax memberAccess
                    || !memberAccess.IsKind(SyntaxKind.SimpleMemberAccessExpression)
                    || memberAccess.Name != name
                    || memberAccess.Parent is not InvocationExpressionSyntax invocation
                    || invocation.Expression != memberAccess
                    || memberAccess.Expression is not IdentifierNameSyntax receiverName)
                {
                    continue;
                }

                if (IsInside(EnclosingType(semanticModel, memberAccess.SpanStart, cancellationToken), oldClass)
                    || !seenSites.Add(document.FilePath + ":" + location.Location.SourceSpan.Start))
                {
                    continue;
                }

                // A call through an interface reaches the forwarder but has no holder to introduce a field for; the retargeter reports it.
                if (!forwarder.Symbol.IsStatic && ForwarderReferenceFilter.IsForeignReceiver(semanticModel.GetTypeInfo(receiverName, cancellationToken).Type, oldClass))
                {
                    continue;
                }

                // A site with an in-scope receiver (or several, which the retargeter reports) needs no field.
                if (ReceiverCandidateLookup.FindCandidates(semanticModel, receiverName.SpanStart, forwarder.TargetType, cancellationToken).Count > 0)
                {
                    continue;
                }

                var line = location.Location.GetLineSpan().StartLinePosition.Line + 1;
                if (fixupMap.Match(document.FilePath, line) is not null)
                {
                    continue;
                }

                var filePath = document.FilePath;
                var callExpression = memberAccess.ToString();

                void Refuse(RetargetRefusalReason reason, params string[] relatedNames)
                {
                    refused.Add(new UnresolvedSite(filePath, line, callExpression, reason, relatedNames));
                }

                // The holder: a field of the old class's type, declared on the type that contains the site.
                // NOTE: a site in a nested or derived type of the holder, or reached through a local/parameter/property/helper return, is refused; support those holders if a use case appears.
                if (semanticModel.GetSymbolInfo(receiverName, cancellationToken).Symbol is not IFieldSymbol oldField)
                {
                    Refuse(RetargetRefusalReason.HolderNotAField, receiverName.Identifier.Text);
                    continue;
                }

                if (!SameType(oldField.Type, oldClass))
                {
                    Refuse(RetargetRefusalReason.HolderFieldTypeNotOldClass, oldField.Name);
                    continue;
                }

                if (!SameType(EnclosingType(semanticModel, memberAccess.SpanStart, cancellationToken), oldField.ContainingType))
                {
                    Refuse(RetargetRefusalReason.HolderFieldDeclaredElsewhere, oldField.Name);
                    continue;
                }

                var holder = oldField.ContainingType;
                if (!sources.TryGetValue(oldField, out var source))
                {
                    source = await FindInitializationSourceAsync(solution, oldField, cancellationToken);
                    sources[oldField] = source;
                }

                if (source is null)
                {
                    Refuse(RetargetRefusalReason.HolderInitializationNotSupported, oldField.Name);
                    continue;
                }

                var planKey = QualifiedName(holder) + "|" + QualifiedName(forwarder.TargetType);
                if (oldFieldByPlanKey.TryGetValue(planKey, out var plannedOldField))
                {
                    if (plannedOldField.Name != oldField.Name)
                    {
                        // NOTE: one plan per (holder, engine type): a second field of the old class's type on the same holder is refused; the retargeter matches a plan by its old field (IntroductionPlan.OldField), not by (HolderType, NewEngineType) alone.
                        Refuse(RetargetRefusalReason.HolderNotSupported, plannedOldField.Name);
                    }

                    continue;
                }

                var templateIsDerived = false;
                if (!initializerTemplates.TryGetValue(forwarder.TargetType.Name, out var template))
                {
                    if (!deriveInitializers)
                    {
                        Refuse(RetargetRefusalReason.MissingInitializerTemplate, forwarder.TargetType.Name);
                        continue;
                    }

                    // Derived per holder from its own initialization source, never cached by type name (a template shared by type name would rewrite a factory holder).
                    template = await DeriveInitializerAsync(solution, source, oldClass, forwarder.TargetType, cancellationToken);
                    if (template is null)
                    {
                        Refuse(RetargetRefusalReason.InitializerNotDerivable, source.ToString());
                        continue;
                    }

                    templateIsDerived = true;
                }

                if (!plannedNames.TryGetValue(holder, out var holderNames))
                {
                    holderNames = new HashSet<string>(StringComparer.Ordinal);
                    plannedNames[holder] = holderNames;
                }

                var fieldName = await TryAddPlanAsync(solution, solutionRoot, holder, oldField, source, forwarder, template, templateIsDerived, holderNames, editsByDocument, introduced, cancellationToken);
                if (fieldName is null)
                {
                    Refuse(RetargetRefusalReason.HolderLineShared, oldField.Name);
                    continue;
                }

                oldFieldByPlanKey[planKey] = oldField;
                plans.Add(new IntroductionPlan(holder, forwarder.TargetType, fieldName, oldField));
            }
        }

        var edits = new Dictionary<DocumentId, IReadOnlyList<TextChange>>();
        foreach (var (documentId, byPosition) in editsByDocument)
        {
            edits[documentId] = byPosition.Select(p => new TextChange(new TextSpan(p.Key, 0), p.Value.ToString())).ToList();
        }

        return new IntroductionResult(plans, edits, introduced, refused);
    }

    private static string QualifiedName(ITypeSymbol type) => type.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    // Symbols from different compilations of the same type are distinct objects (see the note in ReceiverCandidateLookup), so fall back to the qualified name.
    private static bool SameType(ITypeSymbol? a, ITypeSymbol? b)
    {
        if (a is null || b is null)
        {
            return false;
        }

        return SymbolEqualityComparer.Default.Equals(a.OriginalDefinition, b.OriginalDefinition)
            || string.Equals(QualifiedName(a), QualifiedName(b), StringComparison.Ordinal);
    }

    private static INamedTypeSymbol? EnclosingType(SemanticModel semanticModel, int position, CancellationToken cancellationToken)
    {
        for (var symbol = semanticModel.GetEnclosingSymbol(position, cancellationToken); symbol is not null; symbol = symbol.ContainingSymbol)
        {
            if (symbol is INamedTypeSymbol type)
            {
                return type;
            }
        }

        return null;
    }

    private static bool IsInside(INamedTypeSymbol? type, INamedTypeSymbol container)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (SameType(current, container))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNullForgiving(ExpressionSyntax expression)
    {
        return expression is PostfixUnaryExpressionSyntax postfix
            && postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression)
            && (postfix.Operand is DefaultExpressionSyntax
                || (postfix.Operand is LiteralExpressionSyntax literal
                    && (literal.IsKind(SyntaxKind.NullLiteralExpression) || literal.IsKind(SyntaxKind.DefaultLiteralExpression))));
    }

    /// <summary>The simple assignments `f = value;` that write the field, or null when some write has another shape (compound, ref/out, increment, deconstruction, not a statement in a block).</summary>
    private static async Task<List<AssignmentExpressionSyntax>?> FindFieldWritesAsync(Solution solution, IFieldSymbol field, CancellationToken cancellationToken)
    {
        var writes = new List<AssignmentExpressionSyntax>();
        var references = await SymbolFinder.FindReferencesAsync(field, solution, cancellationToken);
        foreach (var location in references.SelectMany(r => r.Locations))
        {
            var root = await location.Document.GetSyntaxRootAsync(cancellationToken);
            if (root?.FindNode(location.Location.SourceSpan) is not SimpleNameSyntax name)
            {
                continue;
            }

            ExpressionSyntax target = name.Parent is MemberAccessExpressionSyntax access && access.Name == name ? access : name;
            switch (target.Parent)
            {
                case AssignmentExpressionSyntax assignment when assignment.Left == target:
                    if (!assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) || assignment.Parent is not ExpressionStatementSyntax { Parent: BlockSyntax })
                    {
                        return null;
                    }

                    writes.Add(assignment);
                    break;
                case ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) || argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword):
                    return null;
                case ArgumentSyntax { Parent: TupleExpressionSyntax tuple } when tuple.Parent is AssignmentExpressionSyntax deconstruction && deconstruction.Left == tuple:
                    return null;
                case PrefixUnaryExpressionSyntax prefix when prefix.IsKind(SyntaxKind.PreIncrementExpression) || prefix.IsKind(SyntaxKind.PreDecrementExpression):
                    return null;
                case PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.PostIncrementExpression) || postfix.IsKind(SyntaxKind.PostDecrementExpression):
                    return null;
            }
        }

        return writes;
    }

    /// <summary>
    /// The invocation or object creation the old field is initialized from: its declaration initializer when it has one and is written nowhere else, otherwise the right side of its single
    /// assignment (a declaration initializer of `null!` or `default!` is tolerated beside that assignment). Null when the field is not supported as a holder.
    /// </summary>
    private static async Task<ExpressionSyntax?> FindInitializationSourceAsync(Solution solution, IFieldSymbol field, CancellationToken cancellationToken)
    {
        if (field.DeclaringSyntaxReferences is not [var declarationRef])
        {
            return null;
        }

        var declaratorNode = await declarationRef.GetSyntaxAsync(cancellationToken);
        if (declaratorNode is not VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Variables.Count: 1, Parent: FieldDeclarationSyntax } } declarator)
        {
            return null;
        }

        var writes = await FindFieldWritesAsync(solution, field, cancellationToken);
        if (writes is null)
        {
            return null;
        }

        var declarationInitializer = declarator.Initializer?.Value;
        ExpressionSyntax source;
        if (declarationInitializer is not null && writes.Count == 0)
        {
            source = declarationInitializer;
        }
        else if (writes.Count == 1 && (declarationInitializer is null || IsNullForgiving(declarationInitializer)))
        {
            source = writes[0].Right;
        }
        else
        {
            return null;
        }

        return source is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax ? source : null;
    }

    /// <summary>
    /// The holder's own initialization source with its single old-class type node swapped for the target type: `Make.Create<Old>(a)` -> `Make.Create<New>(a)`, `new Old(a)` -> `new New(a)`.
    /// Null (not derivable) for any other shape: no type argument, several type arguments, a type argument or created type that is not the old class, or an implicit `new(..)`.
    /// </summary>
    private static async Task<string?> DeriveInitializerAsync(Solution solution, ExpressionSyntax source, INamedTypeSymbol oldClass, INamedTypeSymbol targetType, CancellationToken cancellationToken)
    {
        TypeSyntax? typeNode = null;
        if (source is InvocationExpressionSyntax invocation)
        {
            var genericName = invocation.Expression switch
            {
                GenericNameSyntax generic => generic,
                MemberAccessExpressionSyntax { Name: GenericNameSyntax generic } => generic,
                _ => null,
            };
            if (genericName is not null && genericName.TypeArgumentList.Arguments.Count == 1)
            {
                typeNode = genericName.TypeArgumentList.Arguments[0];
            }
        }
        else if (source is ObjectCreationExpressionSyntax creation)
        {
            typeNode = creation.Type;
        }

        if (typeNode is null)
        {
            return null;
        }

        var sourceDocument = solution.GetDocument(source.SyntaxTree);
        if (sourceDocument is null || await sourceDocument.GetSemanticModelAsync(cancellationToken) is not { } model)
        {
            return null;
        }

        if (!SameType(model.GetTypeInfo(typeNode, cancellationToken).Type, oldClass))
        {
            return null;
        }

        var targetText = targetType.WithNullableAnnotation(NullableAnnotation.None).ToMinimalDisplayString(model, source.SpanStart);
        var text = source.ToString();
        var relativeStart = typeNode.SpanStart - source.SpanStart;
        return text.Substring(0, relativeStart) + targetText + text.Substring(relativeStart + typeNode.Span.Length);
    }

    private static List<string> GetArgumentTexts(ExpressionSyntax source)
    {
        var argumentList = source switch
        {
            InvocationExpressionSyntax invocation => invocation.ArgumentList,
            BaseObjectCreationExpressionSyntax creation => creation.ArgumentList,
            _ => null,
        };
        return argumentList?.Arguments.Select(a => a.ToString()).ToList() ?? new List<string>();
    }

    /// <summary>Replaces {argN} and {oldArgs} in one left-to-right pass (so argument text is never rescanned); an {argN} beyond the argument count throws.</summary>
    private static string ExpandTemplate(string template, IReadOnlyList<string> arguments, string typeName)
    {
        var result = new StringBuilder();
        var i = 0;
        while (i < template.Length)
        {
            if (string.CompareOrdinal(template, i, OldArgsPlaceholder, 0, OldArgsPlaceholder.Length) == 0)
            {
                result.Append(string.Join(", ", arguments));
                i += OldArgsPlaceholder.Length;
                continue;
            }

            if (string.CompareOrdinal(template, i, ArgPlaceholderPrefix, 0, ArgPlaceholderPrefix.Length) == 0)
            {
                var digitsStart = i + ArgPlaceholderPrefix.Length;
                var digitsEnd = digitsStart;
                while (digitsEnd < template.Length && template[digitsEnd] >= '0' && template[digitsEnd] <= '9')
                {
                    digitsEnd++;
                }

                if (digitsEnd > digitsStart && string.CompareOrdinal(template, digitsEnd, ArgPlaceholderSuffix, 0, ArgPlaceholderSuffix.Length) == 0)
                {
                    var index = int.TryParse(template.AsSpan(digitsStart, digitsEnd - digitsStart), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : int.MaxValue;
                    if (index < 1 || index > arguments.Count)
                    {
                        var available = arguments.Count == 0 ? "has no arguments" : "has " + arguments.Count + " top-level argument(s), so {arg1}.." + ArgPlaceholder(arguments.Count) + " are available";
                        throw new InvalidArgumentException("The initializer template for '" + typeName + "' uses " + template.Substring(i, digitsEnd + ArgPlaceholderSuffix.Length - i) + ", but the initializer of the old field " + available + "; {oldArgs} stands for all of them. No changes were made.");
                    }

                    result.Append(arguments[index - 1]);
                    i = digitsEnd + ArgPlaceholderSuffix.Length;
                    continue;
                }
            }

            result.Append(template[i]);
            i++;
        }

        return result.ToString();
    }

    private static string ChooseFieldName(INamedTypeSymbol holder, string typeName, HashSet<string> plannedNames)
    {
        var taken = new HashSet<string>(plannedNames, StringComparer.Ordinal);
        for (var type = holder; type is not null; type = type.BaseType)
        {
            taken.UnionWith(type.MemberNames);
        }

        var baseName = "_" + char.ToLowerInvariant(typeName[0]) + typeName.Substring(1);
        var candidate = baseName;
        for (var suffix = 2; taken.Contains(candidate); suffix++)
        {
            candidate = baseName + suffix.ToString(CultureInfo.InvariantCulture);
        }

        return candidate;
    }

    /// <summary>
    /// Builds the text that puts <paramref name="content"/> on its own line directly after the line(s) holding <paramref name="node"/>, with the node's indentation and the file's line ending.
    /// False when the node shares its lines with other code (so a whole-line insertion would be wrong).
    /// </summary>
    private static bool TryBuildLineInsertion(SourceText text, SyntaxNode node, string content, out int position, out string insertion)
    {
        position = 0;
        insertion = string.Empty;
        var startLine = text.Lines.GetLineFromPosition(node.SpanStart);
        var endLine = text.Lines.GetLineFromPosition(node.Span.End);
        var indent = text.ToString(TextSpan.FromBounds(startLine.Start, node.SpanStart));

        // Only a trailing comment may share the last line (it is part of the node's trailing trivia).
        if (!string.IsNullOrWhiteSpace(indent) || node.FullSpan.End < endLine.End)
        {
            return false;
        }

        var lineBreak = text.ToString(TextSpan.FromBounds(endLine.End, endLine.EndIncludingLineBreak));
        position = endLine.EndIncludingLineBreak;
        if (lineBreak.Length == 0)
        {
            // Last line of the file without a line break.
            var line = text.Lines.Count > 1 ? text.ToString(TextSpan.FromBounds(text.Lines[0].End, text.Lines[0].EndIncludingLineBreak)) : string.Empty;
            insertion = (line.Length == 0 ? Environment.NewLine : line) + indent + content;
            return true;
        }

        insertion = indent + content + lineBreak;
        return true;
    }

    private static void AddInsertion(Dictionary<DocumentId, SortedDictionary<int, StringBuilder>> editsByDocument, DocumentId documentId, int position, string insertion)
    {
        if (!editsByDocument.TryGetValue(documentId, out var byPosition))
        {
            byPosition = new SortedDictionary<int, StringBuilder>();
            editsByDocument[documentId] = byPosition;
        }

        if (!byPosition.TryGetValue(position, out var builder))
        {
            builder = new StringBuilder();
            byPosition[position] = builder;
        }

        builder.Append(insertion);
    }

    /// <summary>
    /// Plans one introduced field for (holder, forwarder target type): the field declaration directly after the old field and, when the old field is assigned in a method, the assignment directly after the
    /// old one. Returns the chosen field name, or null (nothing recorded) when the old field's lines cannot take a whole-line insertion.
    /// </summary>
    private static async Task<string?> TryAddPlanAsync(Solution solution, string? solutionRoot, INamedTypeSymbol holder, IFieldSymbol oldField, ExpressionSyntax source, ForwarderMethod forwarder, string template, bool templateIsDerived, HashSet<string> plannedNames, Dictionary<DocumentId, SortedDictionary<int, StringBuilder>> editsByDocument, List<IntroducedField> introduced, CancellationToken cancellationToken)
    {
        var declaringReference = SingleElement.OrAmbiguous(oldField.DeclaringSyntaxReferences, "field", oldField.Name);
        if (declaringReference is null
            || await declaringReference.GetSyntaxAsync(cancellationToken) is not VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: FieldDeclarationSyntax fieldDeclaration } } declarator)
        {
            return null;
        }

        var fieldDocument = solution.GetDocument(fieldDeclaration.SyntaxTree);
        if (fieldDocument?.FilePath is null || await fieldDocument.GetSemanticModelAsync(cancellationToken) is not { } fieldModel)
        {
            return null;
        }

        var typeName = forwarder.TargetType.Name;
        // A derived initializer is the finished text (the old expression with its type swapped), so it is used verbatim and never run through the placeholder expander.
        var initializerText = templateIsDerived ? template : ExpandTemplate(template, GetArgumentTexts(source), typeName);
        var fieldName = ChooseFieldName(holder, typeName, plannedNames);
        var typeText = forwarder.TargetType.WithNullableAnnotation(NullableAnnotation.None).ToMinimalDisplayString(fieldModel, fieldDeclaration.SpanStart);

        // readonly survives only when the old field is initialized by its declaration: a field assigned in a method cannot be readonly (CS0191).
        var declarationDriven = source.Parent is EqualsValueClauseSyntax;
        var parts = new List<string>();
        foreach (var modifier in fieldDeclaration.Modifiers)
        {
            if (modifier.IsKind(SyntaxKind.NewKeyword) || (modifier.IsKind(SyntaxKind.ReadOnlyKeyword) && !declarationDriven))
            {
                continue;
            }

            parts.Add(modifier.Text);
        }

        parts.Add(typeText);
        var declaration = fieldName;
        if (declarationDriven)
        {
            declaration += " = " + initializerText;
        }
        else if (declarator.Initializer is not null)
        {
            // A `null!` / `default!` declaration initializer beside the assignment is copied as is.
            declaration += " = " + declarator.Initializer.Value;
        }

        parts.Add(declaration + ";");
        var fieldText = await fieldDocument.GetTextAsync(cancellationToken);
        if (!TryBuildLineInsertion(fieldText, fieldDeclaration, string.Join(" ", parts), out var fieldPosition, out var fieldInsertion))
        {
            return null;
        }

        DocumentId? statementDocumentId = null;
        var statementPosition = 0;
        var statementInsertion = string.Empty;
        if (source.Parent is AssignmentExpressionSyntax assignment && assignment.Parent is ExpressionStatementSyntax statement)
        {
            var statementDocument = solution.GetDocument(statement.SyntaxTree);
            if (statementDocument is null)
            {
                return null;
            }

            var statementText = await statementDocument.GetTextAsync(cancellationToken);
            var left = assignment.Left is MemberAccessExpressionSyntax access ? access.Expression + "." + fieldName : fieldName;
            if (!TryBuildLineInsertion(statementText, statement, left + " = " + initializerText + ";", out statementPosition, out statementInsertion))
            {
                return null;
            }

            statementDocumentId = statementDocument.Id;
        }

        AddInsertion(editsByDocument, fieldDocument.Id, fieldPosition, fieldInsertion);
        if (statementDocumentId is not null)
        {
            AddInsertion(editsByDocument, statementDocumentId, statementPosition, statementInsertion);
        }

        plannedNames.Add(fieldName);
        introduced.Add(new IntroducedField(new FilePathWrapper(fieldDocument.FilePath, solutionRoot), holder.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), fieldName, typeText));
        return fieldName;
    }
}

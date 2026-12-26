using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Engines.Basic.CopyAndObsolete;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Basic;

public sealed record IntroductionPlan(INamedTypeSymbol HolderType, INamedTypeSymbol NewEngineType, string FieldName, IFieldSymbol OldField);

public sealed record SiteEdit(DocumentId DocumentId, TextChange Change, RewrittenCallSite Row);

public sealed record SiteRetargetResult(IReadOnlyList<SiteEdit> Edits, IReadOnlyList<UnresolvedSite> Unresolved);

public static class ForwarderSiteRetargeter
{
    public static async Task<SiteRetargetResult> RetargetAsync(Solution solution, string? solutionRoot, INamedTypeSymbol oldClass, IReadOnlyList<ForwarderMethod> forwarders, IReadOnlyList<ForwarderProperty> properties, IReadOnlyDictionary<string, string>? propertyAccessors, Dictionary<string, string>? callSiteFixups, IReadOnlyList<IntroductionPlan> plannedIntroductions, CancellationToken cancellationToken)
    {
        var edits = new List<SiteEdit>();
        var unresolved = new List<UnresolvedSite>();
        var fixups = CallSiteFixupMap.Parse(callSiteFixups, solutionRoot);
        var seen = new HashSet<(DocumentId DocumentId, TextSpan Span)>();
        foreach (var property in properties)
        {
            string? accessor = null;
            propertyAccessors?.TryGetValue(property.Symbol.Name, out accessor);
            var propertyReferences = await SymbolFinder.FindReferencesAsync(property.Symbol, solution, cancellationToken);
            foreach (var location in propertyReferences.SelectMany(r => r.Locations))
            {
                if (!location.Location.IsInSource || location.Document.FilePath is null)
                {
                    continue;
                }

                // Cascaded references (overrides, interface members) can report one site twice.
                if (!seen.Add((location.Document.Id, location.Location.SourceSpan)))
                {
                    continue;
                }

                await RetargetPropertySiteAsync(location, property, accessor, oldClass, edits, unresolved, cancellationToken);
            }
        }

        foreach (var forwarder in forwarders)
        {
            var locations = await ForwarderReferenceFilter.FindLocationsAsync(solution, forwarder.Symbol, cancellationToken);
            foreach (var location in locations)
            {
                if (!location.Location.IsInSource || location.Document.FilePath is null)
                {
                    continue;
                }

                // Cascaded references (overrides, interface members) can report one site twice.
                if (!seen.Add((location.Document.Id, location.Location.SourceSpan)))
                {
                    continue;
                }

                await RetargetSiteAsync(location, forwarder, oldClass, plannedIntroductions, fixups, edits, unresolved, cancellationToken);
            }
        }

        return new SiteRetargetResult(edits, unresolved);
    }

    private static async Task RetargetSiteAsync(ReferenceLocation location, ForwarderMethod forwarder, INamedTypeSymbol oldClass, IReadOnlyList<IntroductionPlan> plannedIntroductions, CallSiteFixupMap fixups, List<SiteEdit> edits, List<UnresolvedSite> unresolved, CancellationToken cancellationToken)
    {
        var document = location.Document;
        var filePath = document.FilePath!;
        var span = location.Location.SourceSpan;
        // UnresolvedSite.Line and RewrittenCallSite.Line are the 1-based line of the referenced NAME (the MoveMember preview convention).
        var line = location.Location.GetLineSpan().StartLinePosition.Line + 1;
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (root is null || model is null)
        {
            unresolved.Add(new UnresolvedSite(filePath, line, forwarder.Symbol.Name, RetargetRefusalReason.NoCandidateIntroducible, Array.Empty<string>()));
            return;
        }

        // findInsideTrivia so a doc-comment cref yields the cref node, not the whole member declaration.
        var referenceNode = root.FindNode(span, findInsideTrivia: true);
        var name = referenceNode.AncestorsAndSelf().OfType<SimpleNameSyntax>().FirstInOrderOrDefault(n => n.Identifier.Span == span);
        var memberAccess = name?.Parent is MemberAccessExpressionSyntax parentAccess && parentAccess.Name == name ? parentAccess : referenceNode.Parent as MemberAccessExpressionSyntax;
        // The MoveMember convention, so the de-duplication key of the engine matches the introducer's rows.
        var callExpression = memberAccess?.ToString() ?? referenceNode.ToString();

        void Refuse(RetargetRefusalReason reason, IReadOnlyList<string>? relatedNames = null)
        {
            // Every refusal leaves a matching fixup unused, so the row names its key.
            unresolved.Add(new UnresolvedSite(filePath, line, callExpression, reason, relatedNames ?? Array.Empty<string>(), fixups.Match(filePath, line)?.Key));
        }

        if (IsInsideOldClass(model, referenceNode, oldClass, cancellationToken))
        {
            Refuse(RetargetRefusalReason.InsideOldClass);
            return;
        }

        if (IsInsideCref(root, span))
        {
            Refuse(RetargetRefusalReason.DocCommentReference);
            return;
        }

        if (name is null)
        {
            Refuse(RetargetRefusalReason.NonSimpleReceiver);
            return;
        }

        if (IsNameOfUse(model, referenceNode, cancellationToken))
        {
            Refuse(RetargetRefusalReason.NameOfUse);
            return;
        }

        if (name.Parent is MemberBindingExpressionSyntax || (memberAccess is not null && ReceiverChainHasBinding(memberAccess.Expression)))
        {
            Refuse(RetargetRefusalReason.ConditionalAccess);
            return;
        }

        SyntaxNode siteNode = memberAccess is not null ? memberAccess : name;
        if (!(siteNode.Parent is InvocationExpressionSyntax invocation && invocation.Expression == siteNode))
        {
            Refuse(RetargetRefusalReason.MethodGroup);
            return;
        }

        // A call through an interface the old class implements reaches the forwarder but is not on the old class, so it is never re-pointed.
        if (!forwarder.Symbol.IsStatic && memberAccess is not null && ForwarderReferenceFilter.IsForeignReceiver(model.GetTypeInfo(memberAccess.Expression, cancellationToken).Type, oldClass))
        {
            Refuse(RetargetRefusalReason.ReceiverNotOldClass);
            return;
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        if (forwarder.ReceiverKind == ForwarderReceiverKind.StaticType)
        {
            // A static forwarder needs no receiver: only the qualifier (or a bare name) is re-pointed at the target type.
            // An instance forwarder over a static target replaces the whole receiver, so a call or a write inside it would be lost.
            if (!forwarder.Symbol.IsStatic && memberAccess is not null && HasSideEffect(model, memberAccess.Expression, cancellationToken))
            {
                Refuse(RetargetRefusalReason.ReceiverHasSideEffect, new[] { memberAccess.Expression.ToString() });
                return;
            }

            var qualifierPosition = memberAccess is not null ? memberAccess.Expression.SpanStart : name.SpanStart;
            var targetClassName = forwarder.TargetType.ToMinimalDisplayString(model, qualifierPosition);
            var qualifierEdit = MoveMemberTextEdits.BuildReferenceEdit(root, span, targetClassName);
            if (qualifierEdit is not { } qualifierChange)
            {
                Refuse(RetargetRefusalReason.NonSimpleReceiver);
                return;
            }

            edits.Add(new SiteEdit(document.Id, qualifierChange, new RewrittenCallSite(filePath, line, sourceText.ToString(qualifierChange.Span), qualifierChange.NewText ?? string.Empty)));
            return;
        }

        // An instance forwarder needs an explicit receiver to replace (a bare call has an implicit this).
        if (memberAccess is null || !memberAccess.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.SimpleMemberAccessExpression))
        {
            Refuse(RetargetRefusalReason.NonSimpleReceiver);
            return;
        }

        var receiverExpression = memberAccess.Expression;
        string? newReceiver;
        if (IsSimpleReceiver(receiverExpression))
        {
            newReceiver = ResolveInstanceReceiver(model, name, memberAccess, forwarder, oldClass, plannedIntroductions, fixups, filePath, line, cancellationToken, out var refusal, out var relatedNames);
            if (newReceiver is null)
            {
                Refuse(refusal, relatedNames);
                return;
            }
        }
        else
        {
            // A cast, 'as', parentheses or '!' around a simple receiver has no side effect to lose, so a fixup may replace it; no candidate is chosen automatically.
            if (!IsSimpleReceiver(UnwrapReceiver(receiverExpression)))
            {
                Refuse(RetargetRefusalReason.NonSimpleReceiver);
                return;
            }

            if (fixups.Match(filePath, line) is not { } wrappedFixup || wrappedFixup.Value == CallSiteFixupMap.NewKeyword)
            {
                Refuse(RetargetRefusalReason.ReceiverNeedsFixup);
                return;
            }

            newReceiver = wrappedFixup.Value;
        }

        edits.Add(new SiteEdit(document.Id, new TextChange(receiverExpression.Span, newReceiver), new RewrittenCallSite(filePath, line, receiverExpression.ToString(), newReceiver)));
    }

    // A property site: the accessor path is inserted immediately before the member name, so reads, writes, compound assignments and m?.P all keep their shape.
    private static async Task RetargetPropertySiteAsync(ReferenceLocation location, ForwarderProperty property, string? accessor, INamedTypeSymbol oldClass, List<SiteEdit> edits, List<UnresolvedSite> unresolved, CancellationToken cancellationToken)
    {
        var document = location.Document;
        var filePath = document.FilePath!;
        var span = location.Location.SourceSpan;
        var line = location.Location.GetLineSpan().StartLinePosition.Line + 1;
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (root is null || model is null)
        {
            unresolved.Add(new UnresolvedSite(filePath, line, property.Symbol.Name, RetargetRefusalReason.NoCandidateIntroducible, Array.Empty<string>()));
            return;
        }

        var referenceNode = root.FindNode(span, findInsideTrivia: true);
        var name = referenceNode.AncestorsAndSelf().OfType<SimpleNameSyntax>().FirstInOrderOrDefault(n => n.Identifier.Span == span);
        var memberAccess = name?.Parent is MemberAccessExpressionSyntax parentAccess && parentAccess.Name == name ? parentAccess : referenceNode.Parent as MemberAccessExpressionSyntax;
        var callExpression = memberAccess?.ToString() ?? referenceNode.ToString();

        void Refuse(RetargetRefusalReason reason, IReadOnlyList<string>? relatedNames = null)
        {
            unresolved.Add(new UnresolvedSite(filePath, line, callExpression, reason, relatedNames ?? Array.Empty<string>()));
        }

        if (IsInsideOldClass(model, referenceNode, oldClass, cancellationToken))
        {
            Refuse(RetargetRefusalReason.InsideOldClass);
            return;
        }

        if (IsInsideCref(root, span))
        {
            Refuse(RetargetRefusalReason.DocCommentReference);
            return;
        }

        if (name is null)
        {
            Refuse(RetargetRefusalReason.NonSimpleReceiver);
            return;
        }

        if (IsNameOfUse(model, referenceNode, cancellationToken))
        {
            Refuse(RetargetRefusalReason.NameOfUse);
            return;
        }

        // The static type the property is read from: the receiver's, or the enclosing type for a bare name.
        ITypeSymbol? receiverType;
        if (memberAccess is not null && memberAccess.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.SimpleMemberAccessExpression))
        {
            receiverType = model.GetTypeInfo(memberAccess.Expression, cancellationToken).Type;
        }
        else if (name.Parent is MemberBindingExpressionSyntax binding)
        {
            var conditional = binding.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstInOrderOrDefault(c => c.WhenNotNull.Span.Contains(binding.Span));
            receiverType = conditional is null ? null : model.GetTypeInfo(conditional.Expression, cancellationToken).Type;
        }
        else if (memberAccess is null && name.Parent is AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax initializer } initializerAssignment && initializerAssignment.Left == name && initializer.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.ObjectInitializerExpression))
        {
            // new Old { P = x } and 'with { P = x }' name the property with no receiver to put the accessor on.
            Refuse(RetargetRefusalReason.ReceiverNotOldClass);
            return;
        }
        else if (memberAccess is null && name.Parent is not (NameEqualsSyntax or NameColonSyntax))
        {
            var enclosing = name.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault();
            receiverType = enclosing is null ? null : model.GetDeclaredSymbol(enclosing, cancellationToken) as ITypeSymbol;
        }
        else
        {
            Refuse(RetargetRefusalReason.NonSimpleReceiver);
            return;
        }

        // SymbolFinder cascades to interface members the property implements, so a site through the interface type is found too; it is not a call of this forwarder.
        if (!IsOldClassOrSubclass(receiverType, oldClass))
        {
            Refuse(RetargetRefusalReason.ReceiverNotOldClass);
            return;
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        if (accessor is null && property.ReceiverKind == ForwarderReceiverKind.StaticType && property.Symbol.IsStatic)
        {
            // A static forwarder needs no accessor: the qualifier (or a bare name) is re-pointed at the target type.
            var qualifierPosition = memberAccess is not null ? memberAccess.Expression.SpanStart : name.SpanStart;
            var targetClassName = property.TargetType.ToMinimalDisplayString(model, qualifierPosition);
            if (MoveMemberTextEdits.BuildReferenceEdit(root, span, targetClassName) is not { } qualifierChange)
            {
                Refuse(RetargetRefusalReason.NonSimpleReceiver);
                return;
            }

            edits.Add(new SiteEdit(document.Id, qualifierChange, new RewrittenCallSite(filePath, line, sourceText.ToString(qualifierChange.Span), qualifierChange.NewText ?? string.Empty)));
            return;
        }

        if (accessor is null)
        {
            Refuse(RetargetRefusalReason.MissingAccessor, property.HolderName is null ? Array.Empty<string>() : new[] { property.HolderName });
            return;
        }

        var insert = new TextChange(new TextSpan(name.SpanStart, 0), accessor + ".");
        edits.Add(new SiteEdit(document.Id, insert, new RewrittenCallSite(filePath, line, name.Identifier.ValueText, accessor + "." + name.Identifier.ValueText)));
    }

    private static bool IsOldClassOrSubclass(ITypeSymbol? type, INamedTypeSymbol oldClass)
    {
        if (type is ITypeParameterSymbol typeParameter)
        {
            return typeParameter.ConstraintTypes.Any(constraint => IsOldClassOrSubclass(constraint, oldClass));
        }

        for (var current = type; current is not null; current = current.BaseType)
        {
            if (SameType(current, oldClass))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ResolveInstanceReceiver(SemanticModel model, SimpleNameSyntax name, MemberAccessExpressionSyntax memberAccess, ForwarderMethod forwarder, INamedTypeSymbol oldClass, IReadOnlyList<IntroductionPlan> plannedIntroductions, CallSiteFixupMap fixups, string filePath, int line, CancellationToken cancellationToken, out RetargetRefusalReason refusal, out IReadOnlyList<string> relatedNames)
    {
        refusal = RetargetRefusalReason.NoCandidateIntroducible;
        relatedNames = Array.Empty<string>();

        // The lookup position is the receiver's SpanStart, not the member name's (see the comment on lookupPosition in MemberMoveEngine.PreviewInstanceMoveCallSitesAsync).
        var candidates = ReceiverCandidateLookup.FindCandidates(model, memberAccess.Expression.SpanStart, forwarder.TargetType, cancellationToken).Select(s => s.Name).Distinct(StringComparer.Ordinal).ToList();
        // A lone candidate is taken only while at most one holder of the old class is in scope; with two, nothing says which holder it belongs to.
        if (candidates is [var onlyCandidate] && ReceiverCandidateLookup.FindCandidates(model, memberAccess.Expression.SpanStart, oldClass, cancellationToken).Count < 2)
        {
            return onlyCandidate;
        }

        IntroductionPlan? plan = null;
        if (candidates.Count == 0)
        {
            plan = FindPlan(model, name, forwarder, plannedIntroductions, cancellationToken);
            if (plan is not null && ReceiverIsPlannedOldField(model, memberAccess.Expression, plan, cancellationToken))
            {
                return plan.FieldName;
            }
        }

        // A fixup fills only a site the lookup left unresolved (none, or ambiguous); it never overwrites a resolved one.
        if (fixups.Match(filePath, line) is { } fixup)
        {
            if (fixup.Value == CallSiteFixupMap.NewKeyword)
            {
                // A "new" receiver would construct a throwaway instance per call; it is not a receiver the retarget can name.
                refusal = RetargetRefusalReason.ReceiverNeedsFixup;
                return null;
            }

            return fixup.Value;
        }

        if (plan is not null)
        {
            refusal = RetargetRefusalReason.HolderNotSupported;
            relatedNames = new[] { plan.OldField.Name };
            return null;
        }

        if (candidates.Count == 0)
        {
            refusal = RetargetRefusalReason.NoCandidateIntroducible;
        }
        else
        {
            refusal = RetargetRefusalReason.Ambiguous;
            relatedNames = candidates;
        }

        return null;
    }

    private static IntroductionPlan? FindPlan(SemanticModel model, SyntaxNode siteNode, ForwarderMethod forwarder, IReadOnlyList<IntroductionPlan> plannedIntroductions, CancellationToken cancellationToken)
    {
        // The introducer plans a field on the innermost type declaration that holds the site.
        var holderDeclaration = siteNode.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault();
        if (holderDeclaration is null || model.GetDeclaredSymbol(holderDeclaration, cancellationToken) is not INamedTypeSymbol holder)
        {
            return null;
        }

        return plannedIntroductions.FirstInOrderOrDefault(p => SameType(p.HolderType, holder) && SameType(p.NewEngineType, forwarder.TargetType));
    }

    private static bool ReceiverIsPlannedOldField(SemanticModel model, ExpressionSyntax receiver, IntroductionPlan plan, CancellationToken cancellationToken)
    {
        // Only a plain name or this.Name can be the planned old field; any other receiver shape matches no plan.
        var isPlainOrThis = receiver is IdentifierNameSyntax
            || receiver is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax };
        if (!isPlainOrThis)
        {
            return false;
        }

        if (model.GetSymbolInfo(receiver, cancellationToken).Symbol is not IFieldSymbol field)
        {
            return false;
        }

        return field.Name == plan.OldField.Name && SameType(field.ContainingType, plan.OldField.ContainingType);
    }

    private static bool IsInsideOldClass(SemanticModel model, SyntaxNode node, INamedTypeSymbol oldClass, CancellationToken cancellationToken)
    {
        foreach (var typeDeclaration in node.AncestorsAndSelf().OfType<TypeDeclarationSyntax>())
        {
            if (model.GetDeclaredSymbol(typeDeclaration, cancellationToken) is INamedTypeSymbol symbol && SameType(symbol, oldClass))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsInsideCref(SyntaxNode root, TextSpan span)
    {
        return root.FindToken(span.Start, findInsideTrivia: true).Parent?.AncestorsAndSelf().Any(n => n is CrefSyntax) == true;
    }

    private static bool IsNameOfUse(SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        foreach (var invocation in node.Ancestors().OfType<InvocationExpressionSyntax>())
        {
            if (IsNameOfInvocation(model, invocation, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    // nameof binds to no symbol; a user method that happens to be called nameof does.
    private static bool IsNameOfInvocation(SemanticModel model, InvocationExpressionSyntax invocation, CancellationToken cancellationToken)
    {
        return invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" } && model.GetSymbolInfo(invocation, cancellationToken).Symbol is null;
    }

    // A method or constructor call, an await, an assignment or ++/-- anywhere inside the receiver; dropping the receiver would drop its effect.
    internal static bool HasSideEffect(SemanticModel model, ExpressionSyntax receiver, CancellationToken cancellationToken)
    {
        return receiver.DescendantNodesAndSelf().Any(node => node switch
        {
            InvocationExpressionSyntax invocation => !IsNameOfInvocation(model, invocation, cancellationToken),
            BaseObjectCreationExpressionSyntax or AnonymousObjectCreationExpressionSyntax or AwaitExpressionSyntax or AssignmentExpressionSyntax => true,
            PrefixUnaryExpressionSyntax prefix => prefix.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.PreIncrementExpression) || prefix.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.PreDecrementExpression),
            PostfixUnaryExpressionSyntax postfix => postfix.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.PostIncrementExpression) || postfix.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.PostDecrementExpression),
            _ => false,
        });
    }

    private static bool ReceiverChainHasBinding(ExpressionSyntax receiver)
    {
        // Walks only the receiver chain (a.b.M, a.b().M, a.b[0].M); a binding inside an argument does not make the call conditional.
        var current = receiver;
        while (true)
        {
            switch (current)
            {
                case MemberBindingExpressionSyntax:
                case ElementBindingExpressionSyntax:
                    return true;
                case MemberAccessExpressionSyntax access:
                    current = access.Expression;
                    break;
                case InvocationExpressionSyntax invocation:
                    current = invocation.Expression;
                    break;
                case ElementAccessExpressionSyntax elementAccess:
                    current = elementAccess.Expression;
                    break;
                case ParenthesizedExpressionSyntax parenthesized:
                    current = parenthesized.Expression;
                    break;
                default:
                    return false;
            }
        }
    }

    // The receiver inside any nesting of casts, 'as', parentheses and postfix '!'.
    private static ExpressionSyntax UnwrapReceiver(ExpressionSyntax receiver)
    {
        return receiver switch
        {
            ParenthesizedExpressionSyntax parenthesized => UnwrapReceiver(parenthesized.Expression),
            CastExpressionSyntax cast => UnwrapReceiver(cast.Expression),
            BinaryExpressionSyntax binary when binary.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.AsExpression) => UnwrapReceiver(binary.Left),
            PostfixUnaryExpressionSyntax postfix when postfix.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.SuppressNullableWarningExpression) => UnwrapReceiver(postfix.Operand),
            _ => receiver,
        };
    }

    private static bool IsSimpleReceiver(ExpressionSyntax receiver)
    {
        // An identifier, this, or a chain of identifiers joined by '.' (_engine, this.Engine, Fixture.Engine); anything else (a call, an indexer, a cast) is not.
        return receiver switch
        {
            IdentifierNameSyntax => true,
            ThisExpressionSyntax => true,
            MemberAccessExpressionSyntax access => access.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.SimpleMemberAccessExpression) && access.Name is IdentifierNameSyntax && IsSimpleReceiver(access.Expression),
            _ => false,
        };
    }

    private static bool SameType(ITypeSymbol? left, ITypeSymbol? right)
    {
        if (left is null || right is null)
        {
            return false;
        }

        if (SymbolEqualityComparer.Default.Equals(left, right))
        {
            return true;
        }

        // Symbols of one type seen through two compilations compare unequal (see ReceiverCandidateLookup), so fall back to the fully-qualified name.
        var format = SymbolDisplayFormat.FullyQualifiedFormat.WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted);
        return string.Equals(left.ToDisplayString(format), right.ToDisplayString(format), StringComparison.Ordinal);
    }
}

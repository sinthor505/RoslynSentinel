using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RoslynSentinel.Engines.Basic;

/// <summary>Which of MoveMember's routes handled a moved member.</summary>
public enum MoveMemberRoute
{
    /// <summary>Static member: its declaration moves and every reference is rewritten to the target type (no receiver involved).</summary>
    StaticDirectRewrite,

    /// <summary>Instance member: every call site's receiver expression is rewritten (autoResolveCallSites / callSiteFixups).</summary>
    InstanceCallSiteRewrite,

    /// <summary>The target is a base type of the source class: the member is pulled up and call sites keep working unchanged.</summary>
    BaseTypePullUp,

    /// <summary>Instance member moved into a static class: it is made static and its callers are rewritten to the target type.</summary>
    StaticTargetConversion,
}

/// <summary>One moved member as MoveMember classified it: its name, whether it was detected as static, and the route taken.</summary>
public record MovedMemberClassification(string MemberName, bool IsStatic, MoveMemberRoute Route);

/// <summary>
/// The one place MoveMember decides whether a member to move is static or instance. The decision is by symbol
/// (<c>IsStatic</c> is true for a <c>const</c> field, which has no <c>static</c> keyword), so a batch of private static helpers
/// plus <c>const</c> fields is not misrouted to the instance path. A type (nested class, enum, delegate) and an operator
/// have no receiver and count as static. Without a usable semantic model the modifiers decide, treating <c>const</c> as static.
/// </summary>
internal static class MoveMemberStaticness
{
    public static bool IsStatic(MemberDeclarationSyntax member, SemanticModel? semanticModel, CancellationToken cancellationToken = default)
    {
        if (member is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax)
        {
            return true;
        }

        if (semanticModel != null && semanticModel.SyntaxTree == member.SyntaxTree)
        {
            var symbol = member is BaseFieldDeclarationSyntax field
                ? (field.Declaration.Variables.Count > 0 ? semanticModel.GetDeclaredSymbol(field.Declaration.Variables[0], cancellationToken) : null)
                : semanticModel.GetDeclaredSymbol(member, cancellationToken);
            if (symbol != null)
            {
                return symbol.IsStatic;
            }
        }

        return member.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.ConstKeyword));
    }

    /// <summary>The declared names of a moved member: one per field or event-field variable, else the member's own name.</summary>
    public static IReadOnlyList<string> Names(MemberDeclarationSyntax member) => member switch
    {
        BaseFieldDeclarationSyntax field => field.Declaration.Variables.Select(v => v.Identifier.Text).ToList(),
        MethodDeclarationSyntax method => [method.Identifier.Text],
        PropertyDeclarationSyntax property => [property.Identifier.Text],
        EventDeclarationSyntax eventDeclaration => [eventDeclaration.Identifier.Text],
        IndexerDeclarationSyntax => ["this[]"],
        BaseTypeDeclarationSyntax type => [type.Identifier.Text],
        DelegateDeclarationSyntax delegateDeclaration => [delegateDeclaration.Identifier.Text],
        OperatorDeclarationSyntax op => [$"operator {op.OperatorToken.Text}"],
        _ => [member.Kind().ToString()],
    };

    /// <summary>One classification row per moved member name (a multi-variable field gives one row per variable).</summary>
    public static List<MovedMemberClassification> Classify(IEnumerable<MemberDeclarationSyntax> membersToMove, SemanticModel? semanticModel, Func<MemberDeclarationSyntax, bool, MoveMemberRoute> routeOf, CancellationToken cancellationToken = default)
    {
        var rows = new List<MovedMemberClassification>();
        foreach (var member in membersToMove)
        {
            var isStatic = IsStatic(member, semanticModel, cancellationToken);
            var route = routeOf(member, isStatic);
            rows.AddRange(Names(member).Select(name => new MovedMemberClassification(name, isStatic, route)));
        }

        return rows;
    }

    /// <summary>The one-line text form of <see cref="Classify"/> for the result Notes.</summary>
    public static string Describe(IReadOnlyList<MovedMemberClassification> rows) =>
        "Moved member classification: " + string.Join("; ", rows.Select(r => $"{r.MemberName} = {(r.IsStatic ? "static" : "instance")} ({r.Route})"));
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

// Ratchet for the broad-catch rule of plan_exception_taxonomy (Step 7, Q2). In the Services.* and Tools.* projects a
// `catch (Exception)` whose block throws a new exception must skip the family: its `when` filter mentions SentinelException,
// or checks only .NET types. A checked type name counts as a project type when a repo file declares it; a filter with no
// type check (for example `when (flag)`) is flagged. A bare `throw;` and a catch that returns a result do not count.
// The failure message lists each flagged catch as file:line.
[TestFixture]
[Category("Ratchet")]
public class BroadCatchFamilyFilterTests
{
    private const string FamilyTypeName = "SentinelException";

    [Test]
    public void BroadCatchThatThrows_SkipsTheFamily()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var projectTypeNames = CollectProjectTypeNames(repo);
        var broadCatchCount = 0;
        var flagged = new List<string>();
        foreach (var (relativePath, root) in RepoSourceScan.ParseSources(repo, IncludeScannedProject, includeServerControl: true))
        {
            foreach (var catchClause in root.DescendantNodes().OfType<CatchClauseSyntax>().Where(IsBroadCatch))
            {
                broadCatchCount++;
                var thrown = ThrownNew(catchClause).ToList();
                if (thrown.Count == 0 || IsFiltered(catchClause, projectTypeNames))
                {
                    continue;
                }

                var line = catchClause.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                var filter = catchClause.Filter?.FilterExpression?.ToString() ?? "none";
                flagged.Add($"{relativePath}:{line} in {EnclosingMemberName(catchClause)}: throws {thrown[0]}; filter: {filter}");
            }
        }

        Assert.That(broadCatchCount, Is.GreaterThan(0), "The scan found no catch (Exception) clause; the scanner matches nothing.");
        Assert.That(flagged, Is.Empty,
            "Broad catches that throw a new exception must filter out SentinelException (when (ex is not SentinelException ...)) "
            + "or check only .NET types. Flagged:\n" + string.Join("\n", flagged));
    }

    private static bool IncludeScannedProject(string dirName) =>
        dirName.StartsWith("RoslynSentinel.Services.", StringComparison.Ordinal)
        || dirName.StartsWith("RoslynSentinel.Tools.", StringComparison.Ordinal)
        || dirName == "RoslynSentinel.SubAgent.Harness";

    private static bool IncludeProductProject(string dirName) =>
        dirName.StartsWith("RoslynSentinel.", StringComparison.Ordinal)
        && !dirName.StartsWith("RoslynSentinel.Tests", StringComparison.Ordinal);

    // Every type name the product projects declare, so a filter that checks one of them is a project type, not a .NET type.
    private static HashSet<string> CollectProjectTypeNames(string repo)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, root) in RepoSourceScan.ParseSources(repo, IncludeProductProject))
        {
            foreach (var declaration in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                names.Add(declaration.Identifier.ValueText);
            }
        }

        return names;
    }

    private static bool IsBroadCatch(CatchClauseSyntax catchClause) =>
        catchClause.Declaration is { } declaration
        && declaration.Type.ToString().Trim() is "Exception" or "System.Exception";

    // The operand of each `throw new` statement or throw expression in the catch block.
    private static IEnumerable<BaseObjectCreationExpressionSyntax> ThrownNew(CatchClauseSyntax catchClause) =>
        catchClause.Block.DescendantNodes()
            .Select(node => node switch
            {
                ThrowStatementSyntax statement => statement.Expression,
                ThrowExpressionSyntax expression => expression.Expression,
                _ => null,
            })
            .OfType<BaseObjectCreationExpressionSyntax>();

    private static bool IsFiltered(CatchClauseSyntax catchClause, HashSet<string> projectTypeNames)
    {
        var filter = catchClause.Filter?.FilterExpression;
        if (filter is null)
        {
            return false;
        }

        if (filter.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
            .Any(name => name.Identifier.ValueText == FamilyTypeName))
        {
            return true;
        }

        // Only .NET types: at least one type check, and none of the checked names is a type the product projects declare.
        var checkedNames = filter.DescendantNodesAndSelf().OfType<IsPatternExpressionSyntax>()
            .SelectMany(isPattern => isPattern.Pattern.DescendantNodesAndSelf())
            .Select(CheckedTypeName)
            .OfType<string>()
            .ToList();
        return checkedNames.Count > 0 && checkedNames.All(name => !projectTypeNames.Contains(name));
    }

    private static string? CheckedTypeName(SyntaxNode node) => node switch
    {
        TypePatternSyntax typePattern => LastName(typePattern.Type),
        DeclarationPatternSyntax declarationPattern => LastName(declarationPattern.Type),
        ConstantPatternSyntax constantPattern => LastName(constantPattern.Expression),
        _ => null,
    };

    private static string? LastName(SyntaxNode? node) => node switch
    {
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
        SimpleNameSyntax simple => simple.Identifier.ValueText,
        _ => null,
    };

    private static string EnclosingMemberName(SyntaxNode node) =>
        node.Ancestors()
            .Select(ancestor => ancestor switch
            {
                MethodDeclarationSyntax method => method.Identifier.ValueText,
                LocalFunctionStatementSyntax local => local.Identifier.ValueText,
                ConstructorDeclarationSyntax constructor => constructor.Identifier.ValueText,
                _ => null,
            })
            .OfType<string>()
            .FirstOrDefault() ?? "<no method>";
}

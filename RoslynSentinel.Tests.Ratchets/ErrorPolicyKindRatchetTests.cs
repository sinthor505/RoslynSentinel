using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using NUnit.Framework;

using RoslynSentinel.Common.ErrorPolicy;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Ratchets;

// Ratchet for error-policy kinds (plan_error_codes_follow_cause.md): every missing-target kind that a Common, Engines.Basic, Engines.Advanced or Tools.Basic
// throw site passes to NotFoundException or MemberRefactoringNotFound must be a MissingTargetKinds.<Name> constant, not a string literal,
// and must either map through ErrorPolicyClassifier.MapKind or be deliberately unmapped (MissingTargetKinds.UnmappedKinds).
// Rule: use MissingTargetKinds constants; a new kind goes into MissingTargetKinds (Common) and into one of its three sets (FileKinds, SymbolKinds, UnmappedKinds).
// Non-constant arguments (variables, ?? expressions) are skipped.
[TestFixture]
[Category("ErrorPolicyKindRatchet")]
[Category("Ratchet")]
public class ErrorPolicyKindRatchetTests
{
    // Exactly the number of kind sites CollectKindSites finds in ScannedProjects (measured 196 at HEAD 121e33c1 by running this class with the floor raised
    // and reading the count from the assertion message). Lower it only with a deliberate site removal; a drop means the scan stopped matching throw sites.
    // 196 -> 194: the two "Solution path not found" throws became PreconditionNotMetException (no missing-target kind).
    // 194 -> 189: five refusals that are not lookup misses became TargetIneligibleException or SnippetLookup.ResolveOrThrow (MemberMove, ProjectStructure, SyntaxUpgrade).
    private const int MinimumKindSites = 189;
    private const string FactoryType = "MemberRefactoringNotFound";
    private const string DeclarationFactoryType = "DeclarationNotFound";
    private const string FactoryFile = "RoslynSentinel.Engines.Core/NotFound/MemberRefactoringNotFound.cs";

    private static readonly string[] ScannedProjects = { "RoslynSentinel.Common", "RoslynSentinel.Tools.Core", "RoslynSentinel.Git", "RoslynSentinel.Engines.Basic", "RoslynSentinel.Engines.Advanced", "RoslynSentinel.Engines.Core", "RoslynSentinel.Engines.BuildTest", "RoslynSentinel.Engines.Analysis", "RoslynSentinel.Engines.Modernization", "RoslynSentinel.Engines.Core.Workspace", "RoslynSentinel.Tools.Basic", "RoslynSentinel.Services.Core", "RoslynSentinel.Rendering", "RoslynSentinel.Services.Basic", "RoslynSentinel.Services.Advanced", "RoslynSentinel.Services.SubAgent", "RoslynSentinel.SubAgent.Harness" };

    // Statement-like and structural targets with no policy key. Compared case-insensitively.
    private static readonly IReadOnlySet<string> DeliberatelyUnmappedKinds = MissingTargetKinds.UnmappedKinds;

    private static string RepoRoot() => RepoRootLocator.Find(AppContext.BaseDirectory);

    private static bool IsScannedProject(string directoryName) => ScannedProjects.Contains(directoryName, StringComparer.Ordinal);

    private static List<(string RelativePath, SyntaxNode Root)> ParseScannedSources() => RepoSourceScan.ParseSources(RepoRoot(), IsScannedProject, includeServerControl: true);

    // Every production project: a RoslynSentinel.* directory holding a .csproj whose name does not start with RoslynSentinel.Tests (the test and test-support projects).
    private static bool IsProductionProject(string directoryName)
    {
        if (!directoryName.StartsWith("RoslynSentinel.", StringComparison.Ordinal) || directoryName.StartsWith("RoslynSentinel.Tests", StringComparison.Ordinal))
        {
            return false;
        }

        return Directory.EnumerateFiles(Path.Combine(RepoRoot(), directoryName), "*.csproj", SearchOption.TopDirectoryOnly).Any();
    }

    // Parses every .cs file of the projects the predicate accepts (see RepoSourceScan).
    private static List<(string RelativePath, SyntaxNode Root)> ParseSources(Func<string, bool> includeProject) => RepoSourceScan.ParseSources(RepoRoot(), includeProject);

    // The argument for a parameter: the named one when the call names it, otherwise the positional one at the given index.
    private static ExpressionSyntax? ArgumentAt(BaseArgumentListSyntax? list, int position, string name)
    {
        if (list is null)
        {
            return null;
        }

        var named = list.Arguments.FirstOrDefault(argument => argument.NameColon?.Name.Identifier.ValueText == name);
        if (named is not null)
        {
            return named.Expression;
        }

        return list.Arguments.Where(argument => argument.NameColon is null).ElementAtOrDefault(position)?.Expression;
    }

    // The missing-target kind an argument passes: a string literal, or a MissingTargetKinds.<Name> constant resolved to its value.
    // IsLiteral is false for the constant form. Any other argument (a variable, a ?? expression) gives a null Kind and is skipped.
    private static (string? Kind, bool IsLiteral) KindOf(ExpressionSyntax? expression)
    {
        if (expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression))
        {
            return (literal.Token.ValueText, true);
        }

        if (expression is MemberAccessExpressionSyntax access
            && access.Expression is IdentifierNameSyntax receiver
            && receiver.Identifier.ValueText == nameof(MissingTargetKinds))
        {
            var field = typeof(MissingTargetKinds).GetField(access.Name.Identifier.ValueText, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            return (field is { IsLiteral: true } ? (string?)field.GetRawConstantValue() : null, false);
        }

        return (null, false);
    }

    private static bool IsToolNotFoundType(TypeSyntax type) => type switch
    {
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText == "NotFoundException",
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText == "NotFoundException",
        _ => false,
    };

    // Matches <factoryType>.<method>(...) anywhere, and the unqualified <method>(...) inside the factory file itself. Generalised over the factory type: it now serves
    // MemberRefactoringNotFound and DeclarationNotFound, so callers pass the receiver name explicitly.
    private static bool IsFactoryCall(InvocationExpressionSyntax invocation, string factoryType, string method, bool inFactoryFile)
    {
        if (invocation.Expression is MemberAccessExpressionSyntax access)
        {
            return access.Expression is IdentifierNameSyntax receiver
                && receiver.Identifier.ValueText == factoryType
                && access.Name.Identifier.ValueText == method;
        }

        return inFactoryFile && invocation.Expression is IdentifierNameSyntax call && call.Identifier.ValueText == method;
    }

    private static void AddSite(List<(string Kind, string Site, bool IsLiteral)> sites, string relativePath, SyntaxNode node, (string? Kind, bool IsLiteral) kind)
    {
        if (kind.Kind is null)
        {
            return;
        }

        var line = node.SyntaxTree.GetLineSpan(node.Span).StartLinePosition.Line + 1;
        sites.Add((kind.Kind, relativePath + ":" + line, kind.IsLiteral));
    }

    private static List<(string Kind, string Site, bool IsLiteral)> CollectKindSites(IEnumerable<(string RelativePath, SyntaxNode Root)> sources)
    {
        var sites = new List<(string Kind, string Site, bool IsLiteral)>();
        foreach (var (relativePath, root) in sources)
        {
            var inFactoryFile = relativePath == FactoryFile;
            foreach (var node in root.DescendantNodes())
            {
                if (node is ObjectCreationExpressionSyntax creation && IsToolNotFoundType(creation.Type))
                {
                    AddSite(sites, relativePath, creation, KindOf(ArgumentAt(creation.ArgumentList, 1, "missingTargetKind")));
                }
                else if (node is ImplicitObjectCreationExpressionSyntax implicitCreation && inFactoryFile)
                {
                    AddSite(sites, relativePath, implicitCreation, KindOf(ArgumentAt(implicitCreation.ArgumentList, 1, "missingTargetKind")));
                }
                else if (node is InvocationExpressionSyntax invocation)
                {
                    if (IsFactoryCall(invocation, FactoryType, "Declaration", inFactoryFile))
                    {
                        // The sixth parameter (missingTargetKind) wins; otherwise the kindLabel (first) argument is the kind.
                        var kind = KindOf(ArgumentAt(invocation.ArgumentList, 5, "missingTargetKind"));
                        if (kind.Kind is null)
                        {
                            kind = KindOf(ArgumentAt(invocation.ArgumentList, 0, "kindLabel"));
                        }

                        AddSite(sites, relativePath, invocation, kind);
                    }
                    else if (IsFactoryCall(invocation, FactoryType, "Unresolved", inFactoryFile))
                    {
                        AddSite(sites, relativePath, invocation, KindOf(ArgumentAt(invocation.ArgumentList, 0, "missingTargetKind")));
                    }
                    else if (IsFactoryCall(invocation, DeclarationFactoryType, "NotFound", false))
                    {
                        AddSite(sites, relativePath, invocation, KindOf(ArgumentAt(invocation.ArgumentList, 6, "missingTargetKind")));
                    }
                    else if (IsFactoryCall(invocation, DeclarationFactoryType, "NoneDeclared", false))
                    {
                        AddSite(sites, relativePath, invocation, KindOf(ArgumentAt(invocation.ArgumentList, 3, "missingTargetKind")));
                    }
                }
            }
        }

        return sites;
    }

    [Test]
    public void LiteralMissingTargetKinds_AreMappedOrDeliberatelyUnmapped()
    {
        var sources = ParseScannedSources();
        Assert.That(sources, Is.Not.Empty, "The scan found no .cs files in the scanned projects; the repo root lookup is broken.");

        var sites = CollectKindSites(sources);
        Assert.That(
            sites.Count,
            Is.GreaterThanOrEqualTo(MinimumKindSites),
            $"The scan found {sites.Count} missing-target kind sites (literal or MissingTargetKinds constant); expected at least {MinimumKindSites}. The scan is probably not matching the throw sites.");

        var offenders = sites
            .Where(site => !DeliberatelyUnmappedKinds.Contains(site.Kind) && ErrorPolicyClassifier.MapKind(FailureCode.NotFound, site.Kind) is null)
            .OrderBy(site => site.Site, StringComparer.Ordinal)
            .Select(site => $"  '{site.Kind}' at {site.Site}")
            .ToList();

        Assert.That(
            offenders,
            Is.Empty,
            "Literal missing-target kinds with no policy mapping. A new kind must be added to ErrorPolicyClassifier SymbolKinds/FileKinds, "
                + "or to MissingTargetKinds.UnmappedKinds (Common):" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Test]
    public void NoRawLiteralMissingTargetKinds_UseMissingTargetKindsConstants()
    {
        var literals = CollectKindSites(ParseScannedSources())
            .Where(site => site.IsLiteral)
            .OrderBy(site => site.Site, StringComparer.Ordinal)
            .Select(site => $"  {site.Site} (kind \"{site.Kind}\") - use MissingTargetKinds.<Name>")
            .ToList();

        Assert.That(
            literals,
            Is.Empty,
            "Missing-target kinds must be passed as MissingTargetKinds constants, not string literals:" + Environment.NewLine + string.Join(Environment.NewLine, literals));
    }

    // Ban: no production code (every non-test project, not just ScannedProjects) may build a NotFoundException without a missing-target kind, because the
    // error-policy filter needs the kind to classify a not-found. A kind is the second positional argument or a named missingTargetKind: argument; a named
    // snippet:/candidates: argument in second position is not one. Scope: an explicit `new NotFoundException(...)`, qualified or not. A target-typed
    // `new(...)` is out of scope (the target type is not visible without a semantic model); the scan skips it.
    [Test]
    public void ToolNotFoundException_InProductionCode_AlwaysCarriesAMissingTargetKind()
    {
        var sources = ParseSources(IsProductionProject);
        Assert.That(sources, Is.Not.Empty, "The scan found no .cs files in the production projects; the repo root lookup is broken.");

        var offenders = new List<string>();
        foreach (var (relativePath, root) in sources)
        {
            foreach (var creation in root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
            {
                if (!IsToolNotFoundType(creation.Type) || ArgumentAt(creation.ArgumentList, 1, "missingTargetKind") is not null)
                {
                    continue;
                }

                var line = creation.SyntaxTree.GetLineSpan(creation.Span).StartLinePosition.Line + 1;
                offenders.Add($"  {relativePath}:{line}");
            }
        }

        Assert.That(
            offenders,
            Is.Empty,
            "NotFoundException built without a missing-target kind in production code. Pass a MissingTargetKinds constant as the second argument (or missingTargetKind:):"
                + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Test]
    public void DeliberatelyUnmappedKinds_MapToNull()
    {
        var mapped = DeliberatelyUnmappedKinds
            .Where(kind => ErrorPolicyClassifier.MapKind(FailureCode.NotFound, kind) is not null)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.That(
            mapped,
            Is.Empty,
            "These kinds are listed as deliberately unmapped but now map to a policy key; remove them from MissingTargetKinds.UnmappedKinds (Common): "
                + string.Join(", ", mapped));
    }
}

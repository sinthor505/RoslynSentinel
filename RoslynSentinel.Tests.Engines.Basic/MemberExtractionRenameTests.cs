using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.Extraction;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// The rename steps of ExtractClassWithForwarders: renaming a type to a fresh sentinel name and back must leave the
/// solution text unchanged, and sentinel names must be valid identifiers that avoid taken names.
/// </summary>
[TestFixture]
public class MemberExtractionRenameTests
{
    private const string FooSource =
        "public class Foo\n" +
        "{\n" +
        "    public Foo() { }\n" +
        "\n" +
        "    /// <summary>Uses <see cref=\"Foo\"/>.</summary>\n" +
        "    public string Describe()\n" +
        "    {\n" +
        "        var t = typeof(Foo);\n" +
        "        return nameof(Foo) + t.Name;\n" +
        "    }\n" +
        "}\n";

    private const string CallerSource =
        "public class Caller\n" +
        "{\n" +
        "    public object Make() => new Foo();\n" +
        "}\n";

    [Test]
    public async Task RenameRoundTrip_ProducesEmptyDiff()
    {
        using var workspace = InMemoryWorkspace.Create(("Foo.cs", FooSource), ("Caller.cs", CallerSource));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);

        var foo = await FindTypeAsync(s0, "Foo", ct);
        var sentinel = ExtractionSolutionOps.NewSentinelName("Foo", new HashSet<string>());
        var s1 = await ExtractionSolutionOps.RenameTypeAsync(s0, foo, sentinel, ct);

        var s1Compilation = await s1.Projects.Single().GetCompilationAsync(ct);
        var errors = s1Compilation!.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.That(errors, Is.Empty);
        Assert.That(s1Compilation.GetTypeByMetadataName(sentinel), Is.Not.Null);

        var sentinelType = await FindTypeAsync(s1, sentinel, ct);
        var s5 = await ExtractionSolutionOps.RenameTypeAsync(s1, sentinelType, "Foo", ct);

        var diff = await ExtractionSolutionOps.DiffAsync(s0, s5, null, ct);
        Assert.That(diff, Has.Count.EqualTo(0));
    }

    [Test]
    public void Sentinel_IsValidIdentifierAndAvoidsTakenNames()
    {
        var taken = new HashSet<string> { "Source", "Source_taken" };
        var seen = new HashSet<string>();

        for (var i = 0; i < 20; i++)
        {
            var name = ExtractionSolutionOps.NewSentinelName("Source", taken);

            Assert.That(SyntaxFacts.IsValidIdentifier(name), Is.True, $"'{name}' is not a valid identifier");
            Assert.That(taken, Does.Not.Contain(name), $"'{name}' is a taken name");
            Assert.That(seen.Add(name), Is.True, $"'{name}' repeated an earlier sentinel");
            taken.Add(name);
        }

        var first = ExtractionSolutionOps.NewSentinelName("Source", new HashSet<string>());
        var second = ExtractionSolutionOps.NewSentinelName("Source", new HashSet<string>());
        Assert.That(first, Is.Not.EqualTo(second));
    }

    private static async Task<INamedTypeSymbol> FindTypeAsync(Solution solution, string metadataName, CancellationToken ct)
    {
        var compilation = await solution.Projects.Single().GetCompilationAsync(ct);
        return compilation!.GetTypeByMetadataName(metadataName)
            ?? throw new InvalidOperationException($"Type '{metadataName}' was not found in the solution.");
    }
}

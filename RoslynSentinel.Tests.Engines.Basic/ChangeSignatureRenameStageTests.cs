using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>The rename stage of ChangeSignature: placeholder renames across the hierarchy, then composition and diff.</summary>
[TestFixture]
[Category("ChangeSignatureResult")]
public class ChangeSignatureRenameStageTests
{
    private const string Eol = "\r\n";
    private const string PlaceholderMarker = "__renaming";

    private static string Lines(params string[] lines) => string.Join(Eol, lines) + Eol;

    private static async Task<ChangeSignatureTarget> TargetAsync(InMemoryWorkspace workspace, string typeName, string methodName)
    {
        var solution = workspace.Manager.CurrentSolution!;
        var compilation = await solution.Projects.Single().GetCompilationAsync();
        var method = compilation!.GetTypeByMetadataName(typeName)!.GetMembers(methodName).OfType<IMethodSymbol>().Single();
        var parameters = method.Parameters.Select(p => new MethodParameterInfo(p.Name, p.Type.ToDisplayString(), null)).ToList();
        return new ChangeSignatureTarget(solution, method, method.GetDocumentationCommentId()!, false, parameters);
    }

    // Every argument and every parameter use by the position it binds to, which a rename must not change.
    private static async Task<List<string>> BindingsAsync(Solution solution)
    {
        var bindings = new List<string>();
        foreach (var document in solution.Projects.Single().Documents.OrderBy(d => d.Name, StringComparer.Ordinal))
        {
            var root = await document.GetSyntaxRootAsync();
            var model = await document.GetSemanticModelAsync();
            foreach (var node in root!.DescendantNodes())
            {
                if (node is InvocationExpressionSyntax invocation && model!.GetOperation(invocation) is IInvocationOperation operation)
                {
                    bindings.AddRange(operation.Arguments.Select(a => $"argument {a.Value.Syntax} -> {a.Parameter!.Ordinal}"));
                }
                else if (node is IdentifierNameSyntax identifier && identifier.Parent is not NameColonSyntax
                    && model!.GetSymbolInfo(identifier).Symbol is IParameterSymbol parameter)
                {
                    bindings.Add($"use -> {parameter.Ordinal}");
                }
            }
        }

        return bindings;
    }

    private static async Task AssertCompilesAsync(Solution solution)
    {
        var compilation = await solution.Projects.Single().GetCompilationAsync();
        var errors = compilation!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString());
        Assert.That(errors, Is.Empty);
    }

    private static async Task<List<string>> ParameterNamesAsync(Solution solution, string typeName, string methodName)
    {
        var compilation = await solution.Projects.Single().GetCompilationAsync();
        var method = compilation!.GetTypeByMetadataName(typeName)!.GetMembers(methodName).OfType<IMethodSymbol>().Single();
        return method.Parameters.Select(p => p.Name).ToList();
    }

    [TestCase(new[] { 0, 1 }, new[] { "second", "first" }, "second,first,third")]
    [TestCase(new[] { 0, 1, 2 }, new[] { "second", "third", "fourth" }, "second,third,fourth")]
    public async Task Swap_KeepsBehaviour(int[] indexes, string[] names, string expectedNames)
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Calc.cs", Lines(
                "public static class Calc",
                "{",
                "    public static int Sub(int first, int second, int third) => first - (second * 10) - (third * 100);",
                "}")),
            ("Caller.cs", Lines(
                "public static class Caller",
                "{",
                "    public static int Use() => Calc.Sub(1, 2, 3) + Calc.Sub(third: 4, first: 5, second: 6);",
                "}")));
        var target = await TargetAsync(workspace, "Calc", "Sub");
        var before = await BindingsAsync(target.Solution);
        var renames = indexes.Zip(names, (index, name) => new ParameterRename(index, name)).ToList();

        var result = await ChangeSignatureRenameStage.ApplyAsync(target, renames, new HashSet<int>(), CancellationToken.None);

        Assert.That(result.Error, Is.Null);
        var renamed = result.Request!.Solution;
        await AssertCompilesAsync(renamed);
        Assert.That(string.Join(",", await ParameterNamesAsync(renamed, "Calc", "Sub")), Is.EqualTo(expectedNames));
        Assert.That(await BindingsAsync(renamed), Is.EqualTo(before));
        Assert.That(result.Request.OldNames.Keys, Is.EquivalentTo(indexes));

        var composed = await ChangeSignatureRenameStage.ComposeAsync(target.Solution, result.Request, null, names, null, CancellationToken.None);

        Assert.That(composed.Changes, Has.Count.EqualTo(2));
        Assert.That(composed.Changes.Values, Has.None.Contains(PlaceholderMarker));
        Assert.That(composed.Mentions.Select(m => m.OldName), Is.Empty);
    }

    [Test]
    public async Task InterfaceAndImplementation_OneRowPerCounterpart_OldNameMentionReported()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("IRun.cs", Lines("public interface IRun", "{", "    void Run(int a, int b);", "}")),
            ("Runner.cs", Lines(
                "public class Runner : IRun",
                "{",
                "    public void Run(int a, int b) { var text = \"a\"; }",
                "}")));
        var target = await TargetAsync(workspace, "IRun", "Run");

        var result = await ChangeSignatureRenameStage.ApplyAsync(
            target, [new ParameterRename(0, "x"), new ParameterRename(1, "y")], new HashSet<int>(), CancellationToken.None);

        Assert.That(result.Error, Is.Null);
        Assert.That(result.Counterparts, Has.Count.EqualTo(1));
        Assert.That(result.Counterparts.Single().Outcome, Is.EqualTo(ItemOutcome.Succeeded));
        Assert.That(result.Counterparts.Single().Line, Is.EqualTo(3));
        Assert.That(await ParameterNamesAsync(result.Request!.Solution, "Runner", "Run"), Is.EqualTo(new[] { "x", "y" }));

        var composed = await ChangeSignatureRenameStage.ComposeAsync(target.Solution, result.Request, null, ["x", "y"], null, CancellationToken.None);

        Assert.That(composed.Mentions.Select(m => m.OldName), Is.EqualTo(new[] { "a" }));
    }

    [Test]
    public async Task RemovedNameReused_DocElementsOfEveryDeclarationAreRewritten()
    {
        static string[] Documented(string declaration) =>
        [
            "    /// <summary>Uses <paramref name=\"first\"/>.</summary>",
            "    /// <param name=\"first\">Removed.</param>",
            "    /// <param name=\"second\">Kept.</param>",
            declaration,
        ];
        using var workspace = InMemoryWorkspace.Create(
            ("IRun.cs", Lines(["public interface IRun", "{", .. Documented("    void Run(int first, int second);"), "}"])),
            ("Runner.cs", Lines(["public class Runner : IRun", "{", .. Documented("    public void Run(int first, int second) { }"), "}"])));
        var target = await TargetAsync(workspace, "IRun", "Run");

        var result = await ChangeSignatureRenameStage.ApplyAsync(
            target, [new ParameterRename(1, "first")], new HashSet<int> { 0 }, CancellationToken.None);

        Assert.That(result.Error, Is.Null);
        Assert.That(result.Request!.OldNames, Is.EquivalentTo(new Dictionary<int, string> { [0] = "first", [1] = "second" }));
        foreach (var document in result.Request.Solution.Projects.Single().Documents)
        {
            var text = (await document.GetTextAsync()).ToString();
            var docLines = text.Split(Eol).Where(line => line.TrimStart().StartsWith("///", StringComparison.Ordinal)).ToList();
            Assert.That(docLines, Is.EqualTo(new[]
            {
                "    /// <summary>Uses <c>first</c>.</summary>",
                "    /// <param name=\"first\">Kept.</param>",
            }), document.Name);
        }
    }

    [Test]
    public async Task RenameToTheSameName_HasNoRequest()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Calc.cs", Lines("public static class Calc", "{", "    public static void Run(int a) { }", "}")));
        var target = await TargetAsync(workspace, "Calc", "Run");

        var result = await ChangeSignatureRenameStage.ApplyAsync(target, [new ParameterRename(0, "a")], new HashSet<int>(), CancellationToken.None);

        Assert.That(result.Error, Is.Null);
        Assert.That(result.Request, Is.Null);
        Assert.That(result.Counterparts, Is.Empty);
    }
}

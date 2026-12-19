using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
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

        // While planning, every line keeps the committed file's line number.
        foreach (var document in result.Request.Solution.Projects.Single().Documents.Where(d => d.Name is "IRun.cs" or "Runner.cs"))
        {
            var committed = await target.Solution.GetDocument(document.Id)!.GetTextAsync();
            Assert.That((await document.GetTextAsync()).Lines.Count, Is.EqualTo(committed.Lines.Count), document.Name);
        }

        var composed = await ChangeSignatureRenameStage.ComposeAsync(target.Solution, result.Request, null, ["first"], null, CancellationToken.None);

        Assert.That(composed.Changes, Has.Count.EqualTo(2));
        foreach (var (path, text) in composed.Changes)
        {
            var docLines = text.Split(Eol).Where(line => line.TrimStart().StartsWith("///", StringComparison.Ordinal)).ToList();
            Assert.That(docLines, Is.EqualTo(new[]
            {
            "    /// <summary>Uses <c>first</c>.</summary>",
            "    /// <param name=\"first\">Kept.</param>",
        }), path.ToString());
        }
    }

    // The stage, then the planner on its solution, then composition: what the service does for a mixed change.
    private static async Task<(ChangeSignatureResult Planned, ComposedSignatureChange Composed)> ChangeAsync(
        InMemoryWorkspace workspace,
        ChangeSignatureTarget target,
        string[] newNames,
        IReadOnlyList<SignatureParameterSpec> parameters,
        IReadOnlyList<ParameterRename> renames,
        ChangeSignatureOldSignature oldSignature = ChangeSignatureOldSignature.auto)
    {
        var removed = Enumerable.Range(0, target.Symbol.Parameters.Length)
            .Except(parameters.OfType<ExistingParameterSpec>().Select(p => p.OriginalIndex))
            .ToHashSet();
        var stage = await ChangeSignatureRenameStage.ApplyAsync(target, renames, removed, CancellationToken.None);
        Assert.That(stage.Error, Is.Null);
        var planned = await new RoslynSentinel.Engines.Basic.SignatureEdit.ChangeSignatureEngine(workspace.Manager).ChangeSignatureAsync(
            "Calc.cs", target.Symbol.Name, parameters, oldSignature: oldSignature, renamedBase: stage.Request);
        Assert.That(planned.Error, Is.Null);
        var composed = await ChangeSignatureRenameStage.ComposeAsync(target.Solution, stage.Request!, planned.Changes, newNames, null, CancellationToken.None);
        return (planned, composed);
    }

    private static async Task<Solution> WithChangesAsync(Solution solution, DocumentChangeSet changes)
    {
        foreach (var (path, text) in changes)
        {
            var document = DocumentLookup.RequireDocument(solution, path);
            var encoding = (await document.GetTextAsync()).Encoding;
            solution = solution.WithDocumentText(document.Id, SourceText.From(text, encoding));
        }

        return solution;
    }

    private static List<string> FileNames(DocumentChangeSet changes) =>
        changes.Keys.Select(path => Path.GetFileName(path.ToString())).ToList();

    [Test]
    public async Task Swap_KeepsBehaviour_RemovedNameReused()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Calc.cs", Lines(
                "public static class Calc",
                "{",
                "    public static int Sub(int first, int second, int third) => second - (third * 10);",
                "}")),
            ("Caller.cs", Lines(
                "public static class Caller",
                "{",
                "    public static int Use() => Calc.Sub(1, 2, 3) + Calc.Sub(third: 4, first: 5, second: 6);",
                "}")));
        var target = await TargetAsync(workspace, "Calc", "Sub");

        var (_, composed) = await ChangeAsync(
            workspace, target, ["first", "third"],
            [new ExistingParameterSpec(1), new ExistingParameterSpec(2)],
            [new ParameterRename(1, "first")]);

        var changed = await WithChangesAsync(target.Solution, composed.Changes);
        await AssertCompilesAsync(changed);
        Assert.That(composed.Changes.Values, Has.None.Contains(PlaceholderMarker));
        Assert.That(await ParameterNamesAsync(changed, "Calc", "Sub"), Is.EqualTo(new[] { "first", "third" }));
        // The kept parameters are now at positions 0 and 1, and each argument still reaches the same logical parameter.
        Assert.That(await BindingsAsync(changed), Is.EquivalentTo(new[]
        {
            "use -> 0",
            "use -> 1",
            "argument 2 -> 0",
            "argument 3 -> 1",
            "argument 6 -> 0",
            "argument 4 -> 1",
        }));
    }

    [Test]
    public async Task MixedRenameReorder_OneChangeSet()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Calc.cs", Lines(
                "public static class Calc",
                "{",
                "    public static int Sub(int a, int b) => a - b;",
                "}")),
            ("Caller.cs", Lines(
                "public static class Caller",
                "{",
                "    public static int Use() => Calc.Sub(1, 2);",
                "}")),
            // Named in the new order already: only the rename changes this file.
            ("Named.cs", Lines(
                "public static class Named",
                "{",
                "    public static int Use() => Calc.Sub(b: 3, a: 4);",
                "}")));
        var target = await TargetAsync(workspace, "Calc", "Sub");

        var (planned, composed) = await ChangeAsync(
            workspace, target, ["x", "b"],
            [new ExistingParameterSpec(1), new ExistingParameterSpec(0)],
            [new ParameterRename(0, "x")]);

        var changed = await WithChangesAsync(target.Solution, composed.Changes);
        await AssertCompilesAsync(changed);
        Assert.That(await ParameterNamesAsync(changed, "Calc", "Sub"), Is.EqualTo(new[] { "b", "x" }));
        Assert.That(FileNames(composed.Changes), Is.EquivalentTo(new[] { "Calc.cs", "Caller.cs", "Named.cs" }));
        Assert.That(FileNames(planned.Changes), Is.EquivalentTo(new[] { "Calc.cs", "Caller.cs" }));
    }

    // The wording is the behaviour under test: the refusal names the original parameter and no placeholder.
    [Test]
    [Category("MessageTextSubject")]
    public async Task RemovedNameStillUsedInBody_RefusalNamesOriginal()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Calc.cs", Lines(
                "public static class Calc",
                "{",
                "    public static int Sub(int first, int second) => first - second;",
                "}")));
        var target = await TargetAsync(workspace, "Calc", "Sub");
        var stage = await ChangeSignatureRenameStage.ApplyAsync(target, [new ParameterRename(1, "first")], new HashSet<int> { 0 }, CancellationToken.None);

        var thrown = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await new RoslynSentinel.Engines.Basic.SignatureEdit.ChangeSignatureEngine(workspace.Manager)
            .ChangeSignatureAsync("Calc.cs", "Sub", [new ExistingParameterSpec(1)], renamedBase: stage.Request));

        Assert.That(thrown!.Message, Does.Contain("'first'").And.Not.Contain(PlaceholderMarker));
    }

    [Test]
    public async Task Wrapper_KeepsOldNames()
    {
        // The new default 'Limit' is private to Calc, so the call in Caller cannot take it and stays on the wrapper.
        using var workspace = InMemoryWorkspace.Create(
            ("Calc.cs", Lines(
                "public class Calc",
                "{",
                "    private const int Limit = 5;",
                "",
                "    public int Sub(int a, int b) => a - b;",
                "",
                "    public int Inside() => Sub(b: 6, a: 7);",
                "}")),
            ("Caller.cs", Lines(
                "public static class Caller",
                "{",
                "    public static int Use(Calc calc) => calc.Sub(b: 2, a: 1);",
                "}")));
        var target = await TargetAsync(workspace, "Calc", "Sub");

        var (planned, composed) = await ChangeAsync(
            workspace, target, ["x", "y", "scale"],
            [new ExistingParameterSpec(0), new ExistingParameterSpec(1), new NewParameterSpec("scale", "int", "Limit")],
            [new ParameterRename(0, "x"), new ParameterRename(1, "y")],
            ChangeSignatureOldSignature.keepAsDeprecatedWrapper);

        Assert.That(planned.SkippedCallSites, Has.Count.EqualTo(1));
        var changed = await WithChangesAsync(target.Solution, composed.Changes);
        await AssertCompilesAsync(changed);
        var compilation = await changed.Projects.Single().GetCompilationAsync();
        var overloads = compilation!.GetTypeByMetadataName("Calc")!.GetMembers("Sub").OfType<IMethodSymbol>().ToList();
        var wrapper = overloads.Single(m => m.Parameters.Length == 2);
        Assert.That(wrapper.Parameters.Select(p => p.Name), Is.EqualTo(new[] { "a", "b" }));

        var caller = changed.Projects.Single().Documents.Single(d => d.Name == "Caller.cs");
        var call = (await caller.GetSyntaxRootAsync())!.DescendantNodes().OfType<InvocationExpressionSyntax>().Single();
        var bound = (await caller.GetSemanticModelAsync())!.GetSymbolInfo(call).Symbol;
        Assert.That(bound?.GetDocumentationCommentId(), Is.EqualTo(wrapper.GetDocumentationCommentId()));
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

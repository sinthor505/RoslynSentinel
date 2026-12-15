using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

// plan_resolver_reads_and_ratchet Step 18 (Q5): the trace takes the declaration on the exact line, narrowed by contextSnippet.
// Asserts exception types, missing-target kinds and candidate rows, never message wording.
[TestFixture]
public sealed class VariableTraceEngineTests
{
    private const string FileName = "Trace.cs";

    private const string TwoLambdas =
        "using System.Linq;\n" +
        "public class C\n" +
        "{\n" +
        "    public void M(int[] items)\n" +
        "    {\n" +
        "        var r = items.Select(x => x).Where(x => x > 0);\n" +
        "    }\n" +
        "}\n";

    private FakeWorkspaceManager _workspaceManager = null!;
    private SymbolNavigationEngine _engine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void Load(string source)
        => _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(FileName, source)]));

    [Test]
    public async Task OneDeclarationOnTheLine_IsTraced()
    {
        Load("public class C\n{\n    public void M()\n    {\n        int count = 0;\n        count++;\n    }\n}\n");

        var report = await _engine.TraceVariableLifetimeAsync(FileName, "count", 5);

        Assert.That(report.DeclarationLine, Is.EqualTo(5));
        Assert.That(report.Accesses, Has.Count.EqualTo(2));
    }

    [TestCase("item", 5)]
    [TestCase("text", 7)]
    [TestCase("number", 9)]
    public async Task ForeachPatternAndOutVarDeclarations_AreTraced(string name, int line)
    {
        Load(
            "public class C\n" +
            "{\n" +
            "    public void M(object[] items)\n" +
            "    {\n" +
            "        foreach (var item in items)\n" +
            "        {\n" +
            "            if (item is string text)\n" +
            "            {\n" +
            "                if (int.TryParse(text, out var number))\n" +
            "                {\n" +
            "                    number++;\n" +
            "                }\n" +
            "            }\n" +
            "        }\n" +
            "    }\n" +
            "}\n");

        var report = await _engine.TraceVariableLifetimeAsync(FileName, name, line);

        Assert.That(report.DeclarationLine, Is.EqualTo(line));
        Assert.That(report.Accesses, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task OffTheDeclarationLine_IsNotFoundWithARowPerDeclaringLine()
    {
        Load("public class C\n{\n    public void A() { int x = 1; }\n    // between\n    public void B() { int x = 2; }\n}\n");

        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(() => _engine.TraceVariableLifetimeAsync(FileName, "x", 4));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Variable));
        Assert.That(ex.MissingTargetName, Is.EqualTo("x"));
        Assert.That(ex.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 3, 5 }));
        Assert.That(ex.Candidates!.Select(c => c.Selections!.Single().LineNumber), Is.EqualTo(new int?[] { 3, 5 }));
    }

    [Test]
    public async Task NameDeclaredNowhere_IsNotFoundWithNoRows()
    {
        Load("public class C\n{\n    public void A() { int x = 1; }\n}\n");

        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(() => _engine.TraceVariableLifetimeAsync(FileName, "missing", 3));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Variable));
        Assert.That(ex.Candidates, Is.Null);
    }

    [Test]
    public async Task ParameterAndLocalOnOneLine_IsAmbiguousAndEachRowSelectsItsOwn()
    {
        Load("public class C\n{\n    public void A(int x) { } public void B() { int x = 1; }\n}\n");

        var ex = await Assert.ThrowsAsync<ToolAmbiguousMatchException>(() => _engine.TraceVariableLifetimeAsync(FileName, "x", 3));

        Assert.That(ex!.Candidates!.Select(c => c.Kind), Is.EqualTo(new[] { "parameter", "local" }));
        foreach (var row in ex.Candidates!)
        {
            var selection = row.Selections!.Single();
            var report = await _engine.TraceVariableLifetimeAsync(FileName, "x", selection.LineNumber!.Value, selection.ContextSnippet);
            Assert.That(report.ScopeDescription, Does.EndWith(row.Kind == "parameter" ? "A" : "B"));
        }
    }

    [Test]
    public async Task TwoLambdaParametersOnOneLine_IsAmbiguous()
    {
        Load(TwoLambdas);

        var ex = await Assert.ThrowsAsync<ToolAmbiguousMatchException>(() => _engine.TraceVariableLifetimeAsync(FileName, "x", 6));

        Assert.That(ex!.Candidates, Has.Count.EqualTo(2));
        Assert.That(ex.Candidates!.Select(c => c.Selections!.Single().ContextSnippet), Is.All.Not.Null);
    }

    [Test]
    public async Task ContextSnippet_SelectsOneOfTwoOnTheLine()
    {
        Load(TwoLambdas);

        var report = await _engine.TraceVariableLifetimeAsync(FileName, "x", 6, "Where(x => x > 0)");

        // The declaration and the one read of the second lambda's parameter.
        Assert.That(report.Accesses, Has.Count.EqualTo(2));
        Assert.That(report.Accesses[1].Column, Is.GreaterThan(report.Accesses[0].Column));
        Assert.That(report.Accesses[0].Column, Is.GreaterThan(30));
    }

    [Test]
    public async Task ContextSnippetPickingNoDeclarationOnTheLine_IsNotFoundWithTheLineRows()
    {
        Load(TwoLambdas);

        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(() => _engine.TraceVariableLifetimeAsync(FileName, "x", 6, "items.Nothing"));

        Assert.That(ex!.Candidates, Has.Count.EqualTo(2));
    }
}

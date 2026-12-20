#pragma warning disable CS8618
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("StructuralRefinementEngine")]
public class SafeDeleteTargetTests
{
    private IWorkspaceManager _workspaceManager;
    private StructuralRefinementEngine _engine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.Create<StructuralRefinementEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    [Test]
    public async Task SingleCandidate_SnippetOutsideIt_IsNotFound()
    {
        // Helper is the only declaration named Helper; the snippet selects Other, so nothing the snippet selects is Helper.
        var code = "public class C\n{\n    public void Helper()\n    {\n        var a = 1;\n    }\n\n    public void Other()\n    {\n        var b = 2;\n    }\n}\n";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", code)]);
        _workspaceManager.SetTestSolution(solution);

        var ex = await Assert.ThrowsAsync<NotFoundException>(() =>
            _engine.SafeDeleteSymbolAsync("Test.cs", "Helper", "public void Other()", null, null));

        Assert.That(ex!.MissingTargetName, Is.EqualTo("Helper"));
    }

    [Test]
    public async Task SnippetOnOwnConstructor_RemovesOnlyTheConstructor()
    {
        var code = "public class Widget\n{\n    public Widget()\n    {\n    }\n}\n";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", code)]);
        _workspaceManager.SetTestSolution(solution);

        var result = await _engine.SafeDeleteSymbolAsync("Test.cs", "Widget", "public Widget()", null, null);

        Assert.That(result.UpdatedText, Does.Contain("class Widget"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Widget()"));
    }

    [Test]
    public async Task SnippetOnClassLine_RemovesTheClass()
    {
        var code = "public class Widget\n{\n    public Widget()\n    {\n    }\n}\n";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", code)]);
        _workspaceManager.SetTestSolution(solution);

        var result = await _engine.SafeDeleteSymbolAsync("Test.cs", "Widget", "public class Widget", null, null);

        Assert.That(result.UpdatedText, Does.Not.Contain("Widget"));
    }

    [Test]
    public async Task SnippetAlsoMatchingElsewhere_RemovesTheNamedSymbol()
    {
        // The snippet occurs inside Named (a candidate) and inside Unrelated (not a candidate): only Named owns a match.
        var code = "public class C\n{\n    public void Named()\n    {\n        var total = 1;\n    }\n\n    public void Unrelated()\n    {\n        var total = 1;\n    }\n}\n";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", code)]);
        _workspaceManager.SetTestSolution(solution);

        var result = await _engine.SafeDeleteSymbolAsync("Test.cs", "Named", "var total = 1;", null, null);

        Assert.That(result.UpdatedText, Does.Not.Contain("Named"));
        Assert.That(result.UpdatedText, Does.Contain("Unrelated"));
    }

    [Test]
    public async Task SnippetOnDocCommentLine_RemovesThatSymbol()
    {
        var code = "public class C\n{\n    /// <summary>Helper doc.</summary>\n    public void Helper()\n    {\n    }\n\n    public void Keep()\n    {\n    }\n}\n";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", code)]);
        _workspaceManager.SetTestSolution(solution);

        var result = await _engine.SafeDeleteSymbolAsync("Test.cs", "Helper", "/// <summary>Helper doc.</summary>", null, null);

        Assert.That(result.UpdatedText, Does.Not.Contain("Helper"));
        Assert.That(result.UpdatedText, Does.Contain("Keep"));
    }

    [Test]
    public async Task UsedOverload_Refused_CarriesTheReferencesSearchForThatOverload()
    {
        var code = "public class C\n{\n    public void Run(int x)\n    {\n    }\n\n    public void Run(string s)\n    {\n    }\n\n    public void Call() => Run(1);\n}\n";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", code)]);
        _workspaceManager.SetTestSolution(solution);

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(() =>
            _engine.SafeDeleteSymbolAsync("Test.cs", "Run", "public void Run(int x)", null, null));

        Assert.That(ex!.Facts, Is.EqualTo(new IEngineHint[] { new ReferencesSearchHint("Run(int)", "C") }));
    }

    [Test]
    public async Task UsageInAnotherFile_Refused_CarriesADeleteCallThatResolves()
    {
        var declaring = "public class Helper\n{\n    public void Unused()\n    {\n    }\n}\n";
        var using_ = "public class Caller\n{\n    public void Call(Helper h) => h.Unused();\n}\n";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Helper.cs", declaring), ("Caller.cs", using_)]);
        _workspaceManager.SetTestSolution(solution);

        // Line 3, column 37 is the "Unused" usage in Caller.cs.
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(() => _engine.SafeDeleteSymbolAsync("Caller.cs", 3, 37));

        var retry = ex!.Facts.OfType<UnusedSymbolDeleteHint>().Single();
        Assert.That(retry.SymbolName, Is.EqualTo("Unused"));
        Assert.That(Path.GetFileName(retry.FilePath), Is.EqualTo("Helper.cs"));

        // The retried call reaches the declaration: it is refused for its usage, not for a lookup miss.
        var retried = await Assert.ThrowsAsync<TargetIneligibleException>(() =>
            _engine.SafeDeleteSymbolAsync(retry.FilePath, retry.SymbolName, null, null, null));
        Assert.That(retried!.Facts, Is.EqualTo(new IEngineHint[] { new ReferencesSearchHint("Unused", "Helper") }));
    }

    [Test]
    public async Task SeveralTopLevelTypes_SyncWithoutName_CarriesTheTargetTypeRetry()
    {
        var code = "public class First\n{\n}\n\npublic class Second\n{\n}\n";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", code)]);
        _workspaceManager.SetTestSolution(solution);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() => _engine.SyncTypeAndFilenameAsync("Test.cs"));

        var retry = ex!.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Set["targetTypeName"], Is.EqualTo("First"));
    }

    [Test]
    public async Task InterfaceMember_UsedOnlyThroughImplementer_IsDeleted()
    {
        var code = "public interface IGreeter\n{\n    string Greet();\n}\n\npublic class Greeter : IGreeter\n{\n    public string Greet() => \"hello\";\n}\n\npublic class Caller\n{\n    public string Call() => new Greeter().Greet();\n}\n";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", code)]);
        _workspaceManager.SetTestSolution(solution);

        var result = await _engine.SafeDeleteSymbolAsync("Test.cs", "Greet", "string Greet();", null, null);

        Assert.That(result.UpdatedText, Does.Not.Contain("string Greet();"));
        Assert.That(result.UpdatedText, Does.Contain("public string Greet()"));
    }
}

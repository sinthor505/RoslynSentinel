using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>ChangeAccessibilityAsync on type declarations: target selection against same-named constructors, and levels the target cannot take.</summary>
[TestFixture]
[Category("MemberRefactoringEngine")]
public class ChangeAccessibilityTypeTargetTests
{
    private const string FileName = "Orders.cs";

    private const string TypeWithConstructor = """
        namespace Billing;

        /// <summary>Orders.</summary>
        internal sealed class Orders
        {
            private Orders()
            {
            }
        }
        """;

    private IWorkspaceManager _workspaceManager = null!;
    private SignatureEditEngine _engine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.ToolContainer(_workspaceManager).GetRequiredService<SignatureEditEngine>();
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source) =>
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(FileName, source)]));

    private async Task<string> ChangeAsync(string target, AccessibilityLevel level, string? contextSnippet = null) =>
        (await _engine.ChangeAccessibilityAsync(FileName, target, level, contextSnippet)).UpdatedText!.ReplaceLineEndings("\n");

    [Test]
    public async Task TypeSnippet_ChangesTheTypeAndKeepsTheDocCommentAsync()
    {
        SetSource(TypeWithConstructor);

        var text = await ChangeAsync("Orders", AccessibilityLevel.@public, "internal sealed class Orders");

        Assert.That(text, Is.EqualTo(TypeWithConstructor.ReplaceLineEndings("\n").Replace("internal sealed class", "public sealed class")));
    }

    [Test]
    public async Task ConstructorSnippet_ChangesTheConstructorAsync()
    {
        SetSource(TypeWithConstructor);

        var text = await ChangeAsync("Orders", AccessibilityLevel.@public, "private Orders()");

        Assert.That(text, Is.EqualTo(TypeWithConstructor.ReplaceLineEndings("\n").Replace("private Orders()", "public Orders()")));
    }

    [Test]
    public async Task NoSnippet_IsAmbiguousAndEachRowSnippetSelectsItsDeclarationAsync()
    {
        SetSource(TypeWithConstructor);

        var ex = (await Assert.ThrowsAsync<AmbiguousTargetException>(() => ChangeAsync("Orders", AccessibilityLevel.@public)))!;

        Assert.That(ex.Candidates!.Select(c => c.Kind), Is.EquivalentTo(new[] { "class", "constructor" }));
        foreach (var row in ex.Candidates!)
        {
            var snippet = row.Selections!.Select(s => s.ContextSnippet).Single(s => s is not null);
            var text = await ChangeAsync("Orders", AccessibilityLevel.@public, snippet);
            Assert.That(text, Does.Contain(row.Kind == "class" ? "public sealed class Orders" : "public Orders()"));
        }
    }

    [Test]
    public async Task StaticClassWithoutConstructor_ChangesTheClassAsync()
    {
        SetSource("namespace Billing;\n\ninternal static class Assertions\n{\n    public static void Check() { }\n}\n");

        var text = await ChangeAsync("Assertions", AccessibilityLevel.@public);

        Assert.That(text, Does.Contain("public static class Assertions").And.Contain("public static void Check()"));
    }

    [TestCase("class Widget { }", "public class Widget { }")]
    [TestCase("record Widget(int Id);", "public record Widget(int Id);")]
    [TestCase("struct Widget { }", "public struct Widget { }")]
    [TestCase("interface Widget { }", "public interface Widget { }")]
    [TestCase("enum Widget { One }", "public enum Widget { One }")]
    [TestCase("[System.Obsolete]\nsealed class Widget { }", "[System.Obsolete]\npublic sealed class Widget { }")]
    [TestCase("/// <summary>W.</summary>\nclass Widget { }", "/// <summary>W.</summary>\npublic class Widget { }")]
    [TestCase("static internal class Widget { }", "public static class Widget { }")]
    public async Task EveryTypeKind_TakesTheNewLevelAsync(string source, string expected)
    {
        SetSource(source);

        Assert.That(await ChangeAsync("Widget", AccessibilityLevel.@public), Is.EqualTo(expected));
    }

    [TestCase("class Widget { }", AccessibilityLevel.@private)]
    [TestCase("class Widget { }", AccessibilityLevel.@protected)]
    [TestCase("class Widget { }", AccessibilityLevel.protectedInternal)]
    [TestCase("class Widget { }", AccessibilityLevel.privateProtected)]
    [TestCase("struct Outer { class Widget { } }", AccessibilityLevel.@protected)]
    [TestCase("static class Outer { static void Widget() { } }", AccessibilityLevel.privateProtected)]
    public async Task LevelTheTargetCannotTake_IsRefusedWithAWorkingRetryLevelAsync(string source, AccessibilityLevel level)
    {
        SetSource(source);

        var ex = (await Assert.ThrowsAsync<InvalidArgumentException>(() => ChangeAsync("Widget", level)))!;

        var retry = ex.Facts.OfType<RetryInputsHint>().Single();
        var retryLevel = Enum.Parse<AccessibilityLevel>(retry.Set["accessibility"]);
        await ChangeAsync("Widget", retryLevel);
    }

    [TestCase("class Widget { static Widget() { } }", "static Widget()")]
    [TestCase("file class Widget { }", null)]
    [TestCase("delegate void Widget();", null)]
    [TestCase("enum Colour { Widget }", null)]
    [TestCase("partial class Widget { int A; }\npublic partial class Widget { }", "partial class Widget { int A; }")]
    public async Task TargetThatTakesNoChange_IsRefusedAsIneligibleAsync(string source, string? contextSnippet)
    {
        SetSource(source);

        await Assert.ThrowsAsync<TargetIneligibleException>(() => ChangeAsync("Widget", AccessibilityLevel.@internal, contextSnippet));
    }
}

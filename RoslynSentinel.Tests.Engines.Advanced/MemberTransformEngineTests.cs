#pragma warning disable CS8618
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("MemberRefactoringEngine")]
public class MemberTransformEngineTests
{
    private IWorkspaceManager _workspaceManager;
    private MemberTransformEngine _memberTransformEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _memberTransformEngine = new MemberTransformEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private void SetSources(params (string, string)[] files) =>
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [.. files]));

    [Test]
    public async Task ConvertMethodToProperty_SingleReturnNoParams_ConvertsToExpressionProperty()
    {
        SetSource(@"
public class Counter
{
    private int _count;
    public int GetCount() { return _count; }
}");
        var result = await _memberTransformEngine.ConvertMethodToPropertyAsync("Test.cs", "GetCount");
        // Method becomes an expression-bodied property -> no parameter list
        Assert.That(result.UpdatedText, Does.Contain("GetCount"), "Property name should be preserved");
        Assert.That(result.UpdatedText, Does.Contain("=>"), "Should produce expression-bodied property");
        Assert.That(result.UpdatedText, Does.Not.Contain("GetCount()"), "Should not have method parameter parens");
    }

    [Test]
    public async Task ConvertMethodToProperty_MethodWithParameters_ThrowsTargetIneligible()
    {
        const string source = @"
public class Calculator
{
    public int Add(int a, int b) { return a + b; }
}";
        SetSource(source);
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
        {
            await _memberTransformEngine.ConvertMethodToPropertyAsync("Test.cs", "Add");
        });
        var read = ex!.Facts.OfType<RoslynSentinel.Engines.Core.NotFound.ReadTargetHint>().Single();
        Assert.That((read.StartLine, read.EndLine), Is.EqualTo((4, 4)));
    }

    private static readonly string SimpleSource = Sources.Order;

    // --- SortMembers ---
    [Test]
    public async Task SortMembers_AutoStageTrue_ReturnsNotNull()
    {
        SetSource(SimpleSource, "Order.cs");
        var result = await _memberTransformEngine.SortMembersAsync("Order.cs", "Order");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Engines.Core.EditApplication.EditOutcome.Modified));
        // Sort key: member kind category, then static first, then name.
        var positions = new[] { "public Order(", "public string CustomerName", "public int OrderId", "GetLabel()", "GetStatus()" }
            .Select(member => result.UpdatedText!.IndexOf(member, StringComparison.Ordinal))
            .ToArray();
        Assert.That(positions, Has.All.GreaterThanOrEqualTo(0));
        Assert.That(positions, Is.Ordered.Ascending);
    }

    [Test]
    public async Task ConvertMethodToProperty_CallSitesInSeveralFiles_RewritesThemAll()
    {
        SetSources(
            ("Counter.cs", @"public class Counter
{
    private int _count;
    /// <summary>Same as <see cref=""GetCount()""/>.</summary>
    public int GetCount() => _count;
    public int Twice() => GetCount() + this.GetCount();
}"),
            ("Use.cs", @"public class Use
{
    public string Run(Counter c, Counter other)
    {
        var n = nameof(c.GetCount);
        var text = c?.GetCount().ToString();
        return n + text + other.GetCount();
    }
}"));
        var result = await _memberTransformEngine.ConvertMethodToPropertyAsync("Counter.cs", "GetCount");
        var texts = result.Changes.ToDictionary(c => Path.GetFileName(c.Key.ToString()), c => c.Value);
        Assert.That(texts.Keys, Is.EquivalentTo(new[] { "Counter.cs", "Use.cs" }));
        Assert.That(texts["Counter.cs"], Does.Contain("public int GetCount => _count;").And.Contain("GetCount + this.GetCount;").And.Contain("cref=\"GetCount\""));
        Assert.That(texts["Use.cs"], Does.Contain("c?.GetCount.ToString()").And.Contain("other.GetCount;").And.Contain("nameof(c.GetCount)"));
    }

    [TestCase("public class S { public int Get(int a) => a; }", "")]
    [TestCase("public class S { public int Get<T>() => 1; }", "")]
    [TestCase("public class S { public void Get() => System.Console.WriteLine(); }", "")]
    [TestCase("public class S { public async System.Threading.Tasks.Task<int> Get() => await System.Threading.Tasks.Task.FromResult(1); }", "")]
    [TestCase("public class S { public virtual int Get() => 1; }", "")]
    [TestCase("public class S : IGet { public int Get() => 1; }", "public interface IGet { int Get(); }")]
    [TestCase("public class S { public int Get() => 1; }", "public interface IGet { int Get(); } public class D : S, IGet { }")]
    [TestCase("public class S { public int Get() => 1; }", "public class D : S { public int Get(int a) => a; }")]
    [TestCase("public class S : B { public int Get() => 1; }", "public class B { public int Get(int a) => a; }")]
    [TestCase("public partial class S { public int Get() => 1; }", "public partial class S { public int Get(int a) => a; }")]
    [TestCase("public class S { public int Get() => 1; }", "public class C { public System.Func<int> F(S s) => s.Get; }")]
    [TestCase("public class S { public int Get() => 1; }", "public class C { public void Run(S s) { s.Get(); } }")]
    [TestCase("public class S { public int Get() => 1; }", "public class C { public void Run(S s) { s?.Get(); } }")]
    [TestCase("public class S { public int Get() => 1; }", "public class C { public void Run(S s) { System.Action a = () => s.Get(); } }")]
    [TestCase("public class S { public int Get() { var x = 1; return x; } }", "")]
    [TestCase("public class S { public int Get() { /* why */ return 1; } }", "")]
    [TestCase("public class S { [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] public int Get() => 1; }", "")]
    public async Task ConvertMethodToProperty_CannotRewriteCorrectly_ThrowsTargetIneligible(string source, string other)
    {
        SetSources(("Test.cs", source), ("Other.cs", other));
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
            await _memberTransformEngine.ConvertMethodToPropertyAsync("Test.cs", "Get"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    public async Task SortMembers_MissingFile_ThrowsNotFound()
    {
        SetSource("public class Holder { }");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberTransformEngine.SortMembersAsync("MissingFileForNotFoundPin.cs", "Holder");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // ══════════════════════════════════════════════════════════════
    // SortMembersAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task SortMembers_FieldsBeforeMethods()
    {
        SetSource(@"
public class Repo
{
    public void Save() { }
    private string _name;
}
", "Repo.cs");

        var result = await _memberTransformEngine.SortMembersAsync("Repo.cs", "Repo");

        var fieldIdx = result.UpdatedText.IndexOf("_name", StringComparison.Ordinal);
        var methodIdx = result.UpdatedText.IndexOf("Save()", StringComparison.Ordinal);
        Assert.That(fieldIdx, Is.LessThan(methodIdx), "Fields should appear before methods.");
    }

    [Test]
    public async Task SortMembers_ConstructorBeforeProperties()
    {
        SetSource(@"
public class Dto
{
    public string Name { get; set; }
    public int Age { get; set; }
    public Dto(string name) { Name = name; }
}
", "Dto.cs");

        var result = await _memberTransformEngine.SortMembersAsync("Dto.cs", "Dto");

        var ctorIdx = result.UpdatedText.IndexOf("Dto(string name)", StringComparison.Ordinal);
        var propIdx = result.UpdatedText.IndexOf("Name", StringComparison.Ordinal);
        Assert.That(ctorIdx, Is.LessThan(propIdx), "Constructor should appear before properties.");
    }

    [Test]
    public async Task SortMembers_StaticBeforeInstance()
    {
        SetSource(@"
public class Utils
{
    public void InstanceMethod() { }
    public static void StaticMethod() { }
}
", "Utils.cs");

        var result = await _memberTransformEngine.SortMembersAsync("Utils.cs", "Utils");

        var staticIdx = result.UpdatedText.IndexOf("StaticMethod()", StringComparison.Ordinal);
        var instanceIdx = result.UpdatedText.IndexOf("InstanceMethod()", StringComparison.Ordinal);
        Assert.That(staticIdx, Is.LessThan(instanceIdx), "Static methods should come before instance methods.");
    }
}

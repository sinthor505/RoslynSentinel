#pragma warning disable CS8618

using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Q15 (plan_resolver_write_residue Step 10, T10): with a contextSnippet inside a local function, Member(replace) and
/// Member(remove) target that local function, not the outer member of the same name. Without a snippet the outer member
/// still wins, as before.
/// </summary>
[TestFixture]
public class LocalFunctionPrecedenceTests
{
    private const string Corpus = """
        namespace TestProj;

        public class Runner
        {
            public void Run()
            {
                Console.WriteLine("outer-before");
                void Run()
                {
                    Console.WriteLine("inner");
                }
                Console.WriteLine("outer-after");
            }
        }
        """;

    private const string OuterReplacement = """
        public void Run()
        {
            Console.WriteLine("outer-replaced");
        }
        """;

    private IWorkspaceManager _workspaceManager;
    private MemberEditEngine _memberEditEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        _memberEditEngine = provider.GetRequiredService<MemberEditEngine>();
        SetSource(Corpus);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Runner.cs", source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    public async Task Replace_SnippetInsideLocalFunction_ReplacesOnlyTheLocalFunction()
    {
        var result = await _memberEditEngine.ReplaceMemberAsync("Runner.cs", "Run",
            "void Run()\n{\n    Console.WriteLine(\"replaced\");\n}",
            contextSnippet: "Console.WriteLine(\"inner\");");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Not.Contain("Console.WriteLine(\"inner\");"));
        Assert.That(result.UpdatedText, Does.Contain("public void Run()"));
        Assert.That(result.UpdatedText, Does.Contain("Console.WriteLine(\"outer-before\");"));
        Assert.That(result.UpdatedText, Does.Contain("Console.WriteLine(\"outer-after\");"));

        // The replacement sits inside the outer method, between its two marker statements.
        var outerBefore = result.UpdatedText.IndexOf("Console.WriteLine(\"outer-before\");", StringComparison.Ordinal);
        var replaced = result.UpdatedText.IndexOf("Console.WriteLine(\"replaced\");", StringComparison.Ordinal);
        var outerAfter = result.UpdatedText.IndexOf("Console.WriteLine(\"outer-after\");", StringComparison.Ordinal);
        Assert.That(replaced, Is.GreaterThan(outerBefore));
        Assert.That(replaced, Is.LessThan(outerAfter));
    }

    [Test]
    public async Task Replace_SnippetInsideOuterBody_ReplacesTheOuterMember()
    {
        var result = await _memberEditEngine.ReplaceMemberAsync("Runner.cs", "Run", OuterReplacement,
            contextSnippet: "Console.WriteLine(\"outer-after\");");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("Console.WriteLine(\"outer-replaced\");"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Console.WriteLine(\"outer-before\");"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Console.WriteLine(\"inner\");"));
    }

    [Test]
    public async Task Replace_NoSnippet_TargetsTheOuterMemberNotTheLocalFunction()
    {
        var result = await _memberEditEngine.ReplaceMemberAsync("Runner.cs", "Run", OuterReplacement);

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("Console.WriteLine(\"outer-replaced\");"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Console.WriteLine(\"outer-before\");"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Console.WriteLine(\"inner\");"));
    }

    [Test]
    public async Task Remove_SnippetInsideLocalFunction_RemovesOnlyTheLocalFunction()
    {
        var result = await _memberEditEngine.RemoveMemberAsync("Runner.cs", "Run",
            contextSnippet: "Console.WriteLine(\"inner\");");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Not.Contain("Console.WriteLine(\"inner\");"));
        Assert.That(result.UpdatedText, Does.Contain("public void Run()"));
        Assert.That(result.UpdatedText, Does.Contain("Console.WriteLine(\"outer-before\");"));
        Assert.That(result.UpdatedText, Does.Contain("Console.WriteLine(\"outer-after\");"));
    }

    [Test]
    public async Task Remove_SnippetInsideOuterBody_RemovesTheOuterMember()
    {
        var result = await _memberEditEngine.RemoveMemberAsync("Runner.cs", "Run",
            contextSnippet: "Console.WriteLine(\"outer-after\");");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Not.Contain("public void Run()"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Console.WriteLine(\"outer-before\");"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Console.WriteLine(\"inner\");"));
    }

    [Test]
    public async Task Remove_NoSnippet_RemovesTheOuterMemberNotTheLocalFunction()
    {
        var result = await _memberEditEngine.RemoveMemberAsync("Runner.cs", "Run");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Not.Contain("public void Run()"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Console.WriteLine(\"outer-before\");"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Console.WriteLine(\"inner\");"));
    }
}

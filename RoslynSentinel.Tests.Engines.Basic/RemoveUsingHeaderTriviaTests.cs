using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Engines.Basic;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>Which leading trivia survives a removal: the file header and directives around usings do, a member's doc comment does not.</summary>
[TestFixture]
[Category("BasicRefactoringEngine")]
public class RemoveUsingHeaderTriviaTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private BasicRefactoringEngine _refactoringEngine = null!;
    private MemberEditEngine _memberEditEngine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _refactoringEngine = Support.Basic.TestEngines.BasicRefactoringEngine(
            _workspaceManager,
            NullLogger<BasicRefactoringEngine>.Instance,
            Support.Basic.TestEngines.SentinelConfiguration());
        _memberEditEngine = Support.Basic.TestEngines.MemberEditEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(params string[] lines)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", Src(lines))]);
        _workspaceManager.SetTestSolution(solution);
    }

    private static string Src(params string[] lines) => string.Join("\r\n", lines) + "\r\n";

    [Test]
    public async Task RemoveFirstUsing_KeepsTheFileHeaderComment()
    {
        SetSource("// Copyright header", "", "using System;", "using System.Text;", "", "public class C { }");

        var result = await _refactoringEngine.RemoveUsingDirectiveAsync("Test.cs", "System");

        Assert.That(result.UpdatedText, Is.EqualTo(Src("// Copyright header", "", "using System.Text;", "", "public class C { }")));
    }

    [Test]
    public async Task RemoveOnlyUsing_KeepsTheFileHeaderComment()
    {
        SetSource("// Copyright header", "using System;", "", "public class C { }");

        var result = await _refactoringEngine.RemoveUsingDirectiveAsync("Test.cs", "System");

        Assert.That(result.UpdatedText, Is.EqualTo(Src("// Copyright header", "", "public class C { }")));
    }

    [Test]
    public async Task RemoveFirstUsingInsideRegion_KeepsTheRegionPair()
    {
        SetSource("#region Usings", "using System;", "using System.Text;", "#endregion", "", "public class C { }");

        var result = await _refactoringEngine.RemoveUsingDirectiveAsync("Test.cs", "System");

        Assert.That(result.UpdatedText, Is.EqualTo(Src("#region Usings", "using System.Text;", "#endregion", "", "public class C { }")));
    }

    [Test]
    public async Task RemoveLaterUsingUnderIf_KeepsTheDirectivePair()
    {
        SetSource("using System;", "#if !NEVER_DEFINED", "using System.Text;", "#endif", "", "public class C { }");

        var result = await _refactoringEngine.RemoveUsingDirectiveAsync("Test.cs", "System.Text");

        Assert.That(result.UpdatedText, Is.EqualTo(Src("using System;", "#if !NEVER_DEFINED", "#endif", "", "public class C { }")));
    }

    [Test]
    public async Task RemoveFirstMember_DropsItsOwnDocComment()
    {
        SetSource("public class C", "{", "    /// <summary>Goes with Unused.</summary>", "    private void Unused() { }", "", "    public void B() { }", "}");

        var result = await _memberEditEngine.RemoveMemberAsync("Test.cs", "Unused");

        Assert.That(result.UpdatedText, Does.Not.Contain("Goes with Unused").And.Contain("public void B() { }"));
    }
}

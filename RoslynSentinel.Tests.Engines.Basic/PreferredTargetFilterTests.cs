#pragma warning disable CS8618

using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// plan_resolver_write_residue Step 14 (T16): an explicit preferredTarget of class is a filter on SummaryComment and
/// Member(remove), never a fallback. When the name only has a method candidate, the call throws ToolNotFoundException
/// naming the other candidates. Omitted preferredTarget keeps the old behaviour.
/// </summary>
[TestFixture]
public class PreferredTargetFilterTests
{
    private const string MethodOnlyCorpus = """
        namespace TestProj;

        public class Foo
        {
            public void Run() { }
        }
        """;

    private const string MethodOnlyDocumentedCorpus = """
        namespace TestProj;

        public class Foo
        {
            /// <summary>x</summary>
            public void Run() { }
        }
        """;

    private const string ClassWithConstructorCorpus = """
        namespace TestProj;

        public class Foo
        {
            public Foo(int x) { }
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
        SetSource(MethodOnlyCorpus);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Foo.cs", source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    public async Task AddSummaryComment_PreferredTargetClass_MethodOnlyName_IsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await new SummaryCommentEditor(_workspaceManager).AddSummaryCommentAsync("Foo.cs", "Run", "text", preferredTarget: PreferredTarget.@class));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Class));
        Assert.That(ex.Candidates, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public async Task RemoveSummaryComment_PreferredTargetClass_MethodOnlyName_IsNotFound()
    {
        SetSource(MethodOnlyDocumentedCorpus);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await new SummaryCommentEditor(_workspaceManager).RemoveSummaryCommentAsync("Foo.cs", "Run", preferredTarget: PreferredTarget.@class));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Class));
        Assert.That(ex.Candidates, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public async Task MemberRemove_PreferredTargetClass_MethodOnlyName_IsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _memberEditEngine.RemoveMemberAsync("Foo.cs", "Run", preferredTarget: PreferredTarget.@class));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Class));
        Assert.That(ex.Candidates, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public async Task AddSummaryComment_PreferredTargetOmitted_MethodName_ModifiesMethod()
    {
        var result = await new SummaryCommentEditor(_workspaceManager).AddSummaryCommentAsync("Foo.cs", "Run", "Runs the thing.");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("Runs the thing."));
    }

    [Test]
    public async Task MemberRemove_PreferredTargetOmitted_MethodName_RemovesMethod()
    {
        var result = await _memberEditEngine.RemoveMemberAsync("Foo.cs", "Run");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Not.Contain("Run()"));
    }

    [Test]
    public async Task AddSummaryComment_PreferredTargetClass_TypeWithConstructor_ModifiesClass()
    {
        SetSource(ClassWithConstructorCorpus);

        var result = await new SummaryCommentEditor(_workspaceManager).AddSummaryCommentAsync("Foo.cs", "Foo", "Foo summary text.", preferredTarget: PreferredTarget.@class);

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("Foo summary text."));
    }
}

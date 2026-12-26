using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>The notes and the selection a usage search puts on its result records.</summary>
[TestFixture]
[Category("WorkspaceTools")]
public class UsageSearchNoteTests
{
    private const string Reason = "usage search note test";

    private const string FamilySource = """
        public interface IRunner { void Run(); }
        public class Impl : IRunner { public void Run() { } }
        public class Consumer
        {
            public void ViaInterface(IRunner runner) { runner.Run(); }
            public void ViaImpl(Impl impl) { impl.Run(); }
        }
        """;

    private sealed record Harness(IWorkspaceManager Workspace, SymbolRelationshipService Service) : IDisposable
    {
        public void Dispose() => Workspace.Dispose();
    }

    private static Harness Create(string source)
    {
        var workspace = FakeWorkspaceManager.ReadWrite();
        var service = TestTools.Create<SymbolRelationshipService>(workspace);
        workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("A.cs", source)]));
        return new Harness(workspace, service);
    }

    private static List<string> SearchNotes(List<OtherDataItem>? otherData)
        => (otherData ?? []).Where(i => i.Source == OtherDataItem.Sources.Search).Select(i => i.Message).ToList();

    [Test]
    public async Task ContainerNarrowsFamily_NotesHiddenCount()
    {
        using var h = Create(FamilySource);

        var result = await h.Service.FindReferences(Reason, "Run", FindReferencesKind.callers, containingType: "Impl");

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (CallersSearchResult)result;
        var engine = TestTools.Create<SymbolNavigationEngine>(h.Workspace);
        var hits = await engine.FindCallersWithTargetAsync(null, "Run", containingType: "Impl");
        Assert.That(hits.HiddenCount, Is.EqualTo(1));
        // The note keeps the count and the member names; the narrowing input is the RetryInputsHint fact.
        Assert.That(string.Join(" ", SearchNotes(data.OtherData)), Does.Contain($"{hits.HiddenCount} more call sites"));
        Assert.That(string.Join(" ", SearchNotes(data.OtherData)), Does.Contain(string.Join(", ", hits.HiddenMembers)));
        var retry = data.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Remove, Is.EqualTo(new[] { SelectorParameters.ContainerName }));
        Assert.That(retry.Set, Is.Empty);
    }

    [TestCase(FindReferencesKind.callers)]
    [TestCase(FindReferencesKind.all)]
    public async Task HiddenFamilySitesOutsideFileGlob_AreNotOfferedAsync(FindReferencesKind kind)
    {
        using var h = Create(FamilySource);

        var result = await h.Service.FindReferences(Reason, "Run", kind, containingType: "Impl", fileGlob: "Elsewhere*.cs");

        Assert.That(ServiceError.IsError(result), Is.False);
        var facts = ((RoslynSentinel.Common.EngineHints.IHasFacts)result).Facts.OfType<RetryInputsHint>().ToList();
        Assert.That(facts.SelectMany(f => f.Remove), Does.Not.Contain(SelectorParameters.ContainerName));
    }

    [Test]
    public async Task ContainerHidesNothing_AddsNoSearchNote()
    {
        using var h = Create("""
            public interface IRunner { void Run(); }
            public class Impl : IRunner { public void Run() { } }
            public class Consumer { public void ViaInterface(IRunner runner) { runner.Run(); } }
            """);

        var result = await h.Service.FindReferences(Reason, "Run", FindReferencesKind.callers, containingType: "IRunner");

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (CallersSearchResult)result;
        Assert.That(data.Callers, Has.Count.EqualTo(1));
        Assert.That(SearchNotes(data.OtherData), Is.Empty);
    }

    [Test]
    public async Task Implementations_ZeroResults_NamesTarget()
    {
        using var h = Create("public interface IFoo { void M(); }");

        var result = await h.Service.FindReferences(Reason, "M", FindReferencesKind.implementations);

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (ImplementationsSearchResult)result;
        Assert.That(data.Implementations, Is.Empty);
        Assert.That(data.ResolvedTargetDocCommentId, Is.EqualTo("M:IFoo.M"));
    }

    [TestCase(FindReferencesKind.callers)]
    [TestCase(FindReferencesKind.all)]
    public async Task FamilyRoot_SearchResultCarriesSelection(FindReferencesKind kind)
    {
        using var h = Create(FamilySource);

        var result = await h.Service.FindReferences(Reason, "Run", kind);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(result, Is.InstanceOf<ISelectionResult>());
        Assert.That(((ISelectionResult)result).Selection?.Rule, Is.EqualTo(SelectionRules.Family));
    }

    [TestCase(FindReferencesKind.callers, typeof(CallersSearchResult))]
    [TestCase(FindReferencesKind.implementations, typeof(ImplementationsSearchResult))]
    [TestCase(FindReferencesKind.all, typeof(ReferencesSearchResult))]
    public async Task TypeOverOwnConstructor_EverySearchResultCarriesSelection(FindReferencesKind kind, Type resultType)
    {
        using var h = Create("public class Svc { public Svc() { } }");

        var result = await h.Service.FindReferences(Reason, "Svc", kind);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(result, Is.InstanceOf(resultType));
        Assert.That(((ISelectionResult)result).Selection?.Rule, Is.EqualTo(SelectionRules.TypeOverOwnConstructor));
    }
}

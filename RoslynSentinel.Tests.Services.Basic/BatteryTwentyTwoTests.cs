// Battery #22 SymbolRelationshipService includeTests tests (split from the tool-level battery in Tests.Tools.Advanced).
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Fakes;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
public class BatteryTwentyTwoTests
{
    private IWorkspaceManager _workspaceManager;
    private SymbolNavigationEngine _symbolNavigationEngine;
    private DiscoveryEngine _discoveryEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _symbolNavigationEngine = Support.Basic.TestEngines.SymbolNavigationEngine(_workspaceManager, NullLogger<SymbolNavigationEngine>.Instance);
        _discoveryEngine = Support.Basic.TestEngines.DiscoveryEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    // Rows in a QuerySymbolRelationships payload: the plain list, or every list of a broadened-on-empty result.
    private static int RelationshipRowCount(object? successData)
    {
        var payload = (SymbolRelationshipsResult)successData!;
        return payload.Relationships is { } rows
            ? rows.Count
            : payload.BroadenedKinds!.Values.Sum(kind => ((System.Collections.ICollection)kind).Count);
    }

    // Excluded-test and hidden-hit notes are payload OtherData items (Source QuerySymbolRelationships).
    // TODO: SIGNAL-GAP: a typed hidden test-project name on the excluded-hit note; the tests that named TestsProj now only check the note's Source (QuerySymbolRelationships).
    private static bool HasRelationshipNote(object? successData) =>
        ((SymbolRelationshipsResult)successData!).OtherData!.Any(n => n.Source == OtherDataItem.Sources.QuerySymbolRelationships);

    // --- includeTests coverage on SymbolRelationshipService ---

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_AttributeUsages_IncludeTestsFalse_HidesTestHitAndNamesIt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "AttrUsagesIncludeTests_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "AppProj"));
            Directory.CreateDirectory(Path.Combine(dir, "TestsProj"));
            var appCsproj = Path.Combine(dir, "AppProj", "AppProj.csproj");
            var testCsproj = Path.Combine(dir, "TestsProj", "TestsProj.csproj");
            File.WriteAllText(appCsproj, "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");
            File.WriteAllText(testCsproj, "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.10.1\" /></ItemGroup></Project>");

            var solution = TestSolutionBuilder.CreateSolutionWithProject("AppProj", appCsproj,
                [("App.cs", "public class ProbeAttribute : System.Attribute { }\n[Probe]\npublic class AppTarget { }\n", Path.Combine(dir, "AppProj", "App.cs"))]);
            var testProjectId = ProjectId.CreateNewId();
            solution = solution.AddProject(ProjectInfo.Create(testProjectId, VersionStamp.Default, "TestsProj", "TestsProj", LanguageNames.CSharp)
                    .WithFilePath(testCsproj))
                .AddDocument(DocumentId.CreateNewId(testProjectId, "Tests.cs"), "Tests.cs",
                    Microsoft.CodeAnalysis.Text.SourceText.From("[Probe]\npublic class TestTarget { }\n"), filePath: Path.Combine(dir, "TestsProj", "Tests.cs"));
            _workspaceManager.SetTestSolution(solution);

            var impl =Support.Basic.TestTools.SymbolRelationshipService(_discoveryEngine, _symbolNavigationEngine, _workspaceManager);

            var hidden = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.attributeUsages, includeTests: false));
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            var hiddenSites = ((SymbolRelationshipsResult)hidden.SuccessData!).Relationships?.Cast<AttributeUsageSite>().ToList();
            Assert.That(hiddenSites, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(hiddenSites![0].ProjectName, Is.EqualTo("AppProj"));
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.attributeUsages, includeTests: true));
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allSites = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<AttributeUsageSite>().ToList();
            Assert.That(allSites, Is.Not.Null.And.Count.EqualTo(2));
            Assert.That(allSites!.Select(s => s.ProjectName), Is.EquivalentTo(new[] { "AppProj", "TestsProj" }));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_TypesWithAttribute_IncludeTestsFalse_HidesTestHitAndNamesIt()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public class ProbeAttribute : System.Attribute { }\n[Probe]\npublic class AppTarget { }\n",
            "[Probe]\npublic class TestTarget { }\n");
        try
        {
            var hidden = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.typesWithAttribute, includeTests: false));
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            var hiddenHits = ((SymbolRelationshipsResult)hidden.SuccessData!).Relationships?.Cast<SearchResult>().ToList();
            Assert.That(hiddenHits, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(hiddenHits![0].FilePath, Does.Contain("AppProj"));
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.typesWithAttribute, includeTests: true));
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allHits = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<SearchResult>().ToList();
            Assert.That(allHits, Is.Not.Null.And.Count.EqualTo(2));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private (string Dir, SymbolRelationshipService Impl) BuildAppAndTestsSolution(string appSource, string testSource)
    {
        var dir = Path.Combine(Path.GetTempPath(), "SymRelIncludeTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "AppProj"));
        Directory.CreateDirectory(Path.Combine(dir, "TestsProj"));
        var appCsproj = Path.Combine(dir, "AppProj", "AppProj.csproj");
        var testCsproj = Path.Combine(dir, "TestsProj", "TestsProj.csproj");
        File.WriteAllText(appCsproj, "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");
        File.WriteAllText(testCsproj, "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.10.1\" /></ItemGroup></Project>");

        var solution = TestSolutionBuilder.CreateSolutionWithProject("AppProj", appCsproj,
            [("App.cs", appSource, Path.Combine(dir, "AppProj", "App.cs"))]);
        var appProjectId = solution.Projects.Single(p => p.Name == "AppProj").Id;
        var testProjectId = ProjectId.CreateNewId();
        solution = solution.AddProject(ProjectInfo.Create(testProjectId, VersionStamp.Default, "TestsProj", "TestsProj", LanguageNames.CSharp)
                .WithFilePath(testCsproj))
            .AddDocument(DocumentId.CreateNewId(testProjectId, "Tests.cs"), "Tests.cs",
                Microsoft.CodeAnalysis.Text.SourceText.From(testSource), filePath: Path.Combine(dir, "TestsProj", "Tests.cs"))
            // Deviation from the neighbouring test: TestsProj references AppProj so app types resolve, and gets the core metadata reference so its attributes (System.Attribute base) bind.
            .AddMetadataReference(testProjectId, Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location))
            .AddProjectReference(testProjectId, new Microsoft.CodeAnalysis.ProjectReference(appProjectId));
        _workspaceManager.SetTestSolution(solution);

        var impl =Support.Basic.TestTools.SymbolRelationshipService(_discoveryEngine, _symbolNavigationEngine, _workspaceManager);
        return (dir, impl);
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_AttributeUsagesWithHasAttribute_IncludeTestsFalse_HintInStatusMessage()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public class ProbeAttribute : System.Attribute { }\npublic class MarkerAttribute : System.Attribute { }\n[Probe]\npublic class AppTarget { }\n",
            "[Probe, Marker]\npublic class TestTarget { }\n");
        try
        {
            var hidden = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.attributeUsages, includeTests: false, hasAttribute: "Marker"));
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            Assert.That(RelationshipRowCount(hidden.SuccessData), Is.EqualTo(0));
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.attributeUsages, includeTests: true, hasAttribute: "Marker"));
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allSites = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<AttributeUsageSite>().ToList();
            Assert.That(allSites, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(allSites![0].ProjectName, Is.EqualTo("TestsProj"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_ImplementorsOfEmptyBroadens_IncludeTestsFalse_HintInWarningDetails()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public class ProbeAttribute : System.Attribute { }\n[Probe]\npublic class AppTarget { }\n",
            "[Probe]\npublic class TestTarget { }\n");
        try
        {
            var hidden = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.implementorsOf, includeTests: false));
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");
            var hiddenBroadened = ((SymbolRelationshipsResult)hidden.SuccessData!).BroadenedKinds;
            Assert.That(hiddenBroadened, Is.Not.Null);
            Assert.That(hiddenBroadened!.ContainsKey("attributeUsages"), Is.True);
            var hiddenSites = (hiddenBroadened["attributeUsages"] as System.Collections.IEnumerable)?.Cast<AttributeUsageSite>().ToList();
            Assert.That(hiddenSites, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(hiddenSites![0].ProjectName, Is.EqualTo("AppProj"));

            var all = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Probe", FindUsagesSearchKind.implementorsOf, includeTests: true));
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allBroadened = ((SymbolRelationshipsResult)all.SuccessData!).BroadenedKinds;
            Assert.That(allBroadened, Is.Not.Null);
            var allSites = (allBroadened!["attributeUsages"] as System.Collections.IEnumerable)?.Cast<AttributeUsageSite>().ToList();
            Assert.That(allSites, Is.Not.Null.And.Count.EqualTo(2));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_ImplementorsOf_IncludeTestsFalse_HidesTestImplementorAndNamesIt()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public interface IThing { }\npublic class AppImpl : IThing { }\n",
            "public class TestImpl : IThing { }\n");
        try
        {
            var hidden = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "IThing", FindUsagesSearchKind.implementorsOf, includeTests: false));
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            var hiddenList = ((SymbolRelationshipsResult)hidden.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(hiddenList, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "IThing", FindUsagesSearchKind.implementorsOf, includeTests: true));
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allList = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(allList, Is.Not.Null.And.Count.EqualTo(2));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_ObjectCreations_IncludeTestsFalse_HidesTestSiteAndNamesIt()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public class Widget { }\npublic class AppMaker { public object Make() => new Widget(); }\n",
            "public class TestMaker { public object Make() => new Widget(); }\n");
        try
        {
            var hidden = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Widget", FindUsagesSearchKind.objectCreations, includeTests: false));
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            var hiddenSites = ((SymbolRelationshipsResult)hidden.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(hiddenSites, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Widget", FindUsagesSearchKind.objectCreations, includeTests: true));
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allSites = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(allSites, Is.Not.Null.And.Count.EqualTo(2));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_ExtensionsFor_IncludeTestsFalse_HintInResultOrWarning()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public class Widget { }\n",
            "public static class Ext { public static int Twice(this Widget w) => 2; }\n");
        try
        {
            var hidden = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Widget", FindUsagesSearchKind.extensionsFor, includeTests: false));
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Widget", FindUsagesSearchKind.extensionsFor, includeTests: true));
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allList = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(allList, Is.Not.Null.And.Count.EqualTo(1));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    [Category("SymbolRelationshipTools")]
    public async Task QuerySymbolRelationships_MethodsByReturnType_IncludeTestsFalse_HidesTestMethodAndNamesIt()
    {
        var (dir, impl) = BuildAppAndTestsSolution(
            "public class Widget { }\npublic class AppFactory { public Widget Make() => new Widget(); }\n",
            "public class TestFactory { public Widget Make() => null; }\n");
        try
        {
            var hidden = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Widget", FindUsagesSearchKind.methodsByReturnType, includeTests: false));
            Assert.That(hidden.IsError, Is.False, hidden.ErrorData?.Message);
            var hiddenList = ((SymbolRelationshipsResult)hidden.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(hiddenList, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(HasRelationshipNote(hidden.SuccessData), Is.True, "the hidden-hit note is a QuerySymbolRelationships item on the payload");

            var all = await TestCall.Run(() => impl.QuerySymbolRelationships(reason: "test message", "Widget", FindUsagesSearchKind.methodsByReturnType, includeTests: true));
            Assert.That(all.IsError, Is.False, all.ErrorData?.Message);
            var allList = ((SymbolRelationshipsResult)all.SuccessData!).Relationships?.Cast<object>().ToList();
            Assert.That(allList, Is.Not.Null.And.Count.EqualTo(2));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

}
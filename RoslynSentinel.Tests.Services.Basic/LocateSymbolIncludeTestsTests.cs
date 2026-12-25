// Coverage for the includeTests parameter of SymbolNavigationEngine.LocateSymbolAsync (engine layer)
// and SymbolNavigationService.LocateSymbolTool (impl layer). With includeTests: false and no projectName or
// filePath, symbols declared in test projects (TestProjectDetector.IsTestProject) are not searched; an
// explicit projectName naming a test project still finds its symbols.

using System.IO;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WorkspaceTools")]
public class LocateSymbolIncludeTestsTests
{
    private const string TestSdkCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.10.1\" />\n  </ItemGroup>\n</Project>\n";

    private const string PlainCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />\n  </ItemGroup>\n</Project>\n";

    private const string TestsSource = "public class TestMarkerType { }";
    private const string AppSource = "public class AppMarkerType { }";
    private const string TestOnlySymbol = "TestMarkerType";
    private const string AppOnlySymbol = "AppMarkerType";

    private string _dir = string.Empty;
    private IWorkspaceManager _workspaceManager = null!;
    private SymbolNavigationEngine _engine = null!;
    private SymbolNavigationService _impl = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "LocateSymbolIncludeTestsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "TestsProj"));
        Directory.CreateDirectory(Path.Combine(_dir, "AppProj"));
        File.WriteAllText(Path.Combine(_dir, "TestsProj", "TestsProj.csproj"), TestSdkCsproj);
        File.WriteAllText(Path.Combine(_dir, "AppProj", "AppProj.csproj"), PlainCsproj);

        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        _impl = new SymbolNavigationService(
            _engine,
            TestTools.Create<ImpactAnalyzer>(_workspaceManager),
            _workspaceManager,
            NullLogger<SymbolNavigationService>.Instance);

        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestsProj",
            Path.Combine(_dir, "TestsProj", "TestsProj.csproj"),
            [("UnitTest1.cs", TestsSource, Path.Combine(_dir, "TestsProj", "UnitTest1.cs"))]);

        var appProjectId = ProjectId.CreateNewId();
        var appProject = ProjectInfo.Create(appProjectId, VersionStamp.Default, "AppProj", "AppProj", LanguageNames.CSharp)
            .WithFilePath(Path.Combine(_dir, "AppProj", "AppProj.csproj"));
        solution = solution.AddProject(appProject)
            .AddDocument(DocumentId.CreateNewId(appProjectId, "App.cs"), "App.cs",
                SourceText.From(AppSource), filePath: Path.Combine(_dir, "AppProj", "App.cs"));

        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    // The exclusion note is a payload OtherData item (Source Search).
    private static List<OtherDataItem> NotesOf(object result) => result switch
    {
        SymbolSearchResult located => located.OtherData ?? [],
        _ => throw new InvalidOperationException($"Unexpected payload type {result?.GetType().Name}"),
    };

    private static bool HasSearchNote(object result) => NotesOf(result).Any(n => n.Source == OtherDataItem.Sources.Search);

    // ---- Engine layer ----

    [Test]
    public async Task Engine_IncludeTestsFalse_AppSymbolFound()
    {
        var locations = (await _engine.LocateSymbolAsync(AppOnlySymbol, includeTests: false)).Matches;

        Assert.That(locations.Select(l => l.ProjectName), Does.Contain("AppProj"));
    }

    [Test]
    public async Task Engine_IncludeTestsFalse_TestOnlySymbolNotReturned()
    {
        var locations = (await _engine.LocateSymbolAsync(TestOnlySymbol, includeTests: false)).Matches;

        Assert.That(locations, Is.Empty, "a symbol declared only in a test project must not be returned when includeTests is false");
    }

    [Test]
    public async Task Engine_IncludeTestsTrue_TestOnlySymbolReturned()
    {
        var locations = (await _engine.LocateSymbolAsync(TestOnlySymbol, includeTests: true)).Matches;

        Assert.That(locations.Select(l => l.ProjectName), Does.Contain("TestsProj"));
    }

    [Test]
    public async Task Engine_IncludeTestsOmitted_TestOnlySymbolReturned()
    {
        var locations = (await _engine.LocateSymbolAsync(TestOnlySymbol)).Matches;

        Assert.That(locations.Select(l => l.ProjectName), Does.Contain("TestsProj"), "the default for includeTests is true");
    }

    [Test]
    public async Task Engine_IncludeTestsFalse_ExplicitTestProjectName_ReturnsSymbol()
    {
        var locations = (await _engine.LocateSymbolAsync(TestOnlySymbol, projectName: "TestsProj", includeTests: false)).Matches;

        Assert.That(locations.Select(l => l.ProjectName), Does.Contain("TestsProj"),
            "naming the test project explicitly must search it even with includeTests: false");
    }

    // ---- Impl layer ----

    [Test]
    public async Task Impl_IncludeTestsFalse_AppHit_StatusMessageNamesTheExclusion()
    {
        var result = await _impl.LocateSymbol(reason: "test message", symbolName: AppOnlySymbol, includeTests: false);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(HasSearchNote(result), Is.True, "the excluded-test-projects note is a Search item on the payload");
        var includeTestsRetries = ((SymbolSearchResult)result).Facts.OfType<RetryInputsHint>().Where(hint => hint.Set.ContainsKey("includeTests")).ToList();
        Assert.That(includeTestsRetries, Is.Empty, "matches were found, so the include-tests retry is not offered");
    }

    [Test]
    [Category("MessageTextSubject")]
    public async Task Impl_IncludeTestsFalse_TestOnlySymbol_ZeroHitHintNamesTheExclusion()
    {
        var result = await _impl.LocateSymbol(reason: "test message", symbolName: TestOnlySymbol, includeTests: false);

        Assert.That(ServiceError.IsError(result), Is.False);
        var located = (SymbolSearchResult)result;
        Assert.That(located.Matches, Is.Empty);
        // The searched App project declares the similar name AppMarkerType, so the candidate retry is the orientation fact; no whole-solution lead.
        Assert.That(located.Facts.OfType<RetryTargetHint>().Select(hint => hint.Selection.Name), Does.Contain("AppMarkerType"));
        Assert.That(located.Facts.OfType<SymbolListHint>(), Is.Empty);
        var retry = located.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Set, Is.EqualTo(new Dictionary<string, string> { ["includeTests"] = "true" }), "only the include-tests retry: no substring of the name is declared in the searched projects");
        Assert.That(HasSearchNote(result), Is.True, "the exclusion is an OtherData item from source Search");
        // SIGNAL-GAP: the hidden-declaration count and its test project have no typed field on SymbolSearchResult or its OtherData item; only the text carries them.
        var note = NotesOf(result).Single(item => item.Source == OtherDataItem.Sources.Search).Message;
        Assert.That(note, Does.Contain("1 declaration(s) were found in test project(s) (TestsProj 1)"));
    }

    [Test]
    [Category("MessageTextSubject")]
    public async Task Impl_IncludeTestsFalse_NameDeclaredNowhere_ZeroHitHintSaysTestProjectsHoldNoMatch()
    {
        var result = await _impl.LocateSymbol(reason: "test message", symbolName: "NoSuchSymbolAnywhere", includeTests: false);

        Assert.That(ServiceError.IsError(result), Is.False);
        var located = (SymbolSearchResult)result;
        Assert.That(located.Matches, Is.Empty);
        Assert.That(located.Facts.OfType<SymbolListHint>().Single().ProjectName, Is.Null, "the search was not narrowed to a project");
        Assert.That(located.Facts.OfType<RetryTargetHint>(), Is.Empty, "no candidate is declared in the searched projects");
        Assert.That(located.Facts.OfType<RetryInputsHint>(), Is.Empty, "the name is not a substring of any declared name");
        Assert.That(HasSearchNote(result), Is.True, "the exclusion is an OtherData item from source Search");
        // SIGNAL-GAP: the excluded test-project count and the "hold no match" diagnosis have no typed field on SymbolSearchResult or its OtherData item.
        var note = NotesOf(result).Single(item => item.Source == OtherDataItem.Sources.Search).Message;
        Assert.That(note, Does.Contain("test project(s) were also searched and hold no match"));
    }

    [Test]
    public async Task Impl_IncludeTestsTrue_TestOnlySymbol_FoundWithoutExclusionNote()
    {
        var result = await _impl.LocateSymbol(reason: "test message", symbolName: TestOnlySymbol, includeTests: true);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(HasSearchNote(result), Is.False);
    }

    [Test]
    public async Task Impl_IncludeTestsOmitted_TestOnlySymbol_Found()
    {
        var result = await _impl.LocateSymbol(reason: "test message", symbolName: TestOnlySymbol);

        Assert.That(ServiceError.IsError(result), Is.False, "the default for includeTests is true");
        Assert.That(HasSearchNote(result), Is.False);
    }
}

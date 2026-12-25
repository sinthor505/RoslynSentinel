// Coverage for the includeTests parameter of SymbolRelationshipService.FindReferencesTool. With includeTests:
// false, callers whose file lies in a test project (TestProjectDetector.IsTestProject) are dropped before
// the summary is built and a dropped-hits note is added to the payload's OtherData. A filePath that itself lies
// in a test project disables the filter. The test project references AppProj so its caller binds to Svc.

using System.Collections;
using System.IO;
using System.Reflection;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WorkspaceTools")]
public class FindReferencesIncludeTestsTests
{
    private const string TestSdkCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.10.1\" />\n  </ItemGroup>\n</Project>\n";

    private const string PlainCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />\n  </ItemGroup>\n</Project>\n";

    // Test project: a caller of Svc.DoWork and Svc.OnlyFromTests, plus a helper whose Assist is only called inside the test project.
    private const string TestsSource =
        "public class TestCaller { public void Run() { new Svc().DoWork(); new Svc().OnlyFromTests(); } }\n" +
        "public class TestHelper { public void Assist() { } public void UseAssist() { new TestHelper().Assist(); } }";

    // App project: Svc declares DoWork (called from AppCaller and TestCaller) and OnlyFromTests (called only from TestCaller).
    private const string AppSource =
        "public class Svc { public void DoWork() { } public void OnlyFromTests() { } }\n" +
        "public class AppCaller { public void Run() { new Svc().DoWork(); } }";

    private const string DoWorkSnippet = "public void DoWork()";
    private const string OnlyFromTestsSnippet = "public void OnlyFromTests()";
    private const string AssistSnippet = "public void Assist()";

    private string _dir = string.Empty;
    private string _appDocPath = string.Empty;
    private string _testDocPath = string.Empty;
    private IWorkspaceManager _workspaceManager = null!;
    private SymbolRelationshipService _impl = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "FindReferencesIncludeTestsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "TestsProj"));
        Directory.CreateDirectory(Path.Combine(_dir, "AppProj"));
        File.WriteAllText(Path.Combine(_dir, "TestsProj", "TestsProj.csproj"), TestSdkCsproj);
        File.WriteAllText(Path.Combine(_dir, "AppProj", "AppProj.csproj"), PlainCsproj);
        _appDocPath = Path.Combine(_dir, "AppProj", "App.cs");
        _testDocPath = Path.Combine(_dir, "TestsProj", "UnitTest1.cs");

        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _impl = TestTools.Create<SymbolRelationshipService>(_workspaceManager);

        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestsProj",
            Path.Combine(_dir, "TestsProj", "TestsProj.csproj"),
            [("UnitTest1.cs", TestsSource, _testDocPath)]);
        var testsId = solution.Projects.Single(p => p.Name == "TestsProj").Id;
        var testsProject = solution.GetProject(testsId)!;

        var appId = ProjectId.CreateNewId();
        var appProject = ProjectInfo.Create(appId, VersionStamp.Default, "AppProj", "AppProj", LanguageNames.CSharp)
            .WithFilePath(Path.Combine(_dir, "AppProj", "AppProj.csproj"))
            .WithMetadataReferences(testsProject.MetadataReferences);
        solution = solution.AddProject(appProject)
            .AddDocument(DocumentId.CreateNewId(appId, "App.cs"), "App.cs", SourceText.From(AppSource), filePath: _appDocPath)
            .AddProjectReference(testsId, new ProjectReference(appId));

        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    // Search notes (excluded test projects, zero-hit scope) are payload OtherData items.
    private static List<OtherDataItem> NotesOf(object result) => result switch
    {
        CallersSearchResult callers => callers.OtherData ?? [],
        ReferencesSearchResult references => references.OtherData ?? [],
        _ => throw new InvalidOperationException($"Unexpected payload type {result?.GetType().Name}"),
    };

    private static bool HasSearchNote(object result) => NotesOf(result).Any(n => n.Source == OtherDataItem.Sources.Search);

    private static bool HasIncludeTestsRetry(object result) =>
        ((IHasFacts)result).Facts.OfType<RetryInputsHint>().Any(retry => retry.Set.TryGetValue("includeTests", out var value) && value == "true");

    // The payload is typed object; read a named list property and its FilePath values by reflection.
    private static List<string> PathsIn(object result, string listProperty)
    {
        var list = (IEnumerable)result.GetType().GetProperty(listProperty, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)!.GetValue(result)!;
        return list.Cast<object>()
            .Select(item => (string)item.GetType().GetProperty("FilePath")!.GetValue(item)!)
            .ToList();
    }

    private static bool IsInTestDoc(string path) => path.EndsWith("UnitTest1.cs", StringComparison.OrdinalIgnoreCase);
    private static bool IsInAppDoc(string path) => path.EndsWith("App.cs", StringComparison.OrdinalIgnoreCase);

    [Test]
    public async Task Callers_IncludeTestsFalse_DropsTestCallerKeepsAppCallerAndNote()
    {
        var result = await _impl.FindReferences(reason: "test message", symbolName: "DoWork", kind: FindReferencesKind.callers,
            filePath: _appDocPath, contextSnippet: DoWorkSnippet, includeTests: false);

        Assert.That(ServiceError.IsError(result), Is.False);
        var paths = PathsIn(result, "callers");
        Assert.That(paths.Any(IsInAppDoc), Is.True, "the app project caller must be kept");
        Assert.That(paths.Any(IsInTestDoc), Is.False, "the test project caller must be dropped when includeTests is false");
        Assert.That(HasSearchNote(result), Is.True, "the excluded-test-projects note is a Search item on the payload");
        Assert.That(HasIncludeTestsRetry(result), Is.True);
    }

    [Test]
    public async Task Callers_IncludeTestsTrue_KeepsBothAndNoNote()
    {
        var result = await _impl.FindReferences(reason: "test message", symbolName: "DoWork", kind: FindReferencesKind.callers,
            filePath: _appDocPath, contextSnippet: DoWorkSnippet, includeTests: true);

        Assert.That(ServiceError.IsError(result), Is.False);
        var paths = PathsIn(result, "callers");
        Assert.That(paths.Any(IsInAppDoc), Is.True);
        Assert.That(paths.Any(IsInTestDoc), Is.True, "includeTests: true must keep the test project caller");
        Assert.That(HasSearchNote(result), Is.False);
        Assert.That(HasIncludeTestsRetry(result), Is.False);
    }

    [Test]
    public async Task Callers_IncludeTestsOmitted_KeepsBothAndNoNote()
    {
        var result = await _impl.FindReferences(reason: "test message", symbolName: "DoWork", kind: FindReferencesKind.callers,
            filePath: _appDocPath, contextSnippet: DoWorkSnippet);

        Assert.That(ServiceError.IsError(result), Is.False);
        var paths = PathsIn(result, "callers");
        Assert.That(paths.Any(IsInTestDoc), Is.True, "the default for includeTests is true");
        Assert.That(HasSearchNote(result), Is.False);
    }

    [Test]
    public async Task All_IncludeTestsFalse_DropsTestCallerKeepsAppCallerAndNote()
    {
        var result = await _impl.FindReferences(reason: "test message", symbolName: "DoWork", kind: FindReferencesKind.all,
            filePath: _appDocPath, contextSnippet: DoWorkSnippet, includeTests: false);

        Assert.That(ServiceError.IsError(result), Is.False);
        var callerPaths = PathsIn(result, "callers");
        Assert.That(callerPaths.Any(IsInAppDoc), Is.True);
        Assert.That(callerPaths.Any(IsInTestDoc), Is.False);
        Assert.That(HasSearchNote(result), Is.True, "the excluded-test-projects note is a Search item on the payload");
        Assert.That(HasIncludeTestsRetry(result), Is.True);
    }

    [Test]
    public async Task All_IncludeTestsTrue_KeepsBothAndNoNote()
    {
        var result = await _impl.FindReferences(reason: "test message", symbolName: "DoWork", kind: FindReferencesKind.all,
            filePath: _appDocPath, contextSnippet: DoWorkSnippet, includeTests: true);

        Assert.That(ServiceError.IsError(result), Is.False);
        var callerPaths = PathsIn(result, "callers");
        Assert.That(callerPaths.Any(IsInAppDoc), Is.True);
        Assert.That(callerPaths.Any(IsInTestDoc), Is.True);
        Assert.That(HasSearchNote(result), Is.False);
    }

    [Test]
    public async Task Callers_FilePathInsideTestProject_IncludeTestsFalse_KeepsTestHitsWithoutNote()
    {
        // The symbol is declared in the test project, so the filter is disabled and its test-project caller stays.
        var result = await _impl.FindReferences(reason: "test message", symbolName: "Assist", kind: FindReferencesKind.callers,
            filePath: _testDocPath, contextSnippet: AssistSnippet, includeTests: false);

        Assert.That(ServiceError.IsError(result), Is.False);
        var paths = PathsIn(result, "callers");
        Assert.That(paths.Any(IsInTestDoc), Is.True, "a filePath inside the test project must disable the test-hit filter");
        Assert.That(HasSearchNote(result), Is.False);
    }

    [Test]
    public async Task Callers_EverythingDropped_IncludeTestsFalse_StillShowsNote()
    {
        // OnlyFromTests is called only from the test project, so every caller is dropped.
        var result = await _impl.FindReferences(reason: "test message", symbolName: "OnlyFromTests", kind: FindReferencesKind.callers,
            filePath: _appDocPath, contextSnippet: OnlyFromTestsSnippet, includeTests: false);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(PathsIn(result, "callers"), Is.Empty);
        Assert.That(HasSearchNote(result), Is.True, "the excluded-test-projects note is a Search item on the payload");
        Assert.That(HasIncludeTestsRetry(result), Is.True);
    }

    [Test]
    public async Task Callers_SymbolWithNoCallers_StatusMessageExplainsScopeAndOffersSearch()
    {
        // UseAssist is declared in the test project and never called anywhere.
        var result = await _impl.FindReferences(reason: "test message", symbolName: "UseAssist", kind: FindReferencesKind.callers,
            filePath: _testDocPath, contextSnippet: "public void UseAssist()", includeTests: true);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(PathsIn(result, "callers"), Is.Empty);
        Assert.That(((CallersSearchResult)result).Summary.TotalCount, Is.Zero);
        Assert.That(HasSearchNote(result), Is.True, "the zero-hit scope note is a Search item on the payload");
        Assert.That(HasIncludeTestsRetry(result), Is.False, "tests were already included");
    }
}

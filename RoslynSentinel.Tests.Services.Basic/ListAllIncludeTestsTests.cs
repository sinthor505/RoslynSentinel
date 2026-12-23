// Coverage for the includeTests parameter of WorkspaceReadNavigationService.ListAllTool.
// With includeTests: false and no projectName, declarations of projects whose .csproj references
// Microsoft.NET.Test.Sdk (TestProjectDetector.IsTestProject) are hidden and a Search note in
// SymbolListResult.OtherData says how many were hidden. An explicit projectName naming a test project always lists it.

using System.IO;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core.Data;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WorkspaceTools")]
public class ListAllIncludeTestsTests
{
    private const string TestSdkCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.10.1\" />\n  </ItemGroup>\n</Project>\n";

    private const string PlainCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />\n  </ItemGroup>\n</Project>\n";

    private const string TestsSource = "public class UnitTest1 { public void TestMethod_InTestProject() { } } public class SharedName { }";
    private const string AppSource = "public class App { public void Run_InAppProject() { } } public class SharedName { }";
    // TODO: SIGNAL-GAP: the hidden-declaration count and project are only in the Search note; no typed field on SymbolListResult carries them.
    private const string ExclusionPhrase = "hidden because includeTests is false";

    private string _dir = string.Empty;
    private IWorkspaceManager _workspaceManager = null!;
    private WorkspaceReadNavigationService _impl = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "ListAllIncludeTestsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "TestsProj"));
        Directory.CreateDirectory(Path.Combine(_dir, "AppProj"));
        File.WriteAllText(Path.Combine(_dir, "TestsProj", "TestsProj.csproj"), TestSdkCsproj);
        File.WriteAllText(Path.Combine(_dir, "AppProj", "AppProj.csproj"), PlainCsproj);

        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _impl = TestTools.Create<WorkspaceReadNavigationService>(_workspaceManager);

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

    private static IReadOnlyList<SolutionSymbolEntry> EntriesOf(SentinelCallToolResult<object> result) =>
        ((SymbolListResult)result.SuccessData!).Symbols;

    private static string StatusOf(SentinelCallToolResult<object> result) =>
        string.Join(" ", ((SymbolListResult)result.SuccessData!).OtherData?
            .Where(i => i.Source == OtherDataItem.Sources.Search).Select(i => i.Message) ?? Enumerable.Empty<string>());

    // The retry with includeTests: true is a typed fact on the result (RetryInputsHint), not status text.
    private static RetryInputsHint? HiddenTestRetry(SentinelCallToolResult<object> result) =>
        ((SymbolListResult)result.SuccessData!).Facts.OfType<RetryInputsHint>().SingleOrDefault();

    [Test]
    public async Task IncludeTestsFalse_SkipsTestProjectDeclarations()
    {
        var result = await TestCall.Run(() => _impl.ListAll(reason: "test message", includeTests: false));

        Assert.That(result.IsError, Is.False);
        var names = EntriesOf(result).Select(e => e.Name).ToList();
        Assert.That(names, Does.Contain("Run_InAppProject"), "the non-test project must still be listed");
        Assert.That(names, Does.Not.Contain("TestMethod_InTestProject"), "the test project must be skipped when includeTests is false");
        Assert.That(((SymbolListResult)result.SuccessData!).OtherData, Has.Some.Matches<OtherDataItem>(
            i => i.Source == OtherDataItem.Sources.Search && i.Severity == FindingSeverity.Info),
            "the hidden-test note is a Search item at Info");
        Assert.That(StatusOf(result), Does.Contain(ExclusionPhrase));
        var retry = HiddenTestRetry(result);
        Assert.That(retry, Is.Not.Null, "the hidden test declarations name the includeTests retry as a fact");
        Assert.That(retry!.Set["includeTests"], Is.EqualTo("true"));
        Assert.That(retry.Remove, Is.Empty);
    }

    [Test]
    public async Task IncludeTestsTrue_ListsTestProjectDeclarations()
    {
        var result = await TestCall.Run(() => _impl.ListAll(reason: "test message", includeTests: true));

        Assert.That(result.IsError, Is.False);
        var names = EntriesOf(result).Select(e => e.Name).ToList();
        Assert.That(names, Does.Contain("TestMethod_InTestProject"));
        Assert.That(names, Does.Contain("Run_InAppProject"));
        Assert.That(StatusOf(result), Does.Not.Contain(ExclusionPhrase));
    }

    [Test]
    public async Task IncludeTestsOmitted_ListsTestProjectDeclarations()
    {
        var result = await TestCall.Run(() => _impl.ListAll(reason: "test message"));

        Assert.That(result.IsError, Is.False);
        var names = EntriesOf(result).Select(e => e.Name).ToList();
        Assert.That(names, Does.Contain("TestMethod_InTestProject"), "the default for includeTests is true");
        Assert.That(StatusOf(result), Does.Not.Contain(ExclusionPhrase));
    }

    [Test]
    public async Task IncludeTestsFalse_ExplicitTestProjectName_ListsItsSymbolsWithoutExclusionNote()
    {
        var result = await TestCall.Run(() => _impl.ListAll(reason: "test message", projectName: "TestsProj", includeTests: false));

        Assert.That(result.IsError, Is.False);
        var names = EntriesOf(result).Select(e => e.Name).ToList();
        Assert.That(names, Does.Contain("TestMethod_InTestProject"), "naming the test project explicitly must list it even with includeTests: false");
        Assert.That(StatusOf(result), Does.Not.Contain(ExclusionPhrase));
    }

    [Test]
    public async Task IncludeTestsFalse_TruncatedPath_StatusMessageNamesTheExclusion()
    {
        var result = await TestCall.Run(() => _impl.ListAll(reason: "test message", includeTests: false, maxItems: 1));

        Assert.That(result.IsError, Is.False);
        var list = (SymbolListResult)result.SuccessData!;
        Assert.That(list.Summary!.TotalCount, Is.GreaterThan(list.Symbols.Count), "two declarations exist in the included project and the cap is 1");
        Assert.That(list.OtherData, Has.Some.Matches<OtherDataItem>(
            i => i.Source == OtherDataItem.Sources.Search && i.Severity == FindingSeverity.Caution),
            "the truncation warning is a Search item at Caution");
        Assert.That(StatusOf(result), Does.Contain(ExclusionPhrase));
        var retry = HiddenTestRetry(result);
        Assert.That(retry, Is.Not.Null, "the truncated path keeps the includeTests retry fact");
        Assert.That(retry!.Set["includeTests"], Is.EqualTo("true"));
        Assert.That(retry.Remove, Is.Empty);
    }

    [Test]
    public async Task IncludeTestsFalse_ZeroMatchesOnlyBecauseOfExclusion_StatusMessageNamesTheExclusion()
    {
        var result = await TestCall.Run(() => _impl.ListAll(reason: "test message", includeTests: false,
            nameFilter: "TestMethod_InTestProject", exactMatch: true));

        Assert.That(result.IsError, Is.False);
        Assert.That(EntriesOf(result), Is.Empty);
        Assert.That(StatusOf(result), Does.Contain(ExclusionPhrase));
        var retry = HiddenTestRetry(result);
        Assert.That(retry, Is.Not.Null, "the hidden declaration is the retry fact");
        Assert.That(retry!.Set["includeTests"], Is.EqualTo("true"));
        Assert.That(retry.Remove, Is.Empty);
    }

    [Test]
    public async Task IncludeTestsFalse_NameInBothProjects_ReturnsOnlyAppEntryAndNamesTheTestProject()
    {
        var hidden = await TestCall.Run(() => _impl.ListAll(reason: "test message", kind: ListAllKind.@class, nameFilter: "SharedName", includeTests: false));

        Assert.That(hidden.IsError, Is.False);
        Assert.That(EntriesOf(hidden).Count, Is.EqualTo(1), "only the non-test project's SharedName may be listed");
        Assert.That(StatusOf(hidden), Does.Contain("TestsProj"), "the status message must name the hidden test project");
        Assert.That(StatusOf(hidden), Does.Contain(ExclusionPhrase));
        var retry = HiddenTestRetry(hidden);
        Assert.That(retry, Is.Not.Null, "the hidden test project's declaration is the retry fact");
        Assert.That(retry!.Set["includeTests"], Is.EqualTo("true"));

        var shown = await TestCall.Run(() => _impl.ListAll(reason: "test message", kind: ListAllKind.@class, nameFilter: "SharedName", includeTests: true));

        Assert.That(shown.IsError, Is.False);
        Assert.That(EntriesOf(shown).Count, Is.EqualTo(2), "includeTests: true must also list the test project's SharedName");
        Assert.That(StatusOf(shown), Does.Not.Contain(ExclusionPhrase));
        Assert.That(HiddenTestRetry(shown), Is.Null, "nothing is hidden, so there is no retry fact");
    }
}

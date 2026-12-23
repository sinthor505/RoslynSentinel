// Coverage for the includeTests parameter of WorkspaceReadNavigationService.SearchSolutionTextTool.
// Test projects are always scanned; with includeTests: false their hits are hidden and only counted per
// project in the status message. Test projects are those whose .csproj references Microsoft.NET.Test.Sdk
// (TestProjectDetector.IsTestProject).

using System.IO;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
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
// Every pin is on a success OtherData note (the exclusion note is the signal under test); there is no error for ErrorAssert.
// TODO: SIGNAL-GAP: BuildHiddenTestMatchHint (WorkspaceReadNavigationService.cs) has no typed hidden count or per-project list; the "+N ... (Project M)" pins are note text only.
[Category("MessageTextSubject")]
public class SearchSolutionTextIncludeTestsTests
{
    private const string TestSdkCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.10.1\" />\n  </ItemGroup>\n</Project>\n";

    private const string PlainCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />\n  </ItemGroup>\n</Project>\n";

    private const string TestsMarker = "IncludeTestsMarker_InTestProject";
    private const string AppMarker = "IncludeTestsMarker_InAppProject";
    private const string SharedPattern = "IncludeTestsMarker_";

    private string _dir = string.Empty;
    private FakeWorkspaceManager _workspaceManager = null!;
    private WorkspaceReadNavigationService _impl = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "IncludeTestsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "TestsProj"));
        Directory.CreateDirectory(Path.Combine(_dir, "AppProj"));
        File.WriteAllText(Path.Combine(_dir, "TestsProj", "TestsProj.csproj"), TestSdkCsproj);
        File.WriteAllText(Path.Combine(_dir, "AppProj", "AppProj.csproj"), PlainCsproj);

        // SolutionPath supplies the solution root; without it FilePathWrapper.Relative is empty and
        // a '/'-containing fileGlob (matched against the solution-relative path) matches nothing.
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceManager.SolutionPath = Path.Combine(_dir, "Test.slnx");
        _impl = TestTools.Create<WorkspaceReadNavigationService>(_workspaceManager);

        var testsDocPath = Path.Combine(_dir, "TestsProj", "UnitTest1.cs");
        var appDocPath = Path.Combine(_dir, "AppProj", "App.cs");
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestsProj",
            Path.Combine(_dir, "TestsProj", "TestsProj.csproj"),
            [("UnitTest1.cs", "public class UnitTest1 { const string M = \"" + TestsMarker + "\"; }", testsDocPath)]);

        var appProjectId = ProjectId.CreateNewId();
        var appProject = ProjectInfo.Create(appProjectId, VersionStamp.Default, "AppProj", "AppProj", LanguageNames.CSharp)
            .WithFilePath(Path.Combine(_dir, "AppProj", "AppProj.csproj"));
        solution = solution.AddProject(appProject)
            .AddDocument(DocumentId.CreateNewId(appProjectId, "App.cs"), "App.cs",
                SourceText.From("public class App { const string M = \"" + AppMarker + "\"; }"), filePath: appDocPath);

        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static IEnumerable<string> PathsOf(TextSearchResult payload) =>
        payload.Matches.Select(m => m.FilePath.Absolute);

    // The search notes are in TextSearchResult.OtherData (Source Search, or OrientationBreaker).
    private static List<OtherDataItem> NoteItems(SentinelCallToolResult<object> result) =>
        ((TextSearchResult)result.SuccessData!).OtherData?.Where(i => i.Source is OtherDataItem.Sources.Search or "OrientationBreaker").ToList() ?? [];

    private static string NotesText(SentinelCallToolResult<object> result) => string.Join(" ", NoteItems(result).Select(i => i.Message));

    // The retry with includeTests: true is a typed fact on the result (RetryInputsHint), not note text.
    private static RetryInputsHint? RetryFact(SentinelCallToolResult<object> result) => ((TextSearchResult)result.SuccessData!).Facts.OfType<RetryInputsHint>().SingleOrDefault();

    [Test]
    public async Task IncludeTestsFalse_SkipsDocumentsOfTestProjects()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: SharedPattern, includeTests: false));

        Assert.That(result.IsError, Is.False);
        var paths = PathsOf((TextSearchResult)result.SuccessData!).ToList();
        Assert.That(paths.Any(p => p.EndsWith("App.cs", StringComparison.OrdinalIgnoreCase)), Is.True,
            "the non-test project's document must still be scanned");
        Assert.That(paths.Any(p => p.EndsWith("UnitTest1.cs", StringComparison.OrdinalIgnoreCase)), Is.False,
            "the test project's document must not be scanned when includeTests is false");
    }

    [Test]
    public async Task IncludeTestsTrue_ScansDocumentsOfTestProjects()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: SharedPattern, includeTests: true));

        Assert.That(result.IsError, Is.False);
        var paths = PathsOf((TextSearchResult)result.SuccessData!).ToList();
        Assert.That(paths.Any(p => p.EndsWith("UnitTest1.cs", StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(paths.Any(p => p.EndsWith("App.cs", StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(NotesText(result), Does.Not.Contain("hidden because includeTests is false"),
            "nothing is excluded when includeTests is true");
    }

    [Test]
    public async Task IncludeTestsOmitted_DefaultsToScanningTestProjects()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: SharedPattern));

        Assert.That(result.IsError, Is.False);
        var paths = PathsOf((TextSearchResult)result.SuccessData!).ToList();
        Assert.That(paths.Any(p => p.EndsWith("UnitTest1.cs", StringComparison.OrdinalIgnoreCase)), Is.True,
            "the default for includeTests is true, so the test project must be scanned");
    }

    [Test]
    public async Task IncludeTestsFalse_WithMatchesElsewhere_StatusMessageNamesTheExclusion()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: SharedPattern, includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(NoteItems(result).Where(i => i.Source == OtherDataItem.Sources.Search).Select(i => i.Severity),
            Does.Contain(FindingSeverity.Info), "the hidden-test-project note is a Search item at Info");
        Assert.That(NotesText(result), Does.Contain("+1 more in test projects (TestsProj 1)"));
        var retry = RetryFact(result);
        Assert.That(retry, Is.Not.Null, "the hidden hits name the includeTests retry as a fact");
        Assert.That(retry!.Set["includeTests"], Is.EqualTo("true"));
        Assert.That(retry.Remove, Is.Empty);
    }

    [Test]
    public async Task IncludeTestsFalse_ZeroMatchesOnlyBecauseOfExclusion_WarningMentionsExclusion()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: TestsMarker, includeTests: false));

        Assert.That(result.IsError, Is.False, "zero matches is an empty answer, not a failure");
        Assert.That(((TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NoteItems(result), Is.Not.Empty, "the zero-hit explanation is an OtherData note");
        Assert.That(NotesText(result), Does.Contain("hidden because includeTests is false"));
        Assert.That(NotesText(result), Does.Contain("TestsProj 1"));
        var retry = RetryFact(result);
        Assert.That(retry, Is.Not.Null, "the hidden test hit is the retry fact");
        Assert.That(retry!.Set["includeTests"], Is.EqualTo("true"));
        Assert.That(retry.Remove, Is.Empty);
    }

    [Test]
    public async Task IncludeTestsFalse_GlobOnlyMatchingHiddenTestProject_IsNotAnErrorAndNamesIncludeTests()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: SharedPattern,
            fileGlob: "UnitTest1.cs", includeTests: false));

        Assert.That(result.IsError, Is.False, "the glob matched a (hidden) test document, so it is not a glob problem");
        Assert.That(((TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NotesText(result), Does.Contain("TestsProj 1"));
        Assert.That(NotesText(result), Does.Not.Contain("glob problem"));
        var retry = RetryFact(result);
        Assert.That(retry, Is.Not.Null, "the hidden test hit is the retry fact");
        Assert.That(retry!.Set["includeTests"], Is.EqualTo("true"));
        Assert.That(retry.Remove, Is.Empty);
    }

    [Test]
    public async Task IncludeTestsFalse_GlobNamingTestProject_ReturnsTestDocumentWithoutHiddenNote()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: SharedPattern,
            fileGlob: "TestsProj/**/*.cs", includeTests: false));

        Assert.That(result.IsError, Is.False);
        var paths = PathsOf((TextSearchResult)result.SuccessData!).ToList();
        Assert.That(paths.Any(p => p.EndsWith("UnitTest1.cs", StringComparison.OrdinalIgnoreCase)), Is.True,
            "a glob whose first segment names a test project implies includeTests");
        Assert.That(NotesText(result), Does.Not.Contain("hidden because includeTests is false"));
    }

    [Test]
    [Description("A '/' inside a brace list must not end the glob's first path segment: the test-project check cut " +
             "'{TestsProj/**/*.cs,AppProj/**/*.cs}' to '{TestsProj' and rejected it as an unterminated '{'.")]
    public async Task IncludeTestsFalse_BraceListOfProjectGlobs_MatchesBothAndImpliesIncludeTests()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: SharedPattern,
            fileGlob: "{TestsProj/**/*.cs,AppProj/**/*.cs}", includeTests: false));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var paths = PathsOf((TextSearchResult)result.SuccessData!).ToList();
        Assert.That(paths.Any(p => p.EndsWith("App.cs", StringComparison.OrdinalIgnoreCase)), Is.True,
            "the AppProj alternative must match");
        Assert.That(paths.Any(p => p.EndsWith("UnitTest1.cs", StringComparison.OrdinalIgnoreCase)), Is.True,
            "an alternative whose first segment names a test project implies includeTests");
    }

    [Test]
    public async Task IncludeTestsFalse_GlobWithWildcardFirstSegment_StillHidesTestProject()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: SharedPattern,
            fileGlob: "**/*.cs", includeTests: false));

        Assert.That(result.IsError, Is.False);
        var paths = PathsOf((TextSearchResult)result.SuccessData!).ToList();
        Assert.That(paths.Any(p => p.EndsWith("App.cs", StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(paths.Any(p => p.EndsWith("UnitTest1.cs", StringComparison.OrdinalIgnoreCase)), Is.False,
            "'**' names no project, so it must not switch includeTests on");
        Assert.That(NotesText(result), Does.Contain("+1 more in test projects (TestsProj 1)"));
    }

    [Test]
    [Description("Regression: a first segment such as 'RoslynSentinel.*' matched test project names by regex and switched includeTests on, " +
                 "so Search(fileGlob: 'RoslynSentinel.*/**/*.cs', includeTests: false) returned and counted every test project.")]
    public async Task IncludeTestsFalse_WildcardFirstSegmentMatchingTestAndAppProjects_HidesTestProject()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: SharedPattern,
            fileGlob: "*Proj/**/*.cs", includeTests: false));

        Assert.That(result.IsError, Is.False);
        var paths = PathsOf((TextSearchResult)result.SuccessData!).ToList();
        Assert.That(paths.Any(p => p.EndsWith("App.cs", StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(paths.Any(p => p.EndsWith("UnitTest1.cs", StringComparison.OrdinalIgnoreCase)), Is.False,
            "a wildcard that also matches the non-test project names no test project");
        Assert.That(((TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(1), "the summary must not count the hidden test hit");
        Assert.That(((TextSearchResult)result.SuccessData!).Summary.ByFile.Select(f => f.FilePath), Has.None.Contains("UnitTest1.cs"));
        Assert.That(NotesText(result), Does.Contain("+1 more in test projects (TestsProj 1)"));
    }

    [Test]
    public async Task IncludeTestsFalse_WildcardFirstSegmentMatchingOnlyTestProjects_ImpliesIncludeTests()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: SharedPattern,
            fileGlob: "Tests*/**/*.cs", includeTests: false));

        Assert.That(result.IsError, Is.False);
        var paths = PathsOf((TextSearchResult)result.SuccessData!).ToList();
        Assert.That(paths.Any(p => p.EndsWith("UnitTest1.cs", StringComparison.OrdinalIgnoreCase)), Is.True,
            "a wildcard that selects only test projects is an explicit request for them");
        Assert.That(NotesText(result), Does.Not.Contain("hidden because includeTests is false"));
    }

    [Test]
    public async Task IncludeTestsFalse_BraceListOfProjectNamesInFirstSegment_ImpliesIncludeTests()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: SharedPattern,
            fileGlob: "{TestsProj,AppProj}/**/*.cs", includeTests: false));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var paths = PathsOf((TextSearchResult)result.SuccessData!).ToList();
        Assert.That(paths.Any(p => p.EndsWith("UnitTest1.cs", StringComparison.OrdinalIgnoreCase)), Is.True,
            "a brace alternative that names a test project implies includeTests");
        Assert.That(paths.Any(p => p.EndsWith("App.cs", StringComparison.OrdinalIgnoreCase)), Is.True);
    }

    [Test]
    public async Task IncludeTestsFalse_GlobNamingOneTestFile_FindsHitWithoutIncludeTests()
    {
        // The "search for TODO in this file before editing it" shape: an explicit test-file glob with includeTests left false.
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: TestsMarker,
            fileGlob: "TestsProj/UnitTest1.cs", includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(((TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(1));
        Assert.That(PathsOf((TextSearchResult)result.SuccessData!).Single(), Does.EndWith("UnitTest1.cs"));
    }

    [Test]
    public async Task IncludeTestsFalse_ZeroMatchesAnywhere_StatesTestProjectsWereExcludedWithoutRetry()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: "NoSuchTextAnywhere_7f3a",
            includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(((TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NoteItems(result).Select(i => i.Severity), Has.Some.EqualTo(FindingSeverity.Info),
            "the zero-hit explanation is a Search item");
        Assert.That(NotesText(result), Does.Contain("Test projects were excluded"));
        // The test projects hold no match either, so rerunning with includeTests: true would find nothing: no retry fact.
        Assert.That(RetryFact(result), Is.Null);
    }

    [Test]
    public async Task IncludeTestsFalse_ZeroMatchesInExplicitTestFile_DoesNotClaimTestsWereExcluded()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: "NoSuchTextAnywhere_7f3a",
            fileGlob: "TestsProj/UnitTest1.cs", includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(((TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NotesText(result), Does.Not.Contain("Test projects were excluded"),
            "the glob named the test project, so it was searched");
    }

    [TestCase("tests/Checks/**/*.cs")]
    [TestCase("tests/Checks/UnitTest1.cs")]
    [TestCase("{tests/Checks,AppProj}/**/*.cs")]
    public async Task IncludeTestsFalse_GlobNamingTestProjectFolder_ReturnsTestMatch(string fileGlob)
    {
        // The project is named differently from its folder, and the folder is two segments below the solution root.
        var folder = Path.Combine(_dir, "tests", "Checks");
        Directory.CreateDirectory(folder);
        var projectFile = Path.Combine(folder, "Renamed.csproj");
        File.WriteAllText(projectFile, TestSdkCsproj);
        var documentPath = Path.Combine(folder, "UnitTest1.cs");
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "Renamed",
            projectFile,
            [("UnitTest1.cs", "public class UnitTest1 { const string M = \"" + TestsMarker + "\"; }", documentPath)]));

        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: TestsMarker,
            fileGlob: fileGlob, includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(((TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(1));
        Assert.That(PathsOf((TextSearchResult)result.SuccessData!).Single(), Does.EndWith("UnitTest1.cs"));
    }

    [Test]
    public async Task GlobMatchingNoDocument_IsNotAnErrorAndSamplesPathsFromAllProjects()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: SharedPattern,
            fileGlob: "NoSuchFile.cs", includeTests: false));

        Assert.That(result.IsError, Is.False, "a glob that matches nothing is an empty answer, not a failure");
        Assert.That(((TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NotesText(result), Does.Contain("fileGlob 'NoSuchFile.cs' matched 0 documents"));
        Assert.That(NotesText(result), Does.Contain("UnitTest1.cs"), "sample paths must include test-project documents");
        Assert.That(NotesText(result), Does.Contain("App.cs"));
        Assert.That(NotesText(result), Does.Not.Contain("glob problem, not a search-pattern problem"));
    }
}

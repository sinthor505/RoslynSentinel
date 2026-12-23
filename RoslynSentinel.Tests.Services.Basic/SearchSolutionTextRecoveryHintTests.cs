// Coverage for the zero-hit recovery ladder of WorkspaceReadNavigationService.SearchSolutionText: when the
// visible result is empty, ONE extra pass counts relaxed literal candidates (glob dropped, dotted-name
// prefixes, '|' alternatives) and reports the verified retry as a RetryInputsHint fact. Relaxed
// matches are never returned as hits.

using System.IO;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.NotFound;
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
// Subject is the wording of the message: exempt from the long-message-pin ratchet (MessageTextRatchetTests).
[Category("MessageTextSubject")]
public class SearchSolutionTextRecoveryHintTests
{
    private string _dir = string.Empty;

    private FakeWorkspaceManager _workspaceManager = null!;

    private WorkspaceReadNavigationService _impl = null!;

    private static Solution AddProject(Solution solution, string dir, string projectName, string csproj, string docName, string content)
    {
        Directory.CreateDirectory(Path.Combine(dir, projectName));
        var csprojPath = Path.Combine(dir, projectName, projectName + ".csproj");
        File.WriteAllText(csprojPath, csproj);
        var projectId = ProjectId.CreateNewId();
        var project = ProjectInfo.Create(projectId, VersionStamp.Default, projectName, projectName, LanguageNames.CSharp)
            .WithFilePath(csprojPath);
        return solution.AddProject(project)
            .AddDocument(DocumentId.CreateNewId(projectId, docName), docName, SourceText.From(content),
                filePath: Path.Combine(dir, projectName, docName));
    }

    // The zero-hit notes are in TextSearchResult.OtherData: Source Search, or OrientationBreaker when tripped.
    // The hint's counts and candidate names exist only in the item text, so the wording checks below stay (this class is the wording subject).
    // TODO: SIGNAL-GAP: WorkspaceReadNavigationService.BuildRecoveryHintAsync has no typed per-candidate count or project list; the counts are only in the warning text.
    private static List<OtherDataItem> NoteItems(SentinelCallToolResult<object> result) =>
        ((TextSearchResult)result.SuccessData!).OtherData?.Where(i => i.Source is OtherDataItem.Sources.Search or "OrientationBreaker").ToList() ?? [];

    private static string NotesText(SentinelCallToolResult<object> result) => string.Join(" ", NoteItems(result).Select(i => i.Message));

    private static TextSearchResult Payload(SentinelCallToolResult<object> result) => (TextSearchResult)result.SuccessData!;

    // The retry is a typed fact on the result, not note text; at most one RetryInputsHint is reported per search.
    private static RetryInputsHint? RetryFact(SentinelCallToolResult<object> result) => Payload(result).Facts.OfType<RetryInputsHint>().SingleOrDefault();

    // AppProj: Recov.Alpha x2, Recov.Beta x1; LibProj: Recov.Alpha x1; TestsProj (test project): TestOnly x1.
    [SetUp]
    public void SetUp()
    {
        const string testSdkCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.10.1\" />\n  </ItemGroup>\n</Project>\n";
        const string plainCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />\n  </ItemGroup>\n</Project>\n";

        _dir = Path.Combine(Path.GetTempPath(), "RecoveryHintTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);

        // SolutionPath supplies the solution root so '/'-containing globs match solution-relative paths.
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceManager.SolutionPath = Path.Combine(_dir, "Test.slnx");
        _impl = TestTools.Create<WorkspaceReadNavigationService>(_workspaceManager);

        var solution = TestSolutionBuilder.CreateEmptySolution();
        solution = AddProject(solution, _dir, "AppProj", plainCsproj, "App.cs",
            "public class App\n{\n    const string A = \"Recov.Alpha.One\";\n    const string B = \"Recov.Alpha.Two\";\n    const string C = \"Recov.Beta.Three\";\n}\n");
        solution = AddProject(solution, _dir, "LibProj", plainCsproj, "Lib.cs", "// Recov.Alpha.Lib\npublic class Lib { }\n");
        solution = AddProject(solution, _dir, "TestsProj", testSdkCsproj, "UnitTest1.cs", "// TestOnly.Thing.Here\npublic class UnitTest1 { }\n");
        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Test]
    public async Task DottedPattern_NoHits_ReportsPrefixCountsAndNeverReturnsRelaxedMatches()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: "Recov.Alpha.Missing", includeTests: false));

        const string expected = "0 matches for 'Recov.Alpha.Missing'; 3 for 'Recov.Alpha' (AppProj 2, LibProj 1); " +
                                "4 for 'Recov' (AppProj 3, LibProj 1).";
        Assert.That(result.IsError, Is.False);
        Assert.That(Payload(result).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NoteItems(result), Is.Not.Empty, "the recovery hint is an OtherData note");
        Assert.That(NoteItems(result).Select(i => i.Severity), Has.All.EqualTo(FindingSeverity.Info));
        Assert.That(NotesText(result), Does.Contain(expected));
        Assert.That(Payload(result).Matches, Is.Empty, "relaxed matches are advice only, never hits");

        var retry = RetryFact(result);
        Assert.That(retry, Is.Not.Null, "the verified relaxation is the retry fact");
        Assert.That(retry!.Set, Has.Count.EqualTo(1));
        Assert.That(retry.Set["query"], Is.EqualTo("Recov.Alpha"));
        Assert.That(retry.Remove, Is.Empty);
        Assert.That(Payload(result).Facts.OfType<SymbolListHint>().Single().Kind, Is.EqualTo("all"));
    }

    [Test]
    public async Task GlobExcludingTheHits_ReportsGlobDroppedCountAndRemovesTheGlob()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: "Recov.Beta",
            fileGlob: "LibProj/**/*.cs", includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(Payload(result).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NoteItems(result), Is.Not.Empty, "the glob hint is an OtherData note");
        Assert.That(NotesText(result), Does.Contain("1 for the same pattern outside fileGlob 'LibProj/**/*.cs' (AppProj 1)"));
        Assert.That(NotesText(result), Does.Contain("1 for 'Recov' (LibProj 1)"), "dotted prefixes keep the fileGlob");

        var retry = RetryFact(result);
        Assert.That(retry, Is.Not.Null, "the glob-dropped hit is the retry fact");
        Assert.That(retry!.Remove, Is.EqualTo(new[] { "fileGlob" }));
        Assert.That(retry.Set, Is.Empty, "the pattern is unchanged, so only the glob goes");
    }

    [Test]
    public async Task AlternationPattern_NoHits_ReportsEachAlternative()
    {
        // "Nope(" is not a valid regex, so the whole pattern only runs as a literal and hits nothing.
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: "Nope(|Recov.Beta.Three", includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(Payload(result).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NoteItems(result), Is.Not.Empty, "the alternation hint is an OtherData note");
        Assert.That(NotesText(result), Does.Contain("1 for 'Recov.Beta.Three' (AppProj 1)"));
        Assert.That(NotesText(result), Does.Not.Contain("'Nope('"), "alternatives with no hits are not listed");

        var retry = RetryFact(result);
        Assert.That(retry, Is.Not.Null, "the alternative with hits is the retry fact");
        Assert.That(retry!.Set, Has.Count.EqualTo(1));
        Assert.That(retry.Set["query"], Is.EqualTo("Recov.Beta.Three"));
        Assert.That(retry.Remove, Is.Empty);
    }

    [Test]
    public async Task CandidateHitsOnlyInTestProject_ReportsIncludeTestsRetryFact()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: "TestOnly.Thing.Missing", includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(Payload(result).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NoteItems(result), Is.Not.Empty, "the test-only candidate hint is an OtherData note");
        Assert.That(NotesText(result), Does.Contain("1 in test projects for 'TestOnly.Thing' (TestsProj 1; hidden because includeTests is false)"));

        var retry = RetryFact(result);
        Assert.That(retry, Is.Not.Null, "the test-only relaxation is the retry fact");
        Assert.That(retry!.Set["query"], Is.EqualTo("TestOnly.Thing"));
        Assert.That(retry.Set["includeTests"], Is.EqualTo("true"));
        Assert.That(retry.Remove, Is.Empty);

        var withTests = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: "TestOnly.Thing.Missing", includeTests: true));
        Assert.That(NotesText(withTests), Does.Contain("1 for 'TestOnly.Thing' (TestsProj 1)"),
            "with includeTests: true the same hits are visible, not test-only");
    }

    [TestCase("NoSuchToken", Description = "no dot, no '|', no fileGlob: the recovery pass is skipped")]
    [TestCase("Zzz.Yyy.Xxx", Description = "dotted but no candidate hits anything: no hint")]
    public async Task NothingToRelaxOrNothingFound_AddsNoRetryFact(string pattern)
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: pattern, includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(Payload(result).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NotesText(result), Does.Not.Contain("0 matches for"));
        Assert.That(RetryFact(result), Is.Null);
    }

    [Test]
    public async Task VisibleHits_AddNoRetryFact()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: "Recov.Alpha.One", includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(Payload(result).Summary.TotalCount, Is.GreaterThan(0));
        Assert.That(NotesText(result), Does.Not.Contain("0 matches for"));
        Assert.That(RetryFact(result), Is.Null);
    }

    [Test]
    public async Task UnmatchedGlob_ReportsRemoval()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: "Recov.Beta",
            fileGlob: "NoSuchProj/*.cs", includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(Payload(result).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NotesText(result), Does.Contain("matched 0 documents in any project"));
        Assert.That(NotesText(result), Does.Contain("1 for the same pattern outside fileGlob 'NoSuchProj/*.cs' (AppProj 1)"));

        var retry = RetryFact(result);
        Assert.That(retry, Is.Not.Null, "the same call without the unmatched glob is the retry fact");
        Assert.That(retry!.Remove, Is.EqualTo(new[] { "fileGlob" }));
        Assert.That(retry.Set, Is.Empty);
    }

    [Test]
    public async Task NoMatch_IdentifierPattern_ReportsTwoNextSteps()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: "NoSuchToken", includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(Payload(result).Summary.TotalCount, Is.EqualTo(0));
        var facts = Payload(result).Facts;
        Assert.That(facts, Has.Count.EqualTo(2), "a symbol search and a listing, never more than two");
        Assert.That(facts[0], Is.InstanceOf<TargetNotFoundHint>());
        Assert.That(((TargetNotFoundHint)facts[0]).MissingTargetName, Is.EqualTo("NoSuchToken"));
        Assert.That(facts[1], Is.InstanceOf<SymbolListHint>());
        Assert.That(((SymbolListHint)facts[1]).Kind, Is.EqualTo("all"));
    }

    [Test]
    public async Task NoMatch_OtherText_ReportsOne()
    {
        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: "no such token here", includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(Payload(result).Summary.TotalCount, Is.EqualTo(0));
        var facts = Payload(result).Facts;
        Assert.That(facts, Has.Count.EqualTo(1), "text that is not an identifier gets only the listing");
        Assert.That(facts[0], Is.InstanceOf<SymbolListHint>());
        Assert.That(((SymbolListHint)facts[0]).Kind, Is.EqualTo("all"));
    }

    [Test]
    public async Task TopProjectNameSharedByTwoProjects_SuggestsNoProjectGlob()
    {
        const string plainCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />\n  </ItemGroup>\n</Project>\n";
        // Two projects both named AppProj, in different directories: a glob built from either directory would be a silent pick.
        var solution = TestSolutionBuilder.CreateEmptySolution();
        solution = AddProject(solution, _dir, "AppProj", plainCsproj, "App.cs", "public class App\n{\n    const string C = \"Recov.Beta.Three\";\n}\n");
        solution = AddProject(solution, Path.Combine(_dir, "Dup"), "AppProj", plainCsproj, "Other.cs", "public class Other { }\n");
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _impl.SearchSolutionText(reason: "test message", pattern: "Recov.Beta",
            fileGlob: "LibProj/**/*.cs", includeTests: false));

        Assert.That(result.IsError, Is.False);
        Assert.That(Payload(result).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NotesText(result), Does.Contain("outside fileGlob 'LibProj/**/*.cs' (AppProj 1)"));

        var retry = RetryFact(result);
        Assert.That(retry, Is.Not.Null);
        Assert.That(retry!.Remove, Is.EqualTo(new[] { "fileGlob" }));
        Assert.That(retry.Set, Is.Empty, "no project-directory glob is offered when the project name is shared");
    }
}

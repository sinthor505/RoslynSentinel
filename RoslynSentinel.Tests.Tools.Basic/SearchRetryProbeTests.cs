using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.Data;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Tools.Basic;

/// <summary>
/// Tool-level coverage for the Search failure probe: a misplaced-parameter refusal and a zero-match declaration-kind
/// result list verified retries (calls that were run and returned a match); usage modes are never probed; a zero
/// budget probes nothing.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WorkspaceTools")]
public class SearchRetryProbeTests
{
    private const string ProbeFile = "ContosoOrders.Core/SearchModeProbe.cs";

    private const string ProbeSource =
        "namespace ContosoOrders.Core;" + "\n" +
        "public interface ISearchModeProbe" + "\n" +
        "{" + "\n" +
        "    void Target();" + "\n" +
        "}" + "\n" +
        "public class SearchModeProbeImpl : ISearchModeProbe" + "\n" +
        "{" + "\n" +
        "    public void Target() { }" + "\n" +
        "}" + "\n" +
        "public class SearchModeProbeCaller" + "\n" +
        "{" + "\n" +
        "    public void Invoke(ISearchModeProbe probe) { probe.Target(); }" + "\n" +
        "}" + "\n";

    private const string VerifiedRetriesMarker = "Verified retries";

    private sealed record Harness(ContosoOrdersInMemory Solution, WorkspaceTools Tools) : IDisposable
    {
        public void Dispose() => Solution.Dispose();
    }

    private static Task<Harness> CreateHarnessAsync()
    {
        var solution = ContosoOrdersInMemory.Create(
            [(Path.GetFileName(ProbeFile), ProbeSource)],
            []);

        return Task.FromResult(new Harness(solution, TestTools.WorkspaceTools(solution.Manager)));
    }

    // One retry call as the probe printed it, parsed back into Search arguments.
    private sealed record ParsedRetry(SearchMode Mode, string Query, string? FileGlob);

    // Reads each "Search(...) -> file:line" entry after the marker. The call text is what a caller would copy, so the
    // parse takes mode, query and fileGlob the way a caller would.
    private static List<ParsedRetry> ParseRetries(string message)
    {
        var start = message.IndexOf(VerifiedRetriesMarker, StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), "the message must list verified retries");
        var retries = new List<ParsedRetry>();
        foreach (Match call in Regex.Matches(message[start..], @"Search\((?<args>.*?)\) -> "))
        {
            var args = call.Groups["args"].Value;
            var mode = Regex.Match(args, @"mode: (?<mode>[^,)]+)").Groups["mode"].Value.Trim('"');
            var query = Regex.Match(args, @"query: ""(?<query>(?:[^""\\]|\\.)*)""").Groups["query"].Value.Replace("\\\"", "\"").Replace("\\\\", "\\");
            var glob = Regex.Match(args, @"fileGlob: ""(?<glob>(?:[^""\\]|\\.)*)""");
            retries.Add(new ParsedRetry(
                Enum.Parse<SearchMode>(mode == "enum member" ? "enumMember" : mode),
                query,
                glob.Success ? glob.Groups["glob"].Value : null));
        }

        return retries;
    }

    private static int ResultCount(object? data) => data switch
    {
        TextSearchResult text => text.Matches.Count,
        SymbolSearchResult symbols => symbols.Matches.Count,
        SymbolListResult list => list.Symbols.Count,
        _ => throw new AssertionException("Unexpected Search payload type " + data?.GetType().Name),
    };

    [Test]
    [Category("MessageTextSubject")] // the retry call text is the only carrier of the echoed query
    public async Task Search_ClassMode_WithMisplacedContextLines_ErrorEchoesTheCallersQuery()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.SearchSolutionTool(
            reason: "search echo of the caller's call regression",
            SearchMode.@class,
            query: "SearchModeProbeImpl",
            contextLines: 3));

        Assert.That(result.IsError, Is.True);
        ErrorAssert.Is(result.ErrorData, FailureCode.InvalidArgument);
        Assert.That(result.ErrorData!.Message, Does.Match(@"Search\([^)]*""SearchModeProbeImpl"""),
            "the example call must carry the caller's own query");
        Assert.That(result.ErrorData.Message, Does.Not.Contain("MyType"),
            "the canned example must not be used when the caller supplied a query");
    }

    [Test]
    [Category("MessageTextSubject")] // retries are only carried as call text in the message (no typed field yet; TODO in WorkspaceReadNavigationTools.DispatchSearch)
    public async Task Search_ClassMode_WithMisplacedContextLines_EveryListedRetryReturnsAMatch()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.SearchSolutionTool(
            reason: "search verified retries property regression",
            SearchMode.@class,
            query: "SearchModeProbeImpl",
            contextLines: 3));

        ErrorAssert.Is(result.ErrorData, FailureCode.InvalidArgument);
        var message = result.ErrorData!.Message;
        Assert.That(message, Does.Contain(VerifiedRetriesMarker));

        var retries = ParseRetries(message);
        Assert.That(retries, Is.Not.Empty, "at least one retry call must be listed");
        Assert.That(retries.Select(r => r.Mode), Does.Contain(SearchMode.symbol).Or.Contain(SearchMode.text),
            "the symbol or text retry is the one that finds the class");

        foreach (var retry in retries)
        {
            var rerun = await TestCall.Run(() => h.Tools.SearchSolutionTool(
                reason: "search re-run of a listed verified retry",
                retry.Mode,
                query: retry.Query,
                fileGlob: retry.FileGlob));

            Assert.That(rerun.IsError, Is.Not.True, $"{retry.Mode} '{retry.Query}': {rerun.ErrorData?.Message}");
            Assert.That(ResultCount(rerun.SuccessData), Is.GreaterThanOrEqualTo(1),
                $"the listed retry {retry.Mode} '{retry.Query}' must return a match");
        }
    }

    [Test]
    [Category("MessageTextSubject")] // the interface retry is only carried as note text
    public async Task Search_ClassMode_ZeroMatchForAnInterface_NotesAnInterfaceRetry()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.SearchSolutionTool(
            reason: "search zero-match probe note regression",
            SearchMode.@class,
            query: "ISearchModeProbe"));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        var list = (SymbolListResult)result.SuccessData!;
        Assert.That(list.Symbols, Is.Empty, "the name is an interface, so mode class matches nothing");
        Assert.That(list.OtherData ?? [], Has.Some.Matches<OtherDataItem>(
            i => i.Source == OtherDataItem.Sources.Search && i.Message.Contains("mode: interface")));
    }

    [Test]
    [Category("MessageTextSubject")] // asserts the absence of the retry list in the refusal text
    public async Task Search_ReferencesMode_WithMisplacedContextLines_IsNotProbed()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.SearchSolutionTool(
            reason: "search usage modes are not probed regression",
            SearchMode.references,
            query: "NoSuchSymbolAnywhere",
            contextLines: 3));

        Assert.That(result.IsError, Is.True);
        ErrorAssert.Is(result.ErrorData, FailureCode.InvalidArgument);
        Assert.That(result.ErrorData!.Message, Does.Not.Contain(VerifiedRetriesMarker));
    }

    [Test]
    public async Task ProbeAsync_WithZeroBudget_ReturnsNoRetries()
    {
        using var h = await CreateHarnessAsync();
        var manager = h.Solution.Manager;
        var readNav = TestTools.WorkspaceReadNavigationService(manager);
        var symbolNavigation = new SymbolNavigationService(
            TestTools.Create<SymbolNavigationEngine>(manager),
            TestTools.Create<ImpactAnalyzer>(manager),
            manager,
            NullLogger<SymbolNavigationService>.Instance);
        var request = new SearchProbeRequest(SearchMode.@class, "SearchModeProbeImpl", "**/*.cs", null, null, null, ["fileGlob (mode text only)"]);

        var withBudget = await new SearchRetryProbe(readNav, symbolNavigation, manager, TimeSpan.FromSeconds(30)).ProbeAsync(request, CancellationToken.None);
        Assert.That(withBudget, Is.Not.Empty, "positive control: the same request finds a retry when the budget allows");

        var zeroBudget = await new SearchRetryProbe(readNav, symbolNavigation, manager, TimeSpan.Zero).ProbeAsync(request, CancellationToken.None);
        Assert.That(zeroBudget, Is.Empty);
    }

    [Test]
    public async Task ProbeAsync_WhileWarmupRuns_WaitsForItToFinishBeforeProbing()
    {
        using var h = await CreateHarnessAsync();
        var manager = h.Solution.Manager;
        var readNav = TestTools.WorkspaceReadNavigationService(manager);
        var symbolNavigation = new SymbolNavigationService(
            TestTools.Create<SymbolNavigationEngine>(manager),
            TestTools.Create<ImpactAnalyzer>(manager),
            manager,
            NullLogger<SymbolNavigationService>.Instance);
        var request = new SearchProbeRequest(SearchMode.@class, "SearchModeProbeImpl", null, null, null, null, ["contextLines (mode text only)"]);
        var warmup = new RunningWarmup();
        var probe = new SearchRetryProbe(readNav, symbolNavigation, manager, TimeSpan.FromSeconds(30), warmup, TimeSpan.FromSeconds(10));

        var pending = probe.ProbeAsync(request, CancellationToken.None);
        await Task.Delay(400);
        Assert.That(pending.IsCompleted, Is.False, "the probe must still be waiting while the warmup pass runs");

        warmup.Finish();
        var retries = await pending;
        Assert.That(retries, Is.Not.Empty, "once the warmup finished the probe runs and verifies a retry");
    }

    [Test]
    public async Task ProbeAsync_WhenWarmupNeverFinishes_StopsWaitingAtTheCap()
    {
        using var h = await CreateHarnessAsync();
        var manager = h.Solution.Manager;
        var readNav = TestTools.WorkspaceReadNavigationService(manager);
        var symbolNavigation = new SymbolNavigationService(
            TestTools.Create<SymbolNavigationEngine>(manager),
            TestTools.Create<ImpactAnalyzer>(manager),
            manager,
            NullLogger<SymbolNavigationService>.Instance);
        var request = new SearchProbeRequest(SearchMode.@class, "SearchModeProbeImpl", null, null, null, null, ["contextLines (mode text only)"]);
        var probe = new SearchRetryProbe(readNav, symbolNavigation, manager, TimeSpan.FromSeconds(30), new RunningWarmup(), TimeSpan.FromMilliseconds(300));

        var retries = await probe.ProbeAsync(request, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.That(retries, Is.Not.Empty, "the cap passing is not an error: the probe runs cold and still verifies a retry");
    }

    // Only Status is read by the probe; the lifecycle methods are never called.
    private sealed class RunningWarmup : RoslynSentinel.Common.WorkspaceManagement.IWorkspaceWarmup
    {
        private volatile RoslynSentinel.Common.WorkspaceManagement.CompilationWarmupState _state = RoslynSentinel.Common.WorkspaceManagement.CompilationWarmupState.RunningModels;

        public void Finish() => _state = RoslynSentinel.Common.WorkspaceManagement.CompilationWarmupState.Completed;

        public RoslynSentinel.Common.WorkspaceManagement.CompilationWarmupSnapshot Status =>
            new(_state, null, RoslynSentinel.Common.WorkspaceManagement.CompilationWarmupDepth.Models, null, 0, null);

        public void OnSolutionLoaded(Microsoft.CodeAnalysis.Solution solution, int workspaceVersion) { }

        public void OnSolutionReloaded(Microsoft.CodeAnalysis.Solution solution, int workspaceVersion) { }

        public void OnWorkspaceSwapped() { }

        public void OnManagerDisposed() { }
    }

    [Test]
    [Category("MessageTextSubject")] // retries are only carried as call text in the message
    public async Task Search_ClassMode_WithMisplacedContextLines_ListsTheSameCallWithoutThemAsAVerifiedRetry()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.SearchSolutionTool(
            reason: "search primary retry minus misplaced parameter regression",
            SearchMode.@class,
            query: "SearchModeProbeImpl",
            contextLines: 3));

        ErrorAssert.Is(result.ErrorData, FailureCode.InvalidArgument);
        var message = result.ErrorData!.Message;
        var start = message.IndexOf(VerifiedRetriesMarker, StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), "the message must list verified retries");
        Assert.That(message[start..], Does.Match(@"Search\([^)]*mode: class[^)]*\) -> \S+:\d+"),
            "the same call without contextLines must be listed with its file:line");
    }
}

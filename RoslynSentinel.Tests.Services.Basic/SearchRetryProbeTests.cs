using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.Data;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Services.Basic;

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

    private sealed record Harness(ContosoOrdersInMemory Solution, WorkspaceServiceSet Tools) : IDisposable
    {
        public void Dispose() => Solution.Dispose();
    }

    private static Task<Harness> CreateHarnessAsync()
    {
        var solution = ContosoOrdersInMemory.Create(
            [(Path.GetFileName(ProbeFile), ProbeSource)],
            []);

        return Task.FromResult(new Harness(solution, RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(solution.Manager)));
    }


    private static int ResultCount(object? data) => data switch
    {
        TextSearchResult text => text.Matches.Count,
        SymbolSearchResult symbols => symbols.Matches.Count,
        SymbolListResult list => list.Symbols.Count,
        _ => throw new AssertionException("Unexpected Search payload type " + data?.GetType().Name),
    };

    [Test]
    public async Task Search_ClassMode_WithMisplacedContextLines_ErrorEchoesTheCallersQuery()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search echo of the caller's call regression",
            mode: SearchMode.@class,
            query: "SearchModeProbeImpl",
            contextLines: 3, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, ct: default));

        Assert.That(result.IsError, Is.True);
        ErrorAssert.Is(result.ErrorData, FailureCode.InvalidArgument);
        var retries = result.ErrorData!.Facts.OfType<RetryInputsHint>().ToList();
        Assert.That(retries, Is.Not.Empty, "the refusal carries the verified retries as facts");
        Assert.That(retries, Has.All.Matches<RetryInputsHint>(
            retry => retry.Set.TryGetValue("query", out var query) && query == "SearchModeProbeImpl"),
            "every verified retry repeats the caller's own query");
    }

    [Test]
    public async Task Search_ClassMode_WithMisplacedContextLines_EveryListedRetryReturnsAMatch()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search verified retries property regression",
            mode: SearchMode.@class,
            query: "SearchModeProbeImpl",
            contextLines: 3, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, ct: default));

        ErrorAssert.Is(result.ErrorData, FailureCode.InvalidArgument);
        var retries = result.ErrorData!.Facts.OfType<RetryInputsHint>().ToList();
        Assert.That(retries, Is.Not.Empty, "at least one retry must be carried as a fact");
        Assert.That(retries, Has.All.Matches<RetryInputsHint>(retry => retry.FirstHit is not null),
            "a verified retry names the first hit it returned");
        Assert.That(retries.Select(retry => retry.Set["mode"]), Does.Contain("symbol").Or.Contain("text"),
            "the symbol or text retry is the one that finds the class");

        foreach (var retry in retries)
        {
            var mode = Enum.Parse<SearchMode>(retry.Set["mode"], ignoreCase: true);
            var query = retry.Set["query"];
            var fileGlob = retry.Set.TryGetValue("fileGlob", out var glob) ? glob : null;
            var rerun = await TestCall.Run(() => h.Tools.Search.Search(
                reason: "search re-run of a listed verified retry",
                mode: mode,
                query: query,
                fileGlob: fileGlob, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

            Assert.That(rerun.IsError, Is.Not.True, $"{mode} '{query}': {rerun.ErrorData?.Message}");
            Assert.That(ResultCount(rerun.SuccessData), Is.GreaterThanOrEqualTo(1),
                $"the carried retry {mode} '{query}' must return a match");
        }
    }

    [Test]
    public async Task Search_ClassMode_ZeroMatchForAnInterface_NotesAnInterfaceRetry()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search zero-match probe note regression",
            mode: SearchMode.@class,
            query: "ISearchModeProbe", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        var list = (SymbolListResult)result.SuccessData!;
        Assert.That(list.Symbols, Is.Empty, "the name is an interface, so mode class matches nothing");
        var interfaceRetry = list.Facts.OfType<RetryInputsHint>()
            .Single(retry => retry.Set.TryGetValue("mode", out var mode) && mode == "interface");
        Assert.That(interfaceRetry.FirstHit, Is.Not.Null, "the interface retry was run and returned a match");
    }

    [Test]
    public async Task Search_ReferencesMode_WithMisplacedContextLines_IsNotProbed()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search usage modes are not probed regression",
            mode: SearchMode.references,
            query: "NoSuchSymbolAnywhere",
            contextLines: 3, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, ct: default));

        Assert.That(result.IsError, Is.True);
        ErrorAssert.Is(result.ErrorData, FailureCode.InvalidArgument);
        var hints = result.ErrorData!.Facts.OfType<RetryInputsHint>().ToList();
        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints, Has.All.Matches<RetryInputsHint>(h => h.FirstHit is null));
        Assert.That(hints[0].Set, Is.Empty);
        Assert.That(hints[0].Remove, Does.Contain("contextLines"));
    }

    // TODO: flaky on parallel runs - failed once with "Assert.That(zeroBudget, Is.Empty)" and passed alone on rerun.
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

        // TODO: flaky on parallel runs - the zero-budget probe has returned a retry there; it passes alone.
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
    public async Task Search_ClassMode_WithMisplacedContextLines_ListsTheSameCallWithoutThemAsAVerifiedRetry()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search primary retry minus misplaced parameter regression",
            mode: SearchMode.@class,
            query: "SearchModeProbeImpl",
            contextLines: 3, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, ct: default));

        ErrorAssert.Is(result.ErrorData, FailureCode.InvalidArgument);
        var sameCall = result.ErrorData!.Facts.OfType<RetryInputsHint>()
            .Single(retry => retry.Set.TryGetValue("mode", out var mode) && mode == "class");
        Assert.That(sameCall.Remove, Does.Contain("contextLines"),
            "the same call without the misplaced input is the retry");
        Assert.That(sameCall.FirstHit, Is.Not.Null, "the same call was run and returned a first hit");
    }
}

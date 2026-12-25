using System.Text.RegularExpressions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Core.Data;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Core.Navigation;

// One verified Search call (the request the probe ran) plus its first hit, carried from the probe to the Search service.
public sealed record VerifiedRetry(SearchProbeRequest Request, string FirstHit);

// Probe input: the Search call that failed and the parameters the caller put in the wrong place.
public sealed record SearchProbeRequest(SearchMode Mode, string? Query, string? FileGlob, string? ProjectName, string? ContainerName, string? FilePath, IReadOnlyList<string> MisplacedParameters);

public sealed class SearchRetryProbe
{
    private const int MaxCandidates = 4;
    private const string ProbeReason = "Search failure probe retry";
    // 2000 ms: a miss in a kind candidate still scans the whole solution (failure path only).
    private static readonly TimeSpan DefaultBudget = TimeSpan.FromMilliseconds(2000);
    // Upper bound on waiting for the compilation warmup pass (measured 33 s on this 42-project solution): a cold workspace
    // makes every candidate miss the budget, but the caller must not wait on a refusal indefinitely.
    private static readonly TimeSpan DefaultWarmupWait = TimeSpan.FromSeconds(15);

    // Sibling declaration kinds: a type-kind request tries the other type kinds, a member-kind request the other member kinds.
    private static readonly SearchMode[] TypeKinds = [SearchMode.@class, SearchMode.@interface, SearchMode.@struct, SearchMode.record, SearchMode.@enum];
    private static readonly SearchMode[] MemberKinds = [SearchMode.method, SearchMode.property, SearchMode.field, SearchMode.constructor];
    private static readonly SearchMode[] SymbolSiblingKinds = [SearchMode.@class, SearchMode.@interface, SearchMode.method];

    private readonly WorkspaceReadNavigationService _navigation;
    private readonly SymbolNavigationService _symbolNavigation;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly TimeSpan _budget;
    private readonly IWorkspaceWarmup? _warmup;
    private readonly TimeSpan _warmupWait;

    // warmup is null when built outside the container (WorkspaceTools): the probe then never waits.
    public SearchRetryProbe(WorkspaceReadNavigationService navigation, SymbolNavigationService symbolNavigation, IWorkspaceManager workspaceManager, IWorkspaceWarmup? warmup = null)
        : this(navigation, symbolNavigation, workspaceManager, DefaultBudget, warmup)
    {
    }

    // The budget and warmupWait parameters exist so tests can pass TimeSpan.Zero or a short wait.
    internal SearchRetryProbe(WorkspaceReadNavigationService navigation, SymbolNavigationService symbolNavigation, IWorkspaceManager workspaceManager, TimeSpan budget, IWorkspaceWarmup? warmup = null, TimeSpan? warmupWait = null)
    {
        _navigation = navigation;
        _symbolNavigation = symbolNavigation;
        _workspaceManager = workspaceManager;
        _budget = budget;
        _warmup = warmup;
        _warmupWait = warmupWait ?? DefaultWarmupWait;
    }

    public async Task<IReadOnlyList<VerifiedRetry>> ProbeAsync(SearchProbeRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var candidates = BuildCandidates(request);
        if (candidates.Count == 0)
        {
            return [];
        }

        // The budget starts only after the warmup wait, so a cold workspace does not eat it.
        await WaitForWarmupAsync(ct);

        // A zero budget returns here: CancelAfter(Zero) cancels on a timer callback, so the check below can race it.
        if (_budget <= TimeSpan.Zero)
        {
            return [];
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(_budget);
        if (linked.IsCancellationRequested)
        {
            return [];
        }

        var token = linked.Token;
        var tasks = candidates.Select(candidate => Task.Run(() => RunAsync(candidate, token), CancellationToken.None)).ToList();
        try
        {
            // RunAsync never faults; WaitAsync returns at the budget even when a service ignores the token, and the stragglers are dropped below.
            await Task.WhenAll(tasks).WaitAsync(token);
        }
        catch (OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
        }

        var verified = new List<VerifiedRetry>();
        for (var i = 0; i < tasks.Count; i++)
        {
            if (tasks[i].IsCompletedSuccessfully && tasks[i].Result is { } firstHit)
            {
                verified.Add(new VerifiedRetry(candidates[i], firstHit));
            }
        }

        return verified;
    }

    // Polls the warmup status (IWorkspaceWarmup has no awaitable) until the pass is no longer running or the wait cap passes.
    private async Task WaitForWarmupAsync(CancellationToken ct)
    {
        if (_warmup is null)
        {
            return;
        }

        using var cap = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cap.CancelAfter(_warmupWait);
        try
        {
            while (_warmup.Status.State is CompilationWarmupState.RunningCompilations or CompilationWarmupState.RunningModels)
            {
                await Task.Delay(100, cap.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // The cap passing is not an error (the probe runs cold); the caller's own cancellation is.
            ct.ThrowIfCancellationRequested();
        }
    }

    private static List<SearchProbeRequest> BuildCandidates(SearchProbeRequest request)
    {
        var candidates = new List<SearchProbeRequest>();
        if (request.Mode is SearchMode.references or SearchMode.callers or SearchMode.implementations)
        {
            return candidates;
        }

        // Key ignores the misplaced parameters, so seeding it for a misplaced-parameter request would drop candidate (A)
        // (the same call minus those parameters) as a duplicate; only the zero-match request is known to return nothing.
        var seen = new HashSet<(SearchMode, string?, string?, string?, string?, string?)>();
        if (request.MisplacedParameters.Count == 0)
        {
            seen.Add(Key(request));
        }
        void Add(SearchProbeRequest candidate)
        {
            candidate = Normalize(candidate);
            if (candidates.Count < MaxCandidates && seen.Add(Key(candidate)))
            {
                candidates.Add(candidate);
            }
        }

        var noMisplaced = Array.Empty<string>();
        var hasQuery = !string.IsNullOrEmpty(request.Query);

        // (A) same mode, minus every misplaced parameter ("fileGlob (mode text only)" -> "fileGlob").
        var dropped = new HashSet<string>(
            request.MisplacedParameters.Select(entry => entry.Split(' ', 2)[0]),
            StringComparer.OrdinalIgnoreCase);
        Add(request with
        {
            FileGlob = dropped.Contains("fileGlob") ? null : request.FileGlob,
            ProjectName = dropped.Contains("projectName") ? null : request.ProjectName,
            ContainerName = dropped.Contains("containerName") ? null : request.ContainerName,
            FilePath = dropped.Contains("filePath") ? null : request.FilePath,
            MisplacedParameters = noMisplaced,
        });

        // (B) the same query as a literal text search (the glob kept when supplied).
        if (request.Mode != SearchMode.text && hasQuery)
        {
            Add(new SearchProbeRequest(SearchMode.text, Regex.Escape(request.Query!), request.FileGlob, null, null, null, noMisplaced));
        }

        // (C) symbol mode and sibling declaration kinds.
        if (request.Mode != SearchMode.symbol && hasQuery)
        {
            Add(new SearchProbeRequest(SearchMode.symbol, request.Query, request.FileGlob, request.ProjectName, request.ContainerName, request.FilePath, noMisplaced));
        }

        var siblings = request.Mode == SearchMode.symbol ? SymbolSiblingKinds
            : TypeKinds.Contains(request.Mode) ? TypeKinds
            : MemberKinds.Contains(request.Mode) ? MemberKinds
            : [];
        foreach (var kind in siblings)
        {
            if (kind != request.Mode)
            {
                Add(new SearchProbeRequest(kind, request.Query, request.FileGlob, request.ProjectName, request.ContainerName, request.FilePath, noMisplaced));
            }
        }

        return candidates;
    }

    private static (SearchMode, string?, string?, string?, string?, string?) Key(SearchProbeRequest r) =>
        (r.Mode, r.Query, r.FileGlob, r.ProjectName, r.ContainerName, r.FilePath);

    // Keeps only the parameters the target mode accepts, so the rendered call has no misplaced parameter.
    private static SearchProbeRequest Normalize(SearchProbeRequest candidate) => candidate.Mode switch
    {
        SearchMode.text => candidate with { ProjectName = null, ContainerName = null, FilePath = null },
        SearchMode.symbol => candidate,
        SearchMode.attribute => candidate,
        _ => candidate with { FilePath = null },
    };

    // Every Search input a caller can write, except reason. A verified retry removes each one its probe did not use,
    // so the caller's repeated call equals the call the probe ran.
    private static readonly string[] SearchInputs =
    [
        "mode", "query", "fileGlob", "maxResults", "symbolKind", "containerName", "containingNamespace", "projectName",
        "exactMatch", "filePath", "contextSnippet", "lineBefore", "lineAfter", "includeTests", "hasAttribute", "contextLines",
    ];

    /// <summary>The fact for one verified retry: the caller's own Search call with the probe's inputs set and every other input removed; names the first hit.</summary>
    public static RetryInputsHint ToHint(VerifiedRetry retry)
    {
        var request = retry.Request;
        var set = new Dictionary<string, string> { ["mode"] = ModeWireName(request.Mode) };
        void SetIfPresent(string name, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                set[name] = value;
            }
        }

        SetIfPresent("query", request.Query);
        SetIfPresent("fileGlob", request.FileGlob);
        SetIfPresent("projectName", request.ProjectName);
        SetIfPresent("containerName", request.ContainerName);
        SetIfPresent("filePath", request.FilePath);
        return new RetryInputsHint(set, SearchInputs.Where(name => !set.ContainsKey(name)).ToList(), retry.FirstHit);
    }

    // SearchMode.enumMember is "enum member" on the wire; every other member name is its wire name.
    public static string ModeWireName(SearchMode mode) => mode == SearchMode.enumMember ? "enum member" : mode.ToString();

    private static ListAllKind ToListAllKind(SearchMode mode) => mode switch
    {
        SearchMode.all => ListAllKind.all,
        SearchMode.@namespace => ListAllKind.@namespace,
        SearchMode.@class => ListAllKind.@class,
        SearchMode.@interface => ListAllKind.@interface,
        SearchMode.method => ListAllKind.method,
        SearchMode.property => ListAllKind.property,
        SearchMode.@struct => ListAllKind.@struct,
        SearchMode.record => ListAllKind.record,
        SearchMode.@enum => ListAllKind.@enum,
        SearchMode.enumMember => ListAllKind.enumMember,
        SearchMode.constructor => ListAllKind.constructor,
        SearchMode.field => ListAllKind.field,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Not a declaration-kind mode."),
    };

    // Runs one candidate with a cap of 1 result; returns "<solution-relative path>:<line>" for a match, else null. Any failure (including a bad glob) drops the candidate.
    private async Task<string?> RunAsync(SearchProbeRequest candidate, CancellationToken token)
    {
        try
        {
            ToolCallReason reason = ProbeReason;
            switch (candidate.Mode)
            {
                case SearchMode.text:
                    if (string.IsNullOrEmpty(candidate.Query))
                    {
                        return null;
                    }

                    var text = await _navigation.SearchSolutionText(reason, candidate.Query, candidate.FileGlob, maxResults: 1, includeTests: false, contextLines: 0, recordSideEffects: false, cancellationToken: token);
                    return text is TextSearchResult { Matches: [var textHit, ..] } ? Format(textHit.FilePath.Absolute, textHit.Line) : null;
                case SearchMode.symbol:
                    if (string.IsNullOrEmpty(candidate.Query))
                    {
                        return null;
                    }

                    var located = await _symbolNavigation.LocateSymbol(reason, candidate.Query, SymbolKindFilter.any, candidate.ContainerName, null, candidate.ProjectName, candidate.FilePath, exactMatch: true, includeTests: false, fileGlob: candidate.FileGlob, cancellationToken: token);
                    return located is SymbolSearchResult { Matches: [{ FilePath: { } symbolPath } symbolHit, ..] } ? Format(symbolPath, symbolHit.Line) : null;
                case SearchMode.references:
                case SearchMode.callers:
                case SearchMode.implementations:
                case SearchMode.attribute:
                    return null;
                default:
                    var listed = await _navigation.ListAll(reason, ToListAllKind(candidate.Mode), candidate.ProjectName, candidate.Query, exactMatch: true, maxItems: 1, includeTests: false, containingType: candidate.ContainerName, fileGlob: candidate.FileGlob, stopAtMaxItems: true, cancellationToken: token);
                    return listed is SymbolListResult { Symbols: [var entry, ..] } ? Format(entry.FilePath.Absolute, entry.StartLine) : null;
            }
        }
        catch (Exception)
        {
            // One candidate failing (a bad glob, a cancelled or timed-out run) drops only that candidate.
            return null;
        }
    }

    private string Format(string absolutePath, int? line)
    {
        var relative = new FilePathWrapper(absolutePath, _workspaceManager.GetSolutionRoot()).Relative;
        var path = string.IsNullOrEmpty(relative) ? absolutePath : relative;
        return $"{path.Replace('\\', '/')}:{line ?? 1}";
    }
}

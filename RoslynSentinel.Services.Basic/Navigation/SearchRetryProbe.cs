using System.Text.RegularExpressions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Data;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.Navigation;

// One verified Search call (the retry the probe ran) plus its first hit, carried from the probe to the Search tool.
public sealed record VerifiedRetry(string Call, string FirstHit);

// Probe input: the Search call that failed and the parameters the caller put in the wrong place.
public sealed record SearchProbeRequest(SearchMode Mode, string? Query, string? FileGlob, string? ProjectName, string? ContainerName, string? FilePath, IReadOnlyList<string> MisplacedParameters);

public sealed class SearchRetryProbe
{
    private const int MaxCandidates = 4;
    private const string ProbeReason = "Search failure probe retry";
    // 2000 ms: a miss in a kind candidate still scans the whole solution (failure path only).
    private static readonly TimeSpan DefaultBudget = TimeSpan.FromMilliseconds(2000);

    // Sibling declaration kinds: a type-kind request tries the other type kinds, a member-kind request the other member kinds.
    private static readonly SearchMode[] TypeKinds = [SearchMode.@class, SearchMode.@interface, SearchMode.@struct, SearchMode.record, SearchMode.@enum];
    private static readonly SearchMode[] MemberKinds = [SearchMode.method, SearchMode.property, SearchMode.field, SearchMode.constructor];
    private static readonly SearchMode[] SymbolSiblingKinds = [SearchMode.@class, SearchMode.@interface, SearchMode.method];

    private readonly WorkspaceReadNavigationService _navigation;
    private readonly SymbolNavigationService _symbolNavigation;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly TimeSpan _budget;

    public SearchRetryProbe(WorkspaceReadNavigationService navigation, SymbolNavigationService symbolNavigation, IWorkspaceManager workspaceManager)
        : this(navigation, symbolNavigation, workspaceManager, DefaultBudget)
    {
    }

    // The budget overload exists so tests can pass TimeSpan.Zero.
    internal SearchRetryProbe(WorkspaceReadNavigationService navigation, SymbolNavigationService symbolNavigation, IWorkspaceManager workspaceManager, TimeSpan budget)
    {
        _navigation = navigation;
        _symbolNavigation = symbolNavigation;
        _workspaceManager = workspaceManager;
        _budget = budget;
    }

    public async Task<IReadOnlyList<VerifiedRetry>> ProbeAsync(SearchProbeRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var candidates = BuildCandidates(request);
        if (candidates.Count == 0)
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
                verified.Add(new VerifiedRetry(Render(candidates[i]), firstHit));
            }
        }

        return verified;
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

    private static string Render(SearchProbeRequest candidate)
    {
        var pairs = new List<(string Name, string Value)> { ("mode", ModeWireName(candidate.Mode)) };
        if (!string.IsNullOrEmpty(candidate.Query))
        {
            pairs.Add(("query", candidate.Query));
        }

        if (!string.IsNullOrEmpty(candidate.FileGlob))
        {
            pairs.Add(("fileGlob", candidate.FileGlob));
        }

        if (!string.IsNullOrEmpty(candidate.ProjectName))
        {
            pairs.Add(("projectName", candidate.ProjectName));
        }

        if (!string.IsNullOrEmpty(candidate.ContainerName))
        {
            pairs.Add(("containerName", candidate.ContainerName));
        }

        if (!string.IsNullOrEmpty(candidate.FilePath))
        {
            pairs.Add(("filePath", candidate.FilePath));
        }

        return ToolCallHint.Call("Search", pairs.ToArray());
    }

    // SearchMode.enumMember is "enum member" on the wire; every other member name is its wire name.
    private static string ModeWireName(SearchMode mode) => mode == SearchMode.enumMember ? "enum member" : mode.ToString();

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

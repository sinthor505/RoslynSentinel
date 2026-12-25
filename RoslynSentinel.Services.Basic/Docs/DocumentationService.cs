using System.Text;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.Docs;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Services.Core.Docs;
using RoslynSentinel.Services.Core.Vocabulary;

namespace RoslynSentinel.Services.Basic.Docs;

public class DocumentationService
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly SentinelHostOptions _hostOptions;
    private readonly ILogger _logger;

    private const int MaxDocBytes = 512 * 1024;   // 512 KB

    public DocumentationService(
        IWorkspaceManager workspaceManager,
        SentinelHostOptions hostOptions,
        ILogger logger)
    {
        _workspaceManager = workspaceManager;
        _hostOptions = hostOptions;
        _logger = logger;
    }

    private bool IsTestingMode => _hostOptions.OperatingMode == OperatingMode.Testing;

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Resolves the docs root and returns it, or populates <paramref name="error"/> and returns null.
    /// Under <see cref="OperatingMode.Testing"/> this is <c>docs/current/evals/</c>, not <c>docs/</c>.
    /// </summary>
    private string? TryGetDocsRoot(out string error)
    {
        var solutionRoot = _workspaceManager.GetSolutionRoot();
        if (solutionRoot is null)
        {
            error = "Document paths are relative to the loaded solution's docs/ folder. " + SolutionNotLoadedMessage.Build(_workspaceManager.LoadState);
            return null;
        }

        error = "";

        // Testing mode resolves only inside docs/current/evals/ -- never the docType subdirectories or
        // the docs/-wide fallback -- so an eval fixture can carry the same filename as the production
        // doc it mirrors without either resolving to the other -> the collision that made run
        // 20260910-013550-398 execute a different plan than the one it asked for.
        return IsTestingMode
            ? Path.Combine(solutionRoot, "docs", "current", "evals")
            : Path.Combine(solutionRoot, "docs");
    }

    /// <summary>
    /// Resolves the root that per-docType subdirectories (plans/handoffs/completed/documentation)
    /// live under. Some repos archive active docs under docs/current/ (with a matching docs/obsolete/
    /// for retired ones) instead of directly under docs/ -> if docs/current/ exists, root subdirs
    /// there so ProjectDocTool(read/write) can reach what ProjectDocTool(list) already reports.
    /// </summary>
    private static string GetDocTypeSubdirRoot(string docsRoot)
    {
        var currentDir = Path.Combine(docsRoot, "current");
        return Directory.Exists(currentDir) ? currentDir : docsRoot;
    }

    /// <summary>
    /// True when <paramref name="filename"/> names a directory as well as a file -> i.e. the caller
    /// stated <em>where</em> the file is, not just what it's called. Basename fallback must not
    /// override such a request: it discards the directory (see <see cref="FindByBasename"/>), so a
    /// same-named file elsewhere in the tree would be substituted silently. Run
    /// 20260910-013550-398 executed an entirely different plan for 60 turns this way.
    /// </summary>
    private static bool IsPathQualified(string filename) =>
        filename.Contains('/') || filename.Contains('\\');

    /// <param name="subdir">The docType's own subdirectory, e.g. docs/current/plans/.</param>
    /// <param name="docTypeSubdirRoot">The directory those subdirs sit in -> docs/current/ when it
    /// exists, else docs/. Distinct from <paramref name="docsRoot"/>, and the base that action:list
    /// paths for a docs/current/ layout are most naturally written against.</param>
    /// <param name="docsRoot">docs/ (or docs/current/evals/ in testing mode).</param>
    /// <param name="ignoreDocType">Testing mode: resolve against <paramref name="docsRoot"/> alone.</param>
    private static DocReadResult ReadFile(string subdir, string filename, DocType docType, string docTypeSubdirRoot, string docsRoot, bool ignoreDocType)
    {
        // Testing mode ignores docType entirely and resolves against the whole testing doc root:
        // fixtures don't need a docType-shaped layout, and a runner that guesses docType wrong
        // still finds its file. Ambiguity within that root still errors via the guards below.
        var primaryScope = ignoreDocType ? docsRoot : subdir;

        var (ok, fullPath, guardError) = DocPathGuard.ResolveSafe(primaryScope, filename);
        if (ok && File.Exists(fullPath))
        {
            return new DocReadResult
            {
                Found = true,
                Filename = filename,
                Content = File.ReadAllText(fullPath)
            };
        }

        // Exact path relative to the wider roots, before any basename search: a caller who supplied
        // a directory may simply have named one outside the docType subdirs (e.g. tests/… under
        // docs/current/, or under docs/ itself), which is a legitimate exact hit, not a miss.
        // Both bases are tried because a docs/current/ layout makes either spelling reasonable.
        if (!ignoreDocType)
        {
            foreach (var wideRoot in docTypeSubdirRoot == docsRoot
                         ? new[] { docsRoot }
                         : new[] { docTypeSubdirRoot, docsRoot })
            {
                var (wideOk, widePath, _) = DocPathGuard.ResolveSafe(wideRoot, filename);
                if (wideOk && File.Exists(widePath))
                {
                    return new DocReadResult
                    {
                        Found = true,
                        Filename = filename,
                        Content = File.ReadAllText(widePath)
                    };
                }
            }
        }

        // A path-qualified request that missed both exact locations is a hard miss. Falling back to
        // a basename search here would discard the directory the caller explicitly gave and could
        // substitute a same-named file from elsewhere in the tree -> which is exactly how run
        // 20260910-013550-398 spent 60 turns implementing a plan it never asked for.
        if (ok && IsPathQualified(filename))
        {
            return ignoreDocType
                ? Miss(
                    filename,
                    $"'{filename}' was not found under the testing doc root. Names containing a directory separator are treated as explicit relative paths, so no basename fallback was attempted.",
                    DocMissFacts(filename, docType, docsRoot, null, TestingDocsLabel))
                : Miss(
                    filename,
                    $"'{filename}' was not found under docType='{docType}', nor at that path relative to the docs root. Names containing a directory separator are treated as explicit relative paths, so no basename fallback was attempted, and a same-named file in a different directory is not substituted.",
                    DocMissFacts(filename, docType, docsRoot, subdir, ProductionDocsLabel));
        }

        // Fallback 1: match by basename (extension-insensitive) anywhere under the primary scope.
        // Handles a bare name or a wrong/missing extension -> both observed model behaviors when
        // the exact relative path isn't already known.
        var matches = FindByBasename(primaryScope, filename);
        if (matches is [var onlyMatch])
        {
            return new DocReadResult
            {
                Found = true,
                Filename = onlyMatch,
                Content = File.ReadAllText(Path.Combine(primaryScope, onlyMatch)),
                Warning = BuildFallbackWarning(filename, onlyMatch)
            };
        }

        if (matches.Count > 1)
        {
            return AmbiguousName(filename, matches);
        }

        // Fallback 2 (bare names only -> path-qualified requests already returned above): the
        // requested docType's subdirectory doesn't hold it, but action:list walks all of docs/, so
        // search that same full tree before giving up. Covers docs laid out outside the five known
        // docType subdirs. Skipped when ignoreDocType already made the full root the primary scope.
        if (!ignoreDocType)
        {
            var rootMatches = FindByBasename(docsRoot, filename);
            if (rootMatches is [var onlyRootMatch])
            {
                return new DocReadResult
                {
                    Found = true,
                    Filename = onlyRootMatch,
                    Content = File.ReadAllText(Path.Combine(docsRoot, onlyRootMatch)),
                    Warning = BuildFallbackWarning(filename, onlyRootMatch)
                };
            }

            if (rootMatches.Count > 1)
            {
                return AmbiguousName(filename, rootMatches);
            }
        }

        if (!ok)
        {
            return new DocReadResult { Found = false, Filename = filename, ErrorCode = FailureCode.InvalidArgument, Error = guardError };
        }

        string stem = Path.GetFileNameWithoutExtension(Path.GetFileName(filename));
        return ignoreDocType
            ? Miss(
                filename,
                $"No file matching '{stem}' (with or without extension) was found anywhere under the testing doc root.",
                DocMissFacts(filename, docType, docsRoot, null, TestingDocsLabel))
            : Miss(
                filename,
                $"No file matching '{stem}' (with or without extension) was found under docType='{docType}', or anywhere else under docs/.",
                DocMissFacts(filename, docType, docsRoot, subdir, ProductionDocsLabel));
    }

    private static DocReadResult Miss(string filename, string cause, (string Text, IReadOnlyList<IEngineHint> Facts) miss) =>
        new() { Found = false, Filename = filename, ErrorCode = FailureCode.NotFound, Error = miss.Text.Length == 0 ? cause : cause + " " + miss.Text, Facts = miss.Facts };

    private const int MaxAmbiguousRetries = 5;

    // Each match is a relative path that resolves exactly, so the same call with it as the name reads that file.
    private static DocReadResult AmbiguousName(string filename, IReadOnlyList<string> matches) =>
        new()
        {
            Found = false,
            Filename = filename,
            ErrorCode = FailureCode.Ambiguous,
            Error = $"'{filename}' is ambiguous. Did you mean: {string.Join(", ", matches)}",
            Facts = matches.Take(MaxAmbiguousRetries)
                .Select(match => (IEngineHint)new RetryInputsHint(new Dictionary<string, string> { ["name"] = match }, []))
                .ToList(),
        };

    private const string ProductionDocsLabel = "docs/";
    private const string TestingDocsLabel = "docs/current/evals/";

    /// <summary>
    /// The text and facts that close a ProjectDoc read miss: ranked similar doc names (the docType's own files first, so ties
    /// favour them) each with a retry fact, or the no-similar-name sentence with how many files were searched, then the list fact.
    /// <paramref name="retryDocType"/> goes into the retry; any docType resolves a path relative to the docs root.
    /// </summary>
    private static (string Text, IReadOnlyList<IEngineHint> Facts) DocMissFacts(string requested, DocType retryDocType, string docsRoot, string? docTypeSubdir, string docsLabel)
    {
        var docs = Directory.Exists(docsRoot)
            ? Directory.GetFiles(docsRoot, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(docsRoot, f).Replace('\\', '/'))
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToList()
            : [];
        if (docTypeSubdir is not null && Directory.Exists(docTypeSubdir))
        {
            var prefix = Path.GetRelativePath(docsRoot, docTypeSubdir).Replace('\\', '/') + "/";
            docs = docs.Where(d => d.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Concat(docs.Where(d => !d.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        var stem = Path.GetFileNameWithoutExtension(Path.GetFileName(requested));
        var candidates = NameCandidates.Rank(stem, docs, d => Path.GetFileNameWithoutExtension(d));
        var text = candidates.Count == 0
            ? $"No file under {docsLabel} has a name similar to '{stem}' ({docs.Count} file(s) searched)."
            : $"Similar names under {docsLabel}: {string.Join(", ", candidates.Select(c => $"'{c.Item}'"))}.";

        var facts = new List<IEngineHint>();
        foreach (var candidate in candidates)
        {
            facts.Add(new RetryInputsHint(new Dictionary<string, string> { ["docType"] = retryDocType.ToString(), ["name"] = candidate.Item }, []));
        }

        facts.Add(new ProjectDocListHint(retryDocType.ToString()));
        return (text, facts);
    }

    /// <summary>
    /// Returns a warning when a fallback resolved to a path other than the one requested, or null
    /// when the resolved path is what was asked for (a bare name that matched a file at the scope
    /// root, say). Making every substitution visible is the point: the run-398 failure was
    /// undetectable in the transcript precisely because a substituted read looked identical to a hit.
    /// </summary>
    private static string? BuildFallbackWarning(string requested, string resolved)
    {
        var normalizedRequest = requested.Replace('\\', '/');
        return string.Equals(normalizedRequest, resolved, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"Requested '{requested}' but resolved to '{resolved}' by basename fallback. Confirm this is the file you meant before acting on its contents.";
    }

    /// <summary>
    /// Finds files under <paramref name="subdir"/> whose filename matches <paramref name="name"/>
    /// on basename, ignoring extension and (if present in <paramref name="name"/>) subdirectory.
    /// Returns paths relative to <paramref name="subdir"/> with '/' separators.
    /// </summary>
    private static List<string> FindByBasename(string subdir, string name)
    {
        if (!Directory.Exists(subdir))
        {
            return [];
        }

        string wantStem = Path.GetFileNameWithoutExtension(Path.GetFileName(name));
        if (string.IsNullOrEmpty(wantStem))
        {
            return [];
        }

        return Directory.GetFiles(subdir, "*", SearchOption.AllDirectories)
            .Where(f => string.Equals(Path.GetFileNameWithoutExtension(f), wantStem, StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(subdir, f).Replace('\\', '/'))
            .OrderBy(f => f)
            .ToList();
    }

    private static DocWriteResult WriteFile(string subdir, string filename, string content, bool append = false)
    {
        var (ok, fullPath, guardError) = DocPathGuard.ResolveSafe(subdir, filename);
        if (!ok)
        {
            return new DocWriteResult { IsError = true, Filename = filename, ErrorCode = FailureCode.InvalidArgument, Error = guardError };
        }

        int bytes = Encoding.UTF8.GetByteCount(content);
        if (bytes > MaxDocBytes)
        {
            return new DocWriteResult
            {
                IsError = true,
                Filename = filename,
                ErrorCode = FailureCode.InvalidArgument,
                Error = $"Content exceeds {MaxDocBytes} bytes. Documentation files should be concise."
            };
        }

        Directory.CreateDirectory(subdir);

        // Sync MCP tool signature is kept; the payload is capped by MaxDocBytes, so blocking on the async writer is cheap.
        string? existing = File.Exists(fullPath) ? File.ReadAllText(fullPath) : null;
        string text = append ? (existing ?? string.Empty) + content : content;
        string? refusal = EolFileWriter.WriteAllTextResolvedAsync(fullPath, text, existing).GetAwaiter().GetResult();
        if (refusal is not null)
        {
            return new DocWriteResult { IsError = true, Filename = filename, ErrorCode = FailureCode.EolChangeRefused, Error = refusal };
        }

        return new DocWriteResult
        {
            IsError = false,
            Filename = filename,
            FullPath = fullPath,
            BytesWritten = bytes
        };
    }
    // Legacy bare-object implementation behind the ProjectDoc tool; ProjectDocTool throws for its failed results.
    public object ProjectDocCore(
        ToolCallReason reason,
        DocAction action,
        DocType docType,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: name is required for every action except when
        // docType=state (which uses a fixed filename) or action=list.
        string? name = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: content is required when action=write or action=append,
        // not used otherwise.
        string? content = null,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        try
        {
            var rateLimitError = _workspaceManager.RateLimiter.CheckRateLimit("project_doc", 30);
            if (rateLimitError is not null)
            {
                return action == DocAction.read || action == DocAction.list
                    ? new DocReadResult { Found = false, Filename = name ?? "", ErrorCode = FailureCode.RateLimited, Error = rateLimitError }
                    : new DocWriteResult { IsError = true, Filename = name ?? "", ErrorCode = FailureCode.RateLimited, Error = rateLimitError };
            }

            var docsRoot = TryGetDocsRoot(out var error);
            if (docsRoot is null)
            {
                var notLoaded = SolutionNotLoadedMessage.FactsFor(_workspaceManager.LoadState);
                return action == DocAction.read || action == DocAction.list
                    ? new DocReadResult { Found = false, Filename = name ?? "", ErrorCode = FailureCode.SolutionNotLoaded, Error = error, Facts = notLoaded }
                    : new DocWriteResult { IsError = true, Filename = name ?? "", ErrorCode = FailureCode.SolutionNotLoaded, Error = error, Facts = notLoaded };
            }

            // trailers / validate / close: reconcile docs with Plan:/Closes: commit trailers (DocTrailerEngine).
            if (action is DocAction.trailers or DocAction.validate or DocAction.close)
            {
                if (IsTestingMode)
                {
                    return new DocWriteResult { IsError = true, Filename = name ?? "", ErrorCode = FailureCode.InvalidArgument, Error = $"action={action} is not available in testing mode." };
                }

                var repoRoot = _workspaceManager.GetSolutionRoot()!;
                var timeout = TimeSpan.FromSeconds(20);
                if (action == DocAction.trailers)
                {
                    return DocTrailerEngine.ScanTrailers(repoRoot, timeout);
                }

                if (name is null)
                {
                    return new DocWriteResult { IsError = true, Filename = "", ErrorCode = FailureCode.InvalidArgument, Error = "name is required (doc ID, the file name without extension)." };
                }

                if (action == DocAction.validate)
                {
                    return DocTrailerEngine.ValidateId(repoRoot, name, timeout);
                }

                if (content is null)
                {
                    return new DocWriteResult { IsError = true, Filename = name, ErrorCode = FailureCode.InvalidArgument, Error = "content is required for action=close (the new Status text)." };
                }

                return DocTrailerEngine.CloseDoc(repoRoot, name, content, timeout);
            }

            // ── list ───────────────────────────────────────────────────────────────
            if (action == DocAction.list)
            {
                if (!Directory.Exists(docsRoot))
                {
                    return new DocListResult { Files = [], Count = 0 };
                }

                var files = Directory.GetFiles(docsRoot, "*", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(docsRoot, f).Replace('\\', '/'))
                    .OrderBy(f => f)
                    .ToList();
                return new DocListResult { Files = files, Count = files.Count };
            }

            // ── state (special: fixed path, no filename) ─────────────────────────────
            if (docType == DocType.state)
            {
                if (action == DocAction.read)
                {
                    var fullPath = Path.Combine(docsRoot, "migration-state.yaml");
                    if (!File.Exists(fullPath))
                    {
                        // docType state ignores name, so a similar file elsewhere under docs/ is offered as a documentation read.
                        var stateLabel = IsTestingMode ? TestingDocsLabel : ProductionDocsLabel;
                        return Miss(
                            "migration-state.yaml",
                            $"'migration-state.yaml' (docType state) does not exist at {stateLabel}migration-state.yaml; the path is fixed and name is ignored for docType state.",
                            DocMissFacts("migration-state.yaml", DocType.documentation, docsRoot, null, stateLabel));
                    }

                    return new DocReadResult { Found = true, Filename = "migration-state.yaml", Content = File.ReadAllText(fullPath) };
                }
                if (action == DocAction.write)
                {
                    if (content is null)
                    {
                        return new DocWriteResult { IsError = true, Filename = "migration-state.yaml", ErrorCode = FailureCode.InvalidArgument, Error = "content is required for action=write." };
                    }

                    int bytes = System.Text.Encoding.UTF8.GetByteCount(content);
                    if (bytes > MaxDocBytes)
                    {
                        return new DocWriteResult { IsError = true, Filename = "migration-state.yaml", ErrorCode = FailureCode.InvalidArgument, Error = $"Content exceeds {MaxDocBytes} bytes." };
                    }

                    var stateDir = Path.Combine(docsRoot);
                    var statePath = Path.Combine(stateDir, "migration-state.yaml");
                    Directory.CreateDirectory(stateDir);
                    string? stateExisting = File.Exists(statePath) ? File.ReadAllText(statePath) : null;
                    // Sync MCP tool signature is kept; the payload is capped by MaxDocBytes, so blocking on the async writer is cheap.
                    string? stateRefusal = EolFileWriter.WriteAllTextResolvedAsync(statePath, content, stateExisting, cancellationToken).GetAwaiter().GetResult();
                    if (stateRefusal is not null)
                    {
                        return new DocWriteResult { IsError = true, Filename = "migration-state.yaml", ErrorCode = FailureCode.EolChangeRefused, Error = stateRefusal };
                    }
                    return new DocWriteResult { IsError = false, Filename = "migration-state.yaml", FullPath = statePath, BytesWritten = bytes };
                }
                return new DocWriteResult { IsError = true, Filename = "migration-state.yaml", ErrorCode = FailureCode.InvalidArgument, Error = $"action='{action}' is not valid for docType=state. Valid: read, write." };
            }

            // ── file-based doc types ───────────────────────────────────────────────
            if (name is null)
            {
                return action == DocAction.read
                    ? (object)new DocReadResult { Found = false, Filename = "", ErrorCode = FailureCode.InvalidArgument, Error = "name is required for file-based operations." }
                    : new DocWriteResult { IsError = true, Filename = "", ErrorCode = FailureCode.InvalidArgument, Error = "name is required for file-based operations." };
            }

            var docTypeSubdirRoot = GetDocTypeSubdirRoot(docsRoot);
            var subdir = docType switch
            {
                DocType.plan => Path.Combine(docTypeSubdirRoot, "plans"),
                DocType.handoff => Path.Combine(docTypeSubdirRoot, "handoffs"),
                DocType.completed_work => Path.Combine(docTypeSubdirRoot, "completed"),
                DocType.documentation => Path.Combine(docTypeSubdirRoot, "documentation"),
                _ => null
            };

            if (subdir is null)
            {
                return action == DocAction.read
                    ? (object)new DocReadResult { Found = false, Filename = name, ErrorCode = FailureCode.InvalidArgument, Error = $"Unhandled docType '{docType}'." }
                    : new DocWriteResult { IsError = true, Filename = name, ErrorCode = FailureCode.InvalidArgument, Error = $"Unhandled docType '{docType}'." };
            }

            if (action == DocAction.write && content is null)
            {
                return new DocWriteResult { IsError = true, Filename = name, ErrorCode = FailureCode.InvalidArgument, Error = "content is required for action=write." };
            }

            if (action == DocAction.append && content is null)
            {
                return new DocWriteResult { IsError = true, Filename = name, ErrorCode = FailureCode.InvalidArgument, Error = "content is required for action=append." };
            }

            return action switch
            {
                DocAction.read => (object)ReadFile(subdir, name, docType, docTypeSubdirRoot, docsRoot, ignoreDocType: IsTestingMode),
                DocAction.write => WriteFile(subdir, name, content!),
                DocAction.append => docType == DocType.completed_work
                    ? WriteFile(subdir, name, content!, append: true)
                    : (object)new DocWriteResult { IsError = true, Filename = name, ErrorCode = FailureCode.InvalidArgument, Error = "action=append is only valid for docType=completed_work." },
                _ => (object)new DocWriteResult { IsError = true, Filename = name, ErrorCode = FailureCode.InvalidArgument, Error = $"Unhandled action '{action}'." }
            };
        }
        // A failed trailer scan, ID check or close names its own code, message and facts; the boundary maps it.
        catch (DocumentationRefusedException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ProjectDoc ({Action}/{DocType}) failed", action, docType);
            // A SentinelException names its own cause; an I/O or access failure on a writing action is a refused write.
            var errorCode = ex switch
            {
                RoslynSentinel.Common.ErrorVocabulary.SentinelException toolEx => toolEx.ErrorCode,
                IOException or UnauthorizedAccessException when action is DocAction.write or DocAction.append or DocAction.close => FailureCode.WriteFailed,
                _ => null,
            };
            return new DocWriteResult { IsError = true, Filename = name ?? "", ErrorCode = errorCode, Error = $"ProjectDoc failed unexpectedly ({ex.GetType().Name}). Check the server log for details." };
        }
    }

    public object ProjectDocTool(
    ToolCallReason reason,
    DocAction action,
    DocType docType,
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: name is required for every action except when
    // docType=state (which uses a fixed filename) or action=list.
    string? name = null,
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: content is required when action=write or action=append,
    // not used otherwise.
    string? content = null,
    // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        var core = ProjectDocCore(reason, action, docType, name, content, cancellationToken);
        var error = Fold(core);
        return error is null ? core : throw ToException(error, name);
    }

    // The family exception for a folded error, so the boundary classifies it by type; code, message and facts are kept.
    private static SentinelException ToException(ResultError error, string? name) => error.ErrorCode switch
    {
        FailureCode.NotFound => new NotFoundException(error.Message, MissingTargetKinds.Document, name) { Facts = error.Facts },
        FailureCode.Ambiguous => new AmbiguousTargetException(error.Message) { Facts = error.Facts },
        FailureCode.InvalidArgument => new InvalidArgumentException(error.Message) { Facts = error.Facts },
        FailureCode.SolutionNotLoaded => new SolutionNotLoadedException(error.Message) { Facts = error.Facts },
        FailureCode.EolChangeRefused or FailureCode.WriteFailed => new EditRefusedException(error.ErrorCode, error.Message) { Facts = error.Facts },
        _ => new OperationBlockedException(error.ErrorCode, error.Message) { Facts = error.Facts },
    };

    /// <summary>
    /// The error rule for <see cref="ProjectDocTool"/>: returns the <see cref="ResultError"/> for a failed
    /// <see cref="ProjectDocCore"/> result, or null when the DTO is the success data. The read, write and list results carry
    /// their own Code/Message; a returned trailer scan, ID or close result is a success (a failure is thrown as
    /// <see cref="DocumentationRefusedException"/>). The error carries the core's facts (IHasFacts.Facts).
    /// </summary>
    internal static ResultError? Fold(object core)
    {
        ResultError? error = core switch
        {
            DocReadResult r => r.IsError ? ToError(r.Code, r.Message) : null,
            DocWriteResult w => w.IsError ? ToError(w.Code, w.Message) : null,
            DocListResult l => l.IsError ? ToError(l.Code, l.Message) : null,
            DocTrailerScanResult => null,
            DocTrailerIdResult => null,
            DocCloseResult => null,
            _ => ToError(FailureCode.Exception, "ProjectDoc returned an unrecognized result."),
        };
        return error is null ? null : error with { Facts = (core as RoslynSentinel.Common.EngineHints.IHasFacts)?.Facts ?? [] };

        static ResultError ToError(string? code, string? message)
            => new(code ?? FailureCode.Exception, message ?? "ProjectDoc failed.");
    }
}

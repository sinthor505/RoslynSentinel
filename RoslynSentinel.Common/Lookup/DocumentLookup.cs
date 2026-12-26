using System.Diagnostics.CodeAnalysis;

using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Common.Lookup;

/// <summary>Outcome of a path-to-<see cref="Document"/> lookup.</summary>
public enum DocumentLookupStatus
{
    /// <summary>Exactly one document (or one file shared by several projects) was resolved.</summary>
    Found,

    /// <summary>No document matched. <see cref="DocumentLookupResult.CandidatePaths"/> holds the closest real paths, if any.</summary>
    NotFound,

    /// <summary>A bare file name matched more than one distinct file. <see cref="DocumentLookupResult.CandidatePaths"/> lists them.</summary>
    Ambiguous,
}

/// <summary>
/// Result of <see cref="DocumentLookup.TryGetDocument"/>. A result type rather than a nullable
/// <see cref="Microsoft.CodeAnalysis.Document"/> because the two failure shapes (not found, ambiguous) each
/// carry the paths a caller needs to recover, and the lookup is the only place that knows them.
/// FileCandidates carries the ranked file candidates of a not-found lookup (null when built without them).
/// Tool-layer callers use <see cref="ToResultError"/>; engine-layer callers use
/// <see cref="GetDocumentOrThrow"/>, which throws the matching <see cref="SentinelException"/> subclass so
/// <c>ToolErrorMapper</c> reports the right error code.
/// </summary>
public sealed record DocumentLookupResult(
    DocumentLookupStatus Status,
    string RequestedPath,
    Document? Document,
    IReadOnlyList<string> CandidatePaths,
    int SearchedProjectCount,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<(string TypeName, string FilePath)>? DeclaringTypeFiles = null, [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<FileCandidate>? FileCandidates = null,
    [property: System.Text.Json.Serialization.JsonIgnore] (string NewPath, string ToolName)? MovedTo = null,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<string>? FolderFileNames = null) : IOperationResult
{
    /// <summary>True when the lookup failed; mirrors <see cref="IsFound"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => !IsFound;

    /// <summary>Error code for a failed lookup: Ambiguous or NotFound; null when found.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsFound ? null : Status == DocumentLookupStatus.Ambiguous ? FailureCode.Ambiguous : FailureCode.NotFound;

    /// <summary>Failure text for a failed lookup; null when found.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => IsFound ? null : Describe();

    /// <summary>Explicit: the positional <see cref="Status"/> is a <see cref="DocumentLookupStatus"/>, so the IOperationResult view is exposed here.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    ResultStatus IOperationResult.Status => ResultStatusExtensions.FromFlag(IsError, Code);

    /// <summary>True when <see cref="Document"/> is populated.</summary>
    public bool IsFound => Status == DocumentLookupStatus.Found && Document is not null;

    /// <summary>Returns the document when found.</summary>
    public bool TryGetDocument([NotNullWhen(true)] out Document? document)
    {
        document = IsFound ? Document : null;
        return document is not null;
    }

    /// <summary>
    /// Returns the document, or throws <see cref="NotFoundException"/> /
    /// <see cref="AmbiguousTargetException"/> carrying <see cref="Describe"/> as its message.
    /// </summary>
    public Document GetDocumentOrThrow()
    {
        if (TryGetDocument(out var document))
        {
            return document;
        }

        var text = DescribeWithFacts();
        if (Status == DocumentLookupStatus.Ambiguous)
        {
            // TODO: no per-candidate retry facts here, the path input's name is unknown; callers that know it use RequireUnambiguous first
            throw new AmbiguousTargetException(text.Message) { Facts = text.Facts };
        }

        throw new NotFoundException(text.Message, MissingTargetKinds.Document, RequestedPath) { Facts = text.Facts };
    }

    /// <summary>
    /// Agent-facing explanation of a failed lookup: names the closest real paths (not found) or the
    /// candidates (ambiguous), and says casing is not the cause. Empty string when found. Text only; the
    /// facts behind the next steps come from <see cref="DescribeWithFacts"/>.
    /// </summary>
    public string Describe() => DescribeWithFacts().Message;

    /// <summary>The ambiguous-match text: names the candidate paths and asks for the full path. It names no tool, so it carries no facts.</summary>
    private string AmbiguousText()
    {
        var list = string.Join("\n", CandidatePaths.Select(c => $"  - {c}"));
        return $"'{RequestedPath}' matches {CandidatePaths.Count} different files in the solution, so a bare file name is ambiguous. " +
               "Pass the full path of the one you meant:\n" + list;
    }

    /// <summary>
    /// Typed-fact twin of <see cref="Describe"/>: the same diagnosis as a <see cref="FileNotFoundText"/>, with the facts that carry the next
    /// steps. Found gives empty text; ambiguous names no tool and carries no facts; otherwise the text and facts come from
    /// <see cref="FileNotFoundMessage.Compose"/>.
    /// </summary>
    public FileNotFoundText DescribeWithFacts()
    {
        if (Status == DocumentLookupStatus.Found)
        {
            return new FileNotFoundText(string.Empty, []);
        }

        if (Status == DocumentLookupStatus.Ambiguous)
        {
            return new FileNotFoundText(AmbiguousText(), []);
        }

        return FileNotFoundMessage.Compose(RequestedPath, FileCandidates ?? CandidatePaths.Select(p => new FileCandidate(p, 0, true)).ToList(), SearchedProjectCount, DeclaringTypeFile.From(DeclaringTypeFiles), MovedTo?.NewPath, MovedTo?.ToolName, FolderFileNames);
    }

    /// <summary>
    /// Builds the structured tool error for a failed lookup: <see cref="FailureCode.NotFound"/> or
    /// <see cref="FailureCode.Ambiguous"/>, with <see cref="Describe"/> as the message. Only call
    /// when <see cref="IsFound"/> is false.
    /// </summary>
    public ResultError ToResultError()
    {
        // error-policy side channel (plan_error_policy_pointer Step 12); text-neutral
        if (Status == DocumentLookupStatus.NotFound)
        {
            OperationContext.Current?.RecordMissingTarget("file");
        }

        var text = DescribeWithFacts();
        return new(Status == DocumentLookupStatus.Ambiguous ? FailureCode.Ambiguous : FailureCode.NotFound, text.Message) { Facts = text.Facts };
    }
}

/// <summary>What <see cref="DocumentScope"/> selects.</summary>
public enum DocumentScopeKind
{
    /// <summary>One file, by path.</summary>
    File,

    /// <summary>Every document of one project.</summary>
    Project,

    /// <summary>Every document in the solution.</summary>
    Solution,
}

/// <summary>
/// Selects the documents <see cref="IWorkspaceReader.GetDocumentsAsync"/> returns: one file, one
/// project or the whole solution. Built through the factory methods so an invalid combination
/// (a project scope with no project key) is unrepresentable.
/// </summary>
public sealed class DocumentScope
{
    public DocumentScopeKind Kind
    {
        get;
    }
    public FilePathWrapper File
    {
        get;
    }
    public ProjectId? ProjectId
    {
        get;
    }
    public string? ProjectName
    {
        get;
    }

    private DocumentScope(DocumentScopeKind kind, FilePathWrapper file, ProjectId? projectId, string? projectName)
    {
        Kind = kind;
        File = file;
        ProjectId = projectId;
        ProjectName = projectName;
    }

    /// <summary>Every document in the solution.</summary>
    public static DocumentScope WholeSolution { get; } = new(DocumentScopeKind.Solution, default, null, null);

    /// <summary>The single document at <paramref name="path"/>, resolved by <see cref="DocumentLookup.TryGetDocument"/>.</summary>
    public static DocumentScope ForFile(FilePathWrapper path) => new(DocumentScopeKind.File, path, null, null);

    /// <summary>Every document of the project with this id (the exact key; use when a <see cref="Project"/> is already in hand).</summary>
    public static DocumentScope ForProject(ProjectId projectId) => new(DocumentScopeKind.Project, default, projectId, null);

    /// <summary>Every document of the project with this name (case-insensitive; the key a tool parameter carries).</summary>
    public static DocumentScope ForProject(string projectName) => new(DocumentScopeKind.Project, default, null, projectName);
}

/// <summary>One loaded document offered by a file-not-found error: its path, the edit distance between file stems (0 for a same-file-name match) and whether its file name equals the requested one.</summary>
public sealed record FileCandidate(string Path, int Distance, bool SameFileName);

/// <summary>
/// The one implementation of path-to-<see cref="Document"/> lookup. <see cref="IWorkspaceReader"/>
/// implementations run it on the snapshot the caller's <see cref="ReadSource"/> selects; it stays
/// public for callers that hold a forked or speculative <see cref="Solution"/> the reader cannot
/// hand out. Built on <see cref="Solution.GetDocumentIdsWithFilePath"/>, so it inherits Roslyn's
/// OrdinalIgnoreCase path comparer by construction -- never a hand-rolled <c>d.FilePath == x</c>,
/// whose case sensitivity depends on whether <c>x</c> is statically a string or a
/// <see cref="FilePathWrapper"/>. See docs/current/design/design_read_chokepoint.md step 5.
/// </summary>
// TODO: interim in Common (text that lower layers throw): the not-found and ambiguous texts need typed facts before it can move up
public static class DocumentLookup
{
    private const int MaxClosestPaths = 5;
    private const int MaxAmbiguousPaths = 10;
    private const int MaxDeclaringTypeFiles = 3;

    private const int MaxFileCandidates = 3;

    private static readonly char[] Separators = ['\\', '/'];

    /// <summary>
    /// Resolves <paramref name="path"/> to a document. Rules, in order:
    /// 1) exact path, ignoring case (a file shared by several projects, e.g. a multi-targeted one, is one file and
    /// resolves to its first document);
    /// 2) a bare file name (no directory part), matched against the document name and the file name of its path (a
    /// document's name is not always the file name), but only if exactly one distinct file in the solution has that name --
    /// two or more is <see cref="DocumentLookupStatus.Ambiguous"/>, never first-wins;
    /// 3) otherwise <see cref="DocumentLookupStatus.NotFound"/> with the closest real paths (same file name).
    /// A path directly under the solution root whose file does not exist is indistinguishable from a bare name
    /// once <see cref="_workspaceManager.ResolveFromWire"/> has resolved it, so it takes rule 2 as well.
    /// </summary>
    public static DocumentLookupResult TryGetDocument(Solution solution, FilePathWrapper path)
    {
        // Writes that take a bare name resolve it through WriteTargetResolver (RoslynSentinel.Engines.Core.Resolution), not this lookup.
        var requested = path.Absolute;
        var projectCount = solution.Projects.Count();
        if (string.IsNullOrWhiteSpace(requested))
        {
            return new DocumentLookupResult(DocumentLookupStatus.NotFound, requested, null, [], projectCount);
        }

        var exact = solution.GetDocumentIdsWithFilePath(requested)
            .Select(solution.GetDocument)
            .FirstInOrderOrDefault(d => d is not null);
        if (exact is not null)
        {
            return new DocumentLookupResult(DocumentLookupStatus.Found, requested, exact, [], projectCount);
        }

        var bareName = GetBareFileName(path);
        if (bareName is not null)
        {
            var byName = solution.Projects
                .SelectMany(p => p.Documents)
                .Where(d => PathComparison.Comparer.Equals(d.Name, bareName)
                    || PathComparison.Comparer.Equals(Path.GetFileName(d.FilePath), bareName))
                .ToList();
            var distinctPaths = byName
                .Select(d => d.FilePath ?? d.Name)
                .Distinct(PathComparison.Comparer)
                .ToList();
            if (distinctPaths.Count == 1)
            {
                return new DocumentLookupResult(DocumentLookupStatus.Found, requested, byName[0], [], projectCount);
            }

            if (distinctPaths.Count > 1)
            {
                return new DocumentLookupResult(DocumentLookupStatus.Ambiguous, bareName, null, distinctPaths.Take(MaxAmbiguousPaths).ToList(), projectCount);
            }
        }

        var candidates = FindFileCandidates(solution, requested);
        return new DocumentLookupResult(DocumentLookupStatus.NotFound, requested, null, candidates.Where(c => c.SameFileName).Select(c => c.Path).ToList(), projectCount, FindDeclaringTypeFiles(solution, requested), candidates, FindMovedTo(solution, requested), FindFolderFileNames(solution, requested));
    }

    /// <summary>
    /// Where the server itself moved the file at <paramref name="requestedPath"/> to (<see cref="FileMoveMemory.Shared"/>), and by which tool, or null
    /// when it did not or the new path is no longer a document of <paramref name="solution"/> (a stale record must not send the caller to a
    /// file that is gone). The one place the not-found errors of the lookup, ReadFile and the navigation reads ask.
    /// </summary>
    public static (string NewPath, string ToolName)? FindMovedTo(Solution solution, string requestedPath)
    {
        if (!FileMoveMemory.Shared.TryGetCurrentPath(requestedPath, out var currentPath, out var toolName)
            || solution.GetDocumentIdsWithFilePath(currentPath).IsEmpty)
        {
            return null;
        }

        return (currentPath, toolName);
    }

    /// <summary>
    /// Throws <see cref="AmbiguousTargetException"/> when <paramref name="path"/> is a bare name matching several files, with one
    /// <see cref="RetryInputsHint"/> per candidate that sets <paramref name="inputName"/> (the caller's name for the path input) to
    /// that file's full path. Every other outcome returns, so the caller keeps its own handling of a miss.
    /// </summary>
    public static void RequireUnambiguous(Solution solution, FilePathWrapper path, string inputName)
    {
        var result = TryGetDocument(solution, path);
        if (result.Status != DocumentLookupStatus.Ambiguous)
        {
            return;
        }

        throw new AmbiguousTargetException(result.Describe())
        {
            Facts = [.. result.CandidatePaths.Select(candidate => (IEngineHint)new RetryInputsHint(new Dictionary<string, string> { [inputName] = candidate }, []))]
        };
    }

    /// <summary>
    /// Resolves path or throws NotFoundException / AmbiguousTargetException; the engine-layer replacement for an inline FirstOrDefault + not-found return.
    /// </summary>
    public static Document RequireDocument(Solution solution, FilePathWrapper path) => TryGetDocument(solution, path).GetDocumentOrThrow();

    /// <summary>
    /// Resolves path like TryGetDocument but returns null when the file is not found (for callers that keep their own not-found handling); throws AmbiguousTargetException when a bare file name matches several different files, never first-wins.
    /// </summary>
    public static Document? FindDocumentOrNull(Solution solution, FilePathWrapper path)
    {
        var result = TryGetDocument(solution, path);
        return result.Status == DocumentLookupStatus.NotFound ? null : result.GetDocumentOrThrow();
    }

    /// <summary>
    /// The real paths of documents whose file name matches the file name of <paramref name="requestedPath"/>
    /// (ignoring case), at most <paramref name="max"/>. Shared by the not-found errors of the lookup and of ReadFile.
    /// </summary>
    [Obsolete("Use FindFileCandidates")]
    public static IReadOnlyList<string> FindClosestPaths(Solution solution, string requestedPath, int max = MaxClosestPaths)
    {
        var requestedFileName = Path.GetFileName(requestedPath);
        if (string.IsNullOrEmpty(requestedFileName))
        {
            return [];
        }

        return solution.Projects
            .SelectMany(p => p.Documents)
            .Where(d => !string.IsNullOrEmpty(d.FilePath) && PathComparison.Comparer.Equals(Path.GetFileName(d.FilePath), requestedFileName))
            .Select(d => d.FilePath!)
            .Distinct(PathComparison.Comparer)
            .Take(max)
            .ToList();
    }

    /// <summary>
    /// The loaded documents offered as "did you mean" for a file that was not found: same-file-name matches first
    /// (distance 0), then documents whose file stem is similar, nearest first. At most <paramref name="max"/> in total;
    /// empty when nothing is similar.
    /// </summary>
    public static IReadOnlyList<FileCandidate> FindFileCandidates(Solution solution, string requestedPath, int max = MaxFileCandidates)
    {
        var requestedFileName = Path.GetFileName(requestedPath);
        if (string.IsNullOrEmpty(requestedFileName))
        {
            return [];
        }

        var paths = solution.Projects
            .SelectMany(p => p.Documents)
            .Where(d => !string.IsNullOrEmpty(d.FilePath))
            .Select(d => d.FilePath!)
            .Distinct(PathComparison.Comparer)
            .ToList();

        var sameName = paths
            .Where(p => PathComparison.Comparer.Equals(Path.GetFileName(p), requestedFileName))
            .Take(max)
            .Select(p => new FileCandidate(p, 0, true))
            .ToList();

        var result = new List<FileCandidate>(sameName);
        var room = max - sameName.Count;
        if (room > 0)
        {
            var remaining = paths
                .Where(p => !PathComparison.Comparer.Equals(Path.GetFileName(p), requestedFileName))
                .ToList();
            var stem = Path.GetFileNameWithoutExtension(requestedFileName);
            result.AddRange(NameCandidates.Rank(stem, remaining, p => Path.GetFileNameWithoutExtension(p), room)
                .Select(r => new FileCandidate(r.Item, r.Distance, false)));
        }

        return result;
    }

    /// <summary>
    /// The file names (no directory part, de-duplicated, sorted ordinal-ignoring-case) of every loaded document of any project that sits directly in the folder <paramref name="requestedPath"/> names, i.e. its directory. A path with no directory part (and a relative one) is resolved against the solution root of the current tool call. Returns null, doing no work, when the folder cannot be determined (bare name with no known solution root); an empty list means no loaded document is in that folder. FileNotFoundMessage renders it only in the current-workspace no-candidates text.
    /// </summary>
    public static IReadOnlyList<string>? FindFolderFileNames(Solution solution, string requestedPath)
    {
        var folder = FolderOf(requestedPath);
        if (folder is null)
        {
            return null;
        }

        return solution.Projects
            .SelectMany(p => p.Documents)
            .Where(d => !string.IsNullOrEmpty(d.FilePath) && PathComparison.Comparer.Equals(FolderOf(d.FilePath!), folder))
            .Select(d => Path.GetFileName(d.FilePath!))
            .Distinct(PathComparison.Comparer)
            .OrderBy(n => n, PathComparison.Comparer)
            .ToList();
    }

    // The directory part of a path with '/' read as '\' and no trailing separator; a path with no directory part names the solution root of the
    // current tool call (null when unknown), and a relative one is anchored at that root.
    private static string? FolderOf(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalized = path.Replace('/', '\\');
        var root = OperationContext.Current?.SolutionRoot;
        if (!Path.IsPathRooted(normalized))
        {
            if (root is null)
            {
                return null;
            }

            normalized = Path.Combine(root, normalized).Replace('/', '\\');
        }

        var directory = Path.GetDirectoryName(normalized);
        return string.IsNullOrEmpty(directory) ? null : directory.TrimEnd('\\');
    }

    /// <summary>
    /// When the file name of <paramref name="requestedPath"/> (without its .cs extension) is the name of a top-level type
    /// declared in the loaded solution, the (type name, file) pairs of the files declaring it, at most <paramref name="max"/>.
    /// Used by the not-found errors: after a type is renamed or moved, an agent still asks for the file named after the
    /// type, and the declaring file is the answer. Excludes files whose own name equals the requested one (those are
    /// <see cref="FindClosestPaths"/> candidates). Syntax only; an unparseable document is skipped.
    /// </summary>
    public static IReadOnlyList<(string TypeName, string FilePath)> FindDeclaringTypeFiles(Solution solution, string requestedPath, int max = MaxDeclaringTypeFiles)
    {
        if (string.IsNullOrWhiteSpace(requestedPath)
            || !string.Equals(Path.GetExtension(requestedPath), ".cs", PathComparison.Comparison))
        {
            return [];
        }

        var stem = Path.GetFileNameWithoutExtension(requestedPath);
        var requestedFileName = Path.GetFileName(requestedPath);
        if (string.IsNullOrEmpty(stem))
        {
            return [];
        }

        var found = new List<(string TypeName, string FilePath)>();
        foreach (var document in solution.Projects.SelectMany(p => p.Documents))
        {
            if (found.Count >= max)
            {
                break;
            }

            var filePath = document.FilePath;
            if (string.IsNullOrEmpty(filePath)
                || PathComparison.Comparer.Equals(Path.GetFileName(filePath), requestedFileName)
                || found.Any(f => PathComparison.Comparer.Equals(f.FilePath, filePath)))
            {
                continue;
            }

            // Error path only: parsing a document the workspace has not parsed yet is acceptable here.
            var root = document.GetSyntaxRootAsync().GetAwaiter().GetResult();
            // Collects every matching top-level type of the file (a list-all lookup, not a first-match pick: the file is
            // listed once per distinct spelling of the name, so partial declarations do not repeat it).
            var declaredNames = root is null
                ? []
                : root.DescendantNodes()
                    .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.BaseTypeDeclarationSyntax>()
                    .Where(t => t.Parent is not Microsoft.CodeAnalysis.CSharp.Syntax.BaseTypeDeclarationSyntax
                                && string.Equals(t.Identifier.ValueText, stem, StringComparison.OrdinalIgnoreCase))
                    .Select(t => t.Identifier.ValueText)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
            foreach (var declaredName in declaredNames)
            {
                found.Add((declaredName, filePath));
            }
        }

        return found;
    }

    /// <summary>
    /// Selects documents by <paramref name="scope"/>. A file scope that does not resolve, or a project scope naming no
    /// project, throws <see cref="NotFoundException"/> / <see cref="AmbiguousTargetException"/> rather than
    /// returning an empty list, because an empty list would read as "nothing to analyze" instead of "the scope was wrong".
    /// A project scope selected by name that matches several projects with different file paths also throws
    /// <see cref="AmbiguousTargetException"/>; same-named projects sharing one file path (multi-target loads) are merged.
    /// </summary>
    public static IReadOnlyList<Document> GetDocuments(Solution solution, DocumentScope scope)
    {
        switch (scope.Kind)
        {
            case DocumentScopeKind.File:
                return [TryGetDocument(solution, scope.File).GetDocumentOrThrow()];

            case DocumentScopeKind.Project:
                var projects = scope.ProjectId is not null
                    ? solution.Projects.Where(p => p.Id == scope.ProjectId).ToList()
                    : solution.Projects.Where(p => string.Equals(p.Name, scope.ProjectName, StringComparison.OrdinalIgnoreCase)).ToList();
                if (projects.Count == 0)
                {
                    var key = scope.ProjectId is not null ? scope.ProjectId.ToString() : scope.ProjectName;
                    throw new NotFoundException(
                        ProjectNotFoundDetail.Build(key ?? string.Empty, solution.Projects.Select(p => p.Name).ToList(), "scopeName"), missingTargetKind: MissingTargetKinds.Project, missingTargetName: key);
                }

                if (scope.ProjectId is null &&
                    projects.Select(p => (p.FilePath ?? "<null>").ToUpperInvariant()).Distinct().Count() > 1)
                {
                    var candidates = string.Join("; ", projects.Select(p => $"{p.Name} ({p.FilePath ?? "<null>"})"));
                    throw new AmbiguousTargetException(
                        $"Project name '{scope.ProjectName}' matches {projects.Count} projects in the loaded solution: {candidates}. GetDocuments never merges same-named projects. Next: rename one of the projects or scope by file instead.");
                }

                return projects.SelectMany(p => p.Documents).ToList();

            default:
                return solution.Projects.SelectMany(p => p.Documents).ToList();
        }
    }

    // A bare file name is either a rootless wrapper with no directory part (the implicit string
    // conversion, or ResolveFromWire with no solution root), or a path ResolveFromWire resolved to a single
    // segment under the solution root (Relative has no separator).
    private static string? GetBareFileName(FilePathWrapper path)
    {
        var absolute = path.Absolute;
        if (!Path.IsPathRooted(absolute) && absolute.IndexOfAny(Separators) < 0)
        {
            return absolute;
        }

        var relative = path.Relative;
        if (!string.IsNullOrEmpty(relative) && relative.IndexOfAny(Separators) < 0 && relative != ".." && relative != ".")
        {
            return relative;
        }

        return null;
    }

    /// <summary>
    /// The one loaded document that a bare file name (no directory part) resolves to, as a
    /// <see cref="FileCandidate"/> with distance 0. Returns null when <paramref name="requestedPath"/>
    /// has a directory part, when no loaded document has that file name, or when two or more distinct
    /// paths do.
    /// </summary>
    // TODO: the filePath read tools (ReadFile, GetFileOutline) refuse an ambiguous bare name as NotFound with no per-candidate retry
    public static FileCandidate? TryResolveUniqueBareName(Solution solution, string requestedPath)
    {
        if (string.IsNullOrEmpty(requestedPath) || requestedPath.Contains('/') || requestedPath.Contains('\\'))
        {
            return null;
        }

        var matches = solution.Projects
            .SelectMany(p => p.Documents)
            .Where(d => !string.IsNullOrEmpty(d.FilePath))
            .Select(d => d.FilePath!)
            .Distinct(PathComparison.Comparer)
            .Where(p => PathComparison.Comparer.Equals(Path.GetFileName(p), requestedPath))
            .Take(2)
            .ToList();

        return matches is [var only] ? new FileCandidate(only, 0, true) : null;
    }
}

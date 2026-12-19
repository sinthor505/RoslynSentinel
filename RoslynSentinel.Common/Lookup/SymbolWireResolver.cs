using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Common.Lookup;

/// <summary>
/// The one not-found path behind <c>ISymbolResolver.ResolveFromWireAsync</c> (RenameSymbol, DeleteUnusedSymbol,
/// PreviewRenameImpact). <see cref="ResolveAsync"/> resolves the id; when it does not resolve it tries, in order: the shape
/// check (an id without a kind prefix can never resolve), the missing-parameter-list fallback
/// (<see cref="MissingParameterListResolver"/>: one method of that name is used and the resolution carries a note; several
/// overloads throw <see cref="InvalidArgumentException"/> listing their full ids),
/// and finally <see cref="SymbolNotFoundDetail.DescribeAsync"/> over the named project (plan_not_found_error_orientation Step 4c), which reports facts. An id that does not
/// resolve throws <see cref="NotFoundException"/> (kind <see cref="MissingTargetKinds.Symbol"/>, the id as name); a returned resolution is always resolved.
/// Both <c>PersistentWorkspaceManager</c> and the test fake call this so they cannot disagree.
/// </summary>
public static class SymbolWireResolver
{
    /// <param name="resolveSymbol">Resolves a handle to a symbol, or null when it does not resolve.</param>
    /// <param name="getCommittedSolution">The committed solution, read only on the not-found path.</param>
    /// <param name="projectName">The project the caller named.</param>
    /// <param name="docCommentId">The id the caller passed.</param>
    /// <param name="retryCall">Unused since plan_navigation_typed_facts Step 5a; see the TODO on the signature.</param>
    /// <param name="isCallable">Unused since plan_navigation_typed_facts Step 5a; see the TODO on the signature.</param>
    public static async Task<SymbolResolution> ResolveAsync(
        Func<SymbolHandle, CancellationToken, Task<ISymbol?>> resolveSymbol,
        Func<CancellationToken, Task<Solution>> getCommittedSolution,
        string projectName,
        string docCommentId,
        CancellationToken cancellationToken,
        // TODO: unused after plan_navigation_typed_facts Step 5a; removed in Step 5c
        Func<string, string?>? retryCall = null,
        Func<string, bool>? isCallable = null)
    {
        SymbolHandle handle = new SymbolHandle(projectName, docCommentId);
        ISymbol? symbol = await resolveSymbol(handle, cancellationToken);
        if (symbol is not null)
        {
            return new SymbolResolution { Symbol = symbol, Handle = handle };
        }

        // Batch H4 R4 T6.1: a changeId from an undo hint ('0cbca485@...') was passed as a docCommentId and got told the symbol
        // "may have been renamed". An ID without a kind prefix can never resolve, so say what the shape is instead.
        if (!Regex.IsMatch(docCommentId ?? "", @"^[NTFPEM]:\S"))
        {
            throw new NotFoundException(NotADocCommentIdText(docCommentId), MissingTargetKinds.Symbol, docCommentId) { Facts = NameFacts(docCommentId) };
        }

        var solution = await getCommittedSolution(cancellationToken);

        // A model often drops the parameter list from a method id (eval run 20261109-233953-684 T8/T10). One method of that
        // name on the type: use it and say so. Several: list the full ids. Anything else is the ranked not-found text below.
        var (unique, overloadIds) = await MissingParameterListResolver.FindAsync(solution, projectName, docCommentId!, cancellationToken);
        if (unique?.GetDocumentationCommentId() is { } fullId)
        {
            var fullHandle = new SymbolHandle(projectName, fullId);
            var byFullId = await resolveSymbol(fullHandle, cancellationToken);
            if (byFullId is not null)
            {
                return new SymbolResolution
                {
                    Symbol = byFullId,
                    Handle = fullHandle,
                    Note = $"docCommentId '{docCommentId}' had no parameter list; it was resolved to the only method of that name, whose full id is '{fullId}'. Pass the full id next time."
                };
            }
        }
        else if (overloadIds.Count > 1)
        {
            throw new InvalidArgumentException(
                $"docCommentId '{docCommentId}' is missing its parameter list, and '{docCommentId![(docCommentId!.LastIndexOf('.') + 1)..]}' has {overloadIds.Count} overloads. Pass the full docCommentId of the one you mean:\n"
                + string.Join("\n", overloadIds.Select(id => "  " + id)));
        }

        var text = await BuildNotFoundTextAsync(solution, projectName, docCommentId!, cancellationToken);
        throw new NotFoundException(text.Message, MissingTargetKinds.Symbol, docCommentId, candidates: text.Candidates) { Facts = text.Facts };
    }

    private static string NotADocCommentIdText(string? docCommentId)
        => $"'{docCommentId}' is not a documentation-comment ID: those start with a kind letter and a colon (T: type, M: method, P: property, F: field, E: event, N: namespace), for example 'T:MyApp.Orders.OrderService'. It is not a changeId from an undo hint.";

    // Facts for a text that is not an id: a plain name is the one a Search by name can find, so it gets the target fact; anything else gets none.
    private static IReadOnlyList<IEngineHint> NameFacts(string? text)
        => text is not null && Regex.IsMatch(text, @"^[A-Za-z_][A-Za-z0-9_.]*$")
            ? [TargetNotFoundHint.From(MissingTargetKinds.Symbol, text)]
            : [];

    /// <summary>
    /// The not-found facts for an engine that resolves a docCommentId itself by walking every project of <paramref name="solution"/>
    /// (SemanticFindReplace's replaceConstruction and removeNullForgiving, invertBoolean) and has no project name to scope by. An id without a
    /// kind prefix gets the shape text and the name facts; otherwise <see cref="SymbolNotFoundDetail.DescribeAsync"/> runs over every project
    /// (the ones the walk searched), so a similar name is reported with its exact docCommentId as a retry target, and with none the
    /// no-similar-name fact.
    /// </summary>
    public static async Task<NotFoundText> DescribeUnresolvedAsync(Solution solution, string docCommentId, CancellationToken cancellationToken)
    {
        if (!Regex.IsMatch(docCommentId ?? "", @"^[NTFPEM]:\S"))
        {
            return new NotFoundText(NotADocCommentIdText(docCommentId), NameFacts(docCommentId));
        }

        var searched = solution.Projects.ToList();
        var (query, kind) = ParseId(docCommentId!);
        return await SymbolNotFoundDetail.DescribeAsync(searched, query, kind, $"all {searched.Count} project(s) of the loaded solution", null, failedId: docCommentId, wholeSolution: true, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Obsolete: the text this returns names tool calls through <paramref name="retryCall"/>. <see cref="DescribeUnresolvedAsync"/> reports the same
    /// miss as facts; new code calls that one.
    /// </summary>
    /// <param name="retryCall">The calling tool's call with only the id corrected, or null; passed straight through to the text.</param>
    [Obsolete("Use DescribeUnresolvedAsync")]
    public static async Task<string> DescribeUnresolvedIdAsync(Solution solution, string docCommentId, Func<string, string?>? retryCall, CancellationToken cancellationToken)
    {
        if (!Regex.IsMatch(docCommentId ?? "", @"^[NTFPEM]:\S"))
        {
            return NotADocCommentIdText(docCommentId);
        }

        var searched = solution.Projects.ToList();
        var (query, kind) = ParseId(docCommentId!);

        // TODO: isCallable: no ActiveToolSurface is in scope here either, so hints name tools unconditionally
        return await SymbolNotFoundDetail.BuildAsync(searched, query, kind, $"all {searched.Count} project(s) of the loaded solution", null, isCallable: null, nextCall: null, cancellationToken, retryCall, wholeSolution: true);
    }

    // Runs the shared candidate builder over the named project (every project with that name, so a multi-target load is
    // covered); a project name that matches nothing falls back to every non-test project and says so in the scope text.
    private static async Task<NotFoundText> BuildNotFoundTextAsync(Solution solution, string projectName, string docCommentId, CancellationToken cancellationToken)
    {
        var named = solution.Projects.Where(p => string.Equals(p.Name, projectName, StringComparison.OrdinalIgnoreCase)).ToList();
        IReadOnlyCollection<Project> searched;
        string scope;
        string? listAllProject;
        if (named.Count > 0)
        {
            searched = named;
            scope = $"project '{projectName}'";
            listAllProject = projectName;
        }
        else
        {
            searched = solution.Projects.Where(p => !IsTestProject(p)).ToList();
            scope = $"{searched.Count} project(s), test projects excluded (no project is named '{projectName}')";
            listAllProject = null;
        }

        var (query, kind) = ParseId(docCommentId);

        // wholeSolution stays false: a named project, or the non-test fallback, is a narrowed search.
        return await SymbolNotFoundDetail.DescribeAsync(searched, query, kind, scope, listAllProject, failedId: docCommentId, cancellationToken: cancellationToken);
    }

    // "M:Ns.Type.Name(System.Int32)" -> ("Ns.Type.Name", "method"); generic arity markers are dropped; N and unknown kinds search any kind.
    private static (string Query, string Kind) ParseId(string docCommentId)
    {
        var body = docCommentId.Length > 2 ? docCommentId[2..] : string.Empty;
        var paren = body.IndexOf('(');
        if (paren >= 0)
        {
            body = body[..paren];
        }

        body = Regex.Replace(body, @"`+\d+", string.Empty).Trim();
        var kind = docCommentId.Length > 0
            ? docCommentId[0] switch
            {
                'T' => "type",
                'M' => "method",
                'P' => "property",
                'F' => "field",
                'E' => "event",
                _ => "any",
            }
            : "any";
        return (body, kind);
    }

    // TODO: unify with RoslynSentinel.Engines.Core.Support.TestProjectDetector (same Microsoft.NET.Test.Sdk check, cached); it lives a layer up, so move it to Common and delete this copy
    private static bool IsTestProject(Project project)
    {
        var path = project.FilePath;
        if (path is null || !File.Exists(path))
        {
            return false;
        }

        try
        {
            return File.ReadAllText(path).Contains("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}

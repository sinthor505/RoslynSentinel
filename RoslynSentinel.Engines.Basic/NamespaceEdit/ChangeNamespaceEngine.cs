using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic.CopyAndObsolete;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Common.EditApplication;

namespace RoslynSentinel.Engines.Basic.NamespaceEdit;

/// <summary>
/// Plans a namespace change across a committed solution: composes the set overload of <see cref="CopyAndObsoleteCallerRewrite"/> (moved, not copied) into one
/// <see cref="CallerRewriteResult"/> after the checks that belong to the change itself (one target namespace per call, one namespace per file, every part of a
/// partial type in the set, valid namespace names) and adds the name-shadowing facts. Nothing is written and nothing is compiled here; the caller compiles the
/// candidate and applies it. A refusal is thrown as <see cref="RoslynSentinel.Common.ErrorVocabulary.EditRefusedException"/> with facts and options.
/// </summary>
public static class ChangeNamespaceEngine
{
    /// <summary>
    /// Plans the namespace change of the files named by <paramref name="request"/>, one <see cref="NamespaceMove"/> per file. Checks, in order (each a refusal with
    /// facts and options): every new namespace is a valid namespace name; the moves share one new namespace (<c>InvalidArgument</c>, the distinct targets listed);
    /// each file is a document of <paramref name="committed"/> and declares its top-level types in one namespace (<c>TargetIneligible</c>); every part of a partial
    /// type that moves is in the set (<c>TargetIneligible</c>, the missing parts listed). Then the shared core rewrites the set and its callers; its refusals
    /// (overlapping edits, a file shape the namespace swap cannot edit) are returned as they are. On success the result also carries the name-shadowing facts:
    /// a type that has the name of a segment of the new namespace and either sits in the namespace the segment is declared in, or is used by its simple name in a
    /// moved file (where the namespace segment would now be found first). The shadowing facts never refuse; the compile check of the caller is the backstop.
    /// </summary>
    // NOTE: compile rounds (CopyAndObsoleteMigration.MaxCompileRounds = 3): RunCoreAsync is tied to the copyAndObsolete source/destination pair and cannot be reused, so this plans a single pass; the tool's compile gate refuses a candidate that does not compile instead of retrying callers with forced Qualify mode.
    public static Task<CallerRewriteResult> PlanAsync(ChangeNamespaceRequest request, Solution committed, CancellationToken cancellationToken)
        => PlanMovesAsync(request.Moves, committed, [], request.AllowSeveralTargets, cancellationToken);

    // How many names a refusal or fact lists before it says "and N more".
    private const int MaxNamed = 10;

    /// <summary>
    /// Plans a namespace change for a file or a folder. <paramref name="path"/> is one document of <paramref name="committed"/>, or a folder: every document under it
    /// (subfolders included, no globs, <c>bin</c> and <c>obj</c> folders left out; a file that declares no top-level type, or declares its types only in the global namespace, is left out with a fact; a single named file in the global namespace moves). Exactly one of
    /// <paramref name="newNamespace"/> (one target for every file) and <paramref name="matchFolder"/> (each file gets <see cref="FolderNamespace.Expected"/>) must be given
    /// (<c>InvalidArgument</c> otherwise). A matchFolder set whose files expect different namespaces is planned as several targets in one change.
    /// The moves are then planned as in <see cref="PlanAsync(ChangeNamespaceRequest, Solution, CancellationToken)"/>; a path that is neither a document nor a folder holding
    /// documents is refused with the document lookup's not-found error.
    /// </summary>
    public static async Task<CallerRewriteResult> PlanAsync(FilePathWrapper path, string? newNamespace, bool matchFolder, Solution committed, CancellationToken cancellationToken)
    {
        var facts = new List<string>();
        var moves = new List<NamespaceMove>();
        await ExpandMovesAsync(path, newNamespace, matchFolder, committed, moves, facts, cancellationToken);

        // Several targets are legitimate here: matchFolder gives each file its own folder namespace, and newNamespace gives one target.
        return await PlanMovesAsync(moves, committed, facts, true, cancellationToken);
    }

    /// <summary>
    /// Plans several (file or folder, new namespace) mappings as one change: each path is expanded as in the single-path overload with its own fixed namespace, and all moves
    /// are planned together (several targets allowed), so the caller compiles and applies once. A file named by two mappings (a path given twice, or a file and a folder that
    /// holds it) is refused with <c>InvalidArgument</c>; every refusal of the single-path overload applies per mapping.
    /// </summary>
    public static async Task<CallerRewriteResult> PlanAsync(IReadOnlyList<(FilePathWrapper Path, string NewNamespace)> mappings, Solution committed, CancellationToken cancellationToken)
    {
        var facts = new List<string>();
        var moves = new List<NamespaceMove>();
        foreach (var (path, newNamespace) in mappings)
        {
            await ExpandMovesAsync(path, newNamespace, false, committed, moves, facts, cancellationToken);
        }

        var twice = moves.GroupBy(move => move.FilePath.Absolute, PathComparison.Comparer).FirstInOrderOrDefault(group => group.Count() > 1);
        if (twice is not null)
        {
            throw WriteRefusal.ToException(new ResultError(FailureCode.InvalidArgument,
                $"'{twice.Key}' is named by {twice.Count()} mappings (a path given twice, or a file and a folder that holds it), and one file gets one namespace. Options: name each file once; to give the files of one folder different namespaces, name those files instead of the folder."));
        }

        return await PlanMovesAsync(moves, committed, facts, true, cancellationToken);
    }

    // Expands one path into its moves, appended to allMoves with the facts of the expansion; a refusal is thrown.
    private static async Task ExpandMovesAsync(FilePathWrapper path, string? newNamespace, bool matchFolder, Solution committed, List<NamespaceMove> allMoves, List<string> allFacts, CancellationToken cancellationToken)
    {
        var hasNamespace = !string.IsNullOrWhiteSpace(newNamespace);
        if (hasNamespace == matchFolder)
        {
            throw WriteRefusal.ToException(new ResultError(FailureCode.InvalidArgument, hasNamespace
                ? "Both newNamespace and matchFolder were given, and they name two different targets. Options: pass newNamespace for one fixed namespace, or matchFolder for the namespace each file's folder gives."
                : "Neither newNamespace nor matchFolder was given, so the target namespace is unknown. Options: pass newNamespace for one fixed namespace, or matchFolder for the namespace each file's folder gives."));
        }

        var documents = ExpandDocuments(committed, path, out var isFolder, out var expandRefusal);
        if (documents is null)
        {
            throw WriteRefusal.ToException(expandRefusal!);
        }

        var facts = new List<string>();
        var moves = new List<NamespaceMove>();
        var globalFiles = new List<string>();
        foreach (var document in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var filePath = new FilePathWrapper(document.FilePath!);
            var found = await DeclaredNamespacesAsync(document, cancellationToken);
            if (found.Count == 0)
            {
                if (isFolder)
                {
                    facts.Add($"'{filePath.Absolute}' declares no top-level type, so it was left out of the namespace change.");
                    continue;
                }

                throw WriteRefusal.ToException(new ResultError(FailureCode.TargetIneligible,
                    $"'{filePath.Absolute}' declares no top-level type (class, struct, interface, enum, record or delegate), so there is no namespace to change. Options: name a file that declares one, or a folder."));
            }

            if (found.Count > 1)
            {
                throw WriteRefusal.ToException(MultiNamespaceRefusal(filePath, found));
            }

            // The global namespace is usually deliberate (an assembly-wide setup class), so a folder run does not move such a file.
            if (isFolder && found[0].Length == 0)
            {
                globalFiles.Add(filePath.Absolute);
                continue;
            }

            var target = matchFolder ? FolderNamespace.Expected(document.Project, filePath) : newNamespace!.Trim();
            if (target is null)
            {
                throw WriteRefusal.ToException(new ResultError(FailureCode.PreconditionNotMet,
                    $"Project '{document.Project.Name}' has no project file path, so the namespace its folders give '{filePath.Absolute}' cannot be derived. Options: pass newNamespace instead of matchFolder."));
            }

            moves.Add(new NamespaceMove(filePath, found[0], target));
        }

        if (moves.Count == 0 && globalFiles.Count > 0)
        {
            throw WriteRefusal.ToException(new ResultError(FailureCode.PreconditionNotMet,
                $"No file under '{path.Absolute}' was changed: {globalFiles.Count} file(s) declare their types in the global namespace, which a folder run leaves there ({Listed(globalFiles)}), and no other file declares a top-level type. Options: name one of those files itself to move it into a namespace."));
        }

        if (globalFiles.Count > 0)
        {
            facts.Add($"{globalFiles.Count} file(s) declare their types in the global namespace and were left there by this folder run: {Listed(globalFiles)}. A call that names one such file moves it.");
        }

        if (moves.Count == 0)
        {
            throw WriteRefusal.ToException(new ResultError(FailureCode.PreconditionNotMet,
                $"None of the {documents.Count} file(s) under '{path.Absolute}' declares a top-level type, so there is no namespace to change. Options: name a folder that holds types."));
        }

        allMoves.AddRange(moves);
        allFacts.AddRange(facts);
    }

    // The checks of the change itself, then the shared core, then the shadowing facts; leadFacts (from the expansion) come first in the result.
    private static async Task<CallerRewriteResult> PlanMovesAsync(IReadOnlyList<NamespaceMove> moves, Solution committed, List<string> leadFacts, bool allowSeveralTargets, CancellationToken cancellationToken)
    {
        var invalid = moves.Select(move => move.NewNamespace).Where(ns => ns.Length > 0 && !IsValidNamespaceName(ns)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (invalid.Count > 0)
        {
            throw WriteRefusal.ToException(new ResultError(FailureCode.InvalidArgument,
                $"The new namespace {Listed(invalid)} is not a valid namespace name: every dot-separated segment must be a C# identifier (a folder name with a space, a dash or a leading digit does not give one). Options: pass newNamespace with a valid name, or rename the folder."));
        }

        var targets = moves.GroupBy(move => move.NewNamespace, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal).ToList();
        if (targets.Count > 1 && !allowSeveralTargets)
        {
            var described = targets.Select(group => $"'{group.Key}' ({group.Count()} file(s), for example '{group.OrderBy(move => move.FilePath).FirstInOrder().FilePath.Absolute}')");
            throw WriteRefusal.ToException(new ResultError(FailureCode.InvalidArgument,
                $"The files expect {targets.Count} different namespaces: {string.Join(", ", described.Take(MaxNamed))}{(targets.Count > MaxNamed ? $" and {targets.Count - MaxNamed} more" : string.Empty)}. One call changes the files to one namespace. Options: call once per target namespace (one folder at a time), or pass newNamespace to give every file the same one."));
        }

        var active = new List<(NamespaceMove Move, Document Document)>();
        foreach (var move in moves.Where(move => !string.Equals(move.OldNamespace, move.NewNamespace, StringComparison.Ordinal)).OrderBy(move => move.FilePath))
        {
            var lookup = DocumentLookup.TryGetDocument(committed, move.FilePath);
            if (!lookup.TryGetDocument(out var document))
            {
                throw WriteRefusal.ToException(lookup.ToResultError());
            }

            var found = await DeclaredNamespacesAsync(document, cancellationToken);
            if (found.Count > 1)
            {
                throw WriteRefusal.ToException(MultiNamespaceRefusal(move.FilePath, found));
            }

            active.Add((move, document));
        }

        var partialRefusal = await CheckPartialTypesAsync(active, cancellationToken);
        if (partialRefusal is not null)
        {
            throw WriteRefusal.ToException(partialRefusal);
        }

        var result = await CopyAndObsoleteCallerRewrite.RewriteAsync(committed, moves, cancellationToken: cancellationToken);
        if (result.Refusal is { } rewriteRefusal)
        {
            throw WriteRefusal.ToException(rewriteRefusal);
        }

        var shadowing = await ShadowingFactsAsync(active, cancellationToken);
        var staleNames = await StaleNamesAsync(active, WithRewrites(committed, result.Files), cancellationToken);
        return result with { Notes = [.. leadFacts, .. result.Notes, .. shadowing], StaleNames = staleNames };
    }

    /// <summary><paramref name="solution"/> with the new text of every rewritten file, in memory only: what the sources look like once the plan is applied.</summary>
    public static Solution WithRewrites(Solution solution, IReadOnlyList<CallerFileRewrite> files)
    {
        foreach (var file in files)
        {
            foreach (var documentId in solution.GetDocumentIdsWithFilePath(file.FilePath.Absolute))
            {
                solution = solution.WithDocumentText(documentId, SourceText.From(file.NewText));
            }
        }

        return solution;
    }

    // The spellings the change made stale. Per moved top-level type: every dotted suffix of OldNamespace.Type that keeps a namespace segment, minus the suffixes of
    // the new name and minus anything that is still the full name of a type. Per vacated old namespace: the full namespace only.
    private static async Task<IReadOnlyList<QualifiedNameChange>> StaleNamesAsync(IReadOnlyList<(NamespaceMove Move, Document Document)> active, Solution changed, CancellationToken cancellationToken)
    {
        // NOTE: types moved out of the global namespace are not reported: their old name is the bare type name, which would match every unrelated use of the word.
        var named = active.Where(entry => entry.Move.OldNamespace.Length > 0).ToList();
        if (named.Count == 0)
        {
            return [];
        }

        var remainingTypes = new HashSet<string>(StringComparer.Ordinal);
        var remainingNamespaces = new HashSet<string>(StringComparer.Ordinal);
        foreach (var document in changed.Projects.SelectMany(project => project.Documents))
        {
            foreach (var (ns, name) in await TopLevelTypesAsync(document, cancellationToken))
            {
                remainingNamespaces.Add(ns);
                remainingTypes.Add(ns.Length == 0 ? name : $"{ns}.{name}");
            }
        }

        var stale = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (move, document) in named)
        {
            foreach (var (ns, name) in await TopLevelTypesAsync(document, cancellationToken))
            {
                var oldName = $"{ns}.{name}";
                if (!string.Equals(ns, move.OldNamespace, StringComparison.Ordinal) || remainingTypes.Contains(oldName))
                {
                    continue;
                }

                var newName = $"{move.NewNamespace}.{name}";
                var segments = oldName.Split('.');
                for (var i = 0; i < segments.Length - 1; i++)
                {
                    var suffix = string.Join('.', segments.Skip(i));
                    var stillValid = remainingTypes.Contains(suffix)
                        || string.Equals(newName, suffix, StringComparison.Ordinal)
                        || newName.EndsWith("." + suffix, StringComparison.Ordinal);
                    if (!stillValid)
                    {
                        stale.TryAdd(suffix, newName);
                    }
                }
            }

            var below = move.OldNamespace + ".";
            if (!remainingNamespaces.Any(ns => string.Equals(ns, move.OldNamespace, StringComparison.Ordinal) || ns.StartsWith(below, StringComparison.Ordinal)))
            {
                stale.TryAdd(move.OldNamespace, move.NewNamespace);
            }
        }

        return stale.Select(entry => new QualifiedNameChange(entry.Key, entry.Value)).ToList();
    }

    // The namespace and name of every top-level type and delegate the document declares.
    private static async Task<List<(string Namespace, string Name)>> TopLevelTypesAsync(Document document, CancellationToken cancellationToken)
    {
        if (await document.GetSyntaxRootAsync(cancellationToken) is not { } root)
        {
            return [];
        }

        var types = new List<(string Namespace, string Name)>();
        foreach (var node in root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax))
        {
            var name = node switch
            {
                BaseTypeDeclarationSyntax type => type.Identifier.ValueText,
                DelegateDeclarationSyntax callback => callback.Identifier.ValueText,
                _ => null,
            };
            if (name is not null)
            {
                types.Add((CopyAndObsoleteEdits.DeclaredNamespace(node), name));
            }
        }

        return types;
    }

    // The documents the path names: one document, or every document under the folder (null with the refusal when it names neither).
    private static List<Document>? ExpandDocuments(Solution committed, FilePathWrapper path, out bool isFolder, out ResultError? refusal)
    {
        isFolder = false;
        refusal = null;
        var lookup = DocumentLookup.TryGetDocument(committed, path);
        if (lookup.TryGetDocument(out var single))
        {
            return [single];
        }

        if (lookup.Status == DocumentLookupStatus.Ambiguous || string.IsNullOrWhiteSpace(path.Absolute))
        {
            refusal = lookup.ToResultError();
            return null;
        }

        var separator = Path.DirectorySeparatorChar;
        var folder = path.Absolute.TrimEnd(separator) + separator;
        var candidates = new List<Document>();
        foreach (var project in committed.Projects)
        {
            foreach (var document in project.Documents)
            {
                if (document.FilePath is { Length: > 0 } filePath
                    && filePath.StartsWith(folder, PathComparison.Comparison)
                    && !filePath[folder.Length..].Split(separator).SkipLast(1).Any(segment => segment.Equals("obj", StringComparison.OrdinalIgnoreCase) || segment.Equals("bin", StringComparison.OrdinalIgnoreCase)))
                {
                    candidates.Add(document);
                }
            }
        }

        var documents = candidates
            .GroupBy(document => document.FilePath!, PathComparison.Comparer)
            .Select(group => group.FirstInOrder())
            .OrderBy(document => document.FilePath, PathComparison.Comparer)
            .ToList();
        if (documents.Count == 0)
        {
            refusal = lookup.ToResultError();
            return null;
        }

        isFolder = true;
        return documents;
    }

    // The distinct namespaces the document's top-level types (and delegates) are declared in, ordinal-sorted; empty when it declares none.
    public static async Task<List<string>> DeclaredNamespacesAsync(Document document, CancellationToken cancellationToken)
    {
        if (await document.GetSyntaxRootAsync(cancellationToken) is not { } root)
        {
            return [];
        }

        return root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
            .Where(node => node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)
            .Select(CopyAndObsoleteEdits.DeclaredNamespace)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static ResultError MultiNamespaceRefusal(FilePathWrapper file, IReadOnlyList<string> found)
        => new(FailureCode.TargetIneligible,
            $"'{file.Absolute}' declares its top-level types in {found.Count} namespaces ({string.Join(", ", found.Select(ns => ns.Length == 0 ? "the global namespace" : $"'{ns}'"))}), and a namespace change gives all of a file's types one namespace. Options: split the file so each part sits in one namespace, or leave the file out of the namespace change.");

    // A partial type that moves needs every one of its parts in the set: the parts must share one namespace.
    private static async Task<ResultError?> CheckPartialTypesAsync(IReadOnlyList<(NamespaceMove Move, Document Document)> active, CancellationToken cancellationToken)
    {
        var inSet = new HashSet<string>(active.Select(entry => entry.Move.FilePath.Absolute), PathComparison.Comparer);
        var missing = new List<(string Type, string Part)>();
        foreach (var (_, document) in active)
        {
            if (await document.GetSyntaxRootAsync(cancellationToken) is not { } root || await document.GetSemanticModelAsync(cancellationToken) is not { } model)
            {
                continue;
            }

            foreach (var declaration in root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<BaseTypeDeclarationSyntax>())
            {
                if (!declaration.Modifiers.Any(SyntaxKind.PartialKeyword) || model.GetDeclaredSymbol(declaration, cancellationToken) is not { } symbol)
                {
                    continue;
                }

                foreach (var reference in symbol.DeclaringSyntaxReferences)
                {
                    if (reference.SyntaxTree.FilePath is { Length: > 0 } part && !inSet.Contains(part))
                    {
                        missing.Add((symbol.ToDisplayString(), part));
                    }
                }
            }
        }

        if (missing.Count == 0)
        {
            return null;
        }

        var types = missing.Select(entry => entry.Type).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var parts = missing.Select(entry => entry.Part).Distinct(PathComparison.Comparer).Order(PathComparison.Comparer).ToList();
        return new ResultError(FailureCode.TargetIneligible,
            $"The partial type(s) {Listed(types)} have {parts.Count} part(s) outside the namespace change: {Listed(parts)}. A partial type's parts must all sit in one namespace, so moving some of them cannot compile. Options: include the missing parts (name their common folder), or leave the files that hold the other parts out as well.");
    }

    // Name shadowing, as facts only. For each segment of the new namespace: (a) a type of that name in the namespace the segment is declared in, and (b) a type outside
    // the new namespace's chain that a moved file uses by that simple name (the namespace segment is found before a using directive, so it would bind there).
    // A type declared in any moved file (of any target group) is never reported as shadowed: it moves with the change, so its place in the old namespaces is not a clash.
    private static async Task<List<string>> ShadowingFactsAsync(IReadOnlyList<(NamespaceMove Move, Document Document)> active, CancellationToken cancellationToken)
    {
        var allMovedPaths = new HashSet<string>(active.Select(entry => entry.Move.FilePath.Absolute), PathComparison.Comparer);
        var shadows = new List<string>();
        foreach (var group in active.GroupBy(entry => entry.Move.NewNamespace, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            await AddShadowingFactsForTargetAsync(group.Key, group.ToList(), allMovedPaths, shadows, cancellationToken);
        }

        var distinct = shadows.Distinct(StringComparer.Ordinal).ToList();
        if (distinct.Count > MaxNamed)
        {
            var omitted = distinct.Count - MaxNamed;
            distinct = distinct.Take(MaxNamed).ToList();
            distinct.Add($"{omitted} more name-shadowing observation(s) were left out of this list.");
        }

        return distinct;
    }

    // The shadowing observations for the moves that share one new namespace.
    private static async Task AddShadowingFactsForTargetAsync(string target, IReadOnlyList<(NamespaceMove Move, Document Document)> active, HashSet<string> memberPaths, List<string> shadows, CancellationToken cancellationToken)
    {
        var segments = target.Split('.');
        var segmentNames = new HashSet<string>(segments, StringComparer.Ordinal);
        var chain = new HashSet<string>(StringComparer.Ordinal) { string.Empty };
        for (var i = 1; i <= segments.Length; i++)
        {
            chain.Add(string.Join('.', segments.Take(i)));
        }

        foreach (var project in active.Select(entry => entry.Document.Project).DistinctBy(project => project.Id))
        {
            if (await project.GetCompilationAsync(cancellationToken) is not { } compilation)
            {
                continue;
            }

            var parent = compilation.GlobalNamespace;
            for (var i = 0; i < segments.Length; i++)
            {
                if (parent.GetTypeMembers(segments[i]).AnyOneOrDefault() is { } clash
                    && !clash.DeclaringSyntaxReferences.Any(reference => memberPaths.Contains(reference.SyntaxTree.FilePath)))
                {
                    var where = i == 0 ? "the global namespace" : $"'{string.Join('.', segments.Take(i))}'";
                    shadows.Add($"Name shadowing: '{clash.ToDisplayString()}' is a type in {where}, and the new namespace '{target}' also gives '{segments[i]}' there as a namespace; code in {where} that writes '{segments[i]}.' would bind to the namespace.");
                }

                INamespaceSymbol? next = null;
                foreach (var candidate in parent.GetNamespaceMembers())
                {
                    if (string.Equals(candidate.Name, segments[i], StringComparison.Ordinal))
                    {
                        next = candidate;
                        break;
                    }
                }
                if (next is null)
                {
                    break;
                }

                parent = next;
            }
        }

        foreach (var (move, document) in active)
        {
            if (await document.GetSyntaxRootAsync(cancellationToken) is not { } root || await document.GetSemanticModelAsync(cancellationToken) is not { } model)
            {
                continue;
            }

            var uses = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var name in root.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (!segmentNames.Contains(name.Identifier.ValueText) || IsQualifiedRight(name) || name.Ancestors().OfType<UsingDirectiveSyntax>().Any())
                {
                    continue;
                }

                if (model.GetSymbolInfo(name, cancellationToken).Symbol is not INamedTypeSymbol { ContainingType: null } type
                    || !string.Equals(type.Name, name.Identifier.ValueText, StringComparison.Ordinal)
                    || chain.Contains(type.ContainingNamespace.IsGlobalNamespace ? string.Empty : type.ContainingNamespace.ToDisplayString())
                    || type.DeclaringSyntaxReferences.Any(reference => memberPaths.Contains(reference.SyntaxTree.FilePath)))
                {
                    continue;
                }

                var key = type.ToDisplayString();
                uses[key] = uses.GetValueOrDefault(key) + 1;
            }

            foreach (var (typeName, count) in uses)
            {
                shadows.Add($"Name shadowing: '{move.FilePath.Absolute}' uses the type '{typeName}' by its simple name {count} time(s); in the new namespace '{target}' that name is found as a namespace segment first, so the reference would bind to the namespace.");
            }
        }

    }

    private static bool IsQualifiedRight(SimpleNameSyntax name) => name.Parent switch
    {
        QualifiedNameSyntax qualified => qualified.Right == name,
        MemberAccessExpressionSyntax access => access.Name == name,
        AliasQualifiedNameSyntax alias => alias.Name == name,
        MemberBindingExpressionSyntax => true,
        _ => false,
    };

    private static bool IsValidNamespaceName(string ns)
        => ns.Split('.').All(segment => SyntaxFacts.IsValidIdentifier(segment) && SyntaxFacts.GetKeywordKind(segment) == SyntaxKind.None);

    // The items quoted and comma-joined, capped at MaxNamed with a count of the rest.
    private static string Listed(IReadOnlyList<string> items)
        => string.Join(", ", items.Take(MaxNamed).Select(item => $"'{item}'")) + (items.Count > MaxNamed ? $" and {items.Count - MaxNamed} more" : string.Empty);
}

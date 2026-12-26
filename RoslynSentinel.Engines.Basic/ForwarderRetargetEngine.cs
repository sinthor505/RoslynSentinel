using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.CopyAndObsolete;
using RoslynSentinel.Engines.Basic.Extraction;
using RoslynSentinel.Engines.Basic.TestRefactor;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Engines.Basic;

public sealed class ForwarderRetargetEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public ForwarderRetargetEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    public async Task<ForwarderRetargetResult> RetargetAsync(FilePathWrapper filePath, string className, IReadOnlyList<string>? memberNames, Dictionary<string, string>? callSiteFixups, IReadOnlyDictionary<string, string>? introduceInitializers, bool removeForwarders, bool deriveInitializers = false, IReadOnlyDictionary<string, string>? propertyAccessors = null, CancellationToken cancellationToken = default)
    {
        var accessors = NormalizeAccessors(propertyAccessors);
        var original = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var solutionRoot = _workspaceManager.GetSolutionRoot();
        var document = DocumentLookup.RequireDocument(original, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (root is null || semanticModel is null)
        {
            throw MemberRefactoringNotFound.Class(className, null, filePath.Absolute);
        }

        // RequireClass throws AmbiguousTargetException (listing each candidate) when several classes share the name; it collapses
        // partial parts to the first, so a partial class reaches the DeclaringSyntaxReferences guard below instead of being ambiguous.
        var classDeclaration = NameTargetLookup.RequireClass(root, className, filePath);
        if (semanticModel.GetDeclaredSymbol(classDeclaration, cancellationToken) is not INamedTypeSymbol oldClass)
        {
            throw MemberRefactoringNotFound.Class(className, root, filePath.Absolute);
        }

        // Guard: ForwarderShapeReader.Read scans one declaration, so a partial class is refused rather than half-read.
        if (oldClass.DeclaringSyntaxReferences.Length > 1)
        {
            throw new TargetIneligibleException($"Class '{className}' is declared in {oldClass.DeclaringSyntaxReferences.Length} parts (partial); forwarder retargeting reads a single declaration. Options: a class declared in one part.");
        }

        var read = ForwarderShapeReader.Read(semanticModel, classDeclaration, memberNames);
        var refusedMembers = new List<string>(read.RefusedMembers);
        var properties = read.Properties;
        if (removeForwarders && properties.Count > 0)
        {
            // Properties are never removed: the property part of the call is refused, not silently skipped.
            refusedMembers.AddRange(properties.Select(p => ForwarderRefusal.Describe(p.Symbol.Name, ForwarderRefusal.PropertyNotRemovable)));
            properties = Array.Empty<ForwarderProperty>();
        }
        else
        {
            refusedMembers.AddRange(properties
                .Where(p => !accessors.ContainsKey(p.Symbol.Name) && !(p.ReceiverKind == ForwarderReceiverKind.StaticType && p.Symbol.IsStatic))
                .Select(p => ForwarderRefusal.Describe(p.Symbol.Name, ForwarderRefusal.MissingAccessor(p.HolderName ?? p.TargetType.Name))));
        }

        refusedMembers.AddRange(accessors.Keys
            .Where(key => read.Properties.All(p => p.Symbol.Name != key))
            .Select(key => ForwarderRefusal.Describe(key, ForwarderRefusal.AccessorEntryWithoutProperty)));
        if (read.Forwarders.Count == 0 && properties.Count == 0)
        {
            // With memberNames omitted the reader selects every delegating or [Obsolete] method: those names are the verified retry.
            var selectable = memberNames is null ? read.Forwarders : ForwarderShapeReader.Read(semanticModel, classDeclaration, null).Forwarders;
            // The class's real property forwarders (read with every property named): the names a propertyAccessors retry can use.
            var propertyNames = classDeclaration.Members.OfType<PropertyDeclarationSyntax>().Select(p => p.Identifier.ValueText).Distinct(StringComparer.Ordinal).ToList();
            var selectableProperties = propertyNames.Count == 0 ? Array.Empty<ForwarderProperty>() : ForwarderShapeReader.Read(semanticModel, classDeclaration, propertyNames).Properties;
            throw NoForwardersFound(className, filePath, memberNames, refusedMembers, selectable.Select(f => f.Symbol.Name).Distinct(StringComparer.Ordinal).ToList(), selectableProperties.Select(p => p.Symbol.Name).ToList());
        }

        cancellationToken.ThrowIfCancellationRequested();
        IntroductionResult? introduction = null;
        if (introduceInitializers is { Count: > 0 } || deriveInitializers)
        {
            // With deriveInitializers the introducer runs even without templates: each holder's initializer is then derived from its own initialization source.
            introduction = await FixtureFieldIntroducer.PlanAsync(original, solutionRoot, oldClass, read.Forwarders, introduceInitializers ?? new Dictionary<string, string>(), callSiteFixups, deriveInitializers, cancellationToken);
        }

        var plans = introduction?.Plans ?? Array.Empty<IntroductionPlan>();
        var retarget = await ForwarderSiteRetargeter.RetargetAsync(original, solutionRoot, oldClass, read.Forwarders, properties, accessors, callSiteFixups, plans, cancellationToken);

        // Merge: introducer edits win; an overlapping site edit is dropped, reported OverlappingEdit and removed from Retargeted.
        var dropped = new List<SiteEdit>();
        var keptEdits = KeepNonOverlapping(retarget.Edits, introduction?.Edits, dropped);
        var overlapRows = new List<UnresolvedSite>();
        foreach (var edit in dropped)
        {
            overlapRows.Add(await OverlapRowAsync(original, edit, cancellationToken));
        }

        var editMap = BuildEditMap(introduction?.Edits, keptEdits);
        var afterRetarget = await ApplyEditsAsync(original, editMap, cancellationToken);
        var touchedFiles = TouchedFiles(original, editMap.Keys, solutionRoot);

        cancellationToken.ThrowIfCancellationRequested();
        var cleanup = await ForwarderCleanup.RunAsync(afterRetarget, _workspaceManager, filePath, className, memberNames, touchedFiles, removeForwarders, cancellationToken);
        var changes = await ExtractionSolutionOps.DiffAsync(original, cleanup.Solution, solutionRoot, cancellationToken);

        var retargeted = keptEdits.Select(e => e.Row).OrderBy(r => r.FilePath, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Line).ToList();
        var unresolved = MergeUnresolved(retarget.Unresolved, introduction?.Refused ?? Array.Empty<UnresolvedSite>(), overlapRows);
        // A property forwarder is never marked [Obsolete] or removed; it is reported kept, with the unresolved sites that still use it.
        var dispositions = new List<ForwarderDisposition>(cleanup.Forwarders);
        foreach (var property in properties)
        {
            var propertyName = property.Symbol.Name;
            var remaining = unresolved.Count(u => u.CallExpression == propertyName || u.CallExpression.EndsWith("." + propertyName, StringComparison.Ordinal));
            dispositions.Add(new ForwarderDisposition(propertyName, property.TargetType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), remaining > 0 ? ForwarderDispositionKind.KeptUnresolvedCallers : ForwarderDispositionKind.KeptRemovalNotRequested, remaining, false));
        }

        return new ForwarderRetargetResult(changes, retargeted, unresolved, dispositions, refusedMembers, introduction?.Introduced ?? Array.Empty<IntroducedField>(), cleanup.RemovedHolderFields, cleanup.RemovedForwarders, cleanup.RemovedReceiverFields);
    }

    // Trims keys and values and refuses any value that is not identifier(.identifier)*; the compile check later proves the path is accessible and typed right.
    private static Dictionary<string, string> NormalizeAccessors(IReadOnlyDictionary<string, string>? propertyAccessors)
    {
        var accessors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (propertyAccessors is null)
        {
            return accessors;
        }

        foreach (var pair in propertyAccessors)
        {
            var key = pair.Key.Trim();
            var text = (pair.Value ?? string.Empty).Trim();
            if (text.Length == 0 || !text.Split('.').All(part => SyntaxFacts.IsValidIdentifier(part) && SyntaxFacts.GetKeywordKind(part) == SyntaxKind.None))
            {
                throw new InvalidArgumentException(ForwarderRefusal.BadAccessorText(key, text));
            }

            accessors[key] = text;
        }

        return accessors;
    }

    private static TargetIneligibleException NoForwardersFound(string className, FilePathWrapper filePath, IReadOnlyList<string>? memberNames, IReadOnlyList<string> refusedMembers, IReadOnlyList<string> selectableMethodNames, IReadOnlyList<string> selectablePropertyNames)
    {
        var checkedText = memberNames is { Count: > 0 }
            ? "members requested: " + string.Join(", ", memberNames)
            : "every delegating method and every [Obsolete] method of the class";
        var message = $"Class '{className}' in '{System.IO.Path.GetFileName(filePath.Absolute)}' has no member to retarget (checked {checkedText}).";
        if (refusedMembers.Count > 0)
        {
            message += " Refused members, each with its cause: " + string.Join("; ", refusedMembers) + ".";
        }

        message += " Recognised forwarder shapes: a method whose body delegates to '_field.M(...)', 'this._field.M(...)' or a static 'Type.M(...)' call, and a method carrying [Obsolete].";
        message += selectableMethodNames.Count > 0
            ? " Options: memberNames naming " + string.Join(", ", selectableMethodNames.Select(n => "'" + n + "'")) + " (methods of that class this tool can retarget), or omit memberNames to select all of them."
            : $" Class '{className}' has no delegating method and no [Obsolete] method, so there is nothing for this tool to retarget in it.";
        if (selectablePropertyNames.Count > 0)
        {
            var first = selectablePropertyNames[0];
            message += " Property forwarders of this class: " + string.Join(", ", selectablePropertyNames.Select(n => "'" + n + "'")) + ". Options: memberNames naming them with propertyAccessors, e.g. propertyAccessors: {\"" + first + "\": \"<public accessor path on the old class>\"}.";
        }

        return new TargetIneligibleException(message);
    }

    private static bool SpansOverlap(TextSpan left, TextSpan right)
    {
        // A zero-width insert overlaps another edit only strictly inside its span; at a boundary it does not.
        // Two inserts at one position have no defined order, so they count as overlapping.
        if (left.IsEmpty && right.IsEmpty)
        {
            return left.Start == right.Start;
        }

        if (left.IsEmpty)
        {
            return left.Start > right.Start && left.Start < right.End;
        }

        if (right.IsEmpty)
        {
            return right.Start > left.Start && right.Start < left.End;
        }

        return left.Start < right.End && right.Start < left.End;
    }

    private static List<SiteEdit> KeepNonOverlapping(IReadOnlyList<SiteEdit> siteEdits, IReadOnlyDictionary<DocumentId, IReadOnlyList<TextChange>>? introducerEdits, List<SiteEdit> dropped)
    {
        // Introducer edits always win; of two overlapping site edits the earlier one in position order is kept.
        var kept = new List<SiteEdit>();
        var occupied = new Dictionary<DocumentId, List<TextSpan>>();
        if (introducerEdits is not null)
        {
            foreach (var pair in introducerEdits)
            {
                occupied[pair.Key] = pair.Value.Select(c => c.Span).ToList();
            }
        }

        foreach (var edit in siteEdits.OrderBy(e => e.Change.Span.Start).ThenBy(e => e.Change.Span.End))
        {
            if (!occupied.TryGetValue(edit.DocumentId, out var spans))
            {
                spans = new List<TextSpan>();
                occupied[edit.DocumentId] = spans;
            }

            if (spans.Any(s => SpansOverlap(s, edit.Change.Span)))
            {
                dropped.Add(edit);
                continue;
            }

            spans.Add(edit.Change.Span);
            kept.Add(edit);
        }

        return kept;
    }

    private static async Task<UnresolvedSite> OverlapRowAsync(Solution original, SiteEdit edit, CancellationToken cancellationToken)
    {
        // The Retargeted row carries no call expression, so recover it the way the retargeter built it:
        // the member access whose receiver/qualifier is the edited span, else the bare name at that position.
        var callExpression = edit.Row.OldText;
        var document = original.GetDocument(edit.DocumentId);
        if (document is not null && await document.GetSyntaxRootAsync(cancellationToken) is { } root)
        {
            var span = edit.Change.Span;
            var memberAccess = root.FindNode(span, findInsideTrivia: true).AncestorsAndSelf().OfType<MemberAccessExpressionSyntax>().FirstInOrderOrDefault(a => a.Expression.Span == span);
            if (memberAccess is not null)
            {
                callExpression = memberAccess.ToString();
            }
            else if (root.FindToken(span.Start, findInsideTrivia: true).Parent?.AncestorsAndSelf().OfType<SimpleNameSyntax>().FirstInOrderOrDefault() is { } name)
            {
                callExpression = name.ToString();
            }
        }

        return new UnresolvedSite(edit.Row.FilePath, edit.Row.Line, callExpression, RetargetRefusalReason.OverlappingEdit, Array.Empty<string>());
    }

    private static Dictionary<DocumentId, List<TextChange>> BuildEditMap(IReadOnlyDictionary<DocumentId, IReadOnlyList<TextChange>>? introducerEdits, IReadOnlyList<SiteEdit> keptEdits)
    {
        var byDocument = new Dictionary<DocumentId, List<TextChange>>();
        if (introducerEdits is not null)
        {
            foreach (var pair in introducerEdits)
            {
                if (pair.Value.Count > 0)
                {
                    byDocument[pair.Key] = new List<TextChange>(pair.Value);
                }
            }
        }

        foreach (var edit in keptEdits)
        {
            if (!byDocument.TryGetValue(edit.DocumentId, out var changes))
            {
                changes = new List<TextChange>();
                byDocument[edit.DocumentId] = changes;
            }

            changes.Add(edit.Change);
        }

        return byDocument;
    }

    private static async Task<Solution> ApplyEditsAsync(Solution original, Dictionary<DocumentId, List<TextChange>> editMap, CancellationToken cancellationToken)
    {
        // Every change is expressed on the original text, so they are applied in one WithChanges call per document.
        var solution = original;
        foreach (var pair in editMap)
        {
            var document = original.GetDocument(pair.Key) ?? throw new InvalidOperationException("A retarget edit names a document that is not part of the solution.");
            var text = await document.GetTextAsync(cancellationToken);
            var ordered = pair.Value.OrderBy(c => c.Span.Start).ThenBy(c => c.Span.Length).ToList();
            solution = solution.WithDocumentText(pair.Key, text.WithChanges(ordered));
        }

        return solution;
    }

    private static List<FilePathWrapper> TouchedFiles(Solution original, IEnumerable<DocumentId> documentIds, string? solutionRoot)
    {
        var files = new List<FilePathWrapper>();
        foreach (var id in documentIds)
        {
            if (original.GetDocument(id)?.FilePath is { } path)
            {
                var wrapper = new FilePathWrapper(path, solutionRoot);
                if (!files.Contains(wrapper))
                {
                    files.Add(wrapper);
                }
            }
        }

        return files;
    }

    private static List<UnresolvedSite> MergeUnresolved(IReadOnlyList<UnresolvedSite> retargeterRows, IReadOnlyList<UnresolvedSite> introducerRows, IReadOnlyList<UnresolvedSite> overlapRows)
    {
        // De-duplicated on (FilePath, Line, CallExpression); an introducer refusal replaces the retargeter's NoCandidateIntroducible row for the same site.
        var byKey = new Dictionary<string, UnresolvedSite>(StringComparer.Ordinal);
        static string KeyOf(UnresolvedSite site) => site.FilePath.ToUpperInvariant() + "\n" + site.Line + "\n" + site.CallExpression;

        foreach (var row in retargeterRows)
        {
            byKey.TryAdd(KeyOf(row), row);
        }

        foreach (var row in introducerRows)
        {
            var key = KeyOf(row);
            if (!byKey.TryGetValue(key, out var existing) || existing.Reason == RetargetRefusalReason.NoCandidateIntroducible)
            {
                byKey[key] = row;
            }
        }

        foreach (var row in overlapRows)
        {
            byKey.TryAdd(KeyOf(row), row);
        }

        return byKey.Values.OrderBy(r => r.FilePath, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Line).ThenBy(r => r.CallExpression, StringComparer.Ordinal).ToList();
    }
}

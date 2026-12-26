using System.Text.RegularExpressions;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>
/// Turns a post-write <see cref="DiagnosticReport"/> into guidance a model can act on directly,
/// instead of a raw diagnostics dump. Models that hit a generic "here are the new compiler errors"
/// message have been observed pattern-matching the wrong fix category (e.g. adding a `using` for a
/// CS0103 that's actually a missing `ClassName.` qualifier) and then repeating that wrong fix under
/// slightly different framing rather than re-reading the diagnostic. For known diagnostic IDs this
/// adds a targeted hint and symbol-search candidates (CS0103 unresolved names, CS0117/CS1061
/// missing members); anything unrecognized falls through to the plain diagnostics text so nothing
/// regresses for codes not taught yet. CS0122 (inaccessible due to protection level) additionally
/// states the member's current accessibility and the caller's enclosing type directly, rather than
/// leaving the model to infer accessibility from the absence of an error. CS0101/CS0111 (duplicate
/// namespace member / duplicate member signature) name the real file the colliding symbol is
/// already declared in -> these fire when CreateFile/ApplyDiff targets a wrong-but-plausible path
/// for a file that already exists elsewhere in the same project, and without the real path the
/// model has no way to distinguish "you introduced a genuine duplicate" from "you guessed the
/// wrong path for an existing file" (see docs/current/project_readfile_createfile_path_inconsistency_bug.md).
/// </summary>
public static class CompilerErrorLookupHelper
{
    private static readonly Regex Cs0103NameRegex = new(@"The name '([^']+)' does not exist in the current context", RegexOptions.Compiled);
    private static readonly Regex MissingMemberRegex = new(@"'([^']+)' does not contain a definition for '([^']+)'", RegexOptions.Compiled);
    private static readonly Regex Cs0122InaccessibleRegex = new(@"'([^']+)' is inaccessible due to its protection level", RegexOptions.Compiled);
    private static readonly Regex Cs0101DuplicateNamespaceMemberRegex = new(@"The namespace '([^']+)' already contains a definition for '([^']+)'", RegexOptions.Compiled);
    private static readonly Regex Cs0111DuplicateMemberRegex = new(@"Type '([^']+)' already defines a member called '([^']+)'", RegexOptions.Compiled);
    private static readonly Regex Cs0102DuplicateTypeMemberRegex = new(@"The type '([^']+)' already contains a definition for '([^']+)'", RegexOptions.Compiled);
    private static readonly Regex Cs0266ConvertRegex = new(@"Cannot implicitly convert type '([^']+)' to '([^']+)'", RegexOptions.Compiled);
    private static readonly Regex AccessModifierRegex = new(@"\b(public|private|protected|internal)\b", RegexOptions.Compiled);
    private static readonly Regex Cs0737NotPublicRegex = new(@"'([^']+)' cannot implement an interface member because it is not public", RegexOptions.Compiled);

    /// <summary>
    /// Replacement text for a misspelled name when the near-miss name display is Hide.
    /// </summary>
    internal const string HiddenName = "(name omitted)";

    /// <summary>
    /// Returns the misspelled name a CS0117, CS1061 or CS0103 diagnostic reports, or null when the ID
    /// is not one of these or the message does not match its pattern.
    /// </summary>
    public static string? WrongNameOf(DiagnosticInfo diagnostic)
    {
        if (diagnostic.Id is "CS0117" or "CS1061")
        {
            var match = MissingMemberRegex.Match(diagnostic.Message);
            return match.Success ? match.Groups[2].Value : null;
        }

        if (diagnostic.Id == "CS0103")
        {
            var match = Cs0103NameRegex.Match(diagnostic.Message);
            return match.Success ? match.Groups[1].Value : null;
        }

        return null;
    }

    /// <summary>
    /// Replaces each whole-word, ordinal, case-sensitive occurrence of <paramref name="wrongName"/> in
    /// <paramref name="text"/> with <see cref="HiddenName"/>. Returns <paramref name="text"/> unchanged
    /// when <paramref name="wrongName"/> is empty.
    /// </summary>
    public static string HideName(string text, string wrongName)
    {
        if (wrongName.Length == 0)
        {
            return text;
        }

        return Regex.Replace(text, @"\b" + Regex.Escape(wrongName) + @"\b", HiddenName);
    }

    /// <summary>
    /// Safety net applied after the explicit rewording: under NearMissNameDisplay.Hide, removes the
    /// misspelled name from the hint. Returns <paramref name="hint"/> unchanged otherwise.
    /// </summary>
    private static string HideNameInHint(DiagnosticInfo diagnostic, string hint)
    {
        if (RoslynSentinel.Engines.Core.Snippets.NearMissOptions.NameDisplay != RoslynSentinel.Engines.Core.Snippets.NearMissNameDisplay.Hide)
        {
            return hint;
        }

        var wrongName = WrongNameOf(diagnostic);
        return string.IsNullOrEmpty(wrongName) ? hint : HideName(hint, wrongName);
    }

    /// <summary>
    /// Header text of a single or grouped diagnostic. Under NearMissNameDisplay.Hide the misspelled name is removed
    /// from the message, the quoted source line and the expression line, and the corrected line (when one can be
    /// built) replaces the quoted source line. Under Show, or for an ID that carries no misspelled name, the values
    /// come back unchanged.
    /// </summary>
    private static async Task<(string Message, string? SourceLine, string? SpanText)> HeaderPartsAsync(
        DiagnosticInfo diagnostic,
        SymbolNavigationEngine symbolNavigationEngine,
        CancellationToken cancellationToken)
    {
        var wrongName = WrongNameOf(diagnostic);
        if (RoslynSentinel.Engines.Core.Snippets.NearMissOptions.NameDisplay != RoslynSentinel.Engines.Core.Snippets.NearMissNameDisplay.Hide
            || string.IsNullOrEmpty(wrongName))
        {
            return (diagnostic.Message, diagnostic.SourceLine, diagnostic.SpanText);
        }

        var message = HideName(diagnostic.Message, wrongName);

        string? sourceLine = diagnostic.SourceLine;
        if (await FindCorrectedLineAsync(diagnostic, symbolNavigationEngine, cancellationToken) is { } correctedLine)
        {
            sourceLine = correctedLine;
        }
        else if (!string.IsNullOrEmpty(diagnostic.SourceLine))
        {
            sourceLine = HideName(diagnostic.SourceLine, wrongName);
        }

        // The original texts decide the omission, as in DescribeAsync: a span equal to its source line stays omitted.
        string? spanText = string.IsNullOrEmpty(diagnostic.SpanText)
            || string.Equals(diagnostic.SpanText, diagnostic.SourceLine, StringComparison.Ordinal)
            ? null
            : HideName(diagnostic.SpanText, wrongName);

        return (message, sourceLine, spanText);
    }

    /// <summary>
    /// The rejected source line with the misspelled name replaced by the closest existing name, or null when no name
    /// is close, the line has no use of the name, the ID is not CS0117, CS1061 or CS0103, or the lookup fails.
    /// </summary>
    private static async Task<string?> FindCorrectedLineAsync(
        DiagnosticInfo diagnostic,
        SymbolNavigationEngine symbolNavigationEngine,
        CancellationToken cancellationToken)
    {
        try
        {
            if (diagnostic.Id is "CS0117" or "CS1061")
            {
                var match = MissingMemberRegex.Match(diagnostic.Message);
                if (!match.Success)
                {
                    return null;
                }

                var memberName = match.Groups[2].Value;

                var simpleTypeName = match.Groups[1].Value.Split('.').LastInOrder().Split('<').FirstInOrder();
                var memberNames = await LocateVisibleMemberNamesAsync(simpleTypeName, symbolNavigationEngine, cancellationToken);

                var closestMember = CorrectedLineHint.FindClosest(memberName, memberNames);
                return closestMember == null
                    ? null
                    : CorrectedLineHint.RewriteLine(diagnostic.SourceLine, memberName, closestMember, diagnostic.StartColumn, memberAccess: true);
            }

            if (diagnostic.Id == "CS0103")
            {
                var match = Cs0103NameRegex.Match(diagnostic.Message);
                if (!match.Success)
                {
                    return null;
                }

                var name = match.Groups[1].Value;
                var namesInScope = await symbolNavigationEngine.GetNamesInScopeAsync(
                    diagnostic.FilePath, diagnostic.StartLine, diagnostic.StartColumn, cancellationToken);
                var closestName = CorrectedLineHint.FindClosest(name, namesInScope);
                return closestName == null
                    ? null
                    : CorrectedLineHint.RewriteLine(diagnostic.SourceLine, name, closestName, diagnostic.StartColumn, memberAccess: false);
            }

            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The corrected line is an extra; a lookup failure falls back to the hidden source line.
            return null;
        }
    }

    // renamedAwayNames: names the edit renamed away; a CS0103 for one of them is explained by the edit-impact attribution, so DescribeCs0103Async drops the typo/closest-name text.
    // isBatchEdit: the report comes from a batchEdits call; a CS1501/CS7036 then gets the callee-declaration hint (DescribeCallArityAsync), which assumes no batch item edited that declaration.
    // solutionRoot: root the file list is made relative to; null takes it from the engine (SymbolNavigationEngine.SolutionRoot), and with no root known the files are listed by absolute path.
    // Layout: a "Files:" list names each distinct file once ("  [1] path"), then every diagnostic locates itself as "[1]:line", so a 29-diagnostic rejection does not repeat the path 29 times.
    public static async Task<ValidationFailureText> DescribeAsync(
        DiagnosticReport report,
        SymbolNavigationEngine symbolNavigationEngine,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<string>? editedFilePaths = null,
        IReadOnlyCollection<string>? renamedAwayNames = null,
        bool isBatchEdit = false,
        string? solutionRoot = null)
    {
        var root = solutionRoot ?? symbolNavigationEngine.SolutionRoot;
        var fileNumbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var fileList = new List<string>();
        // The ready calls behind the hint text, in the order the hints are written.
        var facts = new List<IEngineHint>();

        // The "[n]" reference of a diagnostic's file; the first use of a file adds its line to the Files list.
        string FileRef(DiagnosticInfo diagnostic)
        {
            var path = diagnostic.FilePath.ToString();
            if (!fileNumbers.TryGetValue(path, out var number))
            {
                number = fileNumbers.Count + 1;
                fileNumbers[path] = number;
                fileList.Add($"  [{number}] {WirePathRewriter.RelativeOrSame(path, root)}");
            }

            return $"[{number}]";
        }

        // Identical diagnostics (same Id AND same Message text) collapse into one line: a single
        // root cause repeated at N sites (e.g. 86 identical CS7036s from one bad MoveMember
        // callSiteFixups value) otherwise reads as N separate problems. GroupBy preserves the
        // first-occurrence order of keys, so output order stays stable relative to the report.
        var parts = new List<string>();

        // A CS0111 inside a type that a CS0101 in the same report says is declared twice follows from that duplicate type; the
        // wrong-path advice of DescribeDuplicateDefinitionAsync misleads there (eval run 20261111-061005-246 T12), so point at
        // the duplicate type instead.
        var duplicatedTypes = report.Diagnostics
            .Where(d => d.Id == "CS0101")
            .Select(d => Cs0101DuplicateNamespaceMemberRegex.Match(d.Message))
            .Where(m => m.Success)
            .Select(m => m.Groups[2].Value)
            .ToHashSet(StringComparer.Ordinal);

        async Task<string?> HintAsync(DiagnosticInfo diagnostic)
        {
            if (diagnostic.Id == "CS0111"
                && Cs0111DuplicateMemberRegex.Match(diagnostic.Message) is { Success: true } cs0111
                && cs0111.Groups[1].Value.Split('.').LastInOrder() is var typeName
                && duplicatedTypes.Contains(typeName))
            {
                return $"  This follows from '{typeName}' being declared twice (see its CS0101); removing the extra '{typeName}' declaration fixes this too.";
            }

            return await DescribeHintAsync(diagnostic, symbolNavigationEngine, facts, cancellationToken, editedFilePaths, renamedAwayNames, isBatchEdit);
        }
        foreach (var group in report.Diagnostics.GroupBy(d => (d.Id, d.Message)))
        {
            var items = group.ToList();
            var first = items[0];
            if (items.Count == 1)
            {
                var singleParts = await HeaderPartsAsync(first, symbolNavigationEngine, cancellationToken);
                var single = $"{first.Id} at {FileRef(first)}:{first.StartLine}: {singleParts.Message}" + (string.IsNullOrEmpty(singleParts.SourceLine) ? string.Empty : "\n    > " + singleParts.SourceLine) + (string.IsNullOrEmpty(singleParts.SpanText) || string.Equals(first.SpanText, first.SourceLine, StringComparison.Ordinal) ? string.Empty : "\n    Expression the error points at: '" + singleParts.SpanText + "'");
                var singleHint = await HintAsync(first);
                parts.Add(singleHint == null ? single : single + "\n" + singleHint);
                continue;
            }

            var locations = items.DistinctBy(d => (d.FilePath.ToString(), d.StartLine)).ToList();
            var shown = string.Join(", ", locations.Take(MaxGroupedLocations).Select(d => $"{FileRef(d)}:{d.StartLine}"));
            var more = locations.Count > MaxGroupedLocations ? $" (+{locations.Count - MaxGroupedLocations} more)" : string.Empty;
            var headerParts = await HeaderPartsAsync(first, symbolNavigationEngine, cancellationToken);
            var header = $"{first.Id} (x{items.Count}): {headerParts.Message} at: {shown}{more}" + (string.IsNullOrEmpty(headerParts.SourceLine) ? string.Empty : "\n    > " + headerParts.SourceLine) + (string.IsNullOrEmpty(headerParts.SpanText) || string.Equals(first.SpanText, first.SourceLine, StringComparison.Ordinal) ? string.Empty : "\n    Expression the error points at: '" + headerParts.SpanText + "'");
            var hint = await HintAsync(first);
            parts.Add(hint == null ? header : header + "\n" + hint);
        }

        var text = fileList.Count == 0
            ? string.Join("\n", parts)
            : "Files:\n" + string.Join("\n", fileList) + "\n" + string.Join("\n", parts);
        return new ValidationFailureText(text, facts.Distinct().ToList());
    }

    /// <summary>
    /// Maximum number of file:line locations listed on one grouped diagnostic line before the rest
    /// are summarized as "(+N more)".
    /// </summary>
    public const int MaxGroupedLocations = 10;

    /// <summary>
    /// Returns the targeted guidance text for a known diagnostic ID, or null when the ID has no
    /// dedicated hint. For a grouped diagnostic this is computed once from the first occurrence -
    /// every member of a group shares the same Id and Message, so the hint is identical.
    /// </summary>
    private static async Task<string?> DescribeHintAsync(
        DiagnosticInfo diagnostic,
        SymbolNavigationEngine symbolNavigationEngine,
        List<IEngineHint> facts,
        CancellationToken cancellationToken,
        IReadOnlyCollection<string>? editedFilePaths,
        IReadOnlyCollection<string>? renamedAwayNames = null,
        bool isBatchEdit = false)
    {
        if (diagnostic.Id == "CS0103")
        {
            return HideNameInHint(diagnostic, await DescribeCs0103Async(diagnostic, symbolNavigationEngine, facts, cancellationToken, renamedAwayNames));
        }

        if (diagnostic.Id is "CS0117" or "CS1061")
        {
            return HideNameInHint(diagnostic, await DescribeMissingMemberAsync(diagnostic, symbolNavigationEngine, facts, cancellationToken, editedFilePaths));
        }

        if (diagnostic.Id == "CS0122")
        {
            return await DescribeCs0122Async(diagnostic, symbolNavigationEngine, cancellationToken);
        }

        if (diagnostic.Id is "CS0101" or "CS0102")
        {
            return await DescribeDuplicateDeclarationAsync(diagnostic, symbolNavigationEngine, facts, cancellationToken, editedFilePaths);
        }

        if (diagnostic.Id == "CS0111")
        {
            return await DescribeDuplicateDefinitionAsync(diagnostic, symbolNavigationEngine, facts, cancellationToken);
        }

        if (diagnostic.Id == "CS0266")
        {
            return await DescribeCs0266Async(diagnostic, symbolNavigationEngine, cancellationToken);
        }

        if (diagnostic.Id == "CS0737")
        {
            return DescribeCs0737(diagnostic);
        }

        if (diagnostic.Id == "CS0107")
        {
            return DescribeCs0107(diagnostic);
        }

        if (diagnostic.Id == "CS0144")
        {
            return await DescribeCs0144Async(diagnostic, symbolNavigationEngine, cancellationToken);
        }

        if (isBatchEdit && diagnostic.Id is "CS1501" or "CS7036")
        {
            return await DescribeCallArityAsync(diagnostic, symbolNavigationEngine, cancellationToken);
        }

        return null;
    }

    private static readonly Regex Cs7036CalleeRegex = new(@"of '([^']+)'", RegexOptions.Compiled);
    private static readonly Regex Cs1501CalleeRegex = new(@"No overload for method '([^']+)' takes", RegexOptions.Compiled);
    private const int MaxCalleeCandidates = 3;

    /// <summary>
    /// CS1501 (no overload takes N arguments) or CS7036 (no argument for a required parameter) in a batchEdits call: the
    /// batch changed call sites but, by assumption, no item edits the callee's declaration, so the workspace declaration is the
    /// current one. States that signature and the two ways forward. A callee that cannot be named or located gets a factual line.
    /// </summary>
    private static async Task<string> DescribeCallArityAsync(
        DiagnosticInfo diagnostic,
        SymbolNavigationEngine symbolNavigationEngine,
        CancellationToken cancellationToken)
    {
        const string Options = "  Options: add an edit that changes the declaration, or change the call sites to match the current signature.";

        // CS7036 names the overload as 'Ns.Type.Method(int, string)' (a constructor as 'Type.Type(int)'); CS1501 names the method only.
        string? displayedSignature = null;
        string? methodName = null;
        string? typeName = null;
        if (diagnostic.Id == "CS7036" && Cs7036CalleeRegex.Match(diagnostic.Message) is { Success: true } cs7036)
        {
            displayedSignature = cs7036.Groups[1].Value;
            var qualified = displayedSignature.Split('(')[0].Split('.');
            methodName = qualified[^1];
            typeName = qualified.Length > 1 ? qualified[^2] : null;
        }
        else if (diagnostic.Id == "CS1501" && Cs1501CalleeRegex.Match(diagnostic.Message) is { Success: true } cs1501)
        {
            methodName = cs1501.Groups[1].Value.Split('.').LastInOrder();
        }

        if (string.IsNullOrEmpty(methodName))
        {
            return "  The callee could not be read from the diagnostic text, so its current signature is not shown.";
        }

        var isConstructor = typeName != null && typeName == methodName;
        IReadOnlyList<SymbolLocation> candidates;
        try
        {
            // A constructor is located through its type: LocateSymbolAsync treats '.ctor' as a dotted name.
            candidates = (await symbolNavigationEngine.LocateSymbolAsync(
                methodName, isConstructor ? "type" : "method", containingType: isConstructor ? null : typeName, includeTests: true, cancellationToken: cancellationToken)).Matches;
            if (candidates.Count == 0 && !isConstructor && typeName != null)
            {
                candidates = (await symbolNavigationEngine.LocateSymbolAsync(
                    methodName, "method", includeTests: true, cancellationToken: cancellationToken)).Matches;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            candidates = [];
        }

        if (displayedSignature != null)
        {
            var where = candidates is [var only] ? $" ({only.FilePath}:{only.Line})" : string.Empty;
            return $"  The callee is currently declared as '{displayedSignature}'{where}; no batchEdits item edits that declaration.\n{Options}";
        }

        if (candidates.Count == 0)
        {
            return $"  The declaration of method '{methodName}' could not be located, so its current signature is not shown.";
        }

        var shown = string.Join("; ", candidates.Take(MaxCalleeCandidates).Select(c => $"{c.ContainingType}.{c.Signature} ({c.FilePath}:{c.Line})"));
        var more = candidates.Count > MaxCalleeCandidates ? $" (+{candidates.Count - MaxCalleeCandidates} more)" : string.Empty;
        return $"  The callee '{methodName}' is currently declared as: {shown}{more}; no batchEdits item edits that declaration.\n{Options}";
    }

    /// <summary>
    /// CS0266 where the target is an interface the source class does not implement: the field or parameter was retyped to the
    /// interface in an edit that does not also add the interface to the class. Verified from the committed semantic model
    /// (target is an interface, source is a non-interface type that does not list it); any other CS0266 (numeric narrowing,
    /// explicit-cast cases, generics, unresolvable names) gets no hint.
    /// </summary>
    private static async Task<string?> DescribeCs0266Async(
        DiagnosticInfo diagnostic,
        SymbolNavigationEngine symbolNavigationEngine,
        CancellationToken cancellationToken)
    {
        var match = Cs0266ConvertRegex.Match(diagnostic.Message);
        if (!match.Success)
        {
            return null;
        }

        var source = match.Groups[1].Value;
        var target = match.Groups[2].Value;
        if (source.Contains('<') || target.Contains('<') || source.Contains('[') || target.Contains('['))
        {
            return null;
        }

        var sourceName = source.Split('.').LastInOrder();
        var targetName = target.Split('.').LastInOrder();
        try
        {
            var targetReport = await symbolNavigationEngine.GetTypeHierarchyAsync(target, cancellationToken: cancellationToken);
            if (!targetReport.IsInterface)
            {
                return null;
            }

            var sourceReport = await symbolNavigationEngine.GetTypeHierarchyAsync(source, cancellationToken: cancellationToken);
            if (sourceReport.IsInterface
                || sourceReport.ImplementedInterfaces.Any(i => i.Split('.').LastInOrder() == targetName))
            {
                return null;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }

        return $"  '{sourceName}' does not implement '{targetName}'. Add ': {targetName}' to {sourceName}'s declaration in the same atomic edit as this change.";
    }

    /// <summary>
    /// Up to 3 non-abstract classes that implement the named interface, ordered by name.
    /// Empty when the name is not an interface in the committed solution, it has no such implementer, or the lookup fails.
    /// </summary>
    private static async Task<List<string>> FindConcreteImplementersAsync(
        string interfaceName,
        SymbolNavigationEngine symbolNavigationEngine,
        CancellationToken cancellationToken)
    {
        const int maxNamed = 3;
        var concrete = new List<string>();
        try
        {
            var report = await symbolNavigationEngine.GetTypeHierarchyAsync(interfaceName, cancellationToken: cancellationToken);
            if (!report.IsInterface)
            {
                return concrete;
            }

            // TypeHierarchyEntry.Kind is Roslyn's TypeKind name.
            var classNames = report.ImplementingTypes
                .Where(t => t.Kind == "Class" && !t.TypeName.Contains('<'))
                .Select(t => t.TypeName)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(n => n, StringComparer.Ordinal);
            foreach (var className in classNames)
            {
                // The hierarchy entries do not say whether a class is abstract; ask per candidate until enough are found.
                // A name that is not one type drops this candidate only, not the whole list.
                try
                {
                    var classReport = await symbolNavigationEngine.GetTypeHierarchyAsync(className, cancellationToken: cancellationToken);
                    if (classReport.IsAbstract)
                    {
                        continue;
                    }
                }
                catch (Exception ex) when (ex is NotFoundException or AmbiguousTargetException)
                {
                    continue;
                }

                concrete.Add(className);
                if (concrete.Count == maxNamed)
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return [];
        }

        return concrete;
    }

    /// <summary>
    /// CS0107 ("More than one protection modifier"): typically a whole-file write that added the new access modifier beside the old one
    /// ("private static internal"). The modifiers found are read from the quoted source line, up to the first '(', '=', '{', '&lt;' or ';',
    /// and left out when the line is not available.
    /// </summary>
    /// <summary>
    /// CS0144 ("Cannot create an instance of the abstract type or interface 'X'"): typically a field retyped to an interface
    /// that kept its target-typed <c>new()</c>. 10-chain runs 214 and 216 (2026-11-10) hit it on step 7 and gave the step up.
    /// </summary>
    private static async Task<string> DescribeCs0144Async(
        DiagnosticInfo diagnostic,
        SymbolNavigationEngine symbolNavigationEngine,
        CancellationToken cancellationToken)
    {
        var quoted = System.Text.RegularExpressions.Regex.Match(diagnostic.Message ?? string.Empty, "'([^']+)'");
        var type = quoted.Success ? quoted.Groups[1].Value : "the interface";
        var implementers = quoted.Success
            ? await FindConcreteImplementersAsync(type, symbolNavigationEngine, cancellationToken)
            : [];
        if (implementers.Count > 0)
        {
            return $"  {type} cannot be created with new() or new {type}(). Keep {type} as the declared type and name a concrete class that implements it on the right-hand side, for example: private readonly {type} _field = new {implementers[0]}();"
                + $" Concrete classes in the solution that implement {type}: {string.Join(", ", implementers)}.";
        }

        var text = $"  {type} cannot be created with new() or new {type}(). Keep {type} as the declared type; the right-hand side can name a concrete class that implements it.";
        if (!quoted.Success)
        {
            return text;
        }

        if (!await HasNoImplementingTypesAsync(type, symbolNavigationEngine, cancellationToken))
        {
            return text;
        }

        text += $" No class in the solution implements '{type}'.";
        var structural = await FindStructuralMatchesAsync(type, symbolNavigationEngine, cancellationToken);
        if (structural.Count > 0)
        {
            text += " " + string.Join(" ", structural.Select(n => $"'{n}' declares all of {type}'s members but does not list {type} as a base type."))
                + (structural.Count == 1
                    ? $" Listing {type} as a base type of {structural[0]} makes new {structural[0]}() valid for a {type}-typed field."
                    : $" Listing {type} as a base type of one of them (for example {structural[0]}) makes new {structural[0]}() valid for a {type}-typed field.");
        }

        return text;
    }

    /// <summary>
    /// True when the name resolves to an interface in the committed solution that no type implements; false when it does not
    /// resolve, is not an interface, has any implementing type (abstract ones included) or the lookup fails.
    /// </summary>
    private static async Task<bool> HasNoImplementingTypesAsync(
        string interfaceName,
        SymbolNavigationEngine symbolNavigationEngine,
        CancellationToken cancellationToken)
    {
        try
        {
            var report = await symbolNavigationEngine.GetTypeHierarchyAsync(interfaceName, cancellationToken: cancellationToken);
            return report.IsInterface && report.ImplementingTypes.Count == 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// Up to 3 classes that declare every member of the named interface without listing it; empty when none or the scan fails.
    /// </summary>
    private static async Task<List<string>> FindStructuralMatchesAsync(
        string interfaceName,
        SymbolNavigationEngine symbolNavigationEngine,
        CancellationToken cancellationToken)
    {
        try
        {
            return (await symbolNavigationEngine.FindStructuralInterfaceMatchesAsync(interfaceName, 3, cancellationToken)).Items.ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return [];
        }
    }

    private static string DescribeCs0107(DiagnosticInfo diagnostic)
    {
        var found = new List<string>();
        if (!string.IsNullOrWhiteSpace(diagnostic.SourceLine))
        {
            var line = diagnostic.SourceLine;
            var header = line[..(line.IndexOfAny(['(', '=', '{', '<', ';']) is var cut and >= 0 ? cut : line.Length)];
            found = AccessModifierRegex.Matches(header).Select(m => m.Value).ToList();
        }

        var foundText = found.Count >= 2 ? $" (found: {string.Join(" ", found)})" : string.Empty;
        return $"  A declaration may have only one access modifier{foundText}. To change accessibility, replace the old modifier with the new one rather than adding a second.";
    }

    /// <summary>CS0737: the member that would implement the interface member is not public; the message already names it.</summary>
    private static string? DescribeCs0737(DiagnosticInfo diagnostic)
    {
        var match = Cs0737NotPublicRegex.Match(diagnostic.Message);
        return match.Success
            ? $"  The implementing member must be public; make '{match.Groups[1].Value}' public (interface members are implemented by public members)."
            : null;
    }

    /// <summary>
    /// True when the quoted source line uses <paramref name="name"/> as an unqualified call (<c>name(</c> or <c>name&lt;T&gt;(</c>).
    /// The line is the only syntax the diagnostic carries: the committed model may not contain the pending edit, so a syntax
    /// lookup by line and column could land on different code. No source line means no claim.
    /// </summary>
    private static bool IsInvocationUse(string? sourceLine, string name)
    {
        if (string.IsNullOrWhiteSpace(sourceLine))
        {
            return false;
        }

        return Regex.IsMatch(sourceLine, $@"(?<![\w.]){Regex.Escape(name)}\s*(<[^<>()]*>)?\s*\(");
    }

    /// <summary>
    /// CS0103 corrected-line sentence: the closest name in scope at the error (locals, members of the enclosing types,
    /// <c>using static</c> imports, imported types) and the rejected source line rewritten with it, e.g.
    /// " Closest name: Overnight. The line with it: case Overnight:". Empty when no name is close, the source line carries
    /// no unqualified use of the name, or the lookup fails: the caller's text then stays as it was. The committed model is
    /// queried at the diagnostic position, so the scope is best effort when the pending edit moved the position.
    /// </summary>
    private static async Task<string> DescribeClosestNameInScopeAsync(
        DiagnosticInfo diagnostic,
        string name,
        SymbolNavigationEngine symbolNavigationEngine,
        CancellationToken cancellationToken)
    {
        try
        {
            var namesInScope = await symbolNavigationEngine.GetNamesInScopeAsync(
                diagnostic.FilePath, diagnostic.StartLine, diagnostic.StartColumn, cancellationToken);
            var closest = CorrectedLineHint.FindClosest(name, namesInScope);
            if (closest == null)
            {
                return string.Empty;
            }

            var sentence = $" Closest name: {closest}.";
            if (CorrectedLineHint.RewriteLine(diagnostic.SourceLine, name, closest, diagnostic.StartColumn, memberAccess: false) is { } correctedLine)
            {
                sentence += $" The line with it: {correctedLine}";
            }

            return sentence;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The hint is an extra; any lookup failure leaves the original text unchanged.
            return string.Empty;
        }
    }

    private static async Task<string> DescribeCs0103Async(
        DiagnosticInfo diagnostic,
        SymbolNavigationEngine symbolNavigationEngine,
        List<IEngineHint> facts,
        CancellationToken cancellationToken,
        IReadOnlyCollection<string>? renamedAwayNames = null)
    {
        var match = Cs0103NameRegex.Match(diagnostic.Message);
        if (!match.Success)
        {
            return "  This is an unresolved-name error, but the name could not be extracted from the diagnostic text to search for it.";
        }

        var name = match.Groups[1].Value;

        IReadOnlyList<SymbolLocation> candidates;
        try
        {
            candidates = (await symbolNavigationEngine.LocateSymbolAsync(name, exactMatch: true, cancellationToken: cancellationToken)).Matches;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return $"  '{name}' is not a known symbol at this location. Common causes: a typo, a missing `using` for its namespace, or (if it's a static member of another class) calling it unqualified - C# does not resolve another class's static members just because you share a namespace or `using` it; qualify the call as ClassName.{name}(...).";
        }

        if (candidates.Count == 0)
        {
            if (renamedAwayNames != null && renamedAwayNames.Contains(name, StringComparer.Ordinal))
            {
                return $"  No symbol named '{name}' was found anywhere in the solution.";
            }

            var closestNameSentence = await DescribeClosestNameInScopeAsync(diagnostic, name, symbolNavigationEngine, cancellationToken);
            if (IsInvocationUse(diagnostic.SourceLine, name))
            {
                // The committed model may not contain the pending edit, so the enclosing type is best effort; a placeholder keeps the call shape complete.
                string? callerType = null;
                try
                {
                    callerType = await symbolNavigationEngine.GetEnclosingTypeNameAsync(
                        diagnostic.FilePath, diagnostic.StartLine, diagnostic.StartColumn, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Fall through with the placeholder container name below.
                }

                // The fact carries the name into a rendered call, so the Hide display applies here as well as to the text.
                var factName = RoslynSentinel.Engines.Core.Snippets.NearMissOptions.NameDisplay == RoslynSentinel.Engines.Core.Snippets.NearMissNameDisplay.Hide ? HiddenName : name;
                facts.Add(new MissingMethodHint(factName, callerType));
                return $"  No symbol named '{name}' was found anywhere in the solution, and it is called here, so the method itself is missing. Declare '{name}' in the same edit as the code that calls it, or add it to the calling type first and then apply this edit again." + closestNameSentence;
            }

            return $"  No symbol named '{name}' was found anywhere in the solution. This is likely a typo, or the member genuinely doesn't exist yet and needs to be added." + closestNameSentence;
        }

        // Null for a file that is not in the loaded solution yet (a new file): its usings are then unknown.
        FileUsingContext? usingContext = null;
        // Null when no project holds the path: every candidate then counts as visible.
        Func<string?, bool>? isVisible = null;
        try
        {
            usingContext = await symbolNavigationEngine.GetFileUsingContextAsync(diagnostic.FilePath, cancellationToken);
            isVisible = await symbolNavigationEngine.GetVisibleDeclarationFilterAsync(diagnostic.FilePath, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fall through without triage below -> the plain candidate list still helps.
        }

        bool Visible(SymbolLocation c) => isVisible == null || isVisible(c.FilePath);

        var suggestions = string.Join("\n", candidates
            .OrderByDescending(Visible)
            .Take(5)
            .Select(c => (c.ContainingType != null
                    ? $"    - {c.ContainingType}.{c.SymbolName} ({c.Signature}) - {c.FilePath}:{c.Line}"
                    : $"    - {c.SymbolName} ({c.Signature}) - {c.FilePath}:{c.Line}")
                + (Visible(c) ? string.Empty : $" [in project {c.ProjectName}, which this file's project does not reference]")));

        var visibleCandidates = candidates.Where(Visible).ToList();
        if (visibleCandidates.Count == 0)
        {
            return $"  '{name}' is declared only in projects this file's project does not reference, so neither a `using` directive nor a qualified name resolves it without a project reference. Candidates found:\n"
                + suggestions;
        }

        // A `using` brings in a namespace's types only; a member of a type (or a nested type) stays behind its containing type.
        var missingUsings = visibleCandidates
            .Where(c => c.ContainingType == null && !string.IsNullOrEmpty(c.ContainingNamespace) && c.ContainingNamespace != "<global namespace>")
            .Where(c => usingContext == null || !usingContext.IsNamespaceInScope(c.ContainingNamespace))
            .Select(c => $"    using {c.ContainingNamespace};")
            .Distinct()
            .ToList();

        if (missingUsings.Count > 0)
        {
            var lead = usingContext != null
                ? $"  '{name}' is not accessible because its namespace is not imported here; one of the following `using` directives is required:\n"
                : $"  '{name}' is a type in another namespace, and this file's current `using` directives could not be read (it is not in the loaded solution yet). If the file lacks it, one of these brings the type into scope:\n";
            return lead + string.Join("\n", missingUsings) + "\n  Candidates found:\n" + suggestions;
        }

        if (visibleCandidates.All(c => c.ContainingType != null))
        {
            return $"  '{name}' exists only as a member of another type, which a `using` directive does not bring into scope. Qualify it as ContainingType.{name} (a static member) or use it through an instance of that type. Candidates found:\n"
                + suggestions;
        }

        return $"  '{name}' is not accessible unqualified from this file; the fully qualified name shown " +
            "below resolves it, and a `using` directive does not. Candidates found:\n"
            + suggestions;
    }

    private static async Task<string> DescribeMissingMemberAsync(
        DiagnosticInfo diagnostic,
        SymbolNavigationEngine symbolNavigationEngine,
        List<IEngineHint> facts,
        CancellationToken cancellationToken,
        IReadOnlyCollection<string>? editedFilePaths)
    {
        var match = MissingMemberRegex.Match(diagnostic.Message);
        if (!match.Success)
        {
            return "  This is a missing-member error, but the type/member names could not be extracted from the diagnostic text to search for them.";
        }

        var typeName = match.Groups[1].Value;
        var memberName = match.Groups[2].Value;
        var hide = RoslynSentinel.Engines.Core.Snippets.NearMissOptions.NameDisplay == RoslynSentinel.Engines.Core.Snippets.NearMissNameDisplay.Hide;
        var isExtensionCandidate = diagnostic.Id == "CS1061";

        // LocateSymbolAsync's containingType filter matches MinimallyQualifiedFormat (simple name,
        // no generic arguments) exactly -> the diagnostic's type name may be fully-qualified or
        // generic-decorated (e.g. "System.Collections.Generic.List<int>"), so reduce to a simple
        // name before using it as a scope filter. If reduction still doesn't match, the solution-wide
        // fallback below still finds the member by name alone.
        var simpleTypeName = typeName.Split('.').LastInOrder().Split('<').FirstInOrder();

        IReadOnlyList<SymbolLocation> candidates;
        try
        {
            // Scope to the named type first -> a typo'd member on the right type is the common case.
            candidates = (await symbolNavigationEngine.LocateSymbolAsync(
                memberName, containingType: simpleTypeName, exactMatch: true, cancellationToken: cancellationToken)).Matches;

            if (candidates.Count == 0)
            {
                // Not on that type at all -> search the whole solution in case the member exists on a
                // different, similarly-named type (or the model has the wrong receiver entirely).
                candidates = (await symbolNavigationEngine.LocateSymbolAsync(
                    memberName, exactMatch: true, cancellationToken: cancellationToken)).Matches;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            candidates = [];
        }

        if (candidates.Count == 0)
        {
            if (isExtensionCandidate)
            {
                facts.Add(new ExtensionLookupHint(simpleTypeName));
                return (hide
                    ? $"  No member or extension method with that name was found anywhere in the solution for type '{typeName}'. This is likely a typo, a member that needs to be added to '{typeName}', or an extension method whose defining namespace needs a `using`."
                    : $"  No member or extension method named '{memberName}' was found anywhere in the solution for type '{typeName}'. This is likely a typo, a member that needs to be added to '{typeName}', or an extension method whose defining namespace needs a `using`.")
                    + (IsEdited(diagnostic.FilePath.ToString()) ? " If this edit renames a use of an existing member, change the member's declaration in the same call." : string.Empty);
            }

            // Name the members that exist on the named type so a misspelled member can be fixed from the list.
            // Private members are left out: the caller cannot reach them anyway.
            List<string> allMemberNames;
            try
            {
                allMemberNames = await LocateVisibleMemberNamesAsync(simpleTypeName, symbolNavigationEngine, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                allMemberNames = [];
            }

            var memberNames = allMemberNames.Take(20).ToList();

            // The closest name leads the message, with both spellings, so a misspelled receiver member
            // is visible before the generic typo advice.
            var closestClause = string.Empty;
            var membersClause = string.Empty;
            if (memberNames.Count > 0)
            {
                membersClause = $" Members of '{typeName}': {string.Join(", ", memberNames)}.";
                // Ranked over every member (not only the 20 listed) in ordinal order, so a tie resolves the same way on every run.
                var closest = RoslynSentinel.Common.Snippets.NameCandidates.Rank(memberName, allMemberNames.OrderBy(n => n, StringComparer.Ordinal), n => n, cap: 1);
                if (closest is [var closestFirst, ..])
                {
                    var closestName = closestFirst.Item;
                    var spelling = closestName.Length <= 30
                        ? $" ({closestName.Length} letters: {string.Join("-", closestName.Select(ch => ch.ToString()))})"
                        : $" ({closestName.Length} letters)";
                    closestClause = hide
                        ? $" Closest existing member of '{typeName}': '{closestName}'{spelling}."
                        : $" Closest existing member of '{typeName}': '{closestName}'. Your edit contains '{memberName}' ({memberName.Length} letters); the member is spelled '{closestName}'{spelling}.";
                }

                // Corrected line: the rejected source line with the misspelled member replaced by the closest one, so the correct spelling
                // appears in the same text that repeats the wrong one. Only for a close name (CorrectedLineHint.FindClosest documents the rule).
                var closestForLine = CorrectedLineHint.FindClosest(memberName, allMemberNames);
                if (closestForLine != null)
                {
                    closestClause += $" Closest member: {typeName}.{closestForLine}.";
                    if (CorrectedLineHint.RewriteLine(diagnostic.SourceLine, memberName, closestForLine, diagnostic.StartColumn, memberAccess: true) is { } correctedLine)
                    {
                        closestClause += $" The line with it: {correctedLine}";
                    }
                }
            }

            var notFound = hide
                ? "  No member with that name was found anywhere in the solution."
                : $"  No member named '{memberName}' was found anywhere in the solution.";
            var likelyTypo = hide
                ? $"This is likely a typo, or the member needs to be added to '{typeName}'."
                : $"This is likely a typo, or '{memberName}' needs to be added to '{typeName}'.";
            var noCandidate = closestClause.Length > 0
                ? notFound + closestClause + membersClause + " " + likelyTypo
                : notFound + " " + likelyTypo + membersClause;

            return noCandidate + (IsEdited(diagnostic.FilePath.ToString()) ? " If this edit renames a use of an existing member, change the member's declaration in the same call." : string.Empty);
        }

        var suggestions = candidates
            .Take(5)
            .Select(c => c.ContainingType != null
                ? $"    - {c.ContainingType}.{c.SymbolName} ({c.Signature}) - {c.FilePath}:{c.Line}"
                : $"    - {c.SymbolName} ({c.Signature}) - {c.FilePath}:{c.Line}");

        var onNamedType = candidates.Any(c => string.Equals(c.ContainingType, simpleTypeName, StringComparison.OrdinalIgnoreCase));
        var editedOnNamedType = candidates.AnyOneOrDefault(c =>
            string.Equals(c.ContainingType, simpleTypeName, StringComparison.OrdinalIgnoreCase) && IsEdited(c.FilePath?.ToString()));
        if (editedOnNamedType is not null)
        {
            return hide
            ? $"  A member with that name is declared in {Path.GetFileName(editedOnNamedType.FilePath?.ToString())}, which this edit changes. If the edit removes or renames that member, this file still uses the old name: change the declaration and every use in one call."
            : $"  '{memberName}' is declared in {Path.GetFileName(editedOnNamedType.FilePath?.ToString())}, which this edit changes. If the edit removes or renames '{memberName}', this file still uses the old name: change the declaration and every use in one call.";
        }

        bool IsEdited(string? path) => IsEditedPath(editedFilePaths, path);

        var explanation = onNamedType
            ? (hide
                ? $"  A member with that name exists on '{typeName}' but isn't accessible the way it was called (wrong overload, wrong accessibility, or a static/instance mismatch)."
                : $"  '{memberName}' exists on '{typeName}' but isn't accessible the way it was called (wrong overload, wrong accessibility, or a static/instance mismatch).")
            : (hide
                ? $"  No member with that name was found on '{typeName}', but one exists elsewhere - likely the wrong receiver type, or the member needs to be added to '{typeName}' instead. Candidates found:"
                : $"  '{memberName}' was not found on '{typeName}', but a member with that name exists elsewhere - likely the wrong receiver type, or '{memberName}' needs to be added to '{typeName}' instead. Candidates found:");

        return explanation + "\n" + string.Join("\n", suggestions);
    }

    // Names of the non-private members declared on types with this simple name; compiler-generated names are left out.
    private static async Task<List<string>> LocateVisibleMemberNamesAsync(
        string simpleTypeName,
        SymbolNavigationEngine symbolNavigationEngine,
        CancellationToken cancellationToken)
    {
        var typeMembers = (await symbolNavigationEngine.LocateSymbolAsync(
            "", containingType: simpleTypeName, exactMatch: false, includeTests: false, cancellationToken: cancellationToken)).Matches;
        return typeMembers
            .Where(c => string.Equals(c.ContainingType, simpleTypeName, StringComparison.OrdinalIgnoreCase)
                && c.Accessibility != "Private"
                && !c.SymbolName.StartsWith('<')
                && !c.SymbolName.StartsWith('.'))
            .Select(c => c.SymbolName)
            .Distinct()
            .ToList();
    }

    private static bool IsEditedPath(IReadOnlyCollection<string>? editedFilePaths, string? path)
    {
        if (editedFilePaths is null || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return editedFilePaths.Any(e => ValidateAndApplyHelper.IsSameFilePath(e, path));
    }

    // The first three entries, then how many are left out.
    private static string BoundedList(IEnumerable<string> entries)
    {
        var all = entries.ToList();
        var more = all.Count > 3 ? $" (+{all.Count - 3} more)" : string.Empty;
        return string.Join(", ", all.Take(3)) + more;
    }

    private static async Task<string> DescribeCs0122Async(
        DiagnosticInfo diagnostic,
        SymbolNavigationEngine symbolNavigationEngine,
        CancellationToken cancellationToken)
    {
        var match = Cs0122InaccessibleRegex.Match(diagnostic.Message);
        if (!match.Success)
        {
            return "  This is an accessibility error, but the member name could not be extracted from the diagnostic text to search for it.";
        }

        var qualifiedName = match.Groups[1].Value;
        var lastDot = qualifiedName.LastIndexOf('.');
        var simpleTypeName = lastDot >= 0 ? qualifiedName[..lastDot] : qualifiedName;
        simpleTypeName = simpleTypeName.Split('.').LastInOrder();
        var memberName = lastDot >= 0 ? qualifiedName[(lastDot + 1)..].Split('(').FirstInOrder() : simpleTypeName;

        IReadOnlyList<SymbolLocation> candidates;
        try
        {
            candidates = (await symbolNavigationEngine.LocateSymbolAsync(
                memberName, containingType: simpleTypeName, exactMatch: true, cancellationToken: cancellationToken)).Matches;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            candidates = [];
        }

        var declarations = candidates.DistinctBy(c => (c.FilePath, c.Line)).ToList();
        if (declarations.Count == 0)
        {
            return $"  '{qualifiedName}' is inaccessible from this call site, but its declaration could not be located to report its current accessibility.";
        }

        string? callerType = null;
        try
        {
            callerType = await symbolNavigationEngine.GetEnclosingTypeNameAsync(
                diagnostic.FilePath, diagnostic.StartLine, diagnostic.StartColumn, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fall through without a caller type name below -> the accessibility guidance still helps.
        }

        // Several declarations can match the name (overloads, same-named types): one level is stated only when all share it.
        var levels = declarations.Select(c => c.Accessibility.ToLowerInvariant()).Distinct().ToList();
        var current = levels is [var level]
            ? $"is currently {level}"
            : $"matches declarations of different accessibility: {BoundedList(declarations.Select(c => $"{c.Accessibility.ToLowerInvariant()} at {c.FilePath}:{c.Line}"))}";
        var calledFrom = callerType != null ? $" from {callerType}" : string.Empty;
        return $"  '{qualifiedName}' {current}. It must be changed to a level accessible{calledFrom} ({diagnostic.FilePath}:{diagnostic.StartLine}).\n"
            + $"  Note: accessibility is set per-member, not inherited from the containing type's accessibility - raising {simpleTypeName}'s own accessibility does not change {memberName}'s.\n" + $"  Fix: change {memberName}'s accessibility first, as its own change, then apply this edit again.";
    }

    /// <summary>
    /// CS0101 ("namespace already contains a definition for X") and CS0102 ("type already contains a definition for X"): the
    /// same name declared twice. The compiler reports only one of the two declarations (in the eval run 20261110-004337-782 it
    /// was the untouched IOrderPricingCalculator.cs, while the duplicate came from the whole-file edit of another file), so the
    /// hint names both files: the diagnostic's own file, and the other one, taken from the files this edit changes when the
    /// diagnostic is in an unedited file, else from the committed declarations of the name. No tool is named.
    /// </summary>
    private static async Task<string> DescribeDuplicateDeclarationAsync(
        DiagnosticInfo diagnostic,
        SymbolNavigationEngine symbolNavigationEngine,
        List<IEngineHint> facts,
        CancellationToken cancellationToken,
        IReadOnlyCollection<string>? editedFilePaths)
    {
        string? containerName = null;
        string? name = null;
        var cs0102 = Cs0102DuplicateTypeMemberRegex.Match(diagnostic.Message);
        if (cs0102.Success)
        {
            containerName = cs0102.Groups[1].Value.Split('.').LastInOrder();
            name = cs0102.Groups[2].Value;
        }
        else if (Cs0101DuplicateNamespaceMemberRegex.Match(diagnostic.Message) is { Success: true } cs0101)
        {
            name = cs0101.Groups[2].Value;
        }

        if (name == null)
        {
            return "  This is a duplicate-definition error, but the duplicated name could not be extracted from the diagnostic text.";
        }

        var diagnosticFile = diagnostic.FilePath.ToString();
        var diagnosticEdited = IsEditedPath(editedFilePaths, diagnosticFile);
        var shortForm = containerName is null
            ? $"  '{name}' is declared more than once in this namespace; keep one declaration."
            : $"  '{name}' is declared more than once in '{containerName}'; keep one declaration.";

        // The other declaration: an edited file when the diagnostic points into an unedited one (the clash is new, so this edit
        // introduced it); otherwise the committed declarations of the name outside the diagnostic's file.
        List<string> others;
        string otherNote;
        if (!diagnosticEdited && editedFilePaths is { Count: > 0 })
        {
            others = editedFilePaths.Where(e => !ValidateAndApplyHelper.IsSameFilePath(e, diagnosticFile)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            otherNote = " (changed by this edit)";
        }
        else
        {
            IReadOnlyList<SymbolLocation> candidates;
            try
            {
                candidates = (await symbolNavigationEngine.LocateSymbolAsync(name, containingType: containerName, exactMatch: true, everyDeclaration: true, cancellationToken: cancellationToken)).Matches;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                candidates = [];
            }

            others = candidates.Select(c => c.FilePath?.ToString())
                .OfType<string>()
                .Where(p => !string.IsNullOrEmpty(p) && !ValidateAndApplyHelper.IsSameFilePath(p, diagnosticFile))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            otherNote = string.Empty;
        }

        if (others.Count == 0 || string.IsNullOrWhiteSpace(diagnosticFile))
        {
            return shortForm;
        }

        // File names; the full path when the names collide.
        string Show(string path) => Path.GetFileName(path.Trim()) is { Length: > 0 } fileName && !others.Concat([diagnosticFile]).Any(o => o != path && Path.GetFileName(o.Trim()) == fileName) ? fileName : path;
        var diagnosticShown = Show(diagnosticFile);
        var othersShown = string.Join(" or ", others.Select(Show));
        var what = containerName is null ? $"'{name}'" : $"'{name}' in '{containerName}'";
        if (!diagnosticEdited && otherNote.Length > 0)
        {
            // The edit's file first, then the unedited file the compiler pointed at.
            facts.Add(new SupersededFileHint(diagnosticFile));
            return $"  {what} is now declared twice: in {othersShown}{otherNote} and in {diagnosticShown}. Keep one declaration: {diagnosticShown} already declares it, so remove the '{name}' declaration from your edit. Or, if {diagnosticShown} is the superseded copy, delete that file.";
        }

        var editedClause = diagnosticEdited ? " (changed by this edit)" : string.Empty;
        if (diagnosticEdited)
        {
            facts.Add(new SupersededFileHint(others[0]));
        }

        return $"  {what} is now declared twice: in {diagnosticShown}{editedClause} and in {othersShown}. Keep one declaration"
            + (diagnosticEdited ? $": {othersShown} already declares it, so remove the '{name}' declaration from your edit. Or, if {Show(others[0])} is the superseded copy, delete that file." : ".");
    }

    /// <summary>
    /// CS0101 ("namespace already contains a definition for X") and CS0111 ("type already defines a
    /// member called X with the same parameter types") both fire when the file being validated is a
    /// wrong-but-plausible path for a file that already exists elsewhere in the same project -> see
    /// docs/current/project_readfile_createfile_path_inconsistency_bug.md. Neither diagnostic's raw
    /// message says where the *other* declaration lives, which leaves a model with no way to tell
    /// "I introduced a genuine duplicate" apart from "I guessed the wrong path for an existing file."
    /// This looks up the colliding symbol by name and, if found at a location other than the
    /// diagnostic's own (wrong) path, names that real file directly.
    /// </summary>
    private static async Task<string> DescribeDuplicateDefinitionAsync(
        DiagnosticInfo diagnostic,
        SymbolNavigationEngine symbolNavigationEngine,
        List<IEngineHint> facts,
        CancellationToken cancellationToken)
    {
        string? typeName = null;
        string? memberName = null;

        var cs0111Match = Cs0111DuplicateMemberRegex.Match(diagnostic.Message);
        if (cs0111Match.Success)
        {
            typeName = cs0111Match.Groups[1].Value.Split('.').LastInOrder();
            memberName = cs0111Match.Groups[2].Value;
        }
        else
        {
            var cs0101Match = Cs0101DuplicateNamespaceMemberRegex.Match(diagnostic.Message);
            if (cs0101Match.Success)
            {
                memberName = cs0101Match.Groups[2].Value;
            }
        }

        if (memberName == null)
        {
            return "  This is a duplicate-definition error, but the colliding name could not be extracted from the diagnostic text to search for it.";
        }

        IReadOnlyList<SymbolLocation> candidates;
        try
        {
            candidates = (await symbolNavigationEngine.LocateSymbolAsync(
                memberName, containingType: typeName, exactMatch: true, cancellationToken: cancellationToken)).Matches;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            candidates = [];
        }

        var elsewhere = candidates
            .Where(c => !string.IsNullOrEmpty(c.FilePath) && !string.Equals(c.FilePath, diagnostic.FilePath.ToString(), StringComparison.OrdinalIgnoreCase))
            .DistinctBy(c => (c.FilePath, c.Line))
            .ToList();

        if (elsewhere.Count == 0)
        {
            // Same-file duplicate: an edit re-declared a member the file already has. Name the existing line, preferring a
            // candidate other than the reported one; without this the hint said "could not be found" and the model re-sent
            // the same edit four times (batch G R4, run 20261111-074907-352, T12-T24).
            var diagnosticFile = diagnostic.FilePath.ToString();
            var sameFile = candidates
                .Where(c => !string.IsNullOrEmpty(c.FilePath) && ValidateAndApplyHelper.IsSameFilePath(c.FilePath, diagnosticFile))
                .Select(c => c.Line)
                .Distinct()
                .Order()
                .ToList();
            // Declarations other than the reported one are the existing ones, when there are any.
            var existingLines = sameFile.Where(line => line != diagnostic.StartLine).ToList();
            if (existingLines.Count == 0)
            {
                existingLines = sameFile;
            }

            if (existingLines.Count > 0)
            {
                // Worded for both an edit that re-declares the member and a rename onto an existing name (RenameSymbolTests).
                var owner = typeName is null ? "the file" : $"'{typeName}'";
                var declares = existingLines is [var onlyLine]
                    ? $"already declares it with these parameter types at line {onlyLine}"
                    : $"already declares that name at lines {BoundedList(existingLines.Select(line => line.ToString()))}";
                return $"  '{memberName}' collides with an existing declaration: {owner} {declares} of this file, so this change would declare it twice. " +
                    "If the member you wanted is already there, keep it and drop the new one; otherwise use a different name or different parameter types.";
            }

            return $"  '{memberName}' collides with an existing declaration, but its real location could not be found - this may be a genuine duplicate rather than a wrong-path new file.";
        }

        if (elsewhere is [var realLocation])
        {
            facts.Add(new ReadTargetHint($"{realLocation.FilePath}"));
            return $"  A declaration of '{memberName}' already exists at {realLocation.FilePath}:{realLocation.Line}. " +
                $"If '{diagnostic.FilePath}' was meant to be that same file, this path is likely wrong - " +
                $"did you mean to edit {realLocation.FilePath} instead of creating a new file here? " +
                "If this really is meant to be a new, separate declaration, rename it to avoid the collision.";
        }

        return $"  Declarations of '{memberName}' already exist at {BoundedList(elsewhere.Select(c => $"{c.FilePath}:{c.Line}"))}. " +
            $"If '{diagnostic.FilePath}' was meant to be one of those files, this path is likely wrong; " +
            "if this really is meant to be a new, separate declaration, rename it to avoid the collision.";
    }
}

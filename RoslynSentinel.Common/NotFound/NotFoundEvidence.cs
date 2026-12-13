using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.RepoQuery;

namespace RoslynSentinel.Common.NotFound;

/// <summary>
/// Evidence notes for a "not found" tool error, so an agent can tell its own typo or guess from a term that another writer
/// removed. A note states evidence, never a cause, and there is no note when there is no evidence. Operation blobs are
/// searched directly rather than the edit attribution ledger: the ledger is per server, the blob folder is per solution
/// root, so it also shows writes from other windows. Git covers what no blob shows. Never throws.
/// </summary>
public static class NotFoundEvidence
{
    private const string FindingSource = "EditAttribution";
    private const string MainAgentId = "main";
    private const int MinNameLength = 3;
    private const int MaxBlobsOpened = 200;
    private const int MaxReasonChars = 160;
    private const int MaxTermChars = 60;

    private static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(60);
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(5);
    private static readonly Regex BlobTimestamp = new(@"_(\d{8}T\d{6}Z)(?:_(\d{7}))?_", RegexOptions.CultureInvariant | RegexOptions.RightToLeft);

    private static readonly TimeSpan AddedWindow = TimeSpan.FromSeconds(15);

    private enum WriterKind
    {
        Self,
        Foreign,
        Unknown,
    }

    /// <summary>
    /// Notes for the current tool call, read from <see cref="ToolCallContext.Current"/>. Empty unless the error code is a
    /// not-found code and the call carries an agent id, a target file, a mapped term and a solution root. A recorded edit effect for the
    /// same term (<see cref="EditEffectEvidence"/>: needs no agent id or file path) is returned instead of the text note, and
    /// it sets <see cref="ToolCallContext.HasEditEffectFact"/>. Empty when the flag is already set, because a builder embedded
    /// the fact in its message (<see cref="SpeculativeAdvice.Resolve"/>).
    /// </summary>
    public static IReadOnlyList<OtherDataItem> ForCurrentCall(string? errorCode)
    {
        // A builder that already embedded the fact in its message sets the flag, so neither the effect note nor the text note is added twice.
        if (ToolCallContext.Current?.HasEditEffectFact == true)
        {
            return [];
        }

        // Wired here rather than at the two call sites (ToolResultMarshaller, CallToolFailureHandler) so both get the same order: effect note first.
        if (EditEffectEvidence.ForCurrentCall(errorCode) is { Count: > 0 } effectNotes)
        {
            if (ToolCallContext.Current is { } effectContext)
            {
                effectContext.HasEditEffectFact = true;
            }

            return effectNotes;
        }

        var context = ToolCallContext.Current;
        if (context is not { AgentId: { } agentId, TargetFilePath: { } filePath, MissingTerm: { } term, SolutionRoot: { } solutionRoot }
            || errorCode is not (ToolErrorCode.NotFound or ToolErrorCode.MethodNotFound or ToolErrorCode.FileNotFound))
        {
            return [];
        }

        return Find(solutionRoot, filePath, term, agentId, context.SessionId, DateTime.UtcNow);
    }

    /// <summary>
    /// Notes for a zero-hit search, read from <see cref="ToolCallContext.Current"/>. Empty unless the call carries an agent id
    /// and a solution root. A text search with a file scope passes searchedScope and isInScope; notes about files outside that scope get a label.
    /// </summary>
    public static IReadOnlyList<OtherDataItem> ForZeroHitSearch(string? solutionRoot, string term, bool isRegex, string? searchedScope = null, Func<string, bool>? isInScope = null)
    {
        var context = ToolCallContext.Current;
        if (context is not { AgentId: { } agentId } || string.IsNullOrWhiteSpace(solutionRoot))
        {
            return [];
        }

        return FindAcrossFiles(solutionRoot, term, isRegex, agentId, context.SessionId, DateTime.UtcNow, searchedScope: searchedScope, isInScope: isInScope);
    }

    /// <summary>
    /// The evidence search: the operation blobs of the last <paramref name="window"/> (default 60 minutes), then Git. Empty
    /// when neither shows the term leaving the file, or when the caller's writes are the only ones and none removed the term.
    /// The caller's own removal is noted on its own; when it removed the term after a foreign write that also touched it, the
    /// note names the caller's write.
    /// </summary>
    public static IReadOnlyList<OtherDataItem> Find(string solutionRoot, string filePath, string term, string agentId, string? sessionId, DateTime utcNow, TimeSpan? window = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(term) || (IsName(term) && term.Length < MinNameLength))
            {
                return [];
            }

            var (note, callerWrote) = SearchBlobs(solutionRoot, filePath, term, agentId, sessionId, utcNow, window ?? DefaultWindow);
            note ??= callerWrote ? null : GitNote(solutionRoot, filePath, term);
            if (note is null)
            {
                return [];
            }

            return [new OtherDataItem(FindingSource, note, FindingSeverity.Info)];
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Not-found evidence search failed: {ex}");
            return [];
        }
    }

    /// <summary>
    /// The zero-hit evidence search across every file in the window: a note for a foreign write that removed the term from a
    /// file, or for a foreign write that put it on disk less than 15 seconds ago. When searchedScope and isInScope are given, a note about a file outside the scope gets a label naming the scope. Never throws.
    /// </summary>
    public static IReadOnlyList<OtherDataItem> FindAcrossFiles(string solutionRoot, string term, bool isRegex, string agentId, string? sessionId, DateTime utcNow, int maxNotes = 3, string? searchedScope = null, Func<string, bool>? isInScope = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(term)
                || (IsName(term) && term.Length < MinNameLength)
                || (isRegex && term.Length < MinNameLength))
            {
                return [];
            }

            return SearchBlobsAcrossFiles(solutionRoot, term, isRegex, agentId, sessionId, utcNow, maxNotes, searchedScope, isInScope)
                .Select(note => new OtherDataItem(FindingSource, note, FindingSeverity.Info))
                .ToList();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Not-found evidence search across files failed: {ex}");
            return [];
        }
    }

    private static (string? Note, bool CallerWrote) SearchBlobs(string solutionRoot, string filePath, string term, string agentId, string? sessionId, DateTime utcNow, TimeSpan window)
    {
        var dir = Path.Combine(solutionRoot, ".roslynsentinel", "operations");
        if (!Directory.Exists(dir))
        {
            return (null, false);
        }

        var cutoff = utcNow - window;
        var recent = Directory.EnumerateFiles(dir, "*.json")
            .Select(path => (BlobPath: path, Written: TimestampOf(path)))
            .Where(blob => blob.Written >= cutoff)
            .OrderByDescending(blob => blob.Written)
            .ThenByDescending(blob => blob.BlobPath, StringComparer.Ordinal)
            .Take(MaxBlobsOpened);

        var callerWrote = false;
        foreach (var blob in recent)
        {
            using var document = TryParse(blob.BlobPath);
            if (document is null
                || !document.RootElement.TryGetProperty("items", out var items)
                || items.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var item in items.EnumerateArray())
            {
                if (!PathMatches(StringOf(item, "FilePath"), filePath)
                    || StringOf(item, "Outcome") is "Skipped" or "Failed" or "RolledBack")
                {
                    continue;
                }

                var writerSession = StringOf(item, "AppliedBySessionId");
                var writerAgent = StringOf(item, "AppliedByAgentId");
                var kind = Classify(writerSession, writerAgent, sessionId, agentId);
                callerWrote |= kind == WriterKind.Self;
                var afterHolds = Holds(AfterSourceOf(item, items), term);
                var beforeHolds = Holds(StringOf(item, "BeforeSource"), term);
                if (!beforeHolds && !afterHolds)
                {
                    continue;
                }

                if (kind == WriterKind.Self && beforeHolds && !afterHolds)
                {
                    return (OwnRemovalNote(term, filePath, agentId, StringOf(document.RootElement, "toolName"), StringOf(item, "AppliedByReason"), utcNow - blob.Written!.Value), callerWrote);
                }

                // Walking newest first, the first pre-image that still holds the term belongs to the write that removed it.
                // An AfterSource that holds the term means the file still had it after that write, so its removal is in a later write or in none.
                if (kind != WriterKind.Foreign)
                {
                    return (null, callerWrote);
                }

                var otherSession = writerSession is not null && sessionId is not null && !string.Equals(writerSession, sessionId, StringComparison.Ordinal);
                if (afterHolds)
                {
                    return (AfterNote(term, filePath, writerAgent, StringOf(item, "AppliedByAgentType"), otherSession, StringOf(document.RootElement, "toolName"), StringOf(item, "AppliedByReason"), utcNow - blob.Written!.Value), callerWrote);
                }

                return (BlobNote(term, filePath, writerAgent, StringOf(item, "AppliedByAgentType"), otherSession, StringOf(document.RootElement, "toolName"), StringOf(item, "AppliedByReason"), utcNow - blob.Written!.Value), callerWrote);
            }
        }

        return (null, callerWrote);
    }

    /// <summary>
    /// Newest recorded writer per requested path from the operation blobs of the last 60 minutes, one pass over the blobs
    /// (newest first, stopping once every path is found). The blob folder is per solution root, so this also sees writes by
    /// other windows that this server's edit attribution ledger never recorded. A path with no blob writer is absent. Never throws.
    /// </summary>
    internal static IReadOnlyDictionary<string, EditAttribution> LatestBlobWriters(string solutionRoot, IReadOnlyCollection<string> paths, DateTime utcNow)
    {
        var found = new Dictionary<string, EditAttribution>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var dir = Path.Combine(solutionRoot, ".roslynsentinel", "operations");
            if (paths.Count == 0 || !Directory.Exists(dir))
            {
                return found;
            }

            var cutoff = utcNow - DefaultWindow;
            var recent = Directory.EnumerateFiles(dir, "*.json")
                .Select(path => (BlobPath: path, Written: TimestampOf(path)))
                .Where(blob => blob.Written >= cutoff)
                .OrderByDescending(blob => blob.Written)
                .ThenByDescending(blob => blob.BlobPath, StringComparer.Ordinal)
                .Take(MaxBlobsOpened);

            foreach (var blob in recent)
            {
                if (found.Count >= paths.Count)
                {
                    break;
                }

                using var document = TryParse(blob.BlobPath);
                if (document is null
                    || !document.RootElement.TryGetProperty("items", out var items)
                    || items.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var tool = StringOf(document.RootElement, "toolName");
                foreach (var item in items.EnumerateArray())
                {
                    var itemPath = StringOf(item, "FilePath");
                    if (StringOf(item, "Outcome") is "Skipped" or "Failed" or "RolledBack")
                    {
                        continue;
                    }

                    foreach (var path in paths)
                    {
                        if (found.ContainsKey(path) || !PathMatches(itemPath, path))
                        {
                            continue;
                        }

                        var reason = StringOf(item, "AppliedByReason");
                        found[path] = new EditAttribution(
                            0,
                            StringOf(item, "AppliedByAgentId"),
                            StringOf(item, "AppliedByAgentType"),
                            tool,
                            reason is null ? null : Clip(reason, MaxReasonChars),
                            blob.Written!.Value,
                            EditAttributionOp.Write,
                            null,
                            StringOf(item, "AppliedBySessionId"));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Blob last-writer lookup failed: {ex}");
        }

        return found;
    }

    // Scans every recent blob, not only those for one file. The newest explaining blob per file wins; a note comes only where a
    // foreign write would explain the term, and names the caller's own write instead when that write removed the term later.
    // The caller's own removal is also noted on its own, after the foreign notes and within maxNotes.
    private static List<string> SearchBlobsAcrossFiles(string solutionRoot, string term, bool isRegex, string agentId, string? sessionId, DateTime utcNow, int maxNotes, string? searchedScope = null, Func<string, bool>? isInScope = null)
    {
        var notes = new List<string>();
        var dir = Path.Combine(solutionRoot, ".roslynsentinel", "operations");
        if (!Directory.Exists(dir))
        {
            return notes;
        }

        // A file that is too large to scan, or cannot be read, holds nothing as far as this search knows.
        static string? ReadSmallFileOrNull(string path)
        {
            try
            {
                return File.Exists(path) && new FileInfo(path).Length <= 2 * 1024 * 1024 ? File.ReadAllText(path) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        var cutoff = utcNow - DefaultWindow;
        var recent = Directory.EnumerateFiles(dir, "*.json")
            .Select(path => (BlobPath: path, Written: TimestampOf(path)))
            .Where(blob => blob.Written >= cutoff)
            .OrderByDescending(blob => blob.Written)
            .ThenByDescending(blob => blob.BlobPath, StringComparer.Ordinal)
            .Take(MaxBlobsOpened);

        // A note about a file outside the searched scope says so; with no scope given, no note is labelled.
        string ScopeLabelFor(string fullPath) => searchedScope is not null && isInScope is not null && !isInScope(fullPath)
            ? $" (outside the searched scope '{searchedScope}')"
            : string.Empty;

        var notedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ownRemovals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var blob in recent)
        {
            if (notes.Count >= maxNotes)
            {
                break;
            }

            using var document = TryParse(blob.BlobPath);
            if (document is null
                || !document.RootElement.TryGetProperty("items", out var items)
                || items.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var item in items.EnumerateArray())
            {
                var itemPath = StringOf(item, "FilePath");
                if (string.IsNullOrEmpty(itemPath)
                    || StringOf(item, "Outcome") is "Skipped" or "Failed" or "RolledBack")
                {
                    continue;
                }

                var writerSession = StringOf(item, "AppliedBySessionId");
                var writerAgent = StringOf(item, "AppliedByAgentId");
                var kind = Classify(writerSession, writerAgent, sessionId, agentId);
                if (kind == WriterKind.Unknown)
                {
                    continue;
                }

                var fullPath = Path.GetFullPath(Path.IsPathRooted(itemPath) ? itemPath : Path.Combine(solutionRoot, itemPath));
                if (notedFiles.Contains(fullPath))
                {
                    continue;
                }

                var scopeLabel = ScopeLabelFor(fullPath);
                var age = utcNow - blob.Written!.Value;
                var agentType = StringOf(item, "AppliedByAgentType");
                var otherSession = writerSession is not null && sessionId is not null && !string.Equals(writerSession, sessionId, StringComparison.Ordinal);
                var afterHeld = TermHeld(AfterSourceOf(item, items), term, isRegex);
                var beforeHeld = TermHeld(StringOf(item, "BeforeSource"), term, isRegex);
                if (kind == WriterKind.Self)
                {
                    if (ownRemovals.ContainsKey(fullPath))
                    {
                        continue;
                    }

                    if (afterHeld)
                    {
                        // The file still held the term after the caller's write, so no older write explains its absence.
                        notedFiles.Add(fullPath);
                    }
                    else if (beforeHeld)
                    {
                        ownRemovals[fullPath] = OwnRemovalNote(term, itemPath, agentId, StringOf(document.RootElement, "toolName"), StringOf(item, "AppliedByReason"), age);
                    }

                    continue;
                }

                if (ownRemovals.TryGetValue(fullPath, out var ownRemovalNote))
                {
                    if (beforeHeld || afterHeld)
                    {
                        notes.Add(ownRemovalNote + scopeLabel);
                        notedFiles.Add(fullPath);
                    }
                }
                else if (beforeHeld && !afterHeld)
                {
                    notes.Add(BlobNote(term, itemPath, writerAgent, agentType, otherSession, StringOf(document.RootElement, "toolName"), StringOf(item, "AppliedByReason"), age) + scopeLabel);
                    notedFiles.Add(fullPath);
                }
                else if (afterHeld && !TermHeld(ReadSmallFileOrNull(fullPath), term, isRegex))
                {
                    notes.Add(AfterNote(term, itemPath, writerAgent, agentType, otherSession, StringOf(document.RootElement, "toolName"), StringOf(item, "AppliedByReason"), age) + scopeLabel);
                    notedFiles.Add(fullPath);
                }
                else if (age < AddedWindow && TermHeld(ReadSmallFileOrNull(fullPath), term, isRegex))
                {
                    var who = writerAgent is null ? "an unidentified writer" : $"agent `{writerAgent}`";
                    if (agentType is not null)
                    {
                        who += $" (type {agentType})";
                    }

                    if (otherSession)
                    {
                        who += " in another session";
                    }

                    notes.Add($"`{ShortTerm(term)}` appears in `{Path.GetFileName(fullPath)}` on disk as written by {who} {EditAttributionFindings.FormatAge(age)} ago; the server has not loaded it yet - retry{scopeLabel}");
                    notedFiles.Add(fullPath);
                }

                if (notes.Count >= maxNotes)
                {
                    break;
                }
            }
        }

        // The caller's own removals come after the foreign notes, so they never crowd one out under the cap.
        foreach (var (removedPath, removalNote) in ownRemovals)
        {
            if (notes.Count >= maxNotes)
            {
                break;
            }

            if (!notedFiles.Contains(removedPath))
            {
                notes.Add(removalNote + ScopeLabelFor(removedPath));
            }
        }

        return notes;
    }

    private static WriterKind Classify(string? writerSession, string? writerAgent, string? callerSession, string callerAgent)
    {
        if (writerSession is not null && callerSession is not null)
        {
            return string.Equals(writerSession, callerSession, StringComparison.Ordinal) && string.Equals(writerAgent, callerAgent, StringComparison.Ordinal)
                ? WriterKind.Self
                : WriterKind.Foreign;
        }

        if (writerAgent is null)
        {
            return WriterKind.Unknown;
        }

        if (string.Equals(writerAgent, callerAgent, StringComparison.Ordinal))
        {
            return WriterKind.Self;
        }

        // Every window's main session is called main, so without a session id that name does not identify a writer.
        return string.Equals(writerAgent, MainAgentId, StringComparison.Ordinal) ? WriterKind.Unknown : WriterKind.Foreign;
    }

    private static string BlobNote(string term, string filePath, string? agent, string? agentType, bool otherSession, string? tool, string? reason, TimeSpan age)
    {
        var who = agent is null ? "an unidentified writer" : $"agent `{agent}`";
        if (agentType is not null)
        {
            who += $" (type {agentType})";
        }

        if (otherSession)
        {
            who += " in another session";
        }

        var because = reason is null ? string.Empty : $": {Clip(reason, MaxReasonChars)}";
        return $"`{ShortTerm(term)}` was in `{Path.GetFileName(filePath)}` before {who} changed it {EditAttributionFindings.FormatAge(age)} ago via {tool ?? "an unnamed tool"}{because}";
    }

    private static string OwnRemovalNote(string term, string filePath, string agent, string? tool, string? reason, TimeSpan age)
    {
        var because = reason is null ? string.Empty : $": {Clip(reason, MaxReasonChars)}";
        return $"`{ShortTerm(term)}` was in `{Path.GetFileName(filePath)}` before your own write (agent `{agent}`) removed it {EditAttributionFindings.FormatAge(age)} ago via {tool ?? "an unnamed tool"}{because}";
    }

    private static string AfterNote(string term, string filePath, string? agent, string? agentType, bool otherSession, string? tool, string? reason, TimeSpan age)
    {
        var who = agent is null ? "an unidentified writer" : $"agent `{agent}`";
        if (agentType is not null)
        {
            who += $" (type {agentType})";
        }

        if (otherSession)
        {
            who += " in another session";
        }

        var because = reason is null ? string.Empty : $": {Clip(reason, MaxReasonChars)}";
        return $"`{ShortTerm(term)}` was still in `{Path.GetFileName(filePath)}` after {who} changed it {EditAttributionFindings.FormatAge(age)} ago via {tool ?? "an unnamed tool"}{because}; it is not in the file now, so a change that no operation blob records removed it";
    }

    // Only reached when no blob explains the removal, so it covers edits made outside any server and writes older than the window.
    private static string? GitNote(string solutionRoot, string filePath, string term)
    {
        var fullPath = Path.GetFullPath(Path.IsPathRooted(filePath) ? filePath : Path.Combine(solutionRoot, filePath));
        var dir = Path.GetDirectoryName(fullPath);
        if (dir is null || !Directory.Exists(dir))
        {
            return null;
        }

        // The file's blob in HEAD, path relative to its own directory, via libgit2 with a CLI fallback (cat-file blob, which like
        // the old `git show HEAD:./file` prints the raw committed content). Null when HEAD has no such file, as the old non-zero exit.
        var head = RepoQueryProvider.Current?.ReadBlobAtHead(dir, Path.GetFileName(fullPath), GitTimeout);
        if (head is null || !Holds(head, term))
        {
            return null;
        }

        if (File.Exists(fullPath) && Holds(File.ReadAllText(fullPath), term))
        {
            return null;
        }

        return $"`{ShortTerm(term)}` is in `{Path.GetFileName(fullPath)}` at HEAD but not on disk: it was changed since the last commit, writer unknown";
    }

    // internal: EditEffectSeeder windows blobs by the same filename timestamp.
    internal static DateTime? TimestampOf(string blobPath)
    {
        var match = BlobTimestamp.Match(Path.GetFileName(blobPath));
        if (!match.Success
            || !DateTime.TryParseExact(match.Groups[1].Value, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var written))
        {
            return null;
        }

        // A blob written before the fraction segment was added counts as the start of its second.
        return match.Groups[2].Success
            ? written.AddTicks(long.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture))
            : written;
    }

    // A blob may be mid-write by another window, so an unreadable one is skipped rather than failing the search.
    private static JsonDocument? TryParse(string blobPath)
    {
        try
        {
            return JsonDocument.Parse(File.ReadAllBytes(blobPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Returns AfterSource, or for a move destination (AfterSourceFromFilePath) the BeforeSource of the item at that path.</summary>
    private static string? AfterSourceOf(JsonElement item, JsonElement items)
    {
        var inline = StringOf(item, "AfterSource");
        if (inline is not null)
        {
            return inline;
        }

        var sourcePath = StringOf(item, "AfterSourceFromFilePath");
        if (string.IsNullOrEmpty(sourcePath))
        {
            return null;
        }

        foreach (var sibling in items.EnumerateArray())
        {
            if (string.Equals(StringOf(sibling, "FilePath"), sourcePath, StringComparison.OrdinalIgnoreCase))
            {
                return StringOf(sibling, "BeforeSource");
            }
        }

        return null;
    }

    private static string? StringOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // The caller's path may be solution-relative or a bare file name, and a blob's may be absolute.
    private static bool PathMatches(string? itemPath, string filePath)
    {
        if (string.IsNullOrEmpty(itemPath))
        {
            return false;
        }

        var item = NormalizePath(itemPath);
        var target = NormalizePath(filePath);
        return item.Equals(target, StringComparison.OrdinalIgnoreCase)
            || item.EndsWith("/" + target, StringComparison.OrdinalIgnoreCase)
            || target.EndsWith("/" + item, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizePath(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.StartsWith("./", StringComparison.Ordinal) ? normalized[2..] : normalized;
    }

    private static bool IsName(string term) => term.All(c => char.IsLetterOrDigit(c) || c == '_');

    private static bool Holds(string? text, string term)
    {
        if (text is null)
        {
            return false;
        }

        return IsName(term)
            ? Regex.IsMatch(text, $@"\b{Regex.Escape(term)}\b", RegexOptions.CultureInvariant)
            : NormalizeLineEndings(text).Contains(NormalizeLineEndings(term), StringComparison.Ordinal);
    }

    // The text search matches a query both literally and as a regex (a+b is both), so a regex term holds when either does.
    // An invalid or slow pattern matches nothing as a regex rather than failing the search.
    private static bool TermHeld(string? text, string term, bool isRegex)
    {
        if (text is null)
        {
            return false;
        }

        if (Holds(text, term))
        {
            return true;
        }

        if (!isRegex)
        {
            return false;
        }

        try
        {
            return Regex.IsMatch(text, term, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(250));
        }
        catch (Exception ex) when (ex is RegexMatchTimeoutException or ArgumentException)
        {
            return false;
        }
    }

    private static string NormalizeLineEndings(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string ShortTerm(string term)
    {
        var trimmed = term.Trim();
        var lineEnd = trimmed.IndexOf('\n');
        return Clip(lineEnd < 0 ? trimmed : trimmed[..lineEnd].TrimEnd('\r'), MaxTermChars);
    }

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max] + "...";
}

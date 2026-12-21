using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common.NotFound;

/// <summary>
/// The one agent-facing explanation for "this path is not a document of the loaded solution", shared by
/// <see cref="DocumentLookupResult.Describe"/> and the ReadFile / GetMethodSource / GetFileOutline not-found errors.
/// Before this, three copies of the text existed and all of them looked only at the loaded documents, so a file that
/// is on disk but outside the solution (or a directory, or a project file) got the misleading "does not exist anywhere".
/// <see cref="Compose"/> probes the disk for a rooted path and picks the first matching branch. It takes the
/// <see cref="FileCandidate"/>s the lookup feeds it from <see cref="DocumentLookup.FindFileCandidates"/>:
/// 1) a directory; 2) a project/solution file; 3) a file that exists on disk but is outside the loaded solution (with
/// the nearest LoadSolution target); 4) a loaded file with the same name exists; 5) nothing matches at all.
/// </summary>
public static class FileNotFoundMessage
{
    private static readonly string[] ProjectOrSolutionExtensions = [".csproj", ".vbproj", ".fsproj", ".sln", ".slnx"];

    /// <summary>
    /// The not-found message with typed facts: the message states the diagnosis, the facts carry the next steps (rendered into
    /// tool-call hints by the Rendering layer). Branch order: directory, project/solution file, outside the solution, moved by the
    /// server, candidates, current-workspace no match, no similar name.
    /// </summary>
    public static FileNotFoundText Compose(
        string requestedPath, IReadOnlyList<FileCandidate> candidates, int searchedProjectCount,
        IReadOnlyList<DeclaringTypeFile>? declaringTypeFiles = null, string? movedToPath = null, string? movedByTool = null,
        IReadOnlyList<string>? folderFileNames = null)
    {
        var sameNamePaths = candidates.Where(c => c.SameFileName).Select(c => c.Path).ToList();
        var diskResult = TryDiskBranchWithFacts(requestedPath, sameNamePaths);
        if (diskResult is not null)
        {
            return diskResult;
        }

        if (movedToPath is not null && movedByTool is not null)
        {
            var movedText = $"File '{requestedPath}' was moved to '{movedToPath}' by an earlier {movedByTool} call in this session" +
                            (movedByTool == "RenameSymbol" ? " (a rename of the type it declares)" : string.Empty) + $". The file is now at '{movedToPath}'.\n  - {movedToPath}";
            return new FileNotFoundText(movedText, [new FileNotFoundHint(FileNotFoundHintKey.MovedByServer, movedToPath)]);
        }

        var declaring = DeclaringTypeSentence(declaringTypeFiles);
        var intro = declaring + $"File '{requestedPath}' was not found in the loaded solution (searched {searchedProjectCount} project(s) by exact path, bare file name and similar file name; path comparison ignores case, so casing is not the cause). ";
        if (candidates.Count > 0)
        {
            var text = intro;
            if (sameNamePaths.Count > 0)
            {
                text += "A file with the same name exists at a different path. ";
            }

            text += "Did you mean one of these?";
            foreach (var candidate in candidates)
            {
                text += $"\n  - {candidate.Path}";
            }

            var message = text + "\nRetry with the exact path of the file you meant. " + SpeculativeAdvice.ResolveForFile("If none of these is the file you meant, it does not exist in this solution.");
            return new FileNotFoundText(message, candidates.Select(c => new FileNotFoundHint(FileNotFoundHintKey.Candidate, c.Path)).ToList());
        }

        // Current workspace (arm H of plan_error_policy_pointer, Step 11g): the server has validated the call and searched the whole solution, so the text leads with that fact.
        if (OperationContext.Current?.WorkspaceCurrent == true)
        {
            return new FileNotFoundText(WorkspaceCurrentNoMatchText(requestedPath, searchedProjectCount, declaring, folderFileNames), []);
        }

        var notFound = intro + "No file in the solution has a similar name. " + SpeculativeAdvice.ResolveForFile("A file read earlier under this name may since have been renamed or moved.");
        return new FileNotFoundText(notFound, [new FileNotFoundHint(FileNotFoundHintKey.NoSimilarName)]);
    }

    // The typed-fact twin of TryDiskBranch: the directory, project/solution and outside-solution branches as a FileNotFoundText with their facts, or null.
    private static FileNotFoundText? TryDiskBranchWithFacts(string requestedPath, IReadOnlyList<string> sameNamePaths)
    {
        if (!IsRooted(requestedPath))
        {
            return null;
        }

        if (SafeDirectoryExists(requestedPath))
        {
            return new FileNotFoundText(
                $"'{requestedPath}' is a directory, not a file. Pass the path of a source file inside it.",
                [new FileNotFoundHint(FileNotFoundHintKey.IsDirectory)]);
        }

        if (SafeFileExists(requestedPath))
        {
            if (ProjectOrSolutionExtensions.Contains(Path.GetExtension(requestedPath), PathComparison.Comparer))
            {
                return new FileNotFoundText(
                    $"'{requestedPath}' is a project/solution file, not a source document; this tool reads source files (.cs) of the loaded solution.",
                    []);
            }

            return OutsideSolutionComposed(requestedPath, sameNamePaths);
        }

        return null;
    }

    // The typed-fact twin of OutsideSolutionText: the load-target sentence is replaced by an OutsideSolution fact carrying the target.
    private static FileNotFoundText OutsideSolutionComposed(string requestedPath, IReadOnlyList<string> sameNamePaths)
    {
        var text = $"'{requestedPath}' exists on disk but is outside the loaded solution (it is not part of any loaded project).";
        var target = FindNearestLoadTarget(requestedPath);
        if (target is null)
        {
            text += " No .sln, .slnx or .csproj was found in its directory or above it, so there is nothing to load for it.";
        }

        if (sameNamePaths.Count > 0)
        {
            text += " A file with the same name exists in the loaded solution; if you meant that one, retry with its exact path:\n" +
                    string.Join("\n", sameNamePaths.Select(c => $"  - {c}"));
        }

        var hints = new List<FileNotFoundHint>();
        if (target is not null)
        {
            hints.Add(new FileNotFoundHint(FileNotFoundHintKey.OutsideSolution, target));
        }

        hints.AddRange(sameNamePaths.Select(p => new FileNotFoundHint(FileNotFoundHintKey.Candidate, p)));
        return new FileNotFoundText(text, hints);
    }

    private static string DeclaringTypeSentence(IReadOnlyList<DeclaringTypeFile>? declaringTypeFiles)
    {
        if (declaringTypeFiles is null || declaringTypeFiles.Count == 0)
        {
            return string.Empty;
        }

        var typeName = declaringTypeFiles[0].TypeName;
        if (declaringTypeFiles.Count == 1)
        {
            return $"Type '{typeName}' is declared in {declaringTypeFiles[0].FilePath}. ";
        }

        return $"Type '{typeName}' is declared in {declaringTypeFiles.Count} files: {string.Join("; ", declaringTypeFiles.Select(d => d.FilePath))}. ";
    }

    // The no-candidates text for a current workspace: the well-formed-call fact first, then the declaring-type sentence (when any), then the search facts. The
    // "renamed or moved" hedge is dropped; a recorded edit-effect fact for the target file (ResolveForFile) still follows. The requested path is shown solution-relative
    // when the call context knows the solution root (the path as given otherwise). With folderFileNames the folder file list follows.
    private static string WorkspaceCurrentNoMatchText(string requestedPath, int searchedProjectCount, string declaring, IReadOnlyList<string>? folderFileNames)
    {
        var shownPath = EditEffectNames.DisplayPath(requestedPath, OperationContext.Current?.SolutionRoot);
        var text = $"Your tool call and file path were well-formed, but file `{shownPath}` does not exist in the solution. " + declaring +
                   $"Searched {searchedProjectCount} project(s) by exact path, bare file name and similar file name; path comparison ignores case, so casing is not the cause; no file in the solution has a similar name.";
        var effectFact = SpeculativeAdvice.ResolveForFile(string.Empty);
        if (effectFact.Length > 0)
        {
            text += " " + effectFact;
        }

        return folderFileNames is null ? text : text + " " + FolderInventoryText(shownPath, folderFileNames);
    }

    /// <summary>The most file names one folder inventory lists; a longer folder says "first 30 of N".</summary>
    internal const int MaxFolderInventoryNames = 30;

    // The files of the folder the missing path names, as a fact. shownPath is the requested path as displayed in the lead sentence (solution-relative when
    // it lies under the solution root); its directory part names the folder, and none (or the solution root itself) names the solution root folder.
    // Names are file names only, de-duplicated and sorted ordinal-ignoring-case, at most MaxFolderInventoryNames.
    private static string FolderInventoryText(string shownPath, IReadOnlyList<string> folderFileNames)
    {
        var directory = Path.GetDirectoryName(shownPath);
        var folder = string.IsNullOrEmpty(directory)
            ? "the solution root folder"
            : $"`{directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)}{Path.DirectorySeparatorChar}`";
        var names = folderFileNames
            .Distinct(PathComparison.Comparer)
            .OrderBy(n => n, PathComparison.Comparer)
            .ToList();
        if (names.Count == 0)
        {
            return $"No file in the solution is in {folder}.";
        }

        var noun = names.Count == 1 ? "file" : "files";
        var shown = names.Take(MaxFolderInventoryNames).ToList();
        var count = names.Count > shown.Count ? $"{names.Count} {noun} (first {shown.Count} of {names.Count})" : $"{names.Count} {noun}";
        return $"{char.ToUpperInvariant(folder[0])}{folder[1..]} contains {count}: {string.Join(", ", shown)}";
    }

    /// <summary>
    /// Walks up from the file's directory: at each level the alphabetically first .sln/.slnx wins, else the first .csproj.
    /// Null when nothing is found up to the root or the disk cannot be read.
    /// </summary>
    private static string? FindNearestLoadTarget(string filePath)
    {
        try
        {
            var directory = Path.GetDirectoryName(filePath);
            while (!string.IsNullOrEmpty(directory))
            {
                var files = Directory.Exists(directory)
                    ? Directory.EnumerateFiles(directory).OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToList()
                    : [];
                var solution = files.FirstInOrderOrDefault(f => HasExtension(f, ".sln") || HasExtension(f, ".slnx"));
                if (solution is not null)
                {
                    return solution;
                }

                var project = files.FirstInOrderOrDefault(f => HasExtension(f, ".csproj"));
                if (project is not null)
                {
                    return project;
                }

                directory = Path.GetDirectoryName(directory);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Unreadable disk state is treated as "nothing found".
        }

        return null;
    }

    private static bool HasExtension(string path, string extension) => string.Equals(Path.GetExtension(path), extension, PathComparison.Comparison);

    private static bool IsRooted(string path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool SafeDirectoryExists(string path)
    {
        try
        {
            return Directory.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool SafeFileExists(string path)
    {
        try
        {
            return File.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}

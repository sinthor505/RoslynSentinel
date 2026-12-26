using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Core.Lookup;

/// <summary>What <see cref="NonProjectFile.Classify"/> decided about a path.</summary>
public enum NonProjectFileStatus
{
    /// <summary>No file exists at the path.</summary>
    Missing,

    /// <summary>The file exists and a loaded project owns it as a document (the document lookup, not this helper, serves it).</summary>
    ProjectDocument,

    /// <summary>The file exists, no project owns it, but it lies outside the solution root.</summary>
    OutsideSolutionRoot,

    /// <summary>A .cs file in a loaded project's folder that is not a document of it (for example removed by Compile Remove): the write chokepoint would compile it as part of that project, so it is not edited as text.</summary>
    ExcludedFromProject,

    /// <summary>The file exists under the solution root, no project owns it and its first bytes contain a NUL, so it is not plain text.</summary>
    NotPlainText,

    /// <summary>The file exists under the solution root, no project owns it and it is plain text (a .cs/.csx file included): the text edit tools may edit it without a compile gate.</summary>
    EligibleText,
}

/// <summary>
/// The one decision about an existing file no loaded project owns, shared by the text edit tools (ReplaceSnippet, ReplaceRange)
/// and DeleteFile so they agree. Sits beside <see cref="DocumentLookup"/>, which answers the project-document half.
/// The rules: a file exists when File.Exists is true for the validated absolute path (<see cref="ExistsOnDisk"/>); it is
/// "non-project" when no document of the solution has that path; it is editable as text when it lies under the solution
/// root, is not binary and is not a .cs file inside a project folder. There is no compile gate for such a file: the write
/// chokepoint's validation skips a path that no project contains and warns for .cs/.csx (UncheckedPathFindings.BuildUncheckedFindings).
/// A project that failed to load is not detected here: the write chokepoint refuses every source write while the load failure stands.
/// </summary>
public static class NonProjectFile
{
    private const int BinarySniffBytes = 8000;

    /// <summary>
    /// True when a file exists at the validated absolute <paramref name="path"/>. It is only the file-exists test used by Classify and by
    /// DeleteFile's Missing check; DeleteFile refuses OutsideSolutionRoot via Classify.
    /// </summary>
    public static bool ExistsOnDisk(FilePathWrapper path)
        => !string.IsNullOrWhiteSpace(path.Absolute) && File.Exists(path.Absolute);

    /// <summary>
    /// Classifies <paramref name="path"/> (already resolved with ResolveFromWire). <paramref name="solution"/> may be null (no project owns
    /// anything then); <paramref name="solutionRoot"/> is the directory of the loaded solution, null when none is known (every
    /// existing file then counts as outside the root).
    /// </summary>
    public static NonProjectFileStatus Classify(Solution? solution, string? solutionRoot, FilePathWrapper path)
    {
        if (!ExistsOnDisk(path))
        {
            return NonProjectFileStatus.Missing;
        }

        if (solution is not null && solution.GetDocumentIdsWithFilePath(path.Absolute).Length > 0)
        {
            return NonProjectFileStatus.ProjectDocument;
        }

        if (!IsUnderRoot(path.Absolute, solutionRoot))
        {
            return NonProjectFileStatus.OutsideSolutionRoot;
        }

        // .csx is never a compile item, so only .cs is refused here.
        // TODO: a .cs excluded from its project's compile cannot be edited as text; it needs the write chokepoint (validation and in-memory fold) to skip it instead of adding it to the project.
        if (solution is not null
            && string.Equals(Path.GetExtension(path.Absolute), ".cs", PathComparison.Comparison)
            && SolutionProjectLocator.FindContainingProject(solution, path.Absolute) is not null)
        {
            return NonProjectFileStatus.ExcludedFromProject;
        }

        return LooksBinary(path.Absolute) ? NonProjectFileStatus.NotPlainText : NonProjectFileStatus.EligibleText;
    }

    /// <summary>
    /// For a <see cref="NonProjectFileStatus.ProjectDocument"/> path: whether the text edit tools may edit it as plain text because
    /// every project lists it only as a non-source item (AdditionalFiles, .editorconfig). <see cref="NonProjectFileStatus.ProjectDocument"/>
    /// means a source document holds the path (the document lookup serves it). The other results are the reasons it is not edited as
    /// text: <see cref="NonProjectFileStatus.ExcludedFromProject"/> for a .cs item (the write chokepoint would compile it),
    /// <see cref="NonProjectFileStatus.OutsideSolutionRoot"/> and <see cref="NonProjectFileStatus.NotPlainText"/>.
    /// </summary>
    public static NonProjectFileStatus ClassifyNonSourceItem(Solution solution, string? solutionRoot, FilePathWrapper path)
    {
        var ids = solution.GetDocumentIdsWithFilePath(path.Absolute);
        if (ids.IsEmpty || ids.Any(id => solution.GetDocument(id) != null))
        {
            return NonProjectFileStatus.ProjectDocument;
        }

        if (!IsUnderRoot(path.Absolute, solutionRoot))
        {
            return NonProjectFileStatus.OutsideSolutionRoot;
        }

        if (string.Equals(Path.GetExtension(path.Absolute), ".cs", PathComparison.Comparison))
        {
            return NonProjectFileStatus.ExcludedFromProject;
        }

        return LooksBinary(path.Absolute) ? NonProjectFileStatus.NotPlainText : NonProjectFileStatus.EligibleText;
    }

    private static bool IsUnderRoot(string absolutePath, string? solutionRoot)
    {
        if (string.IsNullOrWhiteSpace(solutionRoot))
        {
            return false;
        }

        var root = Path.GetFullPath(solutionRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(absolutePath).StartsWith(root, PathComparison.Comparison);
    }

    private static bool LooksBinary(string absolutePath)
    {
        try
        {
            using var stream = new FileStream(absolutePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[BinarySniffBytes];
            var read = stream.Read(buffer, 0, buffer.Length);
            return Array.IndexOf(buffer, (byte)0, 0, read) >= 0;
        }
        catch (IOException)
        {
            // unreadable now: not binary evidence; the edit path reports the real read failure
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}

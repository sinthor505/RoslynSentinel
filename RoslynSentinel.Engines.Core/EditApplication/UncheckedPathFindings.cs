using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Snippets;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>
/// Warning findings for the paths the write chokepoint could not compile-check: .cs and .csx paths no loaded project covers,
/// and new .cs paths a multi-targeted project did not reach for every target.
/// </summary>
public static class UncheckedPathFindings
{
    /// <summary><see cref="OtherDataItem.Source"/> of the warning for a .cs path that no compile check covered.</summary>
    public const string UncheckedFindingSource = "CompileCheck";

    /// <summary>
    /// The .cs and .csx paths among <paramref name="paths"/> that validation skips: <paramref name="solution"/> has no document
    /// for them and, for .cs, no project directory contains them (.csx is never compiled), so there is no compilation to check them against.
    /// </summary>
    private static IReadOnlyList<FilePathWrapper> FindUncheckedPaths(Solution solution, IEnumerable<FilePathWrapper> paths)
        => paths.Where(path =>
            {
                var extension = Path.GetExtension((string)path);
                var isScript = string.Equals(extension, ".csx", StringComparison.OrdinalIgnoreCase);
                return (isScript || string.Equals(extension, ".cs", StringComparison.OrdinalIgnoreCase))
                    && solution.GetDocumentIdsWithFilePath(path).IsEmpty
                    && (isScript || SolutionProjectLocator.FindContainingProject(solution, path) == null);
            })
            .ToList();

    /// <summary>
    /// One Warning finding per path of <see cref="FindUncheckedPaths"/>, then one per new .cs path of a multi-targeted project
    /// for the targets it did not reach; each names the file, never its folders.
    /// </summary>
    public static IReadOnlyList<OtherDataItem> BuildUncheckedFindings(Solution solution, IEnumerable<FilePathWrapper> paths)
    {
        var all = paths.ToList();
        var findings = FindUncheckedPaths(solution, all)
            .Select(path => new OtherDataItem(UncheckedFindingSource,
                $"{Path.GetFileName((string)path)}: no loaded project contains this path; it was not compile-checked.",
                FindingSeverity.Warning))
            .ToList();
        foreach (var path in all)
        {
            if (FindUncheckedTargets(solution, path) is { Count: > 0 } targets)
            {
                findings.Add(new OtherDataItem(UncheckedFindingSource,
                    $"{Path.GetFileName((string)path)}: not compile-checked for target project(s) {string.Join(", ", targets)}; the loaded workspace holds it for one target only until LoadSolution with forceReload.",
                    FindingSeverity.Warning));
            }
        }

        return findings;
    }

    // The sibling targets of the project a new .cs file was added to. A new file has no document, or (after the fold) one in
    // that project only; a file already in another target is not new.
    private static List<string> FindUncheckedTargets(Solution solution, FilePathWrapper path)
    {
        if (!string.Equals(Path.GetExtension((string)path), ".cs", StringComparison.OrdinalIgnoreCase)
            || SolutionProjectLocator.FindContainingProject(solution, path) is not { FilePath: { } projectFile } owner
            || solution.GetDocumentIdsWithFilePath(path).Any(id => id.ProjectId != owner.Id))
        {
            return [];
        }

        return solution.Projects
            .Where(p => p.Id != owner.Id && string.Equals(p.FilePath, projectFile, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Name)
            .ToList();
    }

}

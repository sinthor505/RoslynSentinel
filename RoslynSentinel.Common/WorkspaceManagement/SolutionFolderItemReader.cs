using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.Data;

namespace RoslynSentinel.Common.WorkspaceManagement;

/// <summary>
/// Reads the solution-folder file entries from a classic .sln file on disk.
/// </summary>
internal static class SolutionFolderItemReader
{
    /// <summary>
    /// Relative paths of files attached via the .sln's Solution Folders (i.e. lines inside a
    /// <c>ProjectSection(SolutionItems)</c> block), paired with the enclosing folder's name.
    /// MSBuildWorkspace never represents these as Roslyn Projects/Documents -> <c>Solution.Projects</c>
    /// only contains real buildable projects -> so tools built on top of it (SearchSolutionText,
    /// ListSolutionItems(kind: files)) can never see them. This reads the raw .sln text directly
    /// to surface them instead. Classic .sln format only; .slnx (XML) solutions and in-memory/test
    /// solutions (no real .sln backing) return an empty list.
    /// </summary>
    public static List<SolutionFolderItem> Read(Solution? solution, string? solutionPath)
    {
        var slnPath = solution?.FilePath ?? solutionPath;
        if (string.IsNullOrEmpty(slnPath) || !slnPath.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || !File.Exists(slnPath))
        {
            return [];
        }

        var items = new List<SolutionFolderItem>();
        var currentFolderName = "";
        var inSolutionItemsSection = false;

        foreach (var rawLine in File.ReadLines(slnPath))
        {
            var line = rawLine.Trim();

            if (line.StartsWith("Project(", StringComparison.Ordinal))
            {
                // Project("{TYPE-GUID}") = "Name", "Path-or-Name", "{PROJECT-GUID}"
                var eq = line.IndexOf('=');
                if (eq >= 0)
                {
                    var firstField = line[(eq + 1)..].Split(',').FirstInOrderOrDefault();
                    currentFolderName = firstField?.Trim().Trim('"') ?? "";
                }
                continue;
            }

            if (line.StartsWith("ProjectSection(SolutionItems)", StringComparison.OrdinalIgnoreCase))
            {
                inSolutionItemsSection = true;
                continue;
            }

            if (line.StartsWith("EndProjectSection", StringComparison.OrdinalIgnoreCase))
            {
                inSolutionItemsSection = false;
                continue;
            }

            if (inSolutionItemsSection)
            {
                // Each line is "relative\path = relative\path" (the two sides are always identical).
                var eq = line.IndexOf('=');
                if (eq > 0)
                {
                    var relativePath = line[..eq].Trim();
                    if (!string.IsNullOrEmpty(relativePath))
                    {
                        items.Add(new SolutionFolderItem(relativePath, currentFolderName));
                    }
                }
            }
        }

        return items;
    }
}

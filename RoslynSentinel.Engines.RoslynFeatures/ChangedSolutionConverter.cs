using Microsoft.CodeAnalysis;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.RoslynFeatures;

public static class ChangedSolutionConverter
{
    public static async Task<FeatureResult> ConvertAsync(Solution original, Solution changed, ProviderKey provider, string? solutionRoot, CancellationToken ct)
    {
        var solutionChanges = changed.GetChanges(original);
        if (solutionChanges.GetAddedProjects().Any() || solutionChanges.GetRemovedProjects().Any())
        {
            return Refuse(FeatureOutcome.UnsupportedChange, provider);
        }

        var textByPath = new Dictionary<FilePathWrapper, string>();
        var projectsByPath = new Dictionary<FilePathWrapper, List<string>>();
        var conflictingPaths = new HashSet<FilePathWrapper>();
        var deletes = new List<FilePathWrapper>();
        var deleteSet = new HashSet<FilePathWrapper>();
        var contributingProjects = new List<string>();
        var createsFiles = false;

        foreach (var projectChange in solutionChanges.GetProjectChanges())
        {
            ct.ThrowIfCancellationRequested();
            if (HasNonDocumentChange(projectChange))
            {
                return Refuse(FeatureOutcome.UnsupportedChange, provider);
            }

            var projectName = projectChange.NewProject.Name;
            var writesBefore = textByPath.Count + projectsByPath.Sum(p => p.Value.Count);
            var deletesBefore = deletes.Count;

            void AddWrite(string rawPath, string text)
            {
                var key = new FilePathWrapper(rawPath, solutionRoot);
                if (textByPath.TryGetValue(key, out var existing))
                {
                    if (!string.Equals(existing, text, StringComparison.Ordinal))
                    {
                        conflictingPaths.Add(key);
                    }

                    projectsByPath[key].Add(projectName);
                    return;
                }

                textByPath[key] = text;
                projectsByPath[key] = [projectName];
            }

            void AddDelete(string rawPath)
            {
                var key = new FilePathWrapper(rawPath, solutionRoot);
                if (deleteSet.Add(key))
                {
                    deletes.Add(key);
                }
            }

            foreach (var id in projectChange.GetRemovedDocuments())
            {
                var rawPath = RawPath(original.GetDocument(id)!);
                if (rawPath is null || HeldByAnother(changed, rawPath, id))
                {
                    return Refuse(FeatureOutcome.UnsupportedChange, provider);
                }

                AddDelete(rawPath);
            }

            foreach (var id in projectChange.GetAddedDocuments())
            {
                var doc = changed.GetDocument(id)!;
                var rawPath = RawPath(doc);
                if (rawPath is null)
                {
                    return Refuse(FeatureOutcome.UnsupportedChange, provider);
                }

                if (original.GetDocumentIdsWithFilePath(rawPath).Length > 0)
                {
                    return Refuse(FeatureOutcome.PathAlreadyExists, provider);
                }

                AddWrite(rawPath, (await doc.GetTextAsync(ct).ConfigureAwait(false)).ToString());
                createsFiles = true;
            }

            foreach (var id in projectChange.GetChangedDocuments())
            {
                var oldDoc = original.GetDocument(id)!;
                var newDoc = changed.GetDocument(id)!;
                var oldRaw = RawPath(oldDoc);
                if (oldRaw is null)
                {
                    return Refuse(FeatureOutcome.UnsupportedChange, provider);
                }

                var newPathProperty = newDoc.FilePath;
                var pathChanged = !string.IsNullOrWhiteSpace(newPathProperty)
                    && new FilePathWrapper(newPathProperty, solutionRoot) != new FilePathWrapper(oldRaw, solutionRoot);
                var nameChanged = !string.Equals(oldDoc.Name, newDoc.Name, StringComparison.Ordinal);
                var newText = (await newDoc.GetTextAsync(ct).ConfigureAwait(false)).ToString();

                if (!pathChanged && !nameChanged)
                {
                    if (!oldDoc.Folders.SequenceEqual(newDoc.Folders, StringComparer.Ordinal))
                    {
                        // A folders-only change has no certain disk meaning; refuse rather than guess.
                        return Refuse(FeatureOutcome.UnsupportedChange, provider);
                    }

                    var oldText = (await oldDoc.GetTextAsync(ct).ConfigureAwait(false)).ToString();
                    // Roslyn flags a document as changed after a text-identical round trip; skip those.
                    if (!string.Equals(oldText, newText, StringComparison.Ordinal))
                    {
                        AddWrite(oldRaw, newText);
                    }

                    continue;
                }

                var newRaw = pathChanged ? newPathProperty! : Path.Combine(Path.GetDirectoryName(oldRaw) ?? string.Empty, newDoc.Name);
                if (new FilePathWrapper(newRaw, solutionRoot) == new FilePathWrapper(oldRaw, solutionRoot))
                {
                    return Refuse(FeatureOutcome.CaseOnlyRename, provider);
                }

                if (original.GetDocumentIdsWithFilePath(newRaw).Length > 0)
                {
                    return Refuse(FeatureOutcome.PathAlreadyExists, provider);
                }

                if (HeldByAnother(changed, oldRaw, id))
                {
                    return Refuse(FeatureOutcome.UnsupportedChange, provider);
                }

                AddDelete(oldRaw);
                AddWrite(newRaw, newText);
                createsFiles = true;
            }

            var writesAfter = textByPath.Count + projectsByPath.Sum(p => p.Value.Count);
            if (writesAfter != writesBefore || deletes.Count != deletesBefore)
            {
                contributingProjects.Add(projectName);
            }
        }

        if (conflictingPaths.Count > 0)
        {
            var conflicting = conflictingPaths.SelectMany(p => projectsByPath[p]).Distinct(StringComparer.Ordinal).ToList();
            return new FeatureResult { Outcome = FeatureOutcome.DivergentLinkedTexts, Provider = provider, ConflictingProjects = conflicting };
        }

        if (textByPath.Count == 0 && deletes.Count == 0)
        {
            return Refuse(FeatureOutcome.NoActionOffered, provider);
        }

        if (deletes.Any(textByPath.ContainsKey))
        {
            // The same path is both deleted and written (swap-style rename); uncertain, so refuse.
            return Refuse(FeatureOutcome.UnsupportedChange, provider);
        }

        var changes = new DocumentChangeSet();
        foreach (var (path, text) in textByPath)
        {
            changes[path] = text;
        }

        var distinctProjects = contributingProjects.Distinct(StringComparer.Ordinal).ToList();
        return new FeatureResult
        {
            Outcome = FeatureOutcome.Changed,
            Provider = provider,
            Changes = changes,
            DeletePaths = deletes,
            CreatesFiles = createsFiles,
            ProjectName = distinctProjects.Count > 0 ? distinctProjects[0] : null,
            OtherProjects = distinctProjects.Skip(1).ToList(),
        };
    } // TODO: implement (Step 4)

    private static FeatureResult Refuse(FeatureOutcome outcome, ProviderKey provider) => new() { Outcome = outcome, Provider = provider };

    // A path another document of the solution still holds (a linked file); deleting or moving it would break that document.
    private static bool HeldByAnother(Solution solution, string rawPath, DocumentId self)
        => solution.GetDocumentIdsWithFilePath(rawPath).Any(other => other != self);

    // The document's file path, or project directory + Folders + Name when it has none; null when neither is known (never a bare name).
    private static string? RawPath(Document doc)
    {
        var filePath = doc.FilePath;
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            return filePath;
        }

        var projectPath = doc.Project.FilePath;
        var projectDirectory = string.IsNullOrWhiteSpace(projectPath) ? null : Path.GetDirectoryName(projectPath);
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            return null;
        }

        return Path.Combine(new[] { projectDirectory }.Concat(doc.Folders).Append(doc.Name).ToArray());
    }

    private static bool HasNonDocumentChange(ProjectChanges change)
    {
        var oldProject = change.OldProject;
        var newProject = change.NewProject;
        return change.GetAddedMetadataReferences().Any()
            || change.GetRemovedMetadataReferences().Any()
            || change.GetAddedProjectReferences().Any()
            || change.GetRemovedProjectReferences().Any()
            || change.GetAddedAnalyzerReferences().Any()
            || change.GetRemovedAnalyzerReferences().Any()
            || change.GetAddedAdditionalDocuments().Any()
            || change.GetRemovedAdditionalDocuments().Any()
            || change.GetChangedAdditionalDocuments().Any()
            || change.GetAddedAnalyzerConfigDocuments().Any()
            || change.GetRemovedAnalyzerConfigDocuments().Any()
            || change.GetChangedAnalyzerConfigDocuments().Any()
            || !Equals(oldProject.CompilationOptions, newProject.CompilationOptions)
            || !Equals(oldProject.ParseOptions, newProject.ParseOptions)
            || !string.Equals(oldProject.Name, newProject.Name, StringComparison.Ordinal)
            || !string.Equals(oldProject.AssemblyName, newProject.AssemblyName, StringComparison.Ordinal);
    }
}
